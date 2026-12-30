using System.Windows.Threading;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

// Follow-ups without the wake word, questions VoiceDash asks, timers and reminders, and the PC's own controls.
public sealed partial class CommandCenter
{
    // ---------- a follow-up without the wake word ----------

    // Set while a phrase is carried out that was said without the wake word. It goes along with everything the phrase starts.
    private static readonly AsyncLocal<bool> InFollowUp = new();

    private readonly DispatcherTimer _followTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private DateTimeOffset _followEnds;
    private bool _followUpOpen;
    private bool _answering;  // what's being said is an answer the user asked for, so a follow-up may come after it
    private bool _spoke;      // and it has been heard
    private int _deciding;    // phrases being turned into words: the window stays open for them
    /// <summary>Something was said that isn't carried out yet.</summary>
    internal bool Handling => _deciding > 0 || _pendingSend is not null || _lookingBack > 0;
    private int _lookingBack; // searches of the memory and the history, which come before a model is asked

    private async Task<T> LookBackAsync<T>(Func<Task<T>> search)
    {
        _lookingBack++;
        try { return await search(); }
        finally { _lookingBack--; }
    }
    private bool _toldName;

    public bool FollowUpOn => Rules.MayWakeWord && (_settings.FollowUp ?? Core.FollowUp.IsOn(null, Rules.Profile) && Rules.WakeWord);
    private TimeSpan FollowUpTime => TimeSpan.FromSeconds(Math.Clamp(_settings.FollowUpSeconds, Core.FollowUp.FewestSeconds, Core.FollowUp.MostSeconds));

    /// <summary>For the countdown on screen: seconds left, and 1 down to 0.</summary>
    public int FollowUpSeconds { get => _followSeconds; private set { if (Set(ref _followSeconds, value)) Raise(nameof(StatusText)); } }
    public double FollowUpShare { get => _followShare; private set => Set(ref _followShare, value); }
    private int _followSeconds;
    private double _followShare;

    public bool FollowUpOpen
    {
        get => _followUpOpen;
        private set { if (Set(ref _followUpOpen, value)) UpdateMic(); }
    }

    /// <summary>Called when the voice has stopped and the short pause after it is over.</summary>
    private void OpenFollowUp()
    {
        if (State == MicState.Thinking) return; // more of the answer is coming
        bool answer = _answering && _spoke;
        _answering = _spoke = false;
        if (!answer && _question is not { Heard: false }) return;
        if (_listener is null || !NoticeAccepted || _muted || !_micStarted || _gate.Pending is not null || Desktop.Gate.Pending || InWindow || _pushToTalk) return;
        if (_question is null && !FollowUpOn) return;
        if (_services.Windows.MicUsedByOtherApp) return; // a call or a recording: whatever is said is for that
        if (_question is { } q) q.Heard = true;
        _followEnds = Now + (_question is null ? FollowUpTime : TimeSpan.FromSeconds(Math.Max(10, FollowUpTime.TotalSeconds)));
        _toldName = false;
        FollowUpOpen = true;
        FollowUpTick();
        _followTimer.Start();
        State = MicState.FollowUp;
    }

    private void FollowUpTick()
    {
        var left = _followEnds - Now;
        if (left <= TimeSpan.Zero && _listener?.InSpeech != true && _deciding == 0) { EndFollowUp(); return; } // someone still talking may finish
        FollowUpSeconds = (int)Math.Ceiling(Math.Max(0, left.TotalSeconds));
        FollowUpShare = Math.Clamp(left / (_question is null ? FollowUpTime : TimeSpan.FromSeconds(Math.Max(10, FollowUpTime.TotalSeconds))), 0, 1);
    }

    private void EndFollowUp()
    {
        _followTimer.Stop();
        if (!FollowUpOpen) return;
        FollowUpOpen = false;
        if (State == MicState.FollowUp) State = _muted ? MicState.Muted : MicState.Listening;
        if (_question is { Heard: true } unanswered) DropQuestion(unanswered);
    }

    /// <summary>VoiceDash begins to speak. A question that wasn't answered yet gets its time again afterwards.</summary>
    private void PauseFollowUp()
    {
        if (_answering) _spoke = true;
        if (!FollowUpOpen) return;
        if (_question is { } q) q.Heard = false;
        EndFollowUp();
    }

