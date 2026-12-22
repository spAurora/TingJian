using System;
using System.IO;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;

// The recognizers run out of process, so a failed native provider can be
// replaced without taking the editor down. Never pass audio on a command line.
sealed class Model : IDisposable
{
    Process process;
    BinaryWriter input;
    StreamReader output;
    public readonly string Label;
    public bool Alive
    {
        get
        {
            try
            {
                return process != null && !process.HasExited;
            }
            catch
            {
                return false;
            }
        }
    }

    public Model(bool gpu, bool second)
    {
        string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Engine");
        if (gpu)
            dir = Path.Combine(dir, "cuda");
        var psi = new ProcessStartInfo(Path.Combine(dir, "ListenCore.exe"), (gpu ? "cuda" : "cpu") + (second ? " qwen" : ""))
        {
            CreateNoWindow = true,
            WorkingDirectory = dir,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false)
        };
        try
        {
            process = Process.Start(psi);
            process.ErrorDataReceived += (o, e) =>
            {
            };
            process.BeginErrorReadLine();
            input = new BinaryWriter(process.StandardInput.BaseStream);
            output = process.StandardOutput;
            var msg = Read(gpu ? 30000 : 90000);
            if (!msg.StartsWith("READY "))
                throw new IOException("模型启动失败");
            Label = msg.Substring(6);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    string Read(int timeout)
    {
        var t = output.ReadLineAsync();
        if (!t.Wait(timeout))
            throw new TimeoutException("模型响应超时");
        if (string.IsNullOrEmpty(t.Result))
            throw new IOException("识别进程已退出");
        return t.Result;
    }

    public string Send(byte[] b)
    {
        input.Write(b.Length);
        if (b.Length != 0)
            input.Write(b);
        input.Flush();
        var s = Read(b.Length > 64000 ? 120000 : 45000);
        if (s[0] != 'P' && s[0] != 'F')
            throw new InvalidDataException("模型返回异常");
        return s;
    }

    public void Dispose()
    {
        try
        {
            if (process != null)
            {
                if (!process.HasExited)
                    process.Kill();
                process.Dispose();
            }
        }
        catch
        {
        }

        process = null;
    }
}

sealed class Pipeline
{
    // One owner for each model. Order is determined by audio, not by which
    // pass completes first. The UI stores a replaceable paragraph per ID.
    class Job
    {
        public int Id;
        public byte[] Pcm;
        public string Draft;
    }

    readonly BlockingCollection<byte[]> frames = new BlockingCollection<byte[]>(600);
    readonly BlockingCollection<Job> jobs = new BlockingCollection<Job>(10);
    readonly Model online, review;
    readonly Action<int, string> update;
    readonly Action<string> warning;
    readonly Action finished;
    readonly string source;
    public volatile bool Cancel, Failed, NoReview;
    public volatile int Progress, Peak, Pending;
    public long Samples;
    public Pipeline(Model live, Model qwen, string file, Action<int, string> change, Action<string> warn, Action done)
    {
        online = live;
        review = qwen;
        source = file;
        update = change;
        warning = warn;
        finished = done;
        NoReview = qwen == null || !qwen.Alive;
    }

    public void Start()
    {
        Task.Factory.StartNew(Review, TaskCreationOptions.LongRunning);
        Task.Factory.StartNew(Recognize, TaskCreationOptions.LongRunning);
        if (source != null)
            Task.Factory.StartNew(Import, TaskCreationOptions.LongRunning);
    }

    public void Audio(byte[] bytes, int count)
    {
        if (count < 2 || Failed || frames.IsAddingCompleted)
            return;
        var copy = new byte[count & ~1];
        Buffer.BlockCopy(bytes, 0, copy, 0, copy.Length);
        try
        {
            if (!frames.TryAdd(copy))
                Fail("识别积压过多，已停止接收声音。请稍后重新开始。");
        }
        catch (InvalidOperationException)
        {
        }
    }

    public void Break()
    {
        try
        {
            if (!frames.TryAdd(new byte[0]))
                Fail("缓冲区已满，请重新开始。");
        }
        catch (InvalidOperationException)
        {
        }
    }

    public void End()
    {
        frames.CompleteAdding();
    }

