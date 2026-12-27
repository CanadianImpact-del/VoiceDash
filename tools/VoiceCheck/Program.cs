// Measures the voices on this PC: how soon the first sound comes, how fast they are compared with real time, memory and
// processor time, and which words Whisper hears wrong afterwards. Nothing is played.
//
//   dotnet run --project tools/VoiceCheck -c Release [-- --llama path\to\llama-server.exe --model path\to\model.gguf] [--voice Heart]
//
// --voice measures one voice, by a part of its name, instead of the first of each kind.
// With the last two it loads the local model as well, as when VoiceDash is in use. The voices and speech models are
// downloaded once to tools/SpeechCheck/data (about 850 MB), which Git ignores. Run it plugged in and on battery.

using System.Diagnostics;
using VoiceDash.App.Services;
using VoiceDash.Core;

var here = new DirectoryInfo(AppContext.BaseDirectory);
while (here is not null && !File.Exists(Path.Combine(here.FullName, "VoiceDash.sln"))) here = here.Parent;
Environment.SetEnvironmentVariable("VOICEDASH_DATA", Path.Combine(here?.FullName ?? throw new InvalidOperationException("Run this from VoiceDash's source folder."), "tools", "SpeechCheck", "data"));
Directory.CreateDirectory(AppPaths.Folder);
string? Option(string name) => Array.IndexOf(args, name) is >= 0 and var at && at + 1 < args.Length ? args[at + 1] : null;

// Real kinds of replies: short ones, numbers, names and longer answers.
string[] replies =
[
    "Opening Notepad.",
    "It's 2:30 PM.",
    "Timer set for 1 hour and 20 minutes.",
    "In Toronto it's -2 degrees and cloudy, feeling like -8. Today's high is 1°C, with a 45% chance of snow.",
    "Okay, 4 PM tomorrow: call Sam.",
    "Searching YouTube for chocolate cake recipes.",
    "The moon is about 384,400 km away. Light needs a little over a second to get there.",
    "VoiceDash has used 12,400 tokens today and 1.3 million in all.",
    "Version 10.0.2 came out on December 9, 2026, and costs $49.99.",
    "A grouper is a stout, big mouthed, patient fish that spends much of its life near the reef.",
    "I couldn't find that app on your dashboard. Want me to look for it online?",
    "Rayleigh scattering makes the sky blue, because short waves of light bounce around more than long ones.",
];

using var whisper = new WhisperTranscriber();
await whisper.InitializeAsync(() => Console.WriteLine("Downloading the speech model…"), default);
using var local = new LocalModelServer();
if (Option("--llama") is { } llama && Option("--model") is { } model)
{
    local.Configure(true, llama, model, 60);
    local.BeginLoading();
    for (int i = 0; i < 600 && !local.Ready; i++) await Task.Delay(100);
}
Console.WriteLine($"{Environment.ProcessorCount} threads, {(PluggedIn() ? "plugged in" : "on battery")}, Whisper loaded, local model {(local.Ready ? "loaded" : "not loaded")}.\n");

(ISpeechEngine Engine, string Voice)[] all =
[
    (new PiperVoice(), NaturalVoice.All.First(v => !v.NewFormat).Name),
    .. LocalVoice.All.GroupBy(v => v.Engine).Select(g => ((ISpeechEngine)new LocalSpeechEngine(g.Key), g.First().Name)),
];
if (Option("--voice") is { } wanted)
    all = [.. LocalVoice.All.Where(v => v.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase)).Select(v => ((ISpeechEngine)new LocalSpeechEngine(v.Engine), v.Name))];
Console.OutputEncoding = System.Text.Encoding.UTF8;
Console.WriteLine($"{"",-12}{"first sound",16}{"worst",9}{"x real time",13}{"slowest",9}{"memory",10}{"processor",12}{"words right",13}");
var wrong = new List<string>();
foreach (var (engine, voice) in all)
{
    using var _ = engine;
    await engine.PrepareAsync(voice, 0, Console.WriteLine, default);
    engine.Speak("Warm up.", _ => { }, default);
    var before = (engine as LocalSpeechEngine)?.Usage()?.Processor ?? default;
    var (firsts, speeds, made, length, errors, words) = (new List<double>(), new List<double>(), 0.0, 0.0, 0, 0);
    foreach (var reply in replies)
    {
        var text = ClearSpeech.Expand(reply);
        var sound = new List<float>();
        int rate = 0;
        var clock = Stopwatch.StartNew();
        double first = 0;
        foreach (var piece in engine is LocalSpeechEngine ? ClearSpeech.Pieces(text) : [text])
            engine.Speak(piece, part => { if (first == 0) first = clock.Elapsed.TotalSeconds; sound.AddRange(part.Samples); rate = part.Rate; }, default);
        double took = clock.Elapsed.TotalSeconds, seconds = sound.Count / (double)rate;
        firsts.Add(first); speeds.Add(seconds / took); made += took; length += seconds;

        var heard = await whisper.TranscribeAsync(ToWav(sound, rate), "", default) ?? "";
        var (expected, got) = (Words(text), Words(ClearSpeech.Expand(heard)));
        int off = Distance(expected, got);
        errors += off; words += expected.Length;
        if (off > 0) wrong.Add($"  {engine.Name}: “{reply}” heard as “{heard}”");
    }
    var usage = (engine as LocalSpeechEngine)?.Usage();
    Console.WriteLine($"{engine.Name,-12}{firsts.Average(),14:0.00} s{firsts.Max(),7:0.00} s{length / made,13:0.0}{speeds.Min(),9:0.0}{(usage is { } u ? $"{u.Memory / 1_000_000} MB" : "-"),10}" +
        $"{(usage is { } p ? $"{(p.Processor - before).TotalSeconds / made:0.0} cores" : "-"),12}{1 - errors / (double)words,13:P1}");
}
Console.WriteLine("\nHeard differently (Whisper makes mistakes of its own):");
foreach (var line in wrong) Console.WriteLine(line);
return 0;

static bool PluggedIn() => new WindowsControls().Battery()?.PluggedIn ?? true;

static byte[] ToWav(List<float> samples, int rate)
{
    using var stream = new MemoryStream();
    using var w = new BinaryWriter(stream);
    int size = samples.Count * 2;
    w.Write("RIFF"u8); w.Write(36 + size); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
    w.Write("data"u8); w.Write(size);
    foreach (var s in samples) w.Write((short)(Math.Clamp(s, -1f, 1f) * 32767));
    return stream.ToArray();
}

static string[] Words(string text) => TextNormalizer.Normalize(text.Replace('-', ' ')).Split(' ', StringSplitOptions.RemoveEmptyEntries);

static int Distance(string[] a, string[] b)
{
    var row = Enumerable.Range(0, b.Length + 1).ToArray();
    for (int i = 1; i <= a.Length; i++)
    {
        int corner = row[0];
        row[0] = i;
        for (int j = 1; j <= b.Length; j++)
            (corner, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1)));
    }
    return row[^1];
}
