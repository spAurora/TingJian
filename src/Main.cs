using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Markup;
using System.Windows.Input;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;
using Microsoft.Win32;
using System.Diagnostics;
using W = System.Windows;
using Forms = System.Windows.Forms;

class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            if (new AssemblyName(e.Name).Name != "NAudio")
                return null;
            using (var b = Assembly.GetExecutingAssembly().GetManifestResourceStream("NAudio.dll"))
            using (var mem = new MemoryStream())
            {
                b.CopyTo(mem);
                return Assembly.Load(mem.ToArray());
            }
        };
        try
        {
            var app = new Application();
            var ui = new Desk();
            app.Run(ui.Win);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.GetBaseException().Message, "听笺 · 启动失败");
        }
    }
}

public class Note
{
    public string Preview { get; set; }
    public string When { get; set; }
    public string PathName { get; set; }
}

partial class Desk
{
    CheckBox cpuBox;
    bool forceCpu, hasGpuFiles;
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern bool GetPhysicallyInstalledSystemMemory(out ulong kb);
    static bool SuitableForReview()
    {
        ulong kb;
        return Environment.ProcessorCount >= 4 && (!GetPhysicallyInstalledSystemMemory(out kb) || kb >= 7 * 1024 * 1024UL);
    }

    public Window Win;
    T Get<T>(string name)
        where T : class
    {
        return (T)Win.FindName(name);
    }

    TextBlock T(string n)
    {
        return Get<TextBlock>(n);
    }

    Button B(string n)
    {
        return Get<Button>(n);
    }

    Brush ColorOf(string c)
    {
        return (Brush)new BrushConverter().ConvertFromString(c);
    }

    void Post(Action a)
    {
        if (!closed)
            Win.Dispatcher.BeginInvoke(a);
    }