    void Fail(string msg)
    {
        Failed = true;
        warning(msg);
        End();
    }

    void Import()
    {
        try
        {
            using (var reader = new MediaFoundationReader(source))
            using (var conv = new MediaFoundationResampler(reader, new WaveFormat(16000, 16, 1)))
            {
                conv.ResamplerQuality = 45;
                int n;
                long bytes = 0;
                Duration = reader.TotalTime.TotalSeconds;
                while (!Cancel && !Failed)
                {
                    var b = new byte[3200];
                    n = conv.Read(b, 0, b.Length);
                    if (n <= 0)
                        break;
                    if (n < b.Length)
                        Array.Resize(ref b, n & ~1);
                    while (!Cancel && !Failed && !frames.TryAdd(b, 100))
                    {
                    }

                    bytes += n;
                }

                if (bytes == 0 && !Cancel)
                    warning("音频中没有可读取的声音。");
            }
        }
        catch (Exception)
        {
            if (!Failed)
                warning("音频读取失败，请检查文件或改用 WAV、MP3 格式。");
        }
        finally
        {
            End();
        }
    }

    static string Clean(string s)
    {
        return Regex.Replace(s.Trim(), @"(?<=[，。？！、；：])\s+(?=[\u3400-\u9fff])", "");
    }

    static bool Bad(string result, string draft)
    {
        return string.IsNullOrWhiteSpace(result) || result.Length > Math.Max(50, draft.Length * 4 + 10) || Regex.IsMatch(result, @"(.{2,20})\1{5,}") || (draft.Length > 16 && result.Length * 5 < draft.Length);
    }

    void Review()
    {
        try
        {
            foreach (var job in jobs.GetConsumingEnumerable())
            {
                try
                {
                    if (!NoReview)
                    {
                        var reply = review.Send(job.Pcm).Substring(1).Trim();
                        if (!Bad(reply, job.Draft))
                            update(job.Id, reply);
                    }
                }
                catch
                {
                    NoReview = true;
                    review.Dispose();
                    warning("千问复听中断，已保留实时稿。重启软件可重试。");
                }
                finally
                {
                    Interlocked.Decrement(ref pendingCount);
                    Pending = pendingCount;
                }
            }
        }
        finally
        {
            finished();
        }
    }

    int pendingCount, id;
    string previous = "";
    MemoryStream segment = new MemoryStream();
    void Step(byte[] b)
    {
        if (b.Length > 0)
            segment.Write(b, 0, b.Length);
        string msg = online.Send(b), text = Clean(msg.Substring(1));
        bool end = msg[0] == 'F';
        if (text.Length == 0 && end)
            text = previous;
        if (text != previous)
        {
            update(id, text);
            previous = text;
        }

        if (!end)
            return;
        if (text.Length > 0)
        {
            if (!NoReview && segment.Length >= 9600)
            {
                Interlocked.Increment(ref pendingCount);
                Pending = pendingCount;
                jobs.Add(new Job { Id = id, Pcm = segment.ToArray(), Draft = text });
            }

            id++;
        }

        previous = "";
        segment.SetLength(0);
        segment.Position = 0;
    }

    public double Duration;
    void Recognize()
    {
        try
        {
            foreach (var b in frames.GetConsumingEnumerable())
            {
                if (Cancel)
                    break;
                if (b.Length == 0)
                {
                    Step(b);
                    continue;
                }

                int pk = 0;
                for (int i = 0; i + 1 < b.Length; i += 4)
                    pk = Math.Max(pk, Math.Abs((int)BitConverter.ToInt16(b, i)));
                Peak = pk;
                Interlocked.Add(ref Samples, b.Length / 2);
                Step(b);
                if (Duration > 0)
                    Progress = (int)Math.Min(99, Samples / 160.0 / Duration);
                if (segment.Length >= 32000 * 23 || (segment.Length >= 32000 * 17 && pk < 360))
                    Step(new byte[0]);
            }

            Step(new byte[0]);
        }
        catch (Exception)
        {
            online.Dispose();
            Fail("实时模型中断，已保留收到的文字。请重新加载模型。");
        }
        finally
        {
            segment.Dispose();
            jobs.CompleteAdding();
        }
    }
}
