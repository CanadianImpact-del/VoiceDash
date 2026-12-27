using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using SherpaOnnx;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>What the speech process is told at the start.</summary>
/// <param name="Runtime">The folder with the engines' program files.</param>
/// <param name="Voice">Kokoro: the voice's number. Pocket TTS: the recording it sounds like.</param>
public sealed record SpeechWorkerStart(LocalSpeech Engine, string Runtime, string Models, string Voice, bool British, double Speed);

/// <summary>
/// VoiceDash started as a small helper without a window, only to make speech. The engines bring their own ONNX Runtime,
/// which can't be loaded next to the one VoiceDash uses, and a crash in them ends only this process.
/// Gets one JSON line per sentence, and an empty line to stop. Answers with blocks: a kind, a length and the data.
/// </summary>
internal static class SpeechWorker
{
    public const string Argument = "--speech-worker";
    public const byte Ready = 0, Sound = 1, Done = 2, Failed = 3;

    private static volatile int _stop; // counts the stops asked for

    public static int Run()
    {
        using var output = Console.OpenStandardOutput();
        using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        void Send(byte kind, ReadOnlySpan<byte> data)
        {
            Span<byte> head = stackalloc byte[5];
            head[0] = kind;
            BitConverter.TryWriteBytes(head[1..], data.Length);
            output.Write(head);
            output.Write(data);
            output.Flush();
        }

        try
        {
            var start = JsonSerializer.Deserialize<SpeechWorkerStart>(input.ReadLine() ?? "")!;
            NativeLibrary.SetDllImportResolver(typeof(OfflineTts).Assembly, (name, _, _) =>
                name.Contains("sherpa", StringComparison.OrdinalIgnoreCase) ? NativeLibrary.Load(Path.Combine(start.Runtime, "sherpa-onnx-c-api.dll")) : IntPtr.Zero);
            NativeLibrary.Load(Path.Combine(start.Runtime, "onnxruntime.dll")); // first, so that this one is used and not another on the PC

            string Model(string file) => Path.Combine(start.Models, file);
            var config = new OfflineTtsConfig();
            config.Model.Provider = "cpu";
            LexiconWords? words = null;
            if (start.Engine == LocalSpeech.Pocket)
            {
                config.Model.NumThreads = 2; // more isn't faster
                config.Model.Pocket.LmMain = Model("lm_main.int8.onnx");
                config.Model.Pocket.LmFlow = Model("lm_flow.int8.onnx");
                config.Model.Pocket.Encoder = Model("encoder.onnx");
                config.Model.Pocket.Decoder = Model("decoder.int8.onnx");
                config.Model.Pocket.TextConditioner = Model("text_conditioner.onnx");
                config.Model.Pocket.VocabJson = Model("vocab.json");
                config.Model.Pocket.TokenScoresJson = Model("token_scores.json");
            }
            else
            {
                config.Model.NumThreads = Math.Clamp(Environment.ProcessorCount / 3, 2, 4);
                config.Model.Kokoro.Model = Model("model.onnx");
                config.Model.Kokoro.Voices = Model("voices.bin");
                config.Model.Kokoro.Tokens = Model("tokens.txt");
                // The last one counts for words in both. Each knows words the other doesn't.
                var (us, gb) = (Model("lexicon-us-en.txt"), Model("lexicon-gb-en.txt"));
                config.Model.Kokoro.Lexicon = start.British ? $"{us},{gb}" : $"{gb},{us}";
                words = LexiconWords.Load([us, gb]);
            }
            using var tts = new OfflineTts(config);
            if (tts.SampleRate <= 0) throw new InvalidOperationException("The voice model couldn't be loaded.");
            var (sample, sampleRate) = start.Engine == LocalSpeech.Pocket ? WavAudio.Read(File.ReadAllBytes(Model($"voices/{start.Voice}.wav"))) : ([], 0);

            void Speak(string text)
            {
                int before = _stop;
                var how = new OfflineTtsGenerationConfig { SilenceScale = 0.2f };
                if (start.Engine == LocalSpeech.Pocket)
                {
                    (how.ReferenceAudio, how.ReferenceSampleRate) = (sample, sampleRate);
                    how.NumSteps = 1;
                    // 12.5 a second. Without a limit it can go on for 40 seconds after a few letters.
                    how.Extra["max_frames"] = Math.Clamp(50 + text.Length * 2, 50, 500);
                    how.Extra["seed"] = 1; // the same sentence sounds the same every time
                }
                else (how.Sid, how.Speed) = (int.Parse(start.Voice), (float)start.Speed);
                tts.GenerateWithConfig(words?.Known(text) ?? text, how, new OfflineTtsCallbackProgressWithArg((samples, count, _, _) =>
                {
                    if (_stop != before) return 0;
                    var data = new byte[count * 4];
                    Marshal.Copy(samples, data, 0, data.Length);
                    Send(Sound, data);
                    return 1;
                })).Dispose();
            }

            Speak("Ready."); // the first one is slow, and sets up the voice
            Send(Ready, BitConverter.GetBytes(tts.SampleRate));

            var sentences = new System.Collections.Concurrent.BlockingCollection<string>();
            new Thread(() =>
            {
                while (input.ReadLine() is { } line)
                    if (line.Length == 0) _stop++;
                    else sentences.Add(line);
                Environment.Exit(0); // VoiceDash closed the pipe, or is gone
            })
            { IsBackground = true }.Start();
            foreach (var line in sentences.GetConsumingEnumerable())
            {
                Speak(JsonSerializer.Deserialize<string>(line)!);
                Send(Done, []);
            }
            return 0;
        }
        catch (Exception ex)
        {
            try { Send(Failed, Encoding.UTF8.GetBytes(ex.GetType().Name + ": " + ex.Message)); } catch (IOException) { }
            return 1;
        }
    }
}
