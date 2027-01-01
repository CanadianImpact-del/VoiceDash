using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>What VoiceDash tells its owner: a line in the conversation and, unless that's turned off, the same out loud in the chosen voice.</summary>
internal sealed class Speaking(LogLines lines, ISpeaker speaker, AppSettings settings)
{
    /// <summary>Something was answered or asked, out loud or not.</summary>
    public event Action? Replied;
    /// <summary>What's said next isn't an answer, so nobody is expected to say anything after it.</summary>
    public event Action? Unasked;
    /// <summary>Something to show even when the window is hidden: a title and a text.</summary>
    public event Action<string, string>? Notified;

    public bool OutLoud => settings.SpeakReplies;
    /// <summary>For choosing and comparing voices.</summary>
    public ISpeaker Speaker => speaker;

    public void Reply(string text, bool speak = true) => Reply(new LogEntry(Who.VoiceDash, text, speak && OutLoud), speak);

    /// <summary>For how something ended that takes a moment. What was done just before Stop is only shown.</summary>
    public void Reply(string text, CancellationToken stop) => Reply(text, speak: !stop.IsCancellationRequested);

    public void Reply(LogEntry line, bool speak)
    {
        Show(line);
        if (speak) Say(line.Text);
        Replied?.Invoke();
    }

    /// <summary>The words that go with a card that's on screen already.</summary>
    public void Ask(string aloud)
    {
        Say(aloud);
        Replied?.Invoke();
    }

    /// <summary>Only on screen.</summary>
    public void Show(string text) => Show(new LogEntry(Who.VoiceDash, text, spoken: false));
    public void Show(LogEntry line) => lines.Add(line);
    /// <summary>It has nothing to say after all.</summary>
    public void TakeBack(LogEntry line) => lines.Remove(line);

    public void Say(string words) => speaker.Say(words);

    /// <summary>Stops the voice. False when it wasn't saying anything.</summary>
    public bool Silence()
    {
        if (!speaker.IsSpeaking) return false;
        speaker.StopAll();
        return true;
    }

    /// <summary>For what's said next, when nobody asked for it.</summary>
    public void NotAnAnswer() => Unasked?.Invoke();

    /// <summary>Something failed that nobody thought of. The owner hears that much, and errors.log has the rest.</summary>
    public void DidntWork(string where, Exception ex)
    {
        AppPaths.LogError(where, ex);
        Reply("That didn't work.");
    }

    public void Notify(string title, string text) => Notified?.Invoke(title, text);

    /// <summary>Something the owner didn't just ask for: on screen, as a notification, and maybe out loud.</summary>
    /// <param name="forAnyone">Instead of the text, where others could hear or read it.</param>
    public void Announce(string title, string text, bool speak, string? forAnyone = null)
    {
        Show(new LogEntry(Who.VoiceDash, text, speak && OutLoud));
        Notify(title, forAnyone ?? text);
        if (!speak) return;
        if (!speaker.IsSpeaking) Unasked?.Invoke();
        Say(forAnyone ?? text);
    }

    // ---------- the voice ----------

    public void ApplySettings()
    {
        speaker.Enabled = settings.SpeakReplies;
        speaker.SetPronunciations(ClearSpeech.ReadPronunciations(settings.Pronunciations));
        speaker.Configure(settings.Voice, settings.Rate, settings.Volume);
    }

    public void Choose(string voice)
    {
        settings.Voice = voice;
        settings.Save();
    }

    /// <summary>Says something in the chosen voice, as soon as that's there.</summary>
    public async Task TryAsync()
    {
        Unasked?.Invoke();
        if (speaker.NaturalVoiceLoading)
        {
            Show("Getting that voice ready. The sample plays as soon as it's downloaded.");
            await speaker.WaitUntilReadyAsync();
        }
        Say("Hi, I'm your VoiceDash. It's 2 degrees and cloudy right now. Want me to open Spotify?");
    }
}
