using System.Collections.Concurrent;
using System.Diagnostics;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>How one voice did with one sentence.</summary>
public sealed record VoiceMeasure(TimeSpan FirstSound, TimeSpan Made, TimeSpan Length)
{
    /// <summary>How many times faster than it's spoken. Under 1 it can't keep up.</summary>
    public double Speed => Length / (Made.TotalSeconds > 0 ? Made : TimeSpan.FromMilliseconds(1));
}

/// <summary>
/// Speaks replies with the chosen voice. Keeps the queue, and raises Started and Finished so the mic can pause. A voice
/// that isn't ready, stops working or can't keep up is replaced by the next one in line: Piper, then Windows.
/// </summary>
public sealed class Speaker : ISpeaker
{
    private const int SlowInARow = 2;
    private static readonly TimeSpan Ahead = TimeSpan.FromSeconds(15);

    private readonly WindowsVoices? _windows;
    private readonly ISpeechEngine _piper;
    private readonly IReadOnlyList<ISpeechEngine> _engines; // without Windows
    private readonly ISpeechOutput _output;
    private readonly BlockingCollection<Sentence> _queue = [];
    private CancellationTokenSource _speaking = new(), _preparing = new();
    private ISpeechEngine? _chosen; // null: a Windows voice
    private Task _setup = Task.CompletedTask;
    private static readonly TimeSpan RestartAgain = TimeSpan.FromMinutes(5);
    private long _restarted; // when the chosen voice was last started again; 0: not yet
    private string _voice = "";
    private int _queued, _volume = 100, _rate, _slow;
    private bool _givenUp;
    private bool _silent; // there's nothing to play sound on, and that was said
    private readonly Func<bool> _hasSound;
    private bool _waiting; // for something to play sound on, since the voice was chosen
    private IReadOnlyDictionary<string, string> _pronunciations = new Dictionary<string, string>();

    private sealed record Sentence(string Text, CancellationToken Stop, ISpeechEngine? With = null, TaskCompletionSource<VoiceMeasure?>? Measure = null);

    public event Action? Started;
    public event Action? Finished;
    /// <summary>Something to tell the user, such as a voice download starting or failing.</summary>
    public event Action<string>? Notice;

    public Speaker() : this(new PiperVoice(), [new LocalSpeechEngine(LocalSpeech.Pocket), new LocalSpeechEngine(LocalSpeech.Kokoro)], new SpeechOutput(), HasSound) { }

