using System.Globalization;
using System.Text.RegularExpressions;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>A line in the panel with timers and reminders.</summary>
internal sealed record ComingUp(string What, string When);

/// <summary>Timers and reminders: setting them, asking about them, and saying so when their time has come.</summary>
internal sealed class Timers(Database database, IWindowsControls windows, TimeProvider clock, Questions questions, Speaking speaking) : ICommandHandler, IToolHandler
{
    private const string TooMany = "That's more timers and reminders than I can keep. Cancel some first.";

    private readonly Alarms _alarms = new(database);

    private DateTimeOffset Now => clock.GetLocalNow();
    private TimeZoneInfo Zone => clock.LocalTimeZone;

    public IReadOnlyList<CommandKind> Kinds { get; } = [CommandKind.Timer, CommandKind.Reminder];

    public IReadOnlyList<string> Tools { get; } = ["timer", "reminder"];

    public IReadOnlyList<Alarm> Pending => _alarms.All;

    public Task LoadAsync() => _alarms.LoadAsync();

    public Task<bool> RunAsync(VoiceCommand command, Phrase phrase, Ruling ruling)
    {
        Do(command);
        return Task.FromResult(true);
    }

    public Task<ToolOutcome> RunAsync(ToolRequest request, Ruling ruling)
    {
        var (tool, target) = (request.Action.Action, request.Action.Target);
        var words = tool == "timer" ? "set a timer for " + target : "remind me " + target;
        if (EverydayCommands.Parse(TextNormalizer.Normalize(words), words) is not { Text: not null, Target: "start" or "add" } command)
            return Task.FromResult(new ToolOutcome($"I couldn't tell the time in “{target}”.", IsError: true));
        Do(command);
        return Task.FromResult(new ToolOutcome("VoiceDash did that and is telling the user.", Spoken: ""));
    }

    private void Do(VoiceCommand command) { if (command.Kind == CommandKind.Timer) Timer(command); else Reminder(command); }

    // ---------- when their time has come ----------

    /// <summary>Called every second.</summary>
    public void Tick() { foreach (var alarm in _alarms.TakeDue(Now)) Announce(alarm); }

    private void Announce(Alarm alarm)
    {
        bool late = Now - alarm.Due >= Alarms.Late;
        var due = SpokenTime.Say(alarm.Due, Now, Zone);
        bool locked = windows.Locked;
        if (alarm.Kind == AlarmKind.Timer)
        {
            var done = late ? $"Your {alarm.TimerName} went off at {due}." : $"Your {alarm.TimerName} is done.";
            windows.Chime();
            speaking.Announce("Timer", done, speak: true);
            return;
        }
        var text = late ? $"You had a reminder for {due}: {alarm.Text}." : $"Here's your reminder: {alarm.Text}.";
        // On the lock screen anyone could hear or read it.
        speaking.Announce("Reminder", text, speak: !windows.DoNotDisturb, forAnyone: locked ? "You have a reminder." : null);
    }

    // ---------- what the owner says ----------

    private void Timer(VoiceCommand c)
    {
        switch (c.Target)
        {
            case "start" when c.Text is null:
                questions.Ask("For how long?", text => SpokenTime.Duration(Spare(text)) is { } length ? () => Start(length, c.Detail) : null);
                break;
            case "start": Start(TimeSpan.FromSeconds(long.Parse(c.Text!, CultureInfo.InvariantCulture)), c.Detail); break;
            case "left": speaking.Reply(TimeLeft(c.Text)); break;
            default: Cancel(AlarmKind.Timer, c.Target == "cancel all", c.Text); break;
        }
    }

    // "for ten minutes", "make it ten minutes"
    private static string Spare(string text) => Regex.Replace(TextNormalizer.Normalize(text), @"^(?:make it|for|in|say|at)\s+", "");

    private void Start(TimeSpan length, string? name)
    {
        if (length > TimeSpan.FromDays(1)) { speaking.Reply("A timer can be a day at most. For longer, ask me to remind you."); return; }
        if (_alarms.Add(AlarmKind.Timer, name ?? "", Now + length, Now) is null) { speaking.Reply(TooMany); return; }
        speaking.Reply(name is null ? $"Timer set for {SpokenTime.Say(length)}." : $"{Wording.Capitalize(name)} timer set for {SpokenTime.Say(length)}.");
    }

    private string TimeLeft(string? name)
    {
        var timers = _alarms.Find(AlarmKind.Timer, name);
        if (timers.Count == 0) return name is null ? "No timer is running." : $"I don't have a {name} timer.";
        string Left(Alarm t) => SpokenTime.Say(t.Due - Now);
        return timers.Count == 1
            ? $"{Left(timers[0])} left on your {timers[0].TimerName}."
            : $"You have {timers.Count} timers. " + string.Join(" ", timers.Select(t => $"{Wording.Capitalize(t.TimerName)}: {Left(t)} left."));
    }

