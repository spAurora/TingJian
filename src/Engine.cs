using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using SherpaOnnx;

// Protocol: a little-endian PCM16 byte count + 16 kHz mono data. Zero flushes
// the utterance. One UTF-8 response per request: P = partial, F = final.
class Engine
{
    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32")]
    static extern uint SetErrorMode(uint flags);
    [DllImport("nvcuda.dll")]
    static extern int cuDevicePrimaryCtxGetState(int device, out uint flags, out int active);
    [DllImport("nvcuda.dll")]
    static extern int cuDeviceGetName(StringBuilder name, int size, int device);
    public static string GpuName()
    {
        uint flags;
        int active;
        if (GetModuleHandle("onnxruntime_providers_cuda.dll") == IntPtr.Zero || cuDevicePrimaryCtxGetState(0, out flags, out active) != 0 || active == 0)
            throw new Exception("CUDA inactive");
        var name = new StringBuilder(256);
        return cuDeviceGetName(name, 256, 0) == 0 ? name.ToString().Replace("NVIDIA GeForce ", "") : "CUDA GPU";
    }

    static void Decode(OnlineRecognizer r, OnlineStream s, float[] x, bool flush)
    {
        s.AcceptWaveform(16000, x);
        if (flush)
            s.InputFinished();
        while (r.IsReady(s))
            r.Decode(s);
    }

    static int Main(string[] args)
    {
        SetErrorMode(0x8003);
        bool gpu = args.Length > 0 && args[0] == "cuda";
        try
        {
            if (args.Length > 1)
                return Refine.Run(gpu);
            var cfg = Activator.CreateInstance<OnlineRecognizerConfig>();
            var ext = gpu ? ".onnx" : ".int8.onnx";
            cfg.ModelConfig.Transducer.Encoder = "model/encoder" + ext;
            cfg.ModelConfig.Transducer.Decoder = "model/decoder.onnx";
            cfg.ModelConfig.Transducer.Joiner = "model/joiner" + ext;
            cfg.ModelConfig.Tokens = "model/tokens.txt";
            cfg.ModelConfig.Provider = gpu ? "cuda" : "cpu";
            cfg.ModelConfig.NumThreads = Environment.ProcessorCount <= 2 ? 1 : 2;
            cfg.DecodingMethod = "greedy_search";
            cfg.EnableEndpoint = 1;
            cfg.Rule1MinTrailingSilence = 2.8f;
            cfg.Rule2MinTrailingSilence = 1.65f;
            cfg.Rule3MinUtteranceLength = 26;
            foreach (string path in new[]
            {
                cfg.ModelConfig.Transducer.Encoder,
                cfg.ModelConfig.Transducer.Decoder,
                cfg.ModelConfig.Transducer.Joiner,
                cfg.ModelConfig.Tokens
            }

            )
                if (!File.Exists(path))
                    throw new FileNotFoundException(path);
            using (var r = new OnlineRecognizer(cfg))
            using (var reader = new BinaryReader(Console.OpenStandardInput()))
            using (var writer = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)))
            {
                writer.AutoFlush = true;
                using (var w = r.CreateStream())
                    Decode(r, w, new float[16000], true);
                writer.WriteLine("READY " + (gpu ? GpuName() : "CPU · INT8"));
                while (true)
                    using (var s = r.CreateStream())
                    {
                        for (;;)
                        {
                            int n = reader.ReadInt32();
                            if (n < 0)
                                return 0;
                            if (n > 64000 || n % 2 != 0)
                                throw new InvalidDataException();
                            bool flush = n == 0;
                            float[] samples;
                            if (flush)
                                samples = new float[19200];
                            else
                            {
                                var b = reader.ReadBytes(n);
                                if (b.Length != n)
                                    return 0;
                                samples = new float[n / 2];
                                for (int i = 0; i < samples.Length; i++)
                                    samples[i] = (short)(b[i * 2] | b[2 * i + 1] << 8) / 32768f;
                            }

                            Decode(r, s, samples, flush);
                            string text = r.GetResult(s).Text.Trim().Replace('\r', ' ').Replace('\n', ' ');
                            bool final = flush || r.IsEndpoint(s);
                            writer.WriteLine((final ? "F" : "P") + text);
                            if (flush)
                                break;
                            if (final)
                                r.Reset(s);
                        }
                    }
            }
        }
        catch (EndOfStreamException)
        {
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }
}
