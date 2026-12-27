using System.IO;
using System.Speech.Synthesis;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>A piece of speech: samples from -1 to 1, one channel.</summary>
public readonly record struct AudioPart(float[] Samples, int Rate);

/// <summary>
/// Turns sentences into sound. Speaker decides what's said when, and plays it; an engine only makes the sound.
/// All calls except Voices and Ready come from one thread at a time.
/// </summary>
public interface ISpeechEngine : IDisposable
{
    string Name { get; }
    /// <summary>The names the user can pick, as shown.</summary>
    IReadOnlyList<string> Voices { get; }
    /// <summary>Loaded, with the voice asked for last.</summary>
    bool Ready { get; }
    /// <summary>Downloads what's missing, and loads the voice. Does nothing when it's loaded already.</summary>
    Task PrepareAsync(string voice, int rate, Action<string> notice, CancellationToken ct);
    /// <summary>Makes a sentence, handing over the sound as it comes. Returns when it's complete, throws when it fails.</summary>
    void Speak(string text, Action<AudioPart> sound, CancellationToken ct);
    /// <summary>Gives the memory back.</summary>
    void Unload();
}

/// <summary>The voices that come with Windows. Always there, so they fill in for the others.</summary>
public sealed class WindowsVoices : ISpeechEngine
{
    private const string Mark = " (Windows, robotic)";
    private readonly SpeechSynthesizer _synth = new();

    public string Name => "Windows";
    public IReadOnlyList<string> Voices => [.. _synth.GetInstalledVoices().Where(v => v.Enabled).Select(v => v.VoiceInfo.Name + Mark)];
    public bool Ready => true;

    public Task PrepareAsync(string voice, int rate, Action<string> notice, CancellationToken ct)
    {
        lock (_synth)
        {
            _synth.Rate = Math.Clamp(rate, -10, 10);
            try { if (voice.EndsWith(Mark, StringComparison.Ordinal)) _synth.SelectVoice(voice[..^Mark.Length]); }
            catch (ArgumentException) { /* voice removed since it was chosen */ }
        }
        return Task.CompletedTask;
    }

    public void Speak(string text, Action<AudioPart> sound, CancellationToken ct)
    {
        using var stream = new MemoryStream();
        lock (_synth)
        {
            _synth.SetOutputToWaveStream(stream);
            try { _synth.Speak(text); }
            finally { _synth.SetOutputToNull(); }
        }
        ct.ThrowIfCancellationRequested();
        var (samples, rate) = WavAudio.Read(stream.ToArray());
        sound(new AudioPart(samples, rate));
    }

    public void Unload() { }
    public void Dispose() => _synth.Dispose();
}
