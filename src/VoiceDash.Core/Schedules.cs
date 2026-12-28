using System.Globalization;
using static VoiceDash.Core.Database;

namespace VoiceDash.Core;

/// <summary>Something that runs by itself at a local time on chosen days.</summary>
/// <param name="Zone">The time zone it was last looked at in. 7:00 means 7:00 where the PC is, so this moves along.</param>
/// <param name="Set">When it was turned on or changed: times before that aren't missed.</param>
/// <param name="Last">When it last ran, or was passed over.</param>
public sealed record Scheduled(string Name, SkillSchedule When, string Zone, DateTimeOffset Set, DateTimeOffset? Last);

/// <summary>
/// What runs by itself, and when. Each time runs at most once: across restarts, sleep, a change of time zone or clock, and
/// both changes for daylight saving. However many were missed, only the last one is caught up on.
/// </summary>
public sealed class Schedules(Database db)
{
    internal const string Tables6 =
        "CREATE TABLE schedule (name TEXT PRIMARY KEY, spec TEXT NOT NULL, zone TEXT NOT NULL, set_at TEXT NOT NULL, last_at TEXT);";

    // Further ahead than any time zone: then the clock was wrong when it was written.
    private static readonly TimeSpan Impossible = TimeSpan.FromHours(27);

    private readonly List<Scheduled> _all = [];

    public IReadOnlyList<Scheduled> All { get { lock (_all) return [.. _all]; } }

    public async Task LoadAsync()
    {
        var saved = await db.ReadAsync(c => Rows(c, "SELECT name, spec, zone, set_at, last_at FROM schedule", r => (Name: r.GetString(0), Spec: r.GetString(1), Zone: r.GetString(2), Set: r.GetString(3),
            Last: r.IsDBNull(4) ? null : r.GetString(4))), []);
        lock (_all)
            foreach (var s in saved)
                if (_all.All(a => a.Name != s.Name) && SkillSchedule.Parse(s.Spec) is { } when) _all.Add(new(s.Name, when, s.Zone, Moment(s.Set), s.Last is null ? null : Moment(s.Last)));
    }

    /// <summary>Makes the list match what's wanted now. What stays the same keeps its past.</summary>
    public void Set(IReadOnlyList<(string Name, SkillSchedule When)> wanted, DateTimeOffset now, TimeZoneInfo zone)
    {
        lock (_all)
        {
            foreach (var gone in _all.Where(a => wanted.All(w => w.Name != a.Name)).ToList())
            {
                _all.Remove(gone);
                db.Write(c => Run(c, "DELETE FROM schedule WHERE name = $n", ("n", gone.Name)));
            }
            foreach (var (name, when) in wanted)
            {
                int i = _all.FindIndex(a => a.Name == name);
                if (i < 0) { _all.Add(new(name, when, zone.Id, now, null)); Keep(_all[^1]); }
                else if (!_all[i].When.Equals(when)) { _all[i] = _all[i] with { When = when, Zone = zone.Id, Set = now }; Keep(_all[i]); }
                else if (_all[i].Zone != zone.Id) { _all[i] = _all[i] with { Zone = zone.Id }; Keep(_all[i]); }
            }
        }
    }

    /// <summary>The ones whose time has come. That's written down before anything runs, so nothing runs twice.</summary>
    /// <param name="onlyToday">Not worth catching up on after its day.</param>
    public IReadOnlyList<string> TakeDue(DateTimeOffset now, TimeZoneInfo zone, Func<string, bool> onlyToday)
    {
        var due = new List<string>();
        lock (_all)
            for (int i = 0; i < _all.Count; i++)
            {
                if (Due(_all[i], now, zone, onlyToday(_all[i].Name)) is null) continue;
                _all[i] = _all[i] with { Last = now, Zone = zone.Id };
                Keep(_all[i]);
                due.Add(_all[i].Name);
            }
        return due;
    }

    private void Keep(Scheduled s) => db.Write(c => Run(c, "INSERT OR REPLACE INTO schedule (name, spec, zone, set_at, last_at) VALUES ($n, $s, $z, $a, $l)",
        ("n", s.Name), ("s", s.When.ToString()), ("z", s.Zone), ("a", Time(s.Set)), ("l", s.Last is { } l ? Time(l) : null)));

    /// <summary>The time that should run now, or null.</summary>
    public static DateTimeOffset? Due(Scheduled s, DateTimeOffset now, TimeZoneInfo zone, bool onlyToday)
    {
        var last = s.Last > now + Impossible ? null : s.Last;
        var set = s.Set > now + Impossible ? DateTimeOffset.MinValue : s.Set;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        for (int back = 0; back < 7; back++)
        {
            var day = today.AddDays(-back);
            if (!s.When.Days.Contains(day.DayOfWeek) || At(day, s.When.Time, zone) is var at && at > now) continue;
            bool ran = last is { } l && (l >= at || DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(l, zone).DateTime) == day);
            return ran || at <= set || onlyToday && back > 0 ? null : at;
        }
        return null;
    }

    public static DateTimeOffset Next(SkillSchedule when, DateTimeOffset now, TimeZoneInfo zone)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        for (int i = 0; ; i++)
            if (when.Days.Contains(today.AddDays(i).DayOfWeek) && At(today.AddDays(i), when.Time, zone) is var at && at > now) return at;
    }

    /// <summary>A time the clocks skip counts as the first moment after the gap. One that comes twice is the first.</summary>
    private static DateTimeOffset At(DateOnly day, TimeOnly time, TimeZoneInfo zone)
    {
        var at = day.ToDateTime(time);
        while (zone.IsInvalidTime(at)) at = at.AddMinutes(1);
        return new DateTimeOffset(at, zone.IsAmbiguousTime(at) ? zone.GetAmbiguousTimeOffsets(at).Max() : zone.GetUtcOffset(at));
    }

    /// <summary>"every day at 7 AM", "on weekdays at 7:30 AM", "on Monday and Friday at 6 PM"</summary>
    public static string Say(SkillSchedule when)
    {
        var days = when.ToString().Split(' ')[0] switch
        {
            "daily" => "every day",
            "weekdays" => "on weekdays",
            "weekends" => "on weekends",
            _ => "on " + string.Join(" and ", when.Days.OrderBy(d => ((int)d + 6) % 7)),
        };
        return $"{days} at {when.Time.ToString(when.Time.Minute == 0 ? "h tt" : "h:mm tt", CultureInfo.InvariantCulture)}";
    }
}