    readonly string root = AppDomain.CurrentDomain.BaseDirectory;
    string dir, prefs, path, rememberMic = "", problem = "", saveError = "";
    bool closed, closing, busy, paused, stopping, importing, loading, internalChange, dirty, needSave, refreshing, muted, alwaysQ = true;
    int tick, quiet;
    long lastWrite;
    DateTime tipUntil;
    Model live, qwen;
    Pipeline pipe;
    WaveInEvent mic;
    TextBox editor;
    ComboBox devices;
    CheckBox check;
    ListBox history;
    readonly List<string> lines = new List<string>();
    readonly List<Border> bars = new List<Border>();
    readonly DispatcherTimer timer = new DispatcherTimer();
    readonly Stopwatch clock = new Stopwatch();
    readonly object life = new object ();
    string lastDuration = "00:00:00";
    public Desk()
    {
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
            Win = (Window)XamlReader.Load(stream);
        Win.MaxHeight = double.PositiveInfinity;
        Win.Height = Math.Min(Win.Height, SystemParameters.WorkArea.Height - 20);
        Win.Width = Math.Min(Win.Width, SystemParameters.WorkArea.Width - 20);
        editor = Get<TextBox>("Editor");
        devices = Get<ComboBox>("Mic");
        history = Get<ListBox>("History");
        check = Get<CheckBox>("UseQwen");
        var settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TingJian");
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        dir = Path.Combine(string.IsNullOrWhiteSpace(docs) ? settings : Path.Combine(docs, "听笺"), "转写记录");
        prefs = Path.Combine(settings, "preferences.txt");
        alwaysQ = SuitableForReview();
        cpuBox = Get<CheckBox>("ForceCpu");
        hasGpuFiles = File.Exists(Path.Combine(root, "Engine", "cuda", "ListenCore.exe"));
        cpuBox.Visibility = hasGpuFiles ? Visibility.Visible : Visibility.Collapsed;
        try
        {
            var s = File.ReadAllLines(prefs);
            if (s.Length > 0 && Path.IsPathRooted(s[0]))
                dir = s[0];
            if (s.Length > 1)
                rememberMic = s[1];
            if (s.Length > 2)
                alwaysQ = s[2] != "0";
            if (s.Length > 3)
                forceCpu = s[3] == "1";
        }
        catch
        {
        }

        cpuBox.IsChecked = forceCpu;
        check.IsChecked = alwaysQ;
        cpuBox.Click += (s, e) =>
        {
            forceCpu = cpuBox.IsChecked == true;
            Prefs();
            Load();
        };
        for (int i = 0; i < 50; i++)
        {
            var bar = new Border
            {
                Width = 3,
                Height = 4,
                CornerRadius = new CornerRadius(1.5),
                Margin = new Thickness(1.5, 0, 1.5, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Background = ColorOf("#84B4A1")
            };
            bars.Add(bar);
            Get<StackPanel>("Meter").Children.Add(bar);
        }

        B("NewNote").Click += (s, e) =>
        {
            if (CanLeave())
                Blank();
        };
        B("Copy").Click += (s, e) =>
        {
            try
            {
                Clipboard.SetText(editor.Text);
                Tip("已复制全部文字");
            }
            catch
            {
                Alert("剪贴板正被占用，请稍后重试。");
            }
        };
        B("Export").Click += (s, e) => Export();
        B("Import").Click += (s, e) => Import();
        B("Record").Click += (s, e) =>
        {
            if (busy)
                Stop();
            else if (live == null || !live.Alive)
                Load();
            else
                Begin(null);
        };
        B("Pause").Click += (s, e) => Pause();
        B("Refresh").Click += (s, e) => Devices();
        B("Folder").Click += (s, e) =>
        {
            try
            {
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Alert(ex.Message);
            }
        };
        B("Location").Click += (s, e) => Location();
        devices.SelectionChanged += (s, e) =>
        {
            if (!refreshing && devices.SelectedItem != null)
            {
                rememberMic = devices.SelectedItem.ToString();
                Prefs();
            }
        };
        check.Click += (s, e) =>
        {
            alwaysQ = check.IsChecked == true;
            Prefs();
            Load();
        };
        history.SelectionChanged += (s, e) =>
        {
            var item = history.SelectedItem as Note;
            if (!refreshing && item != null && !busy)
            {
                if (CanLeave())
                    Open(item.PathName);
                else
                    History();
            }
        };
        editor.TextChanged += (s, e) =>
        {
            if (!internalChange && !busy && !editor.IsReadOnly)
            {
                dirty = true;
                Status();
            }

            TextState();
        };
        Win.PreviewKeyDown += (s, e) =>
        {
            if (Keyboard.Modifiers == ModifierKeys.Control)
            {
                if (e.Key == Key.S)
                {
                    if (dirty)
                        SaveEdit();
                    else if (editor.Text.Length > 0)
                        Export();
                    e.Handled = true;
                }

                if (e.Key == Key.N && !busy && CanLeave())
                {
                    Blank();
                    e.Handled = true;
                }
            }
        };
        timer.Interval = TimeSpan.FromMilliseconds(100);
        timer.Tick += (s, e) => Tick();
        timer.Start();
        Win.Closing += (s, e) =>
        {
            if (busy)
            {
                e.Cancel = true;
                closing = true;
                Stop();
                return;
            }

            if (!CanLeave())
            {
                e.Cancel = true;
                closing = false;
                return;
            }

            lock (life)
            {
                closed = true;
                if (live != null)
                    live.Dispose();
                if (qwen != null)
                    qwen.Dispose();
            }

            timer.Stop();
        };
        Win.Loaded += (s, e) =>
        {
            Devices();
            Blank();
            Load();
        };
    }

    void Alert(string s)
    {
        MessageBox.Show(Win, s, "听笺", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    void Tip(string s)
    {
        T("SaveState").Text = s;
        tipUntil = DateTime.Now.AddSeconds(2.5);
    }

    void Prefs()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(prefs));
            File.WriteAllLines(prefs, new[] { dir, rememberMic, alwaysQ ? "1" : "0", forceCpu ? "1" : "0" }, Encoding.UTF8);
        }
        catch
        {
            Tip("无法写入设置，本次选择仅在当前窗口生效");
        }
    }