    /// <summary>For tests.</summary>
    internal Speaker(ISpeechEngine piper, IReadOnlyList<ISpeechEngine> others, ISpeechOutput output, Func<bool> hasSound)
    {
        (_piper, _engines, _output, _hasSound) = (piper, [piper, .. others], output, hasSound);
        try { _windows = new WindowsVoices(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or PlatformNotSupportedException)
        {
            AppPaths.LogError("Finding the Windows voices", ex);
        }
        new Thread(Work) { IsBackground = true, Name = "Speech" }.Start();
    }

    private static bool HasSound() => NAudio.Wave.WaveInterop.waveOutGetNumDevs() > 0;

    public bool Enabled { get; set; } = true;
    public bool IsSpeaking => Volatile.Read(ref _queued) > 0;

    public IReadOnlyList<string> Voices => [.. _engines.SelectMany(e => e.Voices), .. _windows?.Voices ?? []];

    public void SetPronunciations(IReadOnlyDictionary<string, string> list) => _pronunciations = list;

    /// <summary>voice is a name from Voices; null means the default natural voice.</summary>
    public void Configure(string? voice, int rate, int volume)
    {
        if (!Enabled) return; // nothing to download or start for a voice that isn't used
        voice ??= NaturalVoice.Default.Name;
        (_voice, _rate, _volume, _slow, _givenUp) = (voice, rate, volume, 0, false);
        if (_waiting = !_hasSound()) return; // nor for one that can't be heard: replies are only on screen
        _chosen = _engines.FirstOrDefault(e => e.Voices.Contains(voice));
        if (_chosen is null && NaturalVoice.Find(voice) is { } allowed) (_chosen, voice) = (_piper, allowed.Name); // one that isn't allowed here
        (_voice, _restarted) = (voice, 0);
        _preparing.Cancel();
        var ct = (_preparing = new CancellationTokenSource()).Token;
        foreach (var other in _engines) if (other != _chosen && !_comparing) other.Unload();
        _ = _windows?.PrepareAsync(_chosen is null ? voice : "", rate, _ => { }, default);
        _setup = _chosen is { } engine ? PrepareAsync(engine, voice, rate, ct) : Task.CompletedTask;
    }

    private async Task PrepareAsync(ISpeechEngine engine, string voice, int rate, CancellationToken ct)
    {
        try { await Task.Run(() => engine.PrepareAsync(voice, rate, n => Notice?.Invoke(n), ct), ct); }
        catch (OperationCanceledException) { }
        catch (PiperSetupException ex) { Notice?.Invoke(ex.Message + " Until then I'm using the Windows voice."); }
        catch (Exception ex)
        {
            AppPaths.LogError("Setting up the natural voice", ex);
            Notice?.Invoke("I couldn't set up the natural voice, so I'm using the Windows voice. Check your internet connection and pick the voice again in Settings.");
        }
    }

    /// <summary>The chosen natural voice, once it's downloaded and running (or has failed). Completes at once for Windows voices.</summary>
    public Task WaitUntilReadyAsync() => _setup;
    public bool NaturalVoiceLoading => _chosen is not null && !_setup.IsCompleted;

    public void Say(string? text)
    {
        if (!Enabled) return;
        if (_waiting) Configure(_voice, _rate, _volume); // a headset may have been plugged in since
        if (_waiting) return;
        var clean = SpeechText.Clean(text);
        if (clean.Length > 0) Add(new Sentence(clean, _speaking.Token));
    }

    private void Add(Sentence sentence)
    {
        if (Interlocked.Increment(ref _queued) == 1) Started?.Invoke();
        _queue.Add(sentence);
    }

    public void StopAll()
    {
        var old = Interlocked.Exchange(ref _speaking, new CancellationTokenSource());
        old.Cancel();   // the engine stops, and what's queued is dropped
        _output.Stop(); // silence at once
    }

    private void Work()
    {
        foreach (var sentence in _queue.GetConsumingEnumerable())
        {
            VoiceMeasure? measure = null;
            try
            {
                if (!sentence.Stop.IsCancellationRequested) measure = SayNow(sentence);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { AppPaths.LogError("Speaking", ex); }
            void Heard() { OneDone(); sentence.Measure?.TrySetResult(measure); }
            if (sentence.Stop.IsCancellationRequested) { _output.Stop(); Heard(); }
            else _output.WhenHeard(Heard);
        }
    }

    private VoiceMeasure? SayNow(Sentence sentence)
    {
        var text = ClearSpeech.Expand(sentence.Text, _pronunciations);
        if (sentence.With is { } only) return Make(only, text, sentence.Stop);

        if (_chosen is { } chosen && !_givenUp && chosen.Ready)
        {
            try
            {
                var made = Make(chosen, text, sentence.Stop);
                // A second is lost at the start of every sentence, which doesn't count.
                _slow = made.Made > made.Length + TimeSpan.FromSeconds(1) ? _slow + 1 : 0;
                if (_slow >= SlowInARow) GiveUp(chosen, "can't keep up on this PC");
                return made;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                AppPaths.LogError("Speaking with " + chosen.Name, ex);
                if (StartAgain(chosen, sentence.Stop))
                    try { return Make(chosen, text, sentence.Stop); }
                    catch (Exception again) when (again is not OperationCanceledException) { AppPaths.LogError("Speaking again with " + chosen.Name, again); }
                GiveUp(chosen, "stopped working");
            }
        }
        if (_givenUp && _chosen != _piper && PiperReady())
            try { return Make(_piper, text, sentence.Stop); }
            catch (Exception ex) when (ex is not OperationCanceledException) { AppPaths.LogError("Speaking with Piper", ex); }
        return _windows is null ? null : Make(_windows, text, sentence.Stop);
    }

    /// <summary>One hiccup shouldn't cost the voice that was picked: it's started again, unless that was needed a moment ago too.</summary>
    private bool StartAgain(ISpeechEngine engine, CancellationToken stop)
    {
        if (_restarted != 0 && Stopwatch.GetElapsedTime(_restarted) < RestartAgain) return false;
        _restarted = Stopwatch.GetTimestamp();
        try
        {
            engine.Unload();
            engine.PrepareAsync(_voice, _rate, _ => { }, _preparing.Token).WaitAsync(stop).GetAwaiter().GetResult();
            return engine.Ready && engine == _chosen;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            AppPaths.LogError("Starting " + engine.Name + " again", ex);
            return false;
        }
    }

    private void GiveUp(ISpeechEngine engine, string why)
    {
        _givenUp = true; // until a voice is picked again, or VoiceDash starts again
        engine.Unload();
        Notice?.Invoke($"The {engine.Name} voice {why}, so I'm using {(engine != _piper && PiperReady() ? "Piper" : "the Windows voice")}. Pick a voice again in Settings to go back.");
    }

    /// <summary>Piper with a voice that's here already. Nothing is downloaded in the middle of a sentence.</summary>
    private bool PiperReady()
    {
        if (_piper.Ready) return true;
        if (_piper is not PiperVoice) return false;
        if (NaturalVoice.Available.FirstOrDefault(PiperVoice.IsDownloaded) is not { } here) return false;
        try { _piper.PrepareAsync(here.Name, _rate, _ => { }, default).GetAwaiter().GetResult(); }
        catch (Exception ex) { AppPaths.LogError("Starting Piper", ex); }
        return _piper.Ready;
    }

    private VoiceMeasure Make(ISpeechEngine engine, string text, CancellationToken stop)
    {
        while (_output.Waiting > Ahead) { stop.ThrowIfCancellationRequested(); Thread.Sleep(50); }
        var clock = Stopwatch.StartNew();
        TimeSpan? first = null;
        double seconds = 0;
        // Engines that need a while for a long sentence get it in parts, so the first words come sooner.
        foreach (var piece in engine is LocalSpeechEngine ? ClearSpeech.Pieces(text) : [text])
        {
            if (!piece.Any(char.IsLetterOrDigit)) continue; // Pocket TTS makes 40 seconds of noise out of a lone "?"
            AudioPart? held = null; // the last part of a piece ends softly, so it's known only when nothing follows
            bool begins = true;
            engine.Speak(piece, part =>
            {
                // The voice ends by its token, never by an error from here: the rest of its sentence would be heard in place of the next one.
                if (stop.IsCancellationRequested || part.Samples.Length == 0) return;
                first ??= clock.Elapsed;
                seconds += part.Samples.Length / (double)part.Rate;
                if (begins) Fade(part, rising: true);
                begins = false;
                if (held is { } earlier) Play(earlier);
                held = part;
            }, stop);
            if (held is { } last && !stop.IsCancellationRequested) { Fade(last, rising: false); Play(last); }
            stop.ThrowIfCancellationRequested();
        }
        return new VoiceMeasure(first ?? clock.Elapsed, clock.Elapsed, TimeSpan.FromSeconds(seconds));
    }

    /// <summary>With nothing to play it on, the rest isn't said either: it's all on screen, and the mic can come back.</summary>
    private void Play(AudioPart part)
    {
        if (_output.Play(part, _volume)) { _silent = false; return; }
        StopAll();
        if (!_silent) Notice?.Invoke("I can't play sound right now, so my replies are only on screen. I'll speak again when there's a headset or speakers to use.");
        _silent = true;
    }

    /// <summary>A few milliseconds, so that sound doesn't begin or end with a click.</summary>
    private static void Fade(AudioPart part, bool rising)
    {
        int length = Math.Min(part.Rate / 200, part.Samples.Length);
        for (int i = 0; i < length; i++) part.Samples[rising ? i : part.Samples.Length - 1 - i] *= i / (float)length;
    }

    private void OneDone()
    {
        if (Interlocked.Decrement(ref _queued) <= 0)
        {
            Interlocked.Exchange(ref _queued, 0);
            Finished?.Invoke();
        }
    }

    // ---------- comparing voices ----------

    private bool _comparing;

    /// <summary>Gets a voice ready next to the chosen one. EndCompare lets go of the others.</summary>
    public async Task PrepareToCompareAsync(string voice, CancellationToken ct)
    {
        _comparing = true;
        if (_engines.FirstOrDefault(e => e.Voices.Contains(voice)) is not { } engine) return;
        if (engine == _chosen) await _setup;
        await Task.Run(() => engine.PrepareAsync(voice, _rate, _ => { }, ct), ct);
    }

    /// <summary>Says something in one voice, without falling back. Null when it was stopped or failed.</summary>
    public Task<VoiceMeasure?> PlayAsync(string voice, string text)
    {
        ISpeechEngine? engine = _engines.FirstOrDefault(e => e.Voices.Contains(voice)) ?? _windows;
        if (!_hasSound() || engine is null) return Task.FromResult<VoiceMeasure?>(null);
        var measure = new TaskCompletionSource<VoiceMeasure?>();
        Add(new Sentence(SpeechText.Clean(text), _speaking.Token, engine, measure));
        return measure.Task;
    }

    public (long Memory, TimeSpan Processor)? Usage(string voice) => (_engines.FirstOrDefault(e => e.Voices.Contains(voice)) as LocalSpeechEngine)?.Usage();

    public void EndCompare(string? voice)
    {
        StopAll();
        _comparing = false;
        Configure(voice, _rate, _volume);
    }

    public void Dispose()
    {
        StopAll();
        _preparing.Cancel();
        _queue.CompleteAdding();
        foreach (var engine in _engines) engine.Dispose();
        _output.Dispose();
        _windows?.Dispose();
    }
}
