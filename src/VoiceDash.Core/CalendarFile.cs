using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>Something in a calendar on one day. All-day events have no times.</summary>
public sealed record CalendarEntry(string Title, DateTimeOffset Start, DateTimeOffset End, bool AllDay, string Location = "");

/// <summary>
/// Reads calendars in the iCalendar format (.ics) and works out what happens in a stretch of time: time zones, all-day and
/// repeating events, and changed or cancelled ones. What it can't work out is counted, never guessed.
/// </summary>
public static class CalendarFile
{
    private const int MostSteps = 50_000, MostEntries = 500;

    private sealed record Property(string Name, IReadOnlyDictionary<string, string> With, string Value);
    /// <summary>A time as written: in a zone, or floating or a date (Zone null), which means the time here.</summary>
    private readonly record struct Written(DateTime Local, TimeZoneInfo? Zone, bool DateOnly);

    /// <param name="NotRead">Events left out because they use something that isn't understood.</param>
    public sealed record Result(IReadOnlyList<CalendarEntry> Entries, int NotRead);

    /// <exception cref="FormatException">It isn't a calendar.</exception>
    public static Result Between(string text, DateTimeOffset from, DateTimeOffset to, TimeZoneInfo here)
    {
        var events = Events(text);
        var changed = new HashSet<(string, DateTime)>(); // single dates of a repeating event that are described on their own
        foreach (var e in events)
            if (One(e, "RECURRENCE-ID") is { } id && Text(e, "UID") is { } uid)
                try { changed.Add((uid, Moment(Read(id, id.Value), here).UtcDateTime)); } catch (FormatException) { }

        var found = new List<CalendarEntry>();
        int notRead = 0;
        foreach (var e in events)
        {
            try
            {
                if (string.Equals(Text(e, "STATUS"), "CANCELLED", StringComparison.OrdinalIgnoreCase)) continue;
                var start = One(e, "DTSTART") is { } s ? Read(s, s.Value) : throw new FormatException();
                var length = Length(e, start, here);
                var uid = Text(e, "UID") ?? "";
                bool single = One(e, "RECURRENCE-ID") is not null;
                foreach (var at in single ? [start.Local] : Occurrences(e, start, from - length - TimeSpan.FromDays(1), to + TimeSpan.FromDays(1), here))
                {
                    var begins = Moment(start with { Local = at }, here);
                    if (!single && changed.Contains((uid, begins.UtcDateTime))) continue;
                    // Days are counted as days, or a day in which the clocks change would end an hour off.
                    var ends = start.DateOnly ? Moment(start with { Local = at + length }, here) : begins + length;
                    if (begins >= to || (ends <= from && !(begins == ends && begins >= from))) continue;
                    found.Add(new CalendarEntry(Clean(Text(e, "SUMMARY")) is { Length: > 0 } title ? title : "(no title)", TimeZoneInfo.ConvertTime(begins, here), TimeZoneInfo.ConvertTime(ends, here),
                        start.DateOnly, Clean(Text(e, "LOCATION"))));
                }
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or OverflowException or NotSupportedException) { notRead++; }
        }
        return new Result([.. found.OrderBy(f => !f.AllDay).ThenBy(f => f.Start).ThenBy(f => f.Title, StringComparer.Ordinal).Take(MostEntries)], notRead);
    }

    // ---------- the file ----------

