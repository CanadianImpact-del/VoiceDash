using System.Diagnostics;
using VoiceDash.App.Features;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>Takes what the owner said or typed. It may answer something that VoiceDash asked, or stop what's under way. Anything else is one or more commands, which are carried out.</summary>
/// <param name="stopWebsite">False when none is being made.</param>
/// <param name="closeApp">For a yes to the question whether to close one.</param>
/// <param name="aboutCards">What the words mean for the cards on the dashboard, given what they mean without them. Null when there are none, or when it's about something else.</param>
internal sealed class Phrases(Understanding understanding, Questions questions, SkillList skills, SkillStarter starter, BriefReader brief, Func<bool> stopWebsite, Action<Permit, AppEntry> closeApp,
    Func<string, IReadOnlyList<VoiceCommand>, VoiceCommand?> aboutCards, Steps steps, LastRequest lastRequest, History history, Speaking speaking)
{
    /// <summary>Nobody has to be listened to for this one.</summary>
    public event Action? Typed;
    /// <summary>What's said next is an answer to it. True when it was spoken.</summary>
    public event Action<bool>? Answering;
    /// <summary>There was nothing in it.</summary>
    public event Action? Nothing;

    /// <param name="followUp">Said right after an answer, without the wake word: only questions and harmless things then.</param>
    public void Handle(string text, bool fromVoice, bool followUp = false)
    {
        try { HandleNow(text, fromVoice, followUp); }
        catch (InputRefusedException refused) { speaking.Reply(refused.Message); }
        catch (Exception ex) { speaking.DidntWork("Understanding a phrase", ex); }
    }

    private void HandleNow(string text, bool fromVoice, bool followUp)
    {
        if (!fromVoice) Typed?.Invoke();
        if (brief.Skip(text)) return;
        var words = understanding.WithoutName(text);
        if (!questions.AwaitingYesNo && questions.TryAnswer(text, words, fromVoice)) { Answering?.Invoke(fromVoice); return; }
        var clock = Stopwatch.StartNew();
        var commands = understanding.Parser.ParseAll(text); // "open Edge and search for..." is several, run in order
        bool asked = questions.AwaitingYesNo || questions.AwaitingClick;
        if (aboutCards(words, commands) is { } card) commands = [card];
        if (!asked && skills.CommandIn(text) is { } trigger) commands = [trigger];
        var command = commands[0];
        bool no = command.Kind == CommandKind.Deny || FollowUp.IsDone(words);
        // Only when nothing else is waiting for a "no".
        if (no && !asked && !starter.Running && TextNormalizer.Normalize(text).Contains("stop", StringComparison.Ordinal) && stopWebsite())
        {
            Show(text, fromVoice);
            speaking.Reply("Okay, I stopped making the website.");
            return;
        }
        if (no && starter.Stop()) { Show(text, fromVoice); return; }
        if (commands.Count == 1 && command.Kind == CommandKind.None)
        {
            if (!fromVoice && !string.IsNullOrWhiteSpace(text)) speaking.Reply("I didn't catch a command there.");
            Nothing?.Invoke();
            return;
        }

        Answering?.Invoke(fromVoice);
        var said = Show(text, fromVoice);
        var source = fromVoice ? CommandSource.Voice : CommandSource.Typed;
        history.Event(source, "command");

        if (questions.AnswerClosing(command) is var (yes, app))
        {
            lastRequest.Route("parser", clock.Elapsed, command.Kind.ToString());
            if (yes is not null) closeApp(yes, app);
            else speaking.Reply("Okay, leaving it open.");
            return;
        }

        // Nothing said can approve what needs a click; "no" may drop it.
        if (questions.AwaitingClick && command.Kind is CommandKind.Confirm or CommandKind.Deny)
        {
            lastRequest.Route("parser", clock.Elapsed, command.Kind.ToString());
            if (command.Kind == CommandKind.Confirm) speaking.Reply("I need a click for this one. Press Approve on the card in VoiceDash.");
            else questions.CancelClick("Cancelled"); // whoever asked says so
            return;
        }

        _ = steps.RunAsync(commands, text, said, source, clock, followUp);
    }

    private LogEntry Show(string text, bool fromVoice)
    {
        var said = new LogEntry(Who.You, text.Trim(), spoken: fromVoice);
        speaking.Show(said);
        return said;
    }
}

/// <summary>Carries out the commands of one sentence in order. Each is checked when its turn comes; when one is refused, the rest don't run.</summary>
internal sealed class Steps(Abilities abilities, IDesktop desktop, History history, LastRequest lastRequest, WhoAsks who, StopSwitch stop, Speaking speaking)
{
    public async Task RunAsync(IReadOnlyList<VoiceCommand> commands, string text, LogEntry said, CommandSource source, Stopwatch clock, bool followUp)
    {
        who.Aloud = source == CommandSource.Voice;
        who.FollowUp = followUp; // for this phrase only: it goes away when this method returns
        var pressed = stop.Token;
        var started = history.Current;
        lastRequest.Begin();
        var outcome = "";
        for (int i = 0; i < commands.Count; i++)
        {
            var c = commands[i];
            bool typesNext = i + 1 < commands.Count && commands[i + 1].Kind is CommandKind.TypeText or CommandKind.PressKey;
            var before = typesNext && c.Kind is CommandKind.Launch or CommandKind.FocusApp ? desktop.Top()?.Hwnd ?? IntPtr.Zero : IntPtr.Zero;
            bool goOn;
            try
            {
                goOn = await abilities.RunAsync(c, new Phrase(text, source, said, pressed));
                // "open Notepad and type hello": Notepad's window takes a moment.
                if (goOn && typesNext && c.Kind == CommandKind.Launch) await Task.Run(() => desktop.WaitForNewTop(before, TimeSpan.FromSeconds(5)));
            }
            catch (Exception) when (pressed.IsCancellationRequested) { goOn = false; }
            catch (Exception ex) { speaking.DidntWork($"Command {c.Kind}", ex); goOn = false; }
            if (!goOn || pressed.IsCancellationRequested) { outcome = " (stopped)"; break; }
        }
        if (!lastRequest.PassedOn) lastRequest.Route("parser", clock.Elapsed, string.Join('+', commands.Select(c => c.Kind)) + outcome, started);
    }
}
