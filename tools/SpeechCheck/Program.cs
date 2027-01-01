// Measures how well VoiceDash understands speech: how many words are right, how often it misses its wake word, and how
// often it wakes up when nobody spoke to it. It speaks the phrases with Piper, adds noise and other people talking, and
// runs them through the same recognition and the same rules as the app. Each clip is one phrase by itself, except in "one long
// recording": there VoiceDash also has to find where each phrase begins and ends, as it does with a microphone.
//
//   dotnet run --project tools/SpeechCheck -c Release [-- --quick] [--accurate]
//
// The speech models and voices are downloaded once to tools/SpeechCheck/data (about 300 MB; --accurate adds 515 MB and
// needs a graphics card). Your own recordings in tools/SpeechCheck/recordings are checked too: a .wav with a .txt of the
// same name holding the words, or an empty one when it shouldn't wake up. Git ignores both folders.

using System.Diagnostics;
using System.Text;
using NAudio.Wave;
using VoiceDash.App.Services;
using VoiceDash.Core;

bool quick = args.Contains("--quick"), accurate = args.Contains("--accurate");
var here = new DirectoryInfo(AppContext.BaseDirectory);
while (here is not null && !File.Exists(Path.Combine(here.FullName, "VoiceDash.sln"))) here = here.Parent;
var home = Path.Combine(here?.FullName ?? throw new InvalidOperationException("Run this from VoiceDash's source folder."), "tools", "SpeechCheck");
Environment.SetEnvironmentVariable("VOICEDASH_DATA", Path.Combine(home, "data")); // before anything of the app runs
Directory.CreateDirectory(AppPaths.Folder);

const string wake = "dwayne", oneRecording = "one long recording";
string[] commands =
[
    "Dwayne, open Notepad.",
    "Dwayne, what time is it?",
    "Dwayne, scroll down.",
    "Dwayne, what's the weather tomorrow?",
    "Dwayne, search for chocolate cake recipes.",
    "Dwayne, close this tab.",
    "Hey Claude, how far away is the moon?",
    "Dwayne, pause the music.",
    "Dwayne, go to wikipedia.",
    "Dwayne, open my downloads folder.",
];
string[] soundsLikeIt =
[
    "The rain opened a hole in the roof.",
    "Wayne, open the window please.",
    "Do win the game tonight.",
    "The domain opens at nine.",
    "Twain wrote about the river.",
    "Elaine, what time is it?",
];
string[] otherTalk =
[
    "I think we should leave around six to beat the traffic.",
    "Did you close the garage door last night?",
    "The clouds are moving in from the west.",
    "She said she would call me back tomorrow.",
];
if (quick) (commands, soundsLikeIt, otherTalk) = (commands[..5], soundsLikeIt[..3], otherTalk[..2]);
string[] notForIt = [.. soundsLikeIt, .. otherTalk];

using var piper = new PiperVoice();
var voices = NaturalVoice.All.Where(v => !v.NewFormat).Take(quick ? 1 : 3).ToList();
foreach (var voice in voices) await piper.UseAsync(voice, 0, () => Console.WriteLine($"Downloading {voice.Name}…"));

