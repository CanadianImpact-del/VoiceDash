using System.Globalization;

namespace VoiceDash.Core;

public enum AlarmKind { Timer, Reminder }

/// <param name="Text">A timer's name (may be empty), or what to be reminded of.</param>
public sealed record Alarm(long Id, AlarmKind Kind, string Text, DateTimeOffset Due, DateTimeOffset Set)
{
    /// <summary>"your pasta timer", "your 10 minute timer".</summary>
    public string TimerName
    {
        get
        {
            if (Text.Length > 0) return $"{Text} timer";
            var length = SpokenTime.Say(Due - Set);
            return length.Contains(" and ") || length.Contains(',') ? $"timer for {length}" : (length.EndsWith('s') ? length[..^1] : length) + " timer";
        }
    }
}

/// <summary>
/// Timers and reminders. They're kept in the encrypted database, so they survive a restart; without the database they last
/// until VoiceDash closes. Each is announced once, also when its time passed while VoiceDash or the PC was off.
/// A reminder can have an early one: the same text, set at the same moment, and due sooner.
/// </summary>
public sealed class Alarms(Database db)
{
    internal const string Tables2 =
        """
        CREATE TABLE alarm (id INTEGER PRIMARY KEY, kind TEXT NOT NULL, text TEXT NOT NULL, due TEXT NOT NULL, set_at TEXT NOT NULL);
        """;

    public const int Most = 50;
    /// <summary>From here on, an announcement says when it was due.</summary>
    public static readonly TimeSpan Late = TimeSpan.FromMinutes(1);

    private readonly List<Alarm> _all = [];
    private long _next = 1;

    public event Action? Changed;

    /// <summary>The ones still to come, soonest first.</summary>
    public IReadOnlyList<Alarm> All { get { lock (_all) return [.. _all.OrderBy(a => a.Due)]; } }
    public IReadOnlyList<Alarm> Of(AlarmKind kind) => [.. All.Where(a => a.Kind == kind)];

    public async Task LoadAsync()
    {
        var saved = await db.ReadAsync(c => Database.Rows(c, "SELECT id, kind, text, due, set_at FROM alarm",
            r => new Alarm(r.GetInt64(0), Enum.Parse<AlarmKind>(r.GetString(1)), r.GetString(2), Read(r.GetString(3)), Read(r.GetString(4)))), []);
        lock (_all)
        {
            _all.AddRange(saved.Where(s => _all.All(a => a.Id != s.Id)));
            _next = Math.Max(_next, _all.Select(a => a.Id + 1).DefaultIfEmpty(1).Max());
        }
        Changed?.Invoke();
    }

    /// <summary>Null when there are too many already.</summary>
    public Alarm? Add(AlarmKind kind, string text, DateTimeOffset due, DateTimeOffset now)
    {
        Alarm alarm;
        lock (_all)
        {
            if (_all.Count >= Most) return null;
            // Not one after the other, so that one set before loading finished can't take another's number.
            alarm = new Alarm(Math.Max(_next, now.ToUnixTimeMilliseconds()), kind, text, due, now);
            _next = alarm.Id + 1;
            _all.Add(alarm);
        }
        db.Write(c => Database.Insert(c, "alarm", ("id", alarm.Id), ("kind", kind.ToString()), ("text", text), ("due", Database.Time(due)), ("set_at", Database.Time(now))));
        Changed?.Invoke();
        return alarm;
    }

    /// <summary>Another one for the same reminder, ahead of it. Null when there are too many already.</summary>
    public Alarm? AddEarly(Alarm main, DateTimeOffset due) => Add(main.Kind, main.Text, due, main.Set);

    /// <summary>The reminder this is the early one of, or null when it stands by itself.</summary>
    public Alarm? MainOf(Alarm alarm) => MainOf(alarm, All);

    private static Alarm? MainOf(Alarm alarm, IEnumerable<Alarm> all) => alarm.Kind != AlarmKind.Reminder ? null
        : all.LastOrDefault(a => a.Kind == AlarmKind.Reminder && a.Text == alarm.Text && a.Set == alarm.Set && a.Due > alarm.Due);

    /// <summary>The early one of a reminder, if it's still to come.</summary>
    public Alarm? EarlyOf(Alarm main) => All.FirstOrDefault(a => MainOf(a)?.Id == main.Id);

    /// <summary>Early ones go along with their reminder.</summary>
    public void Remove(IEnumerable<Alarm> alarms)
    {
        var gone = alarms.ToList();
        Drop([.. gone, .. gone.Select(EarlyOf).OfType<Alarm>()]);
    }

    private void Drop(IEnumerable<Alarm> alarms)
    {
        var ids = alarms.Select(a => a.Id).ToHashSet();
        if (ids.Count == 0) return;
        lock (_all) _all.RemoveAll(a => ids.Contains(a.Id));
        db.Write(c => { foreach (var id in ids) Database.Run(c, "DELETE FROM alarm WHERE id = $id", ("id", id)); });
        Changed?.Invoke();
    }

    /// <summary>Takes out the ones whose time has come. They're gone from the database before anything is said, so never said twice. An early one is left out when its reminder is due as well.</summary>
    public IReadOnlyList<Alarm> TakeDue(DateTimeOffset now)
    {
        var due = All.Where(a => a.Due <= now).ToList();
        Drop(due);
        return [.. due.Where(a => MainOf(a, due) is null)];
    }

    /// <summary>The ones meant by "the pasta timer" or "the reminder about Sam". Everything of the kind when nothing is named. Never an early one.</summary>
    public IReadOnlyList<Alarm> Find(AlarmKind kind, string? name)
    {
        IReadOnlyList<Alarm> all = [.. Of(kind).Where(a => MainOf(a) is null)];
        var words = TextNormalizer.Normalize(name);
        if (words.Length == 0) return all;
        var exact = all.Where(a => TextNormalizer.Normalize(kind == AlarmKind.Timer ? a.TimerName : a.Text) is var n && (n == words || n == words + " timer")).ToList();
        if (exact.Count > 0) return exact;
        if (kind == AlarmKind.Timer && SpokenTime.Duration(words) is { } length) return [.. all.Where(a => (a.Due - a.Set - length).Duration() < TimeSpan.FromSeconds(1))];
        return [.. all.Where(a => $" {TextNormalizer.Normalize(a.Text)} ".Contains($" {words} ", StringComparison.Ordinal))];
    }

    private static DateTimeOffset Read(string at) => DateTimeOffset.ParseExact(at, "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
}
