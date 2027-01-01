using System.Globalization;
using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>When something should happen, as said. Other is the second possibility when it could be the morning or the evening.</summary>
public sealed record When(DateTimeOffset At, DateTimeOffset? Other = null)
{
    public bool Unclear => Other is not null;
}

/// <summary>Reads numbers, lengths of time and moments as people say them, in digits or in words.</summary>
public static partial class SpokenTime
{
    private static readonly string[] Small =
        ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen",
            "sixteen", "seventeen", "eighteen", "nineteen"];
    private static readonly string[] Tens = ["twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    [GeneratedRegex(@"\b([ap])\.?\s?m\b\.?", RegexOptions.CultureInvariant)] private static partial Regex AmPm();
    [GeneratedRegex(@"(\d)([ap]m)\b", RegexOptions.CultureInvariant)] private static partial Regex GluedAmPm();
    [GeneratedRegex(@"[^a-z0-9:.']+", RegexOptions.CultureInvariant)] private static partial Regex NotWords();

    public static string[] Words(string text)
    {
        var s = text.ToLowerInvariant().Replace('\u2019', '\'').Replace("o'clock", "oclock").Replace("%", " percent");
        s = AmPm().Replace(s, m => m.Groups[1].Value + "m ");
        s = GluedAmPm().Replace(s, "$1 $2");
        return [.. NotWords().Replace(s, " ").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.Trim('.', ':', '\'')).Where(w => w.Length > 0)];
    }

    /// <summary>A whole number from 0 to 9999 at the start: "25", "twenty five", "a hundred and ten". How many words it took is in used, 0 for none.</summary>
    public static int Number(ReadOnlySpan<string> w, out int used)
    {
        used = 0;
        if (w.Length == 0) return 0;
        if (int.TryParse(w[0], NumberStyles.None, CultureInfo.InvariantCulture, out int digits)) { used = 1; return digits; }
        int i = 0, value = 0;
        if (w[0] is "a" or "one" && w.Length > 1 && w[1] == "hundred" || Array.IndexOf(Small, w[0]) is > 0 and < 10 && w.Length > 1 && w[1] == "hundred")
        {
            value = (w[0] == "a" ? 1 : Array.IndexOf(Small, w[0])) * 100;
            i = 2;
            if (i + 1 < w.Length && w[i] == "and" && UnderHundred(w[(i + 1)..], out int more) is var extra && more > 0) { used = i + 1 + more; return value + extra; }
        }
        int rest = UnderHundred(w[i..], out int took);
        used = i + took;
        return used == 0 ? 0 : value + rest;
    }

    private static int UnderHundred(ReadOnlySpan<string> w, out int used)
    {
        used = 0;
        if (w.Length == 0) return 0;
        if (Array.IndexOf(Small, w[0]) is >= 0 and var small) { used = 1; return small; }
        if (Array.IndexOf(Tens, w[0]) is not (>= 0 and var ten)) return 0;
        used = 1;
        int value = (ten + 2) * 10;
        if (w.Length > 1 && Array.IndexOf(Small, w[1]) is > 0 and < 10 and var one) { used = 2; value += one; }
        return value;
    }

    /// <summary>"10 minutes", "an hour and a half", "1 hour 20 minutes", "half an hour". All of the words must belong to it.</summary>
    public static TimeSpan? Duration(string text) => Duration(Words(text), out int used) is { } d && used == Words(text).Length ? d : null;

    public static TimeSpan? Duration(ReadOnlySpan<string> w, out int used)
    {
        var total = TimeSpan.Zero;
        used = 0;
        int i = 0;
        while (i < w.Length)
        {
            int at = i;
            if (used > 0 && w[at] == "and") at++;
            if (at >= w.Length) break;
            var rest = w[at..];
            double count;
            int took;
            if (Is(rest, "half", "an") || Is(rest, "half", "a")) (count, took) = (0.5, 2);
            else if (Is(rest, "a", "quarter", "of", "an") || Is(rest, "quarter", "of", "an") || Is(rest, "three", "quarters", "of", "an"))
                (count, took) = rest[0] == "three" ? (0.75, 4) : (0.25, rest[0] == "a" ? 4 : 3);
            else if (rest[0] is "a" or "an" && !Is(rest, "a", "hundred")) (count, took) = Is(rest, "a", "couple", "of") ? (2, 3) : (1, 1);
            else if (rest[0].Contains('.') && double.TryParse(rest[0], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var point)) (count, took) = (point, 1);
            else { count = Number(rest, out took); if (took == 0) break; }
            if (Is(rest[took..], "and", "a", "half")) { count += 0.5; took += 3; }
            if (took >= rest.Length || Unit(rest[took]) is not { } unit) break;
            took++;
            if (Is(rest[took..], "and", "a", "half")) { count += 0.5; took += 3; } // "an hour and a half"
            total += unit * count;
            used = i = at + took;
        }
        return used > 0 && total > TimeSpan.Zero && total <= TimeSpan.FromDays(366) ? total : null;
    }

    private static TimeSpan? Unit(string word) => word switch
    {
        "second" or "seconds" or "sec" or "secs" => TimeSpan.FromSeconds(1),
        "minute" or "minutes" or "min" or "mins" => TimeSpan.FromMinutes(1),
        "hour" or "hours" or "hr" or "hrs" => TimeSpan.FromHours(1),
        "day" or "days" => TimeSpan.FromDays(1),
        "week" or "weeks" => TimeSpan.FromDays(7),
        _ => null,
    };

    private static bool Is(ReadOnlySpan<string> w, params ReadOnlySpan<string> words) => w.Length >= words.Length && w[..words.Length].SequenceEqual(words);

    private enum Part { None, Morning, Afternoon, Evening, Night }

    /// <summary>"at 4", "in 20 minutes", "tomorrow at half past seven", "friday morning". All of the words must belong to it.</summary>
    public static When? Moment(string text, DateTimeOffset now, TimeZoneInfo zone)
    {
        ReadOnlySpan<string> w = Words(text);
        if (w.Length > 1 && w[0] == "for") w = w[1..]; // "a reminder for friday"
        if (w.Length == 0) return null;
        if (w[0] == "in")
            return Duration(w[1..], out int all) is { } later && all == w.Length - 1 ? new When(Shift(now, later, zone)) : null;
        if (Duration(w, out int length) is { } ahead && Is(w[length..], "from", "now") && w.Length == length + 2) return new When(Shift(now, ahead, zone));

        var local = TimeZoneInfo.ConvertTime(now, zone).DateTime;
        DateTime? day = null;
        var part = Part.None;
        (int Hour, int Minute, bool? Pm)? clock = null;
        int i = 0;
        while (i < w.Length)
        {
            var rest = w[i..];
            if (day is null && Day(rest, local, out var found, out var partOfDay, out int took) && (partOfDay == Part.None || part == Part.None))
            {
                (day, i) = (found, i + took);
                if (partOfDay != Part.None) part = partOfDay;
            }
            else if (part == Part.None && PartOf(rest, out part, out took)) i += took;
            else if (clock is null && Clock(rest, out var time, out took)) (clock, i) = (time, i + took);
            else return null;
        }

        if (clock is not { } c)
        {
            if (day is null && part == Part.None) return null;
            var date = day ?? local.Date;
            var hour = part switch { Part.Afternoon => 14, Part.Evening => 18, Part.Night => 20, _ => 9 };
            var at = date.AddHours(hour);
            if (day is null && at <= local) at = at.AddDays(1);
            return at <= local ? null : new When(ToInstant(at, zone));
        }

        bool? pm = c.Pm ?? part switch
        {
            Part.Morning => false,
            Part.Afternoon or Part.Evening => true,
            Part.Night => c.Hour is >= 5 and < 12,
            _ => null,
        };
        if (c.Hour > 12 || c.Hour == 0) return On(c.Hour); // 24-hour clock
        if (pm is { } sure) return On(c.Hour % 12 + (sure ? 12 : 0));
        if (c.Hour == 12) return On(12);       // nobody means midnight
        if (c.Hour < 6) return On(c.Hour + 12); // nor five in the morning
        var (early, late) = (On(c.Hour), On(c.Hour + 12));
        return early is null ? late : late is null ? early : new When(early.At, late.At);

        When? On(int hour)
        {
            var at = (day ?? local.Date).AddHours(hour).AddMinutes(c.Minute);
            if (at <= local) { if (day is not null) return null; at = at.AddDays(1); }
            return new When(ToInstant(at, zone));
        }
    }

    private static bool Day(ReadOnlySpan<string> w, DateTime local, out DateTime day, out Part part, out int used)
    {
        (day, part, used) = (local.Date, Part.None, 0);
        if (Is(w, "the", "day", "after", "tomorrow")) { (day, used) = (local.Date.AddDays(2), 4); return true; }
        if (w[0] == "tomorrow") { (day, used) = (local.Date.AddDays(1), 1); return true; }
        if (w[0] == "today") { used = 1; return true; }
        if (w[0] == "tonight") { (part, used) = (Part.Night, 1); return true; }
        if (w[0] == "this" && w.Length > 1 && w[1] is "morning" or "afternoon" or "evening")
        {
            (part, used) = (w[1] == "morning" ? Part.Morning : w[1] == "afternoon" ? Part.Afternoon : Part.Evening, 2);
            return true;
        }
        // "a week from today", and "a week from now at 3 pm"
        if (Duration(w, out int length) is { } later && IsDays(later) && (Is(w[length..], "from", "today") || Is(w[length..], "from", "now")))
        {
            (day, used) = (local.Date + later, length + 2);
            return true;
        }
        int at = w[0] is "on" or "next" or "this" ? 1 : 0;
        if (w[0] is not ("next" or "this") && OfMonth(w[at..], local.Date, out day, out used)) { used += at; return true; }
        if (at < w.Length && Enum.TryParse<DayOfWeek>(w[at], ignoreCase: true, out var name) && !char.IsDigit(w[at][0]))
        {
            int ahead = ((int)name - (int)local.DayOfWeek + 7) % 7;
            (day, used) = (local.Date.AddDays(ahead == 0 ? 7 : ahead), at + 1);
            return true;
        }
        return false;
    }

    private static readonly string[] Months = ["january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december"];
    private static readonly string[] Ordinals =
        ["first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth", "tenth", "eleventh", "twelfth", "thirteenth", "fourteenth", "fifteenth",
            "sixteenth", "seventeenth", "eighteenth", "nineteenth", "twentieth"];

    /// <summary>"january 8", "jan 8th 2027", "march the twenty first". Without a year it's the next one there is.</summary>
    private static bool OfMonth(ReadOnlySpan<string> w, DateTime today, out DateTime day, out int used)
    {
        (day, used) = (today, 0);
        if (w.Length < 2) return false;
        var name = w[0] == "sept" ? "sep" : w[0];
        int month = Array.FindIndex(Months, m => m == name || name.Length == 3 && m.StartsWith(name, StringComparison.Ordinal)) + 1;
        if (month == 0) return false;
        int i = w[1] == "the" ? 2 : 1;
        int date = DayNumber(w[i..], out int took);
        if (took == 0 || date is < 1 or > 31) return false;
        i += took;
        int year = today.Year, last = year + 8; // February 29 can be eight years away
        if (i < w.Length && w[i].Length == 4 && int.TryParse(w[i], NumberStyles.None, CultureInfo.InvariantCulture, out int said) && said is >= 2000 and < 2100) (year, last, i) = (said, said, i + 1);
        bool given = year == last;
        for (; year <= last; year++)
            if (date <= DateTime.DaysInMonth(year, month) && new DateTime(year, month, date) is var found && (given || found >= today)) { (day, used) = (found, i); return true; }
        return false;
    }

    /// <summary>"8", "8th", "eight", "eighth", "twenty first".</summary>
    private static int DayNumber(ReadOnlySpan<string> w, out int used)
    {
        used = 0;
        if (w.Length == 0) return 0;
        if (w[0].Length > 2 && w[0][^2..] is "st" or "nd" or "rd" or "th" && int.TryParse(w[0][..^2], NumberStyles.None, CultureInfo.InvariantCulture, out int digits)) { used = 1; return digits; }
        if (Array.IndexOf(Ordinals, w[0]) is >= 0 and var nth) { used = 1; return nth + 1; }
        if (w[0] == "thirtieth") { used = 1; return 30; }
        if (w.Length > 1 && w[0] is "twenty" or "thirty" && Array.IndexOf(Ordinals, w[1]) is >= 0 and < 9 and var one) { used = 2; return (w[0] == "twenty" ? 21 : 31) + one; }
        return Number(w, out used);
    }

    private static bool IsDays(TimeSpan length) => length.Ticks % TimeSpan.TicksPerDay == 0;

    /// <summary>Whole days keep the time on the wall, also when the clocks change in between.</summary>
    private static DateTimeOffset Shift(DateTimeOffset from, TimeSpan by, TimeZoneInfo zone) =>
        IsDays(by) ? ToInstant(TimeZoneInfo.ConvertTime(from, zone).DateTime + by, zone) : from + by;

    /// <summary>A moment ahead of another: "the day before", "two hours earlier", "the night before", "the day before at 9 am". Null when it isn't said like that.</summary>
    public static DateTimeOffset? Before(string text, DateTimeOffset due, TimeZoneInfo zone)
    {
        ReadOnlySpan<string> w = Words(text);
        while (w.Length > 0 && w[0] is "remind" or "me" or "also" or "just" or "maybe" or "please" or "on") w = w[1..];
        if (w.Length > 1 && w[0] == "the") w = w[1..];
        if (w.Length < 1) return null;
        var eve = TimeZoneInfo.ConvertTime(due, zone).Date.AddDays(-1);
        if (Is(w, "night", "before") && w.Length == 2) return ToInstant(eve.AddHours(20), zone);
        if (Is(w, "evening", "before") && w.Length == 2) return ToInstant(eve.AddHours(18), zone);
        if (Unit(w[0]) is not null) w = (string[])["a", .. w];
        if (Duration(w, out int used) is not { } length) return null;
        w = w[used..];
        if (w.Length == 0) return Shift(due, -length, zone);
        if (w[0] is "before" or "earlier" or "early" or "beforehand" or "ahead") w = w[1..];
        else if (Is(w, "in", "advance")) w = w[2..];
        else return null;
        if (w.Length == 0) return Shift(due, -length, zone);
        // A time on that day, and nothing that leads to another one.
        if (!IsDays(length)) return null;
        if (Is(w, "in", "the")) w = w[2..]; // "in the evening"
        var day = TimeZoneInfo.ConvertTime(due, zone).Date - length;
        return Moment(string.Join(' ', w), ToInstant(day, zone), zone) is { } at && TimeZoneInfo.ConvertTime(at.At, zone).Date == day ? at.At : null;
    }

    private static bool PartOf(ReadOnlySpan<string> w, out Part part, out int used)
    {
        int at = Is(w, "in", "the") ? 2 : w[0] is "at" or "in" ? 1 : 0;
        part = at < w.Length ? w[at] switch { "morning" => Part.Morning, "afternoon" => Part.Afternoon, "evening" => Part.Evening, "night" => Part.Night, _ => Part.None } : Part.None;
        used = at + 1;
        return part != Part.None;
    }

    private static bool Clock(ReadOnlySpan<string> w, out (int Hour, int Minute, bool? Pm) time, out int used)
    {
        (time, used) = (default, 0);
        int i = w[0] is "at" or "by" or "around" or "for" ? 1 : 0;
        if (i >= w.Length) return false;
        if (w[i] is "noon" or "midday") { (time, used) = ((12, 0, true), i + 1); return true; }
        if (w[i] == "midnight") { (time, used) = ((12, 0, false), i + 1); return true; }

        int hour, minute = 0;
        if (Is(w[i..], "half", "past") && Hour(w[(i + 2)..], out hour, out int n)) (minute, i) = (30, i + 2 + n);
        else if (ToOrPast(w[i..], out int minutes, out bool past, out int lead) && Hour(w[(i + lead)..], out hour, out n))
        {
            i += lead + n;
            if (past) minute = minutes;
            else (hour, minute) = (hour == 1 ? 12 : hour - 1, 60 - minutes);
        }
        else if (w[i].Split(':') is [var h, var m] && int.TryParse(h, out hour) && int.TryParse(m, out minute) && hour < 24 && minute < 60) i++;
        else if (w[i].Length is 3 or 4 && int.TryParse(w[i], out int together) && together / 100 < 24 && together % 100 < 60) (hour, minute, i) = (together / 100, together % 100, i + 1); // "730"
        else if (Hour(w[i..], out hour, out n))
        {
            i += n;
            if (i < w.Length && w[i] == "oclock") i++;
            else if (Is(w[i..], "oh") || Is(w[i..], "o")) { minute = Number(w[(i + 1)..], out n); if (n == 0 || minute > 9) return false; i += 1 + n; }
            else if (Number(w[i..], out n) is >= 10 and < 60 and var more && n > 0) (minute, i) = (more, i + n);
        }
        else return false;

        bool? pm = i < w.Length && w[i] is "am" or "pm" ? w[i++] == "pm" : null;
        if (pm is not null && hour is 0 or > 12) pm = null;
        (time, used) = ((hour, minute, pm), i);
        return true;
    }

    private static bool Hour(ReadOnlySpan<string> w, out int hour, out int used)
    {
        // Only one word, so that "seven thirty" is an hour and minutes.
        hour = Number(w.Length > 1 ? w[..1] : w, out used);
        return used > 0 && hour is >= 0 and < 24 && !(hour == 0 && w[0] == "zero");
    }

    private static bool ToOrPast(ReadOnlySpan<string> w, out int minutes, out bool past, out int used)
    {
        int i = w[0] == "a" ? 1 : 0;
        if (i < w.Length && w[i] == "quarter") (minutes, used) = (15, i + 1);
        else minutes = Number(w, out used);
        if (used > 0 && used < w.Length && w[used] is "minutes" or "minute") used++;
        past = used < w.Length && w[used] is "past" or "after";
        bool to = used < w.Length && w[used] is "to" or "till" or "before";
        used++;
        return used > 1 && minutes is > 0 and < 60 && (past || to);
    }

    /// <summary>
    /// A local date and time as a moment. A time the clocks skip in spring means just after the gap, and one that comes twice
    /// in autumn means the first.
    /// </summary>
    public static DateTimeOffset ToInstant(DateTime local, TimeZoneInfo zone)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
        {
            var after = local;
            while (zone.IsInvalidTime(after)) after = after.AddMinutes(1);
            local = after;
        }
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset);
    }

    // ---------- saying them ----------

    /// <summary>"4:00 PM", "7:30 AM tomorrow", "9:00 AM on Friday", "9:00 AM on March 3", "9:00 AM on December 20, 2027" when that's far off.</summary>
    public static string Say(DateTimeOffset at, DateTimeOffset now, TimeZoneInfo zone)
    {
        var (when, today) = (TimeZoneInfo.ConvertTime(at, zone), TimeZoneInfo.ConvertTime(now, zone));
        var time = when.ToString(when.Minute == 0 ? "h tt" : "h:mm tt", CultureInfo.InvariantCulture);
        int days = (when.Date - today.Date).Days;
        return days switch
        {
            0 => time,
            1 => time + " tomorrow",
            -1 => time + " yesterday",
            > 1 and < 7 => $"{time} on {when.ToString("dddd", CultureInfo.InvariantCulture)}",
            > 183 when when.Year != today.Year => $"{time} on {when.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)}",
            _ => $"{time} on {when.ToString("MMMM d", CultureInfo.InvariantCulture)}",
        };
    }

    /// <summary>"1 hour and 20 minutes", "45 seconds". Seconds are left out from ten minutes on.</summary>
    public static string Say(TimeSpan length)
    {
        length = length >= TimeSpan.FromMinutes(10) ? TimeSpan.FromMinutes(Math.Round(length.TotalMinutes)) : TimeSpan.FromSeconds(Math.Max(1, Math.Round(length.TotalSeconds)));
        var parts = new[] { (length.Days, "day"), (length.Hours, "hour"), (length.Minutes, "minute"), (length.Seconds, "second") }
            .Where(p => p.Item1 > 0).Select(p => $"{p.Item1} {p.Item2}{(p.Item1 == 1 ? "" : "s")}").ToList();
        return parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1];
    }
}