    /// <summary>A phrase in the window that isn't carried out. What was said isn't written down.</summary>
    private void NotAFollowUp(FollowUpKind kind)
    {
        if (kind == FollowUpKind.Close) { DropQuestion(_question); EndFollowUp(); }
        else if (kind == FollowUpKind.NeedsName && !_toldName)
        {
            _toldName = true;
            Log.Add(new LogEntry(Who.VoiceDash, $"Say “{Capitalize(_settings.WakeWord)}” first for that.", spoken: false));
        }
    }

    // ---------- questions VoiceDash asks ----------

    /// <summary>A question whose answer is taken without the wake word. An answer means only that: it approves nothing.</summary>
    /// <param name="Understand">What to do with an answer, or null when the words aren't one.</param>
    private sealed record OpenQuestion(Func<string, Action?> Understand, LogEntry Card)
    {
        /// <summary>The time for a spoken answer has begun.</summary>
        public bool Heard { get; set; }
        public Action? GivenUp { get; init; }
    }

    private OpenQuestion? _question;

    /// <param name="buttons">Shows Yes and No, for a question that needs no more than that.</param>
    private void Ask(string question, Func<string, Action?> understand, bool speak = true, bool buttons = false, Action? givenUp = null)
    {
        DropQuestion(_question);
        var card = new LogEntry(Who.VoiceDash, question, speak && _settings.SpeakReplies) { AwaitingAnswer = buttons };
        _question = new OpenQuestion(understand, card) { GivenUp = givenUp };
        Log.Add(card);
        if (speak) _speaker.Say(question);
        ResetStateSoon();
    }

    private void DropQuestion(OpenQuestion? question)
    {
        if (question is null || !ReferenceEquals(_question, question)) return;
        _question = null;
        question.Card.AwaitingAnswer = false;
        question.GivenUp?.Invoke();
    }

    private Action? AnswerTo(string text) => _question?.Understand(_parser.WithoutWakeWord(text));

    /// <summary>True when the words were the answer to the open question, and are dealt with.</summary>
    private bool TryAnswer(string text, bool fromVoice)
    {
        if (_question is not { } question) return false;
        if (AnswerTo(text) is not { } act)
        {
            if (FollowUp.IsDone(_parser.WithoutWakeWord(text)))
            {
                Log.Add(new LogEntry(Who.You, text.Trim(), spoken: fromVoice));
                // "Stop" ends the whole skill that asked; "that's all" only leaves this question open.
                if (!TextNormalizer.Normalize(text).Contains("stop") || !StopSkill()) Reply("Okay.");
                DropQuestion(question);
                return true;
            }
            DropQuestion(question); // something else was said, so the question no longer stands
            return false;
        }
        _question = null;
        question.Card.AwaitingAnswer = false;
        Log.Add(new LogEntry(Who.You, text.Trim(), spoken: fromVoice));
        _event = _history.Event(fromVoice ? CommandSource.Voice : CommandSource.Typed, "answer");
        act();
        return true;
    }

    private Func<string, Action?> YesNo(Action yes, Action? no = null) => text => _parser.Parse(text).Kind switch
    {
        CommandKind.Confirm => yes,
        CommandKind.Deny => no ?? (() => { }),
        _ => null,
    };

    // ---------- the clock: timers, reminders and what's planned ----------

    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Alarms _alarms;

    public IReadOnlyList<Alarm> PendingAlarms => _alarms.All;

    /// <summary>Something to show even when the window is hidden: a title and a text.</summary>
    public event Action<string, string>? NotificationRequested;

    private async Task StartClockAsync()
    {
        await _alarms.LoadAsync();
        await _schedules.LoadAsync();
        _schedulesLoaded = true;
        ClockTick();
        _clockTimer.Start();
    }

    internal void ClockTick()
    {
        foreach (var alarm in _alarms.TakeDue(Now)) Announce(alarm);
        ScheduleTick();
    }

    private void Announce(Alarm alarm)
    {
        bool late = Now - alarm.Due >= Alarms.Late;
        var due = SpokenTime.Say(alarm.Due, Now, _services.Clock.LocalTimeZone);
        bool locked = _services.Windows.Locked;
        if (alarm.Kind == AlarmKind.Timer)
        {
            var done = late ? $"Your {alarm.TimerName} went off at {due}." : $"Your {alarm.TimerName} is done.";
            _services.Windows.Chime();
            Notify("Timer", done, speak: true);
            return;
        }
        var text = late ? $"You had a reminder for {due}: {alarm.Text}." : $"Here's your reminder: {alarm.Text}.";
        // On the lock screen anyone could hear or read it.
        const string hidden = "You have a reminder.";
        bool quiet = _services.Windows.DoNotDisturb;
        Log.Add(new LogEntry(Who.VoiceDash, text, spoken: !quiet && _settings.SpeakReplies));
        NotificationRequested?.Invoke("Reminder", locked ? hidden : text);
        if (!quiet) SayUnasked(locked ? hidden : text);
    }