    private static List<List<Property>> Events(string text)
    {
        // Long lines go on in the next one, after a space.
        var lines = Regex.Replace(text.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n'), "\n[ \t]", "").Split('\n');
        if (!lines[0].Trim().Equals("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase)) throw new FormatException("That isn't a calendar.");
        var events = new List<List<Property>>();
        List<Property>? now = null;
        int inside = 0; // a reminder in an event has properties of its own
        foreach (var line in lines)
        {
            if (Parse(line) is not { } p) continue;
            if (p.Name == "BEGIN") { if (now is null) { if (p.Value.Trim().Equals("VEVENT", StringComparison.OrdinalIgnoreCase)) now = []; } else inside++; }
            else if (p.Name == "END")
            {
                if (now is null) continue;
                if (inside > 0) { inside--; continue; }
                events.Add(now);
                now = null;
            }
            else if (now is not null && inside == 0) now.Add(p);
        }
        return events;
    }

    private static Property? Parse(string line)
    {
        // NAME;KEY=value;KEY="value":the rest
        bool quoted = false;
        int colon = -1;
        var breaks = new List<int>();
        for (int i = 0; i < line.Length && colon < 0; i++)
            if (line[i] == '"') quoted = !quoted;
            else if (!quoted && line[i] == ';') breaks.Add(i);
            else if (!quoted && line[i] == ':') colon = i;
        if (colon <= 0) return null;
        breaks.Add(colon);
        var with = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i + 1 < breaks.Count; i++)
        {
            var part = line[(breaks[i] + 1)..breaks[i + 1]];
            int equals = part.IndexOf('=');
            if (equals > 0) with[part[..equals]] = part[(equals + 1)..].Trim('"');
        }
        return new Property(line[..breaks[0]].ToUpperInvariant(), with, line[(colon + 1)..]);
    }

    private static Property? One(List<Property> e, string name) => e.Find(p => p.Name == name);
    private static string? Text(List<Property> e, string name) => One(e, name)?.Value.Trim();

    private static string Clean(string? value)
    {
        if (value is null) return "";
        var s = Regex.Replace(value, @"\\(.)", m => m.Groups[1].Value is "n" or "N" ? " " : m.Groups[1].Value);
        s = Regex.Replace(s, @"\b(?:https?|webcal)://\S+", "(link)", RegexOptions.IgnoreCase); // a meeting's link lets people in
        s = string.Join(' ', new string([.. s.Where(c => !char.IsControl(c) || char.IsWhiteSpace(c))]).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return s.Length > 200 ? s[..199] + "…" : s;
    }

    // ---------- times ----------

    private static Written Read(Property p, string value)
    {
        value = value.Trim();
        if (value.Length == 8) return new(DateTime.ParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture), null, true);
        bool utc = value.EndsWith('Z');
        var local = DateTime.ParseExact(utc ? value[..^1] : value, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);
        return new(local, utc ? TimeZoneInfo.Utc : p.With.TryGetValue("TZID", out var id) ? Zone(id) : null, false);
    }

    /// <summary>By its IANA or Windows name. A zone nobody knows is an error, not the time here.</summary>
    private static TimeZoneInfo Zone(string id)
    {
        // Some programs write a path before the name: /freeassociation.sourceforge.net/Europe/Berlin
        var parts = id.Trim('/', ' ').Split('/');
        for (int i = 0; i < parts.Length; i++)
            if (TimeZoneInfo.TryFindSystemTimeZoneById(string.Join('/', parts[i..]), out var zone)) return zone;
        throw new NotSupportedException("An unknown time zone.");
    }

    private static DateTimeOffset Moment(Written w, TimeZoneInfo here)
    {
        var zone = w.Zone ?? here;
        var local = DateTime.SpecifyKind(w.Local, DateTimeKind.Unspecified);
        // A time the clocks skip in spring is read with the offset from before, as calendars do. One that comes twice is the first.
        if (zone.IsInvalidTime(local)) return new DateTimeOffset(local, zone.GetUtcOffset(local.AddHours(-3)));
        return new DateTimeOffset(local, zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local));
    }

    private static TimeSpan Length(List<Property> e, Written start, TimeZoneInfo here)
    {
        if (One(e, "DTEND") is { } end)
        {
            var at = Read(end, end.Value);
            var length = start.DateOnly ? at.Local.Date - start.Local.Date : Moment(at, here) - Moment(start, here);
            return length < TimeSpan.Zero ? throw new FormatException() : length;
        }
        if (Text(e, "DURATION") is { } d)
        {
            var m = Regex.Match(d, @"^\+?P(?:(\d{1,4})W)?(?:(\d{1,5})D)?(?:T(?:(\d{1,6})H)?(?:(\d{1,6})M)?(?:(\d{1,6})S)?)?$");
            if (!m.Success) throw new FormatException();
            int N(int g) => m.Groups[g].Success ? int.Parse(m.Groups[g].Value, CultureInfo.InvariantCulture) : 0;
            return new TimeSpan(N(1) * 7 + N(2), N(3), N(4), N(5));
        }
        return start.DateOnly ? TimeSpan.FromDays(1) : TimeSpan.Zero;
    }

    // ---------- repeating ----------

    private static readonly string[] Days = ["SU", "MO", "TU", "WE", "TH", "FR", "SA"];

    private static IEnumerable<DateTime> Occurrences(List<Property> e, Written start, DateTimeOffset from, DateTimeOffset to, TimeZoneInfo here)
    {
        IEnumerable<Written> Dates(string name) => e.Where(p => p.Name == name).SelectMany(p => p.Value.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(v => Read(p, v)));
        var left = Dates("EXDATE").Select(d => Moment(d, here)).ToHashSet();
        // In the event's own zone, so that 9:00 stays 9:00 when the clocks change.
        DateTime Own(Written w) => w.Zone is null || start.Zone is null ? w.Local : TimeZoneInfo.ConvertTime(Moment(w, here), start.Zone).DateTime;
        var all = new SortedSet<DateTime>(Dates("RDATE").Select(Own));
        if (e.Exists(p => p.Name == "EXRULE") || e.Count(p => p.Name == "RRULE") > 1) throw new NotSupportedException();
        if (Text(e, "RRULE") is { } rule) all.UnionWith(Rule(rule, start, from, to, here)); else all.Add(start.Local);
        return all.Where(d => !left.Contains(Moment(start with { Local = d }, here)) && !(start.DateOnly && left.Any(l => l.Date == d.Date && l.TimeOfDay == TimeSpan.Zero)));
    }

    private static IEnumerable<DateTime> Rule(string rule, Written start, DateTimeOffset from, DateTimeOffset to, TimeZoneInfo here)
    {
        var parts = rule.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).ToDictionary(p => p[0].Trim().ToUpperInvariant(), p => p.Length == 2 ? p[1].Trim().ToUpperInvariant() : "");
        // By the hour, by week or day number of the year: rare, and better left out than wrong.
        if (parts.Keys.Any(k => k is not ("FREQ" or "INTERVAL" or "COUNT" or "UNTIL" or "BYDAY" or "BYMONTHDAY" or "BYMONTH" or "BYSETPOS" or "WKST"))) throw new NotSupportedException();
        int Number(string name, int otherwise) => parts.TryGetValue(name, out var v) ? int.Parse(v, CultureInfo.InvariantCulture) : otherwise;
        List<int>? Numbers(string name) => parts.TryGetValue(name, out var v) ? [.. v.Split(',').Select(n => int.Parse(n, CultureInfo.InvariantCulture))] : null;
        int every = Math.Max(1, Number("INTERVAL", 1)), count = Number("COUNT", int.MaxValue);
        DateTimeOffset until = DateTimeOffset.MaxValue;
        if (parts.TryGetValue("UNTIL", out var u))
        {
            var last = Read(new("UNTIL", new Dictionary<string, string>(), ""), u);
            until = last.DateOnly ? Moment(new(last.Local.AddDays(1).AddTicks(-1), start.Zone, false), here) : Moment(last with { Zone = last.Zone ?? start.Zone }, here);
        }
        var byDay = parts.TryGetValue("BYDAY", out var b) ? b.Split(',').Select(d => (Nth: d.Length > 2 ? int.Parse(d[..^2], CultureInfo.InvariantCulture) : 0, Day: (DayOfWeek)Array.IndexOf(Days, d[^2..]))).ToList() : null;
        if (byDay?.Any(d => (int)d.Day < 0) == true) throw new FormatException();
        var (byMonthDay, byMonth, positions) = (Numbers("BYMONTHDAY"), Numbers("BYMONTH"), Numbers("BYSETPOS"));
        var weekStart = parts.TryGetValue("WKST", out var w) ? (DayOfWeek)Math.Max(0, Array.IndexOf(Days, w)) : DayOfWeek.Monday;
        var (first, time) = (start.Local.Date, start.Local.TimeOfDay);

        IEnumerable<DateTime> InMonth(int year, int month)
        {
            int days = DateTime.DaysInMonth(year, month);
            bool Fits(DateTime d) =>
                (byMonthDay is null || byMonthDay.Contains(d.Day) || byMonthDay.Contains(d.Day - days - 1)) &&
                (byDay is null || byDay.Any(x => x.Day == d.DayOfWeek && (x.Nth == 0 || x.Nth == (d.Day - 1) / 7 + 1 || x.Nth == -((days - d.Day) / 7 + 1)))) &&
                (byMonthDay is not null || byDay is not null || d.Day == first.Day);
            return Enumerable.Range(1, days).Select(day => new DateTime(year, month, day)).Where(Fits);
        }
        IEnumerable<DateTime> Period(int n)
        {
            switch (parts.GetValueOrDefault("FREQ"))
            {
                case "DAILY":
                    var day = first.AddDays((long)n * every);
                    return (byDay is null || byDay.Any(d => d.Day == day.DayOfWeek)) && (byMonthDay is null || byMonthDay.Contains(day.Day) || byMonthDay.Contains(day.Day - DateTime.DaysInMonth(day.Year, day.Month) - 1)) ? [day] : [];
                case "WEEKLY":
                    if (byMonthDay is not null) throw new NotSupportedException();
                    var week = first.AddDays(-(((int)first.DayOfWeek - (int)weekStart + 7) % 7)).AddDays((long)n * every * 7);
                    return Enumerable.Range(0, 7).Select(i => week.AddDays(i)).Where(d => byDay?.Any(x => x.Day == d.DayOfWeek) ?? d.DayOfWeek == first.DayOfWeek);
                case "MONTHLY":
                    var month = new DateTime(first.Year, first.Month, 1).AddMonths(checked(n * every));
                    return InMonth(month.Year, month.Month);
                case "YEARLY":
                    int year = checked(first.Year + n * every);
                    if (byDay is not null && byMonth is null) throw new NotSupportedException(); // the nth of the year
                    return (byMonth ?? (byMonthDay is null ? [first.Month] : [.. Enumerable.Range(1, 12)])).Order().SelectMany(m => InMonth(year, m));
                default: throw new NotSupportedException();
            }
        }

        var found = new List<DateTime> { start.Local }; // the first one always counts, also when it doesn't fit the rule
        int seen = 1;
        for (int n = 0; n < MostSteps; n++)
        {
            var set = Period(n).Where(d => byMonth is null || byMonth.Contains(d.Month)).ToList();
            if (positions is not null) set = [.. positions.Select(p => p > 0 ? set.ElementAtOrDefault(p - 1) : set.ElementAtOrDefault(set.Count + p)).Where(d => d != default).Distinct().Order()];
            foreach (var d in set)
            {
                var at = d + time;
                if (at <= start.Local) continue;
                var moment = Moment(start with { Local = at }, here);
                if (++seen > count || moment > until || moment > to) return found;
                if (moment >= from) found.Add(at);
            }
        }
        throw new NotSupportedException(); // too many to work out
    }
}
