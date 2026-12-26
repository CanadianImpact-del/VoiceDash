using System.Globalization;
using System.Speech.Recognition;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>A finished phrase. Grammar says which set of phrases it matched.</summary>
/// <summary>Wav is the recording of the phrase, for a more accurate transcription.</summary>
public sealed record Heard(string Text, float Confidence, string Grammar, byte[]? Wav = null)
{
    /// <summary>Just the wake word or "hey Claude" with a pause after: open a few seconds of free listening.</summary>
    public bool IsTrigger => Grammar == VoiceListener.TriggerGrammar;
    public bool IsDictation => Grammar == VoiceListener.DictationGrammar;
    /// <summary>Wake word or "hey Claude" followed by free speech in one breath.</summary>
    public bool IsWakeFree => Grammar is VoiceListener.WakeFreeGrammar;
    public bool IsClaudeFree => Grammar is VoiceListener.ClaudeFreeGrammar;
    public bool IsFreeSpeech => Grammar is VoiceListener.DictationGrammar or VoiceListener.WakeFreeGrammar or VoiceListener.ClaudeFreeGrammar;
}

/// <summary>
/// Listens with the offline Windows recognizer. Commands use fixed phrases built from the app list (fast, accurate).
/// Free-form dictation only runs for a few seconds at a time, after "hey Claude" or the hotkey, because
/// always-on dictation matches every background sound and drowns out the commands.
/// </summary>
public sealed class VoiceListener : IDisposable
{
    public const string WakeGrammar = "wake", DirectGrammar = "direct", TriggerGrammar = "trigger",
        DictationGrammar = "dictation", YesNoGrammar = "yesno", WakeFreeGrammar = "wake-free", ClaudeFreeGrammar = "claude-free";

    // "<wake word> <anything>" is only accepted when the wake word itself was heard clearly; background chatter
    // matched as "claude something" or "dwayne something" scores far lower on that first word.
    private const float TriggerWordThreshold = 0.5f;

    // Commands must be an exact phrase from the list, so a lower score is still safe to act on.
    private const float CommandThreshold = 0.3f;
    // When Windows rejects a phrase but heard a complete command exactly, act on it above this score.
    private const float RescueThreshold = 0.15f;
    private const float DictationThreshold = 0.1f;
    // "Yes" and "no" are short, so Windows scores them low even when it's right; a low score is double-checked with Whisper.
    private const float YesNoThreshold = 0.05f;

    private static readonly string[] LaunchVerbs = ["open", "launch", "start", "run"];
    private static readonly string[] CloseVerbs = ["close", "quit", "exit"];
    private static readonly string[] BuiltIns =
        ["show dashboard", "hide", "hide dashboard", "minimize", "new conversation", "start over"];
    private static readonly string[] YesNo =
        ["yes", "yeah", "yep", "yes please", "do it", "no", "nope", "cancel", "never mind"];
    private static readonly string[] ClaudeTriggers = ["hey claude", "okay claude", "ok claude"];

    private readonly SpeechRecognitionEngine _engine;
    private Grammar? _wakeCommands, _directCommands, _trigger, _dictation, _yesNo, _wakeFree, _claudeFree;
    private int _wakeWordCount = 1;
    private HashSet<string> _completePhrases = new(StringComparer.OrdinalIgnoreCase);
    private bool _running, _awaitingYesNo;

    public event Action<Heard>? HeardPhrase;
    /// <summary>The recognizer's best guess so far, while the user is still talking.</summary>
    public event Action<string, string>? Hypothesis;
    /// <summary>The user stopped talking but nothing usable was recognized.</summary>
    public event Action? Rejected;
    public event Action<int>? Level;
    public event Action<string>? Failed;

    public bool Paused { get; set; }
    public bool PushToTalkActive { get; private set; }
    public bool QuestionActive { get; private set; }

    public VoiceListener()
    {
        var installed = SpeechRecognitionEngine.InstalledRecognizers();
        if (installed.Count == 0)
            throw new InvalidOperationException("Windows speech recognition isn't installed. Add an English speech pack in Settings > Time & language > Speech.");

        var info = installed.FirstOrDefault(r => r.Culture.Name == CultureInfo.CurrentCulture.Name)
                   ?? installed.FirstOrDefault(r => r.Culture.Name == "en-US")
                   ?? installed[0];
        _engine = new SpeechRecognitionEngine(info);

        // Windows' own cut-off (0-100) rejected correct commands on laptop mics; we apply our own checks instead.
        try { _engine.UpdateRecognizerSetting("CFGConfidenceRejectionThreshold", 10); }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or ArgumentException) { TraceLine("rejection threshold setting not supported"); }