    void Devices()
    {
        refreshing = true;
        devices.Items.Clear();
        int best = -1;
        try
        {
            for (int i = 0; i < WaveIn.DeviceCount; i++)
            {
                string label = WaveIn.GetCapabilities(i).ProductName;
                devices.Items.Add(label);
                if (best < 0)
                    best = i;
            }
        }
        catch
        {
        }

        devices.SelectedIndex = devices.Items.Contains(rememberMic) ? devices.Items.IndexOf(rememberMic) : best >= 0 ? best : devices.Items.Count > 0 ? 0 : -1;
        if (devices.Items.Count == 0)
        {
            devices.Items.Add("未检测到麦克风，请连接后刷新");
            devices.SelectedIndex = 0;
        }

        refreshing = false;
        devices.ToolTip = "选择录音设备，连接新设备后点击右侧刷新";
    }

    void Load()
    {
        if (loading || busy)
            return;
        loading = true;
        State();
        T("ModelState").Text = "正在加载本地模型…";
        Get<W.Shapes.Ellipse>("Dot").Fill = ColorOf("#95A7A0");
        bool wantGpu = hasGpuFiles && !forceCpu && File.Exists(Path.Combine(Environment.SystemDirectory, "nvcuda.dll"));
        bool wantReview = alwaysQ;
        Model keepLive = null, keepQ = null;
        lock (life)
        {
            if (live != null && live.Alive && (!live.Label.StartsWith("CPU")) == wantGpu)
                keepLive = live;
            else if (live != null)
                live.Dispose();
            if (qwen != null && qwen.Alive && wantReview)
                keepQ = qwen;
            else if (qwen != null)
                qwen.Dispose();
        }

        Task.Run(() =>
        {
            Model a = keepLive, b = keepQ;
            if (a == null && wantGpu)
            {
                try
                {
                    a = new Model(true, false);
                }
                catch
                {
                }
            }

            if (a == null)
            {
                try
                {
                    a = new Model(false, false);
                }
                catch
                {
                }
            }

            if (a != null && b == null && wantReview && !closed)
            {
                try
                {
                    b = new Model(false, true);
                }
                catch
                {
                }
            }

            lock (life)
            {
                if (closed)
                {
                    if (a != null)
                        a.Dispose();
                    if (b != null)
                        b.Dispose();
                    return;
                }

                live = a;
                qwen = b;
            }

            Post(() =>
            {
                loading = false;
                check.IsChecked = qwen != null;
                ModelState();
                State();
            });
        });
    }

    void ModelState()
    {
        bool ok = live != null && live.Alive;
        bool qok = qwen != null && qwen.Alive;
        T("ModelState").Text = ok ? "本地运行   ·   " + live.Label + "   /   X-ASR" + (qok ? " + Qwen3-ASR 0.6B" : alwaysQ ? "  ·  千问不可用" : "  ·  轻量模式") : "模型加载失败，请检查 Engine 文件夹后重试";
        T("ModelState").ToolTip = "X-ASR 实时听写，Qwen3-ASR 0.6B INT8 在 CPU 上复听定稿。音频只在内存中处理。";
        Get<W.Shapes.Ellipse>("Dot").Fill = ColorOf(ok && (qok || !alwaysQ) ? "#20956D" : "#C28A38");
    }

    void Location()
    {
        if (!CanLeave())
            return;
        using (var f = new Forms.FolderBrowserDialog
        {
            Description = "选择本地转写记录目录（已有文件保留在原位置）",
            SelectedPath = dir
        }

        )
        {
            if (f.ShowDialog() != Forms.DialogResult.OK)
                return;
            try
            {
                CheckDir(f.SelectedPath);
                dir = f.SelectedPath;
                Prefs();
                Blank();
            }
            catch (Exception ex)
            {
                Alert("无法写入该目录：" + ex.Message);
            }
        }
    }