    private void Cancel(AlarmKind kind, bool all, string? name)
    {
        var word = kind == AlarmKind.Timer ? "timer" : "reminder";
        var found = _alarms.Find(kind, name);
        if (found.Count == 0) { speaking.Reply(name is null ? $"There's no {word} to cancel." : $"I don't have a {word} like that."); return; }
        if (found.Count > 1 && !all)
        {
            questions.Ask($"Which one: {Wording.JoinOr(found.Select(Describe))}?", text =>
            {
                var said = TextNormalizer.Normalize(text);
                if (said is "all" or "all of them" or "both" or "every one") return () => { _alarms.Remove(found); speaking.Reply($"Cancelled {found.Count} {word}s."); };
                said = Regex.Replace(said, @"^(?:cancel\s+)?(?:the\s+)?|\s+(?:one|timer|reminder)$", "");
                return said.Length > 0 && _alarms.Find(kind, said) is [var one] ? () => { _alarms.Remove([one]); speaking.Reply($"Cancelled {Describe(one)}."); } : null;
            });
            return;
        }
        _alarms.Remove(found);
        speaking.Reply(found.Count == 1 ? $"Cancelled {Describe(found[0])}." : $"Cancelled {found.Count} {word}s.");

        string Describe(Alarm a) => a.Kind == AlarmKind.Timer ? $"the {a.TimerName}" : $"the one at {SpokenTime.Say(a.Due, Now, Zone)}, {a.Text}";
    }

    private void Reminder(VoiceCommand c)
    {
        switch (c.Target)
        {
            case "list":
                var all = _alarms.Of(AlarmKind.Reminder);
                speaking.Reply(all.Count == 0 ? "You have no reminders." : (all.Count == 1 ? "You have one reminder: " : $"You have {all.Count} reminders: ") +
                    string.Join("; ", all.Take(5).Select(a => $"{SpokenTime.Say(a.Due, Now, Zone)}, {a.Text}")) + (all.Count > 5 ? "; and more on screen." : "."));
                foreach (var more in all.Skip(5)) speaking.Show($"{SpokenTime.Say(more.Due, Now, Zone)}: {more.Text}");
                break;
            case "add": Remind(c.Detail, c.Text); break;
            default: Cancel(AlarmKind.Reminder, c.Target == "cancel all", c.Text); break;
        }
    }

    private void Remind(string? when, string? what)
    {
        if (what is null)
        {
            questions.Ask("What should I remind you about?", text => text.Trim().Length > 1 ? () => Remind(when, Regex.Replace(text.Trim().TrimEnd('.'), "^(?:to|about) ", "", RegexOptions.IgnoreCase)) : null);
            return;
        }
        if (when is null)
        {
            questions.Ask("When should I remind you?", text => Time(text) is null ? null : () => Remind(Time(text), what));
            return;
        }
        if (SpokenTime.Moment(when, Now, Zone) is not { } at)
        {
            speaking.Reply("That time has already passed.");
            return;
        }
        if (at.Unclear)
        {
            questions.Ask($"{SpokenTime.Say(at.At, Now, Zone)}, or {SpokenTime.Say(at.Other!.Value, Now, Zone)}? Morning or evening?", text => TextNormalizer.Normalize(text) switch
            {
                var s when Regex.IsMatch(s, @"\b(?:morning|a ?m)\b") => () => Set(at.At),
                var s when Regex.IsMatch(s, @"\b(?:evening|night|tonight|afternoon|p ?m)\b") => () => Set(at.Other!.Value),
                _ => null,
            });
            return;
        }
        Set(at.At);

        string? Time(string text) => new[] { text, Spare(text), "in " + Spare(text) }.FirstOrDefault(t => SpokenTime.Moment(t, Now, Zone) is not null);
        void Set(DateTimeOffset due) => speaking.Reply(_alarms.Add(AlarmKind.Reminder, what, due, Now) is null ? TooMany : $"Okay, {SpokenTime.Say(due, Now, Zone)}: {what}.");
    }

    // ---------- for the dashboard and the brief ----------

    /// <summary>Running timers with what's left, then the next reminders.</summary>
    public IReadOnlyList<ComingUp> Upcoming =>
    [
        .. _alarms.Of(AlarmKind.Timer).Take(4).Select(a => new ComingUp(Wording.Capitalize(a.TimerName), Left(a.Due - Now))),
        .. _alarms.Of(AlarmKind.Reminder).Take(4).Select(a => new ComingUp(a.Text, SpokenTime.Say(a.Due, Now, Zone))),
    ];

    private static string Left(TimeSpan t) => t <= TimeSpan.Zero ? "0:00" : t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : $"{(int)t.TotalMinutes}:{t:ss}";

    /// <summary>"Call Sam, at 3:00 PM".</summary>
    public IEnumerable<string> RemindersOn(DateOnly day) => _alarms.Of(AlarmKind.Reminder).Select(a => (a.Text, Due: TimeZoneInfo.ConvertTime(a.Due, Zone)))
        .Where(a => DateOnly.FromDateTime(a.Due.DateTime) == day).Select(a => $"{a.Text}, at {a.Due.ToString("h:mm tt", CultureInfo.InvariantCulture)}");
}