using var whisper = new WhisperTranscriber();
await whisper.InitializeAsync(() => Console.WriteLine("Downloading the speech model…"), default);
await whisper.WarmUpAsync(default);
if (accurate) await whisper.LoadAccurateAsync(() => Console.WriteLine("Downloading the accurate speech model…"), default);
Console.WriteLine($"{(whisper.AccurateReady ? "Accurate" : "Quick")} model{(whisper.Fast ? "" : ", on a PC that's too slow for the accurate one")}.");

// Listens like the app, to sound from here instead of a microphone.
var device = new MadeUpMicrophone();
var input = new MicInput { Wanted = () => "made up", Forbidden = () => false, Find = _ => (device, "made up") };
using var listener = new MicListener(input);
await listener.StartAsync();
input.Look();
List<short[]>? heardNow = null;
listener.PhraseEnded += wav => heardNow?.Add(Samples(wav, around: 0));

var clips = new List<(string Kind, string Words, bool ForIt, short[] Sound)>();
foreach (var voice in voices)
{
    var all = Speak(voice, [.. commands, .. notForIt]);
    var chatter = Mix(all.TakeLast(otherTalk.Length)); // several people at once
    var hiss = new Random(1); // every microphone has some
    for (int i = 0; i < all.Count; i++)
    {
        bool forIt = i < commands.Length;
        var words = forIt ? commands[i] : notForIt[i - commands.Length];
        clips.Add(("clean", words, forIt, all[i]));
        clips.Add(("noise, 15 dB", words, forIt, Add(all[i], Noise(all[i].Length, i), 15)));
        clips.Add(("noise, 5 dB", words, forIt, Add(all[i], Noise(all[i].Length, i), 5)));
        clips.Add(("people talking, 10 dB", words, forIt, Add(all[i], chatter, 10)));
        heardNow = [];
        foreach (var part in all[i].Concat(new short[8 * SpeechSegmenter.SampleRate]).Select(x => (short)Math.Clamp(x + hiss.Next(-30, 31), short.MinValue, short.MaxValue)).Chunk(SpeechSegmenter.FrameSamples))
            device.Hear(part);
        clips.Add((oneRecording, words, forIt, heardNow.FirstOrDefault() ?? []));
    }
}
var own = Path.Combine(home, "recordings");
if (Directory.Exists(own))
    foreach (var wav in Directory.EnumerateFiles(own, "*.wav").Where(w => File.Exists(Path.ChangeExtension(w, ".txt"))))
    {
        var words = File.ReadAllText(Path.ChangeExtension(wav, ".txt")).Trim();
        clips.Add(("your recordings", words, words.Length > 0, Samples(File.ReadAllBytes(wav))));
    }

var parser = new CommandParser(wake);
var waiting = new HearingState(wake, WakeWordOn: true, Answering: false, PushToTalk: false, WindowPrefix: "");
const string prompt = "Dwayne, open Notepad. Dwayne, what's the weather in Toronto? Hey Claude, what time is it? Apps: Notepad, Paint, Spotify."; // as the app does
var clock = Stopwatch.StartNew();
var results = new List<(string Kind, bool ForIt, bool Similar, bool Woke, int Errors, int Words)>();
foreach (var clip in clips)
{
    var heard = clip.Sound.Length == 0 ? "" : await whisper.TranscribeAsync(SpeechSegmenter.ToWav(clip.Sound), prompt, default) ?? "";
    var routed = Hearing.Route(heard, waiting, parser);
    bool woke = routed.Send is not null || routed.Window is not null;
    var (expected, got) = (Words(clip.Words), Words(heard));
    results.Add((clip.Kind, clip.ForIt, soundsLikeIt.Contains(clip.Words), woke, clip.Words.Length == 0 ? 0 : Distance(expected, got), expected.Length));
    if (woke != clip.ForIt) Console.WriteLine($"  {(clip.ForIt ? "missed" : "woke up")} ({clip.Kind}): {(clip.Kind == "your recordings" ? "(not shown)" : $"“{clip.Words}” heard as “{heard}”")}");
}

Console.WriteLine($"\n{clips.Count} clips, {clock.Elapsed.TotalSeconds / clips.Count:0.00} s each");
Console.WriteLine($"{"",-24}{"words right",12}{"missed",12}{"false: similar words",24}{"false: other talk",20}");
// The line "all" has the same clips as before there was a long recording, so that it can still be compared.
var each = results.GroupBy(r => r.Kind).ToList();
foreach (var group in each.Where(g => g.Key != oneRecording).Append(results.Where(r => r.Kind != oneRecording).GroupBy(_ => "all").First()).Concat(each.Where(g => g.Key == oneRecording)))
{
    string Share(Func<(string, bool ForIt, bool Similar, bool Woke, int, int), bool> which, bool woke) => $"{group.Count(r => which(r) && r.Woke == woke)} of {group.Count(r => which(r))}";
    Console.WriteLine($"{group.Key,-24}{1 - group.Sum(r => r.Errors) / (double)Math.Max(1, group.Sum(r => r.Words)),12:P1}" +
        $"{Share(r => r.ForIt, false),12}{Share(r => !r.ForIt && r.Similar, true),24}{Share(r => !r.ForIt && !r.Similar, true),20}");
}
return 0;

static List<short[]> Speak(NaturalVoice voice, string[] lines)
{
    var output = Directory.CreateTempSubdirectory("voicedash-speech");
    try
    {
        var psi = new ProcessStartInfo(Path.Combine(AppPaths.Folder, "piper", "piper.exe")) { RedirectStandardInput = true, RedirectStandardError = true, RedirectStandardOutput = true, StandardInputEncoding = new UTF8Encoding(false) };
        foreach (var a in new[] { "--model", Path.Combine(AppPaths.Folder, "voices", voice.Id + ".onnx"), "--json-input" }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.ErrorDataReceived += (_, _) => { };
        p.OutputDataReceived += (_, _) => { };
        p.BeginErrorReadLine();
        p.BeginOutputReadLine();
        for (int i = 0; i < lines.Length; i++)
            p.StandardInput.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { text = lines[i], output_file = Path.Combine(output.FullName, $"{i}.wav") }));
        p.StandardInput.Close();
        p.WaitForExit();
        return [.. lines.Select((_, i) => Samples(File.ReadAllBytes(Path.Combine(output.FullName, $"{i}.wav"))))];
    }
    finally { output.Delete(recursive: true); }
}