    /// <summary>Shows, and maybe says, something the user didn't just ask for.</summary>
    private void Notify(string title, string text, bool speak)
    {
        Log.Add(new LogEntry(Who.VoiceDash, text, speak && _settings.SpeakReplies));
        NotificationRequested?.Invoke(title, text);
        if (speak) SayUnasked(text);
    }

    private void SayUnasked(string text)
    {
        if (!_speaker.IsSpeaking) _answering = false; // after this, nobody is expected to say anything
        _speaker.Say(text);
    }

    private void TimerCommand(VoiceCommand c)
    {
        switch (c.Target)
        {
            case "start" when c.Text is null:
                Ask("For how long?", text => SpokenTime.Duration(Spare(text)) is { } length ? () => StartTimer(length, c.Detail) : null);
                break;
            case "start": StartTimer(TimeSpan.FromSeconds(long.Parse(c.Text!, System.Globalization.CultureInfo.InvariantCulture)), c.Detail); break;
            case "left": Reply(TimeLeft(c.Text)); break;
            default: Cancel(AlarmKind.Timer, c.Target == "cancel all", c.Text); break;
        }
    }

    // "for ten minutes", "make it ten minutes"
    private static string Spare(string text) => System.Text.RegularExpressions.Regex.Replace(TextNormalizer.Normalize(text), @"^(?:make it|for|in|say|at)\s+", "");

    private void StartTimer(TimeSpan length, string? name)
    {
        if (length > TimeSpan.FromDays(1)) { Reply("A timer can be a day at most. For longer, ask me to remind you."); return; }
        if (_alarms.Add(AlarmKind.Timer, name ?? "", Now + length, Now) is null) { Reply(TooMany); return; }
        Reply(name is null ? $"Timer set for {SpokenTime.Say(length)}." : $"{Capitalize(name)} timer set for {SpokenTime.Say(length)}.");
    }

    private const string TooMany = "That's more timers and reminders than I can keep. Cancel some first.";

    private string TimeLeft(string? name)
    {
        var timers = _alarms.Find(AlarmKind.Timer, name);
        if (timers.Count == 0) return name is null ? "No timer is running." : $"I don't have a {name} timer.";
        string Left(Alarm t) => SpokenTime.Say(t.Due - Now);
        return timers.Count == 1
            ? $"{Left(timers[0])} left on your {timers[0].TimerName}."
            : $"You have {timers.Count} timers. " + string.Join(" ", timers.Select(t => $"{Capitalize(t.TimerName)}: {Left(t)} left."));
    }

    private void Cancel(AlarmKind kind, bool all, string? name)
    {
        var word = kind == AlarmKind.Timer ? "timer" : "reminder";
        var found = _alarms.Find(kind, name);
        if (found.Count == 0) { Reply(name is null ? $"There's no {word} to cancel." : $"I don't have a {word} like that."); return; }
        if (found.Count > 1 && !all)
        {
            Ask($"Which one: {JoinOr(found.Select(Describe))}?", text =>
            {
                var said = TextNormalizer.Normalize(text);
                if (said is "all" or "all of them" or "both" or "every one") return () => { _alarms.Remove(found); Reply($"Cancelled {found.Count} {word}s."); };
                said = System.Text.RegularExpressions.Regex.Replace(said, @"^(?:cancel\s+)?(?:the\s+)?|\s+(?:one|timer|reminder)$", "");
                return said.Length > 0 && _alarms.Find(kind, said) is [var one] ? () => { _alarms.Remove([one]); Reply($"Cancelled {Describe(one)}."); } : null;
            });
            return;
        }
        _alarms.Remove(found);
        Reply(found.Count == 1 ? $"Cancelled {Describe(found[0])}." : $"Cancelled {found.Count} {word}s.");

        string Describe(Alarm a) => a.Kind == AlarmKind.Timer ? $"the {a.TimerName}" : $"the one at {SpokenTime.Say(a.Due, Now, _services.Clock.LocalTimeZone)}, {a.Text}";
    }