    void CheckDir(string target)
    {
        Directory.CreateDirectory(target);
        using (var stream = new FileStream(Path.Combine(target, ".tingjian-" + Guid.NewGuid().ToString("N")), FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.DeleteOnClose))
        {
        }
    }

    void History()
    {
        refreshing = true;
        try
        {
            history.Items.Clear();
            B("Folder").ToolTip = dir;
            if (Directory.Exists(dir))
                foreach (var f in new DirectoryInfo(dir).GetFiles("听笺_*.txt").OrderByDescending(x => x.Name).Take(100))
                {
                    try
                    {
                        if (f.Length == 0)
                            continue;
                        string text;
                        using (var rr = f.OpenText())
                        {
                            char[] first = new char[70];
                            int k = rr.Read(first, 0, first.Length);
                            text = new string (first, 0, k).Replace('\r', ' ').Replace('\n', ' ').Trim();
                        }

                        if (text.Length == 0)
                            continue;
                        var item = new Note
                        {
                            Preview = text,
                            When = f.CreationTime.ToString("yyyy/MM/dd   HH:mm"),
                            PathName = f.FullName
                        };
                        history.Items.Add(item);
                        if (f.FullName == path)
                            history.SelectedItem = item;
                    }
                    catch
                    {
                    }
                }
        }
        catch
        {
            Tip("保存目录不可用，请更改位置");
        }
        finally
        {
            refreshing = false;
            Get<TextBlock>("NoHistory").Visibility = history.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    void TextState()
    {
        bool any = editor.Text.Length > 0;
        B("Copy").IsEnabled = any;
        B("Export").IsEnabled = any;
        T("Count").Text = editor.Text.Count(ch => !char.IsWhiteSpace(ch)) + " 字";
        Get<StackPanel>("Empty").Visibility = any || !editor.IsReadOnly ? Visibility.Collapsed : Visibility.Visible;
    }

    void SetText(string value, bool bottom)
    {
        internalChange = true;
        editor.Text = value;
        internalChange = false;
        TextState();
        if (bottom)
            editor.ScrollToEnd();
        else
            editor.ScrollToHome();
    }

    void Blank()
    {
        path = null;
        dirty = false;
        saveError = problem = "";
        lastDuration = "00:00:00";
        editor.IsReadOnly = true;
        tipUntil = DateTime.MinValue;
        SetText("", false);
        History();
        State();
    }

    void Open(string file)
    {
        try
        {
            var val = File.ReadAllText(file, Encoding.UTF8);
            path = file;
            dirty = false;
            problem = saveError = "";
            lastDuration = "00:00:00";
            lastWrite = File.GetLastWriteTimeUtc(file).Ticks;
            editor.IsReadOnly = false;
            SetText(val, false);
            tipUntil = DateTime.MinValue;
            State();
        }
        catch (Exception ex)
        {
            Alert(ex.Message);
            History();
        }
    }

    void Write(string dest, string value)
    {
        var temp = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, value, new UTF8Encoding(true));
            if (File.Exists(dest))
                File.Replace(temp, dest, null);
            else
                File.Move(temp, dest);
        }
        finally
        {
            try
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
            catch
            {
            }
        }
    }

    void AutoSave()
    {
        if (!needSave || string.IsNullOrWhiteSpace(editor.Text))
            return;
        try
        {
            if ((lastWrite == 0 && File.Exists(path)) || (lastWrite != 0 && File.Exists(path) && File.GetLastWriteTimeUtc(path).Ticks != lastWrite))
                throw new IOException("文件已被其他程序修改");
            Write(path, editor.Text);
            lastWrite = File.GetLastWriteTimeUtc(path).Ticks;
            needSave = false;
            saveError = "";
        }
        catch (Exception ex)
        {
            saveError = "自动保存失败，请另存为：" + ex.Message;
        }
    }

