using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>Tells the owner, once, when the microphone is turned down: in Windows, or because everything arrives very quietly.</summary>
internal sealed class QuietMic(IWindowsControls pc, Questions questions, Understanding understanding, Opener opener)
{
    private readonly QuietMicrophone _quiet = new();

    /// <summary>Looks at the level set in Windows.</summary>
    public void Check() { if (_quiet.Input(pc.MicLevel())) Tell(); }

    /// <param name="wav">A phrase with words in it.</param>
    public void Check(byte[] wav) { if (wav.Length > 44 + 3200 && _quiet.Heard(WavAudio.SpeechLevel(wav.AsSpan(44)))) Tell(); }

    private void Tell()
    {
        var level = pc.MicLevel();
        var why = level is { Muted: true } ? "Windows has your microphone muted." : level is { Percent: < QuietMicrophone.LowInput } low
            ? $"Windows has your microphone turned down to {low.Percent} percent." : "Your microphone is very quiet, so I may miss words.";
        var asked = questions.Ask(why + " Open the Windows sound settings?", understanding.YesNo(opener.SoundSettings), speak: false, buttons: true);
        asked.Heard = true; // answered with a click or by name; nothing listens for it
    }
}