    private void ReminderCommand(VoiceCommand c)
    {
        switch (c.Target)
        {
            case "list":
                var all = _alarms.Of(AlarmKind.Reminder);
                Reply(all.Count == 0 ? "You have no reminders." : (all.Count == 1 ? "You have one reminder: " : $"You have {all.Count} reminders: ") +
                    string.Join("; ", all.Take(5).Select(a => $"{SpokenTime.Say(a.Due, Now, _services.Clock.LocalTimeZone)}, {a.Text}")) + (all.Count > 5 ? "; and more on screen." : "."));
                foreach (var more in all.Skip(5)) Log.Add(new LogEntry(Who.VoiceDash, $"{SpokenTime.Say(more.Due, Now, _services.Clock.LocalTimeZone)}: {more.Text}", spoken: false));
                break;
            case "add": Remind(c.Detail, c.Text); break;
            default: Cancel(AlarmKind.Reminder, c.Target == "cancel all", c.Text); break;
        }
    }

    private void Remind(string? when, string? what)
    {
        var zone = _services.Clock.LocalTimeZone;
        if (what is null)
        {
            Ask("What should I remind you about?", text => text.Trim().Length > 1 ? () => Remind(when, System.Text.RegularExpressions.Regex.Replace(text.Trim().TrimEnd('.'), "^(?:to|about) ", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) : null);
            return;
        }
        if (when is null)
        {
            Ask("When should I remind you?", text => Time(text) is null ? null : () => Remind(Time(text), what));
            return;
        }
        if (SpokenTime.Moment(when, Now, zone) is not { } at)
        {
            Reply("That time has already passed.");
            return;
        }
        if (at.Unclear)
        {
            Ask($"{SpokenTime.Say(at.At, Now, zone)}, or {SpokenTime.Say(at.Other!.Value, Now, zone)}? Morning or evening?", text => TextNormalizer.Normalize(text) switch
            {
                var s when System.Text.RegularExpressions.Regex.IsMatch(s, @"\b(?:morning|a ?m)\b") => () => Set(at.At),
                var s when System.Text.RegularExpressions.Regex.IsMatch(s, @"\b(?:evening|night|tonight|afternoon|p ?m)\b") => () => Set(at.Other!.Value),
                _ => null,
            });
            return;
        }
        Set(at.At);

        string? Time(string text) => new[] { text, Spare(text), "in " + Spare(text) }.FirstOrDefault(t => SpokenTime.Moment(t, Now, zone) is not null);
        void Set(DateTimeOffset due) => Reply(_alarms.Add(AlarmKind.Reminder, what, due, Now) is null ? TooMany : $"Okay, {SpokenTime.Say(due, Now, zone)}: {what}.");
    }

    // ---------- volume, players, screen, battery, lock ----------

    private (bool Ok, string Message) ChangeVolume(string action, string? percent)
    {
        var windows = _services.Windows;
        if (windows.Volume() is not var (now, muted)) return (false, "I don't see a speaker to control.");
        switch (action)
        {
            case "level": return (true, muted ? $"The sound is muted, at {now} percent." : $"The volume is at {now} percent.");
            case "mute": return (windows.Mute(true), "Muted.");
            case "unmute": return (windows.Mute(false), "The sound is back on.");
        }
        int to = action switch { "up" => Math.Min(100, now + 10), "down" => Math.Max(0, now - 10), _ => int.Parse(percent!) };
        return windows.SetVolume(to) ? (true, $"Volume at {to} percent.") : (false, "I couldn't change the volume.");
    }

    private (bool Ok, string Message) ChangeBrightness(string action, string? percent)
    {
        if (_services.Windows.Brightness() is not { } now) return (false, "This screen doesn't let me change its brightness.");
        int to = action switch { "up" => Math.Min(100, now + 15), "down" => Math.Max(5, now - 15), _ => int.Parse(percent!) };
        return _services.Windows.SetBrightness(to) ? (true, $"Brightness at {to} percent.") : (false, "This screen doesn't let me change its brightness.");
    }

    private string BatteryText() => _services.Windows.Battery() switch
    {
        null => "This PC doesn't have a battery that I can see.",
        { Percent: 100, PluggedIn: true } => "The battery is full and it's plugged in.",
        { PluggedIn: true } b => $"The battery is at {b.Percent} percent and it's plugged in.",
        { MinutesLeft: { } m } b => $"The battery is at {b.Percent} percent, with about {SpokenTime.Say(TimeSpan.FromMinutes(Math.Max(1, m)))} left.",
        var b => $"The battery is at {b.Percent} percent.",
    };

    private async Task<string> MediaAsync(string action)
    {
        try
        {
            return await _services.Windows.MediaAsync(action) switch
            {
                null => "Nothing is playing that I can control.",
                { Ok: false } => "That player didn't do it.",
                _ => action switch { "play" => "Playing.", "pause" => "Paused.", "next" => "Skipped to the next one.", _ => "Back to the one before." },
            };
        }
        catch (Exception ex) { AppPaths.LogError("Controlling a player", ex); return "That player didn't do it."; }
    }

    /// <summary>"pause", "next song": Spotify's, unless Spotify wasn't named and something else is what's playing.</summary>
    private async Task SpotifyOrPlayerAsync(VoiceCommand c, string said)
    {
        var stop = _stop.Token;
        bool elsewhere = false;
        if (c.Target is not ("playlist" or "play") && !said.Contains("spotify", StringComparison.OrdinalIgnoreCase))
            try { elsewhere = await _services.Windows.PlayingElsewhereAsync(); }
            catch (Exception ex) { AppPaths.LogError("Looking for a player", ex); }
        if (stop.IsCancellationRequested) return;
        if (elsewhere) { await TellAsync(MediaAsync(c.Target!)); return; }
        InBrowser(() => _desktop.Spotify(c.Target!, c.Text));
        await _lastInBrowser;
    }

    private void LockPc()
    {
        Reply("Locking the PC.");
        if (!_services.Windows.Lock()) Reply("Windows didn't let me lock it.");
    }

    /// <summary>The same things when a model asks for them. Null when the action isn't one of these.</summary>
    private ToolOutcome? RunEveryday(ActionTag action)
    {
        ToolOutcome Say((bool Ok, string Message) r) => new(r.Message, IsError: !r.Ok);
        string Number() => int.TryParse(action.Target, out _) ? "set" : action.Target;
        ToolOutcome Said(Action act) { act(); return new ToolOutcome("VoiceDash did that and is telling the user.", Spoken: ""); }
        switch (action.Action)
        {
            case "volume": return Say(ChangeVolume(Number(), action.Target));
            case "brightness": return Say(ChangeBrightness(Number(), action.Target));
            case "battery": return Said(() => Reply(BatteryText()));
            case "lock_pc": return Said(LockPc);
            case "media": return Said(() => Unwaited(TellAsync(MediaAsync(action.Target))));
            case "timer" or "reminder":
                var words = action.Action == "timer" ? "set a timer for " + action.Target : "remind me " + action.Target;
                if (EverydayCommands.Parse(TextNormalizer.Normalize(words), words) is { Text: not null } c && c.Target is "start" or "add")
                    return Said(() => { if (c.Kind == CommandKind.Timer) TimerCommand(c); else ReminderCommand(c); });
                return new ToolOutcome($"I couldn't tell the time in “{action.Target}”.", IsError: true);
            default: return null;
        }
    }

    // ---------- a microphone that's turned down ----------

    private readonly QuietMicrophone _quiet = new();

    /// <param name="wav">A phrase with words in it, or null to look at the level set in Windows.</param>
    private void CheckMicLevel(byte[]? wav)
    {
        bool tell = wav is null
            ? _quiet.Input(_services.Windows.MicLevel())
            : wav.Length > 44 + 3200 && _quiet.Heard(WavAudio.SpeechLevel(wav.AsSpan(44)));
        if (!tell) return;
        var level = _services.Windows.MicLevel();
        var why = level is { Muted: true } ? "Windows has your microphone muted." : level is { Percent: < QuietMicrophone.LowInput } low
            ? $"Windows has your microphone turned down to {low.Percent} percent." : "Your microphone is very quiet, so I may miss words.";
        Ask(why + " Open the Windows sound settings?", YesNo(() =>
        {
            try { Processes.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:sound") { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) { AppPaths.LogError("Opening the sound settings", ex); Reply("I couldn't open them."); }
        }), speak: false, buttons: true);
        if (_question is { } q) q.Heard = true; // answered with a click or by name; nothing listens for it
    }
}
