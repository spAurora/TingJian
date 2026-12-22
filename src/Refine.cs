using System;
using System.Text;
using System.IO;
using SherpaOnnx;

class Refine
{
    public static int Run(bool gpu)
    {
        var c = Activator.CreateInstance<OfflineRecognizerConfig>();
        c.ModelConfig.Qwen3Asr.ConvFrontend = "qwen/conv_frontend.onnx";
        c.ModelConfig.Qwen3Asr.Encoder = "qwen/encoder.int8.onnx";
        c.ModelConfig.Qwen3Asr.Decoder = "qwen/decoder.int8.onnx";
        c.ModelConfig.Qwen3Asr.Tokenizer = "qwen/tokenizer";
        c.ModelConfig.Qwen3Asr.MaxTotalLen = 640;
        c.ModelConfig.Qwen3Asr.MaxNewTokens = 192;
        c.ModelConfig.NumThreads = gpu ? 3 : Math.Max(1, Math.Min(5, Environment.ProcessorCount - 3));
        c.ModelConfig.Provider = gpu ? "cuda" : "cpu";
        using (var r = new OfflineRecognizer(c))
        using (var reader = new BinaryReader(Console.OpenStandardInput()))
        using (var writer = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)))
        {
            writer.AutoFlush = true;
            writer.WriteLine("READY " + (gpu ? Engine.GpuName() : "CPU"));
            for (;;)
            {
                int n = reader.ReadInt32();
                if (n < 0)
                    return 0;
                if (n > 1600000 || n % 2 != 0)
                    throw new InvalidDataException();
                var b = reader.ReadBytes(n);
                if (b.Length != n)
                    return 0;
                var a = new float[n / 2];
                for (int i = 0; i < a.Length; i++)
                    a[i] = (short)(b[2 * i] | b[2 * i + 1] << 8) / 32768f;
                using (var s = r.CreateStream())
                {
                    s.AcceptWaveform(16000, a);
                    r.Decode(s);
                    writer.WriteLine("F" + s.Result.Text.Trim().Replace('\r', ' ').Replace('\n', ' '));
                }
            }
        }
    }
}
