using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>Tells the owner, once, when the microphone is blocked or turned down: in Windows, or because everything arrives very quietly.</summary>
internal sealed class QuietMic(IWindowsControls pc, Questions questions, Understanding understanding, Opener opener)
{
    private readonly QuietMicrophone _quiet = new();
    private OpenQuestion? _blocked;

    /// <summary>It works. Looks at the level set in Windows.</summary>
    public void Check()
    {
        questions.Drop(_blocked);
        if (_quiet.Input(pc.MicLevel())) Tell();
    }

    /// <param name="wav">A phrase with words in it.</param>
    public void Check(byte[] wav) { if (wav.Length > 44 + 3200 && _quiet.Heard(WavAudio.SpeechLevel(wav.AsSpan(44)))) Tell(); }

    private void Tell()
    {
        var level = pc.MicLevel();
        var why = level is { Muted: true } ? "Windows has your microphone muted." : level is { Percent: < QuietMicrophone.LowInput } low
            ? $"Windows has your microphone turned down to {low.Percent} percent." : "Your microphone is very quiet, so I may miss words.";
        Ask(why + " Open the Windows sound settings?", opener.SoundSettings);
    }

    /// <summary>Windows' privacy settings keep it from VoiceDash.</summary>
    public void Blocked() => _blocked = Ask("Windows doesn't let VoiceDash use the microphone. I'll notice when it does, and you can type meanwhile. Open the privacy settings of Windows?", opener.MicrophoneSettings);

    private OpenQuestion Ask(string question, Action open)
    {
        var asked = questions.Ask(question, understanding.YesNo(open), speak: false, buttons: true);
        asked.Heard = true; // answered with a click or by name; nothing listens for it
        return asked;
    }
}