// 16 kHz mono with half a second of silence around it.
static short[] Samples(byte[] wav, int around = 8000)
{
    var converted = WavAudio.ToWhisperFormat(wav, 0);
    var samples = new short[(converted.Length - 44) / 2];
    Buffer.BlockCopy(converted, 44, samples, 0, samples.Length * 2);
    return [.. new short[around], .. samples, .. new short[around]];
}

static short[] Noise(int length, int seed)
{
    var random = new Random(seed);
    double last = 0;
    return [.. Enumerable.Range(0, length).Select(_ => (short)((last = last * 0.9 + (random.NextDouble() - 0.5) * 0.2) * 16000))]; // like a fan: more low than high
}

static short[] Mix(IEnumerable<short[]> sounds)
{
    var all = sounds.ToList();
    return [.. Enumerable.Range(0, all.Max(s => s.Length)).Select(i => (short)Math.Clamp(all.Sum(s => i < s.Length ? s[i] : 0) / 2, short.MinValue, short.MaxValue))];
}

static short[] Add(short[] sound, short[] background, double decibels)
{
    static double Loudness(short[] s) => Math.Sqrt(s.Average(x => (double)x * x)) + 1e-9;
    double scale = Loudness(sound) / Loudness(background) / Math.Pow(10, decibels / 20);
    return [.. sound.Select((x, i) => (short)Math.Clamp(x + background[i % background.Length] * scale, short.MinValue, short.MaxValue))];
}

static string[] Words(string text) => TextNormalizer.Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);

// Words to change, add or leave out to get from one to the other.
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

/// <summary>Gives the app sound as Windows does, only faster.</summary>
sealed class MadeUpMicrophone : IWaveIn
{
    public WaveFormat WaveFormat { get; set; } = new(SpeechSegmenter.SampleRate, 16, 1);
    public event EventHandler<WaveInEventArgs>? DataAvailable;
    public event EventHandler<StoppedEventArgs>? RecordingStopped;

    public void Hear(short[] sound)
    {
        var bytes = new byte[sound.Length * 2];
        Buffer.BlockCopy(sound, 0, bytes, 0, bytes.Length);
        DataAvailable?.Invoke(this, new(bytes, bytes.Length));
    }

    public void StartRecording() { }
    public void StopRecording() => RecordingStopped?.Invoke(this, new());
    public void Dispose() { }
}
