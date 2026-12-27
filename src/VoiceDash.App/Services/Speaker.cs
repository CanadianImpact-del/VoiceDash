using System.Speech.Synthesis;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>
/// Speaks replies with a natural Piper voice (downloaded once) or a built-in Windows voice.
/// Raises Started/Finished so the mic can pause. Until a natural voice is ready, the Windows voice fills in.
/// </summary>
public sealed class Speaker : ISpeaker
{
    private readonly SpeechSynthesizer _synth = new();
    private readonly PiperVoice _piper = new();
    private NaturalVoice? _natural;
    private Task _setup = Task.CompletedTask;
    private int _queued;
    private readonly bool _hasSound;

    public event Action? Started;
    public event Action? Finished;
    /// <summary>Something to tell the user, such as a voice download starting or failing.</summary>
    public event Action<string>? Notice;

    public Speaker()
    {
        try { _synth.SetOutputToDefaultAudioDevice(); _hasSound = true; }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or PlatformNotSupportedException)
        {
            AppPaths.LogError("Finding the speakers", ex); // no sound device: replies show as text
        }
        _synth.SpeakCompleted += (_, _) => OneDone();
        _piper.SentenceDone += OneDone;
    }

    public bool Enabled { get; set; } = true;
    public bool IsSpeaking => Volatile.Read(ref _queued) > 0;
    private bool UsingPiper => _natural is not null && _piper.Ready && _piper.Voice == _natural;

    public IReadOnlyList<string> Voices =>
        NaturalVoice.Available.Select(v => v.Name)
            .Concat(_synth.GetInstalledVoices().Where(v => v.Enabled).Select(v => v.VoiceInfo.Name + " (Windows, robotic)"))
            .ToList();

    /// <summary>voice is a name from Voices; null means the default natural voice.</summary>
    public void Configure(string? voice, int rate, int volume)
    {
        if (!_hasSound || !Enabled) return; // nothing to download or start for a voice that isn't used
        _synth.Rate = Math.Clamp(rate, -10, 10);
        _synth.Volume = Math.Clamp(volume, 0, 100);
        _piper.SetVolume(volume);

        _natural = voice is null ? NaturalVoice.Default : NaturalVoice.Find(voice);
        if (_natural is { } natural)
        {
            _setup = StartPiperAsync(natural, rate, volume);
            return;
        }

        _piper.Unload();
        var windowsName = voice!.Replace(" (Windows, robotic)", "");
        try { _synth.SelectVoice(windowsName); }
        catch (ArgumentException) { /* voice removed since it was chosen */ }
    }

    private async Task StartPiperAsync(NaturalVoice voice, int rate, int volume)
    {
        try
        {
            await Task.Run(() => _piper.UseAsync(voice, rate, volume,
                () => Notice?.Invoke($"Downloading the {voice.Name.Split(' ')[0]} voice (about 80 MB, one time). I'll use the Windows voice until it's ready.")));
        }
        catch (PiperSetupException ex)
        {
            Notice?.Invoke(ex.Message + " Until then I'm using the Windows voice.");
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or IOException or TaskCanceledException
                                       or InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
                                       or InvalidDataException)
        {
            AppPaths.LogError("Setting up the natural voice", ex);
            Notice?.Invoke("I couldn't set up the natural voice, so I'm using the Windows voice. Check your internet connection and pick the voice again in Settings.");
        }
    }

    /// <summary>The chosen natural voice, once it's downloaded and running (or has failed). Completes at once for Windows voices.</summary>
    public Task WaitUntilReadyAsync() => _setup;
    public bool NaturalVoiceLoading => _natural is not null && !_setup.IsCompleted;

    public void Say(string? text)
    {
        if (!Enabled || !_hasSound) return;
        var clean = SpeechText.Clean(text);
        if (clean.Length == 0) return;

        if (Interlocked.Increment(ref _queued) == 1) Started?.Invoke();
        if (UsingPiper) _piper.Say(clean);
        else _synth.SpeakAsync(clean);
    }

    public void StopAll()
    {
        _synth.SpeakAsyncCancelAll(); // SpeakCompleted fires for each, which counts them down
        _piper.StopAll();             // SentenceDone fires for each dropped sentence
    }

    private void OneDone()
    {
        if (Interlocked.Decrement(ref _queued) <= 0)
        {
            Interlocked.Exchange(ref _queued, 0);
            Finished?.Invoke();
        }
    }

    public void Dispose()
    {
        _piper.Dispose();
        _synth.Dispose();
    }
}