        _engine.SpeechRecognized += OnRecognized;
        _engine.SpeechRecognitionRejected += OnRejected;
        _engine.SpeechHypothesized += (_, e) =>
        {
            Trace("hypothesis", e.Result);
            if (!Paused && TriggerHeardClearly(e.Result)) Hypothesis?.Invoke(e.Result.Text, e.Result.Grammar?.Name ?? "");
        };
        _engine.RecognizeCompleted += (_, e) =>
            TraceLine($"recognition stopped: {(e.Error?.Message ?? (e.Cancelled ? "cancelled" : "ended"))}");
        _engine.AudioLevelUpdated += (_, e) => Level?.Invoke(e.AudioLevel);
    }

    /// <summary>Rebuilds the grammars from the current apps and wake word, then (re)starts listening.</summary>
    public void Configure(IEnumerable<AppEntry> apps, string wakeWord, bool wakeWordEnabled)
    {
        Stop();
        _engine.UnloadAllGrammars();

        var culture = _engine.RecognizerInfo.Culture;
        var phrases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in apps)
        {
            // Symbols like ++ or # can't be spoken; give such apps a plain alias ("notepad plus plus").
            foreach (var name in app.SpokenNames().Select(TextNormalizer.Normalize)
                         .Where(n => n.Length > 0 && n.All(c => char.IsLetterOrDigit(c) || c is ' ' or '\'')))
            {
                foreach (var verb in LaunchVerbs.Concat(CloseVerbs)) phrases.Add($"{verb} {name}");
            }
        }
        foreach (var b in BuiltIns) phrases.Add(b);

        var commands = new Choices(phrases.ToArray());
        var wake = TextNormalizer.Normalize(wakeWord);

        _completePhrases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in phrases) { _completePhrases.Add(p); _completePhrases.Add($"{wake} {p}"); }
        foreach (var p in YesNo.Concat(ClaudeTriggers)) _completePhrases.Add(p);

        _wakeWordCount = wake.Split(' ').Length;

        _wakeCommands = Make(WakeGrammar, culture, gb => { gb.Append(wake); gb.Append(commands); });
        _wakeCommands.Enabled = wakeWordEnabled;

        // "dwayne, tell me the date": the wake word, then anything.
        _wakeFree = Make(WakeFreeGrammar, culture, gb => { gb.Append(wake); gb.AppendDictation(); });
        _wakeFree.Enabled = wakeWordEnabled;
        _wakeFree.Weight = 0.5f; // an exact command wins when both fit

        _claudeFree = Make(ClaudeFreeGrammar, culture, gb => { gb.Append(new Choices(ClaudeTriggers)); gb.AppendDictation(); });
        _claudeFree.Enabled = wakeWordEnabled;
        _claudeFree.Weight = 0.5f;

        // Just the wake word or "hey Claude", then a pause: the next few seconds are the command or question.
        _trigger = Make(TriggerGrammar, culture, gb => gb.Append(new Choices(ClaudeTriggers.Append(wake).ToArray())));
        _trigger.Enabled = wakeWordEnabled;
        _completePhrases.Add(wake);

        _directCommands = Make(DirectGrammar, culture, gb => gb.Append(commands));
        _directCommands.Enabled = false;

        _dictation = Make(DictationGrammar, culture, gb => gb.AppendDictation());
        _dictation.Enabled = false;
        _dictation.Weight = 0.3f; // prefer an exact command when both fit

        _yesNo = Make(YesNoGrammar, culture, gb => gb.Append(new Choices(YesNo)));
        _yesNo.Enabled = false;

        foreach (var g in new[] { _wakeCommands, _wakeFree, _claudeFree, _trigger, _directCommands, _dictation, _yesNo })
            _engine.LoadGrammar(g);

        PushToTalkActive = QuestionActive = false;
        Start();
    }

    /// <summary>Hotkey: any command without the wake word, or a question, for a few seconds.</summary>
    public void SetPushToTalk(bool on)
    {
        PushToTalkActive = on;
        if (_directCommands is not null) _directCommands.Enabled = on;
        UpdateDictation();
    }

    /// <summary>After "hey Claude": listen for the free-form question.</summary>
    public void SetQuestion(bool on)
    {
        QuestionActive = on;
        UpdateDictation();
    }

    private void UpdateDictation()
    {
        if (_dictation is not null) _dictation.Enabled = PushToTalkActive || QuestionActive;
    }

    public void SetAwaitingConfirmation(bool on)
    {
        _awaitingYesNo = on;
        if (_yesNo is not null) _yesNo.Enabled = on;
    }

    private static Grammar Make(string name, CultureInfo culture, Action<GrammarBuilder> build)
    {
        var gb = new GrammarBuilder { Culture = culture };
        build(gb);
        return new Grammar(gb) { Name = name };
    }

    private void Start()
    {
        if (_running) return;
        try
        {
            // For testing without a microphone: VOICEDASH_TEST_WAV=<file> plays that recording instead.
            var testWav = Environment.GetEnvironmentVariable("VOICEDASH_TEST_WAV");
            if (testWav is not null && File.Exists(testWav))
                _engine.SetInputToAudioStream(new RealTimeWav(testWav),
                    new System.Speech.AudioFormat.SpeechAudioFormatInfo(16000, System.Speech.AudioFormat.AudioBitsPerSample.Sixteen, System.Speech.AudioFormat.AudioChannel.Mono));
            else _engine.SetInputToDefaultAudioDevice();
            _engine.RecognizeAsync(RecognizeMode.Multiple);
            _running = true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            AppPaths.LogError("Starting the microphone", ex);
            Failed?.Invoke("No microphone found. Plug one in, then reopen VoiceDash. You can still type commands.");
        }
    }

    private void Stop()
    {
        if (!_running) return;
        _engine.RecognizeAsyncCancel();
        _running = false;
    }

    private void OnRecognized(object? sender, SpeechRecognizedEventArgs e)
    {
        Trace("final", e.Result);
        if (Paused) return; // don't hear our own voice
        var name = e.Result.Grammar?.Name ?? "";
        if (!TriggerHeardClearly(e.Result)) { Rejected?.Invoke(); return; }
        var threshold = IsFree(name) ? DictationThreshold : name == YesNoGrammar ? YesNoThreshold : CommandThreshold;
        if (e.Result.Confidence >= threshold) Deliver(e.Result, name);
        else Rejected?.Invoke();
    }

    private void OnRejected(object? sender, SpeechRecognitionRejectedEventArgs e)
    {
        Trace("rejected", e.Result);
        if (Paused) return;
        var result = e.Result;
        var name = result?.Grammar?.Name ?? "";
        var text = result?.Text ?? "";

        // Rescue: Windows scored it low, but it's word for word a complete command (or a real question).
        bool rescue = result is not null && text.Length > 0 && TriggerHeardClearly(result) && (
            (name == YesNoGrammar && result.Confidence >= YesNoThreshold) ||
            (!IsFree(name) && result.Confidence >= RescueThreshold && _completePhrases.Contains(text)) ||
            (IsFree(name) && result.Confidence >= DictationThreshold && text.Contains(' ')));

        if (rescue) { TraceLine("  -> rescued"); Deliver(result!, name); }
        // Waiting for yes or no and Windows couldn't tell what was said: let Whisper listen to it.
        else if (_awaitingYesNo && result?.Audio is not null && name is "" or YesNoGrammar) { TraceLine("  -> yes/no check"); Deliver(result, YesNoGrammar, confidence: 0); }
        else Rejected?.Invoke();
    }

    private static bool IsFree(string grammar) => grammar is DictationGrammar or WakeFreeGrammar or ClaudeFreeGrammar;

    /// <summary>For "wake word + anything" results: was the wake word itself heard with confidence?</summary>
    private bool TriggerHeardClearly(RecognitionResult? result)
    {
        var name = result?.Grammar?.Name;
        if (name is not (WakeFreeGrammar or ClaudeFreeGrammar)) return true;
        int count = name == WakeFreeGrammar ? _wakeWordCount : 2; // "hey claude", "okay claude", "ok claude"
        var words = result!.Words;
        if (words.Count < count) return false;
        for (int i = 0; i < count; i++)
            if (words[i].Confidence < TriggerWordThreshold) return false;
        return true;
    }

    private void Deliver(RecognitionResult result, string grammar, float? confidence = null)
    {
        byte[]? wav = null;
        if (grammar is not TriggerGrammar && result.Audio is { } audio)
        {
            try
            {
                using var ms = new MemoryStream();
                audio.WriteToWaveStream(ms);
                wav = ms.ToArray();
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException) { TraceLine("  no audio: " + ex.Message); }
        }
        HeardPhrase?.Invoke(new Heard(result.Text, confidence ?? result.Confidence, grammar, wav));
    }

    private void Trace(string kind, RecognitionResult? result) =>
        TraceLine($"{kind,-10} grammar={result?.Grammar?.Name ?? "-"} conf={result?.Confidence:0.00} paused={Paused} \"{result?.Text}\"");

    /// <summary>voice.log in %AppData%\VoiceDash: what the recognizer reported, for troubleshooting. Kept on this PC only.</summary>
    public static void TraceLine(string line)
    {
        try
        {
            var path = Path.Combine(AppPaths.Folder, "voice.log");
            if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) File.Delete(path);
            File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} {line}{Environment.NewLine}");
        }
        catch (IOException) { }
    }

    public void Dispose()
    {
        Stop();
        _engine.Dispose();
    }
}

/// <summary>Testing only: plays a 16 kHz mono WAV at real speed, as a microphone would, then silence.</summary>
internal sealed class RealTimeWav(string path) : Stream
{
    private readonly byte[] _pcm = WavAudio.ToWhisperFormat(File.ReadAllBytes(path), 0)[44..];
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private long _sent;

    public override int Read(byte[] buffer, int offset, int count)
    {
        // A short read means "end of recording" to the recognizer, so wait until all of it is due.
        while (_clock.ElapsedMilliseconds * 32 < _sent + count) Thread.Sleep(10); // 16000 samples/s * 2 bytes
        int n = count;
        for (int i = 0; i < n; i++, _sent++) buffer[offset + i] = _sent < _pcm.Length ? _pcm[_sent] : (byte)0;
        return n;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => _pcm.Length + 32_000L * 3600; // the recording, then an hour of silence
    public override long Position { get => _sent; set { } } // the recognizer only asks where it is
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => _sent;
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}