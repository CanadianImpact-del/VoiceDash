using System.Speech.Synthesis;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>Speaks replies with the offline Windows voices. Raises Started/Finished so the mic can pause.</summary>
public sealed class Speaker : IDisposable
{
    private readonly SpeechSynthesizer _synth = new();
    private int _queued;

    public event Action? Started;
    public event Action? Finished;

    public Speaker()
    {
        _synth.SetOutputToDefaultAudioDevice();
        _synth.SpeakCompleted += (_, _) =>
        {
            if (Interlocked.Decrement(ref _queued) <= 0)
            {
                Interlocked.Exchange(ref _queued, 0);
                Finished?.Invoke();
            }
        };
    }

    public bool Enabled { get; set; } = true;
    public bool IsSpeaking => Volatile.Read(ref _queued) > 0;

    public IReadOnlyList<string> Voices =>
        _synth.GetInstalledVoices().Where(v => v.Enabled).Select(v => v.VoiceInfo.Name).ToList();

    public void Configure(string? voice, int rate, int volume)
    {
        if (!string.IsNullOrWhiteSpace(voice) && Voices.Contains(voice))
        {
            try { _synth.SelectVoice(voice); }
            catch (ArgumentException) { /* voice removed since it was chosen */ }
        }
        _synth.Rate = Math.Clamp(rate, -10, 10);
        _synth.Volume = Math.Clamp(volume, 0, 100);
    }

    public void Say(string? text)
    {
        if (!Enabled) return;
        var clean = SpeechText.Clean(text);
        if (clean.Length == 0) return;

        if (Interlocked.Increment(ref _queued) == 1) Started?.Invoke();
        _synth.SpeakAsync(clean);
    }

    public void StopAll() => _synth.SpeakAsyncCancelAll(); // SpeakCompleted fires for each, which resets the count

    public void Dispose() => _synth.Dispose();
}