    bool SaveEdit()
    {
        if (!dirty)
            return true;
        if (saveError != "" || !File.Exists(path) || File.GetLastWriteTimeUtc(path).Ticks != lastWrite)
            return Export();
        try
        {
            Write(path, editor.Text);
            lastWrite = File.GetLastWriteTimeUtc(path).Ticks;
            dirty = false;
            History();
            Tip("已保存修改");
            return true;
        }
        catch (Exception ex)
        {
            Alert(ex.Message);
            return false;
        }
    }

    bool CanLeave()
    {
        if (!dirty)
            return true;
        var r = MessageBox.Show(Win, "是否保存当前文本的修改？", "听笺", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return r == MessageBoxResult.No || r == MessageBoxResult.Yes && SaveEdit();
    }

    bool Export()
    {
        var dlg = new SaveFileDialog
        {
            Title = "另存转写文本",
            Filter = "UTF-8 文本文件|*.txt",
            InitialDirectory = dir,
            FileName = "转写_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt"
        };
        if (dlg.ShowDialog(Win) != true)
            return false;
        try
        {
            if (busy && string.Equals(dlg.FileName, path, StringComparison.OrdinalIgnoreCase))
            {
                Alert("请使用不同文件名，当前记录仍在更新。");
                return false;
            }

            Write(dlg.FileName, editor.Text);
            if (!busy && dirty)
            {
                path = dlg.FileName;
                lastWrite = File.GetLastWriteTimeUtc(path).Ticks;
                dirty = false;
                saveError = "";
                History();
            }

            Tip("已另存为 " + Path.GetFileName(dlg.FileName));
            return true;
        }
        catch (Exception ex)
        {
            Alert(ex.Message);
            return false;
        }
    }

    void Import()
    {
        var dlg = new OpenFileDialog
        {
            Title = "选择本地音频",
            Filter = "音频文件|*.wav;*.mp3;*.m4a;*.aac;*.wma;*.flac;*.mp4|所有文件|*.*"
        };
        if (dlg.ShowDialog(Win) == true)
            Begin(dlg.FileName);
    }

    void Begin(string file)
    {
        if (busy || loading || !CanLeave())
            return;
        try
        {
            CheckDir(dir);
        }
        catch (Exception ex)
        {
            Alert("保存目录不可写，请先更改保存位置。\n" + ex.Message);
            return;
        }

        if (file == null && (devices.SelectedIndex < 0 || WaveIn.DeviceCount == 0))
        {
            Alert("未找到麦克风。请连接麦克风后点击刷新。");
            return;
        }

        string target = Path.Combine(dir, "听笺_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".txt");
        pipe = new Pipeline(live, check.IsChecked == true ? qwen : null, file, (i, text) => Post(() => Update(i, text)), msg => Post(() =>
        {
            problem = msg;
            if (pipe != null && pipe.Failed)
                Stop();
        }), () => Post(Finish));
        importing = file != null;
        paused = stopping = muted = false;
        quiet = 0;
        if (!importing && !StartMic())
        {
            pipe = null;
            return;
        }

        path = target;
        problem = saveError = "";
        dirty = needSave = false;
        tipUntil = DateTime.MinValue;
        lastWrite = 0;
        busy = true;
        lines.Clear();
        editor.IsUndoEnabled = false;
        editor.IsReadOnly = true;
        SetText("", true);
        refreshing = true;
        history.SelectedIndex = -1;
        refreshing = false;
        T("SheetTitle").Text = importing ? Path.GetFileName(file) : "转写文本";
        clock.Restart();
        State();
        pipe.Start();
    }

    bool StartMic()
    {
        WaveInEvent m = null;
        try
        {
            int index = devices.SelectedIndex;
            if (index < 0 || index >= WaveIn.DeviceCount || WaveIn.GetCapabilities(index).ProductName != devices.SelectedItem.ToString())
                throw new IOException("录音设备已变化，请刷新列表后重新选择。");
            m = new WaveInEvent
            {
                DeviceNumber = index,
                WaveFormat = new WaveFormat(16000, 16, 1),
                BufferMilliseconds = 80,
                NumberOfBuffers = 6
            };
            var current = pipe;
            m.DataAvailable += (s, e) => current.Audio(e.Buffer, e.BytesRecorded);
            m.RecordingStopped += (s, e) => Post(() =>
            {
                if (mic != m)
                    return;
                mic = null;
                try
                {
                    m.Dispose();
                }
                catch
                {
                }

                if (e.Exception != null || (!paused && !stopping))
                {
                    problem = "麦克风已断开或停止，请检查设备。";
                    stopping = true;
                }

                if (stopping)
                    current.End();
                else
                    current.Break();
                State();
            });
            mic = m;
            m.StartRecording();
            return true;
        }
        catch (Exception ex)
        {
            mic = null;
            try
            {
                if (m != null)
                    m.Dispose();
            }
            catch
            {
            }

            Alert("无法打开麦克风。请检查 Windows 麦克风权限，或切换录音设备。\n" + ex.Message);
            return false;
        }
    }

    void StopMic()
    {
        if (mic == null)
            return;
        try
        {
            mic.StopRecording();
        }
        catch
        {
            var m = mic;
            mic = null;
            try
            {
                m.Dispose();
            }
            catch
            {
            }

            if (stopping)
                pipe.End();
            else
                pipe.Break();
        }
    }

    void Pause()
    {
        if (!busy || stopping || importing)
            return;
        if (paused)
        {
            if (mic != null || !StartMic())
                return;
            clock.Start();
            paused = false;
            quiet = 0;
        }
        else
        {
            paused = true;
            clock.Stop();
            StopMic();
        }

        State();
    }

    void Stop()
    {
        if (!busy || stopping)
            return;
        stopping = true;
        clock.Stop();
        if (importing)
            pipe.Cancel = true;
        else if (mic != null)
            StopMic();
        else
            pipe.End();
        State();
    }

    void Update(int id, string text)
    {
        while (lines.Count <= id)
            lines.Add("");
        lines[id] = text;
        var follow = editor.VerticalOffset >= editor.ExtentHeight - editor.ViewportHeight - 45;
        double offset = editor.VerticalOffset;
        SetText(string.Join(Environment.NewLine, lines), follow);
        if (!follow)
            editor.ScrollToVerticalOffset(offset);
        needSave = true;
    }

    void Finish()
    {
        if (mic != null)
        {
            var m = mic;
            mic = null;
            try
            {
                m.StopRecording();
                m.Dispose();
            }
            catch
            {
            }
        }

        clock.Stop();
        lastDuration = Format(TimeSpan.FromSeconds(Interlocked.Read(ref pipe.Samples) / 16000.0));
        AutoSave();
        foreach (var bar in bars)
            bar.Height = 4;
        busy = stopping = paused = importing = false;
        pipe = null;
        if (qwen == null || !qwen.Alive)
            check.IsChecked = false;
        dirty = saveError != "";
        if (editor.Text.Length == 0)
        {
            path = null;
            if (problem == "")
                problem = "未识别到语音。请检查输入设备或音量，然后重试。";
        }

        editor.IsReadOnly = path == null;
        editor.IsUndoEnabled = true;
        History();
        ModelState();
        State();
        TextState();
        if (saveError != "" || problem != "")
        {
            Alert((problem + "\n" + saveError).Trim());
        }

        if (closing)
            Win.Close();
    }

    void State()
    {
        bool ready = live != null && live.Alive;
        bool idle = !busy && !loading;
        B("NewNote").IsEnabled = B("Location").IsEnabled = history.IsEnabled = devices.IsEnabled = B("Refresh").IsEnabled = !busy;
        cpuBox.IsEnabled = idle;
        check.IsEnabled = idle && ready;
        B("Import").IsEnabled = idle && ready;
        B("Record").IsEnabled = !loading && !stopping;
        B("Record").Background = ColorOf(busy ? "#B64740" : "#11785D");
        T("ActionLabel").Text = loading ? "加载中…" : stopping ? "正在定稿…" : busy ? (importing ? "停止导入" : "停止转写") : !ready ? "重新加载" : "开始转写";
        T("ActionIcon").Text = busy ? "\uE71A" : "\uE720";
        B("Pause").Visibility = busy && !importing && !stopping ? Visibility.Visible : Visibility.Collapsed;
        B("Pause").Content = paused ? "继续" : "暂停";
        B("Pause").IsEnabled = !paused || mic == null;
        T("Heading").Text = busy ? (importing ? "音频转写" : "实时转写") : path == null ? "实时转写" : "转写记录";
        if (!busy)
        {
            T("SheetTitle").Text = path == null ? "转写文本" : File.Exists(path) ? File.GetCreationTime(path).ToString("yyyy/MM/dd   HH:mm") : "未保存的文本";
            T("Time").Text = lastDuration;
        }

        T("Prompt").Text = busy ? (paused ? "转写已暂停" : importing ? "正在识别音频…" : "正在聆听…") : "准备开始转写";
        T("Hint").Text = busy ? (paused ? "点击「继续」重新打开麦克风" : importing ? "请稍候，文字会逐步显示在这里" : "请对着麦克风说话，文字会显示在这里") : "点击下方「开始转写」，或导入本地音频";
        Status();
    }

    void Status()
    {
        T("State").Text = loading ? "准备中" : !busy ? (live == null || !live.Alive ? "模型未就绪" : path == null ? "待开始" : "已结束") : stopping ? "正在保存" : paused ? "已暂停" : importing ? "导入中  " + pipe.Progress + "%" : muted ? "未检测到声音" : "正在聆听";
        if (DateTime.Now < tipUntil)
            return;
        T("SaveState").ToolTip = path ?? dir;
        T("SaveState").Foreground = ColorOf(saveError != "" || problem != "" ? "#A74837" : "#607A6D");
        T("SaveState").Text = saveError != "" ? saveError : problem != "" ? problem : dirty ? "有未保存的修改  ·  Ctrl + S 保存" : busy ? (pipe.Pending > 0 ? "千问正在复听  ·  实时稿自动保存" : pipe.NoReview ? "实时转写  ·  自动保存为 TXT" : "实时稿自动保存  ·  停顿后千问复听定稿") : path == null ? "自动保存为本地 TXT" : "已保存到本地  ·  点击正文可编辑，Ctrl + S 保存";
    }

    static string Format(TimeSpan x)
    {
        return ((int)x.TotalHours).ToString("00") + x.ToString(@"\:mm\:ss");
    }

    void Tick()
    {
        if (busy)
        {
            tick++;
            if (tick % 10 == 0)
                AutoSave();
            T("Time").Text = Format(importing ? TimeSpan.FromSeconds(Interlocked.Read(ref pipe.Samples) / 16000.0) : clock.Elapsed);
            int pk = paused || stopping ? 0 : pipe.Peak;
            quiet = pk < 42 ? quiet + 1 : 0;
            muted = quiet > 50;
            if (editor.Text.Length == 0 && !importing && !paused && muted)
                T("Hint").Text = "没有检测到声音，请检查麦克风或切换输入设备";
            else if (!paused && !importing && editor.Text.Length == 0)
                T("Hint").Text = "请对着麦克风说话，文字会显示在这里";
            for (int i = 0; i < bars.Count - 1; i++)
                bars[i].Height = bars[i + 1].Height;
            bars.Last().Height = 4 + Math.Min(42, Math.Sqrt(pk / 18000.0) * 44);
        }
        else if (bars.Any(x => x.Height > 4))
        {
            foreach (var x in bars)
                x.Height = 4;
        }

        if (busy || tipUntil != DateTime.MinValue && DateTime.Now >= tipUntil)
        {
            if (DateTime.Now >= tipUntil)
                tipUntil = DateTime.MinValue;
            Status();
        }
    }
}
