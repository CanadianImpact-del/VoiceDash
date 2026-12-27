using System.Globalization;
using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>
/// Writes out what a voice could stumble over: times, dates, temperatures, money, units, versions, numbers and abbreviations.
/// Every voice gets the same words, so they all read "2°C" as two degrees Celsius.
/// </summary>
public static partial class ClearSpeech
{
    private const RegexOptions Any = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;
    private const string Num = @"\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d+(?:\.\d+)?";
    private const string Minus = @"(?<![\w.)])[-−–](?=\d)";
    private const string MonthNames = "January|February|March|April|May|June|July|August|September|October|November|December";

    private static readonly string[] Months = MonthNames.Split('|');
    private static readonly string[] Ones =
        ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen",
            "sixteen", "seventeen", "eighteen", "nineteen"];
    private static readonly string[] Tens = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];
    private static readonly Dictionary<string, string> Ordinals = new()
    {
        ["one"] = "first",
        ["two"] = "second",
        ["three"] = "third",
        ["five"] = "fifth",
        ["eight"] = "eighth",
        ["nine"] = "ninth",
        ["twelve"] = "twelfth",
    };

    // One of it, several of it.
    private static readonly Dictionary<string, (string One, string More)> Units = new(StringComparer.Ordinal)
    {
        ["km/h"] = ("kilometer per hour", "kilometers per hour"),
        ["kph"] = ("kilometer per hour", "kilometers per hour"),
        ["mph"] = ("mile per hour", "miles per hour"),
        ["m/s"] = ("meter per second", "meters per second"),
        ["km"] = ("kilometer", "kilometers"),
        ["cm"] = ("centimeter", "centimeters"),
        ["mm"] = ("millimeter", "millimeters"),
        ["m"] = ("meter", "meters"),
        ["ft"] = ("foot", "feet"),
        ["mi"] = ("mile", "miles"),
        ["kg"] = ("kilogram", "kilograms"),
        ["g"] = ("gram", "grams"),
        ["mg"] = ("milligram", "milligrams"),
        ["lb"] = ("pound", "pounds"),
        ["lbs"] = ("pound", "pounds"),
        ["oz"] = ("ounce", "ounces"),
        ["L"] = ("liter", "liters"),
        ["ml"] = ("milliliter", "milliliters"),
        ["mL"] = ("milliliter", "milliliters"),
        ["TB"] = ("terabyte", "terabytes"),
        ["GB"] = ("gigabyte", "gigabytes"),
        ["MB"] = ("megabyte", "megabytes"),
        ["KB"] = ("kilobyte", "kilobytes"),
        ["kB"] = ("kilobyte", "kilobytes"),
        ["MB/s"] = ("megabyte per second", "megabytes per second"),
        ["GB/s"] = ("gigabyte per second", "gigabytes per second"),
        ["Mbps"] = ("megabit per second", "megabits per second"),
        ["Gbps"] = ("gigabit per second", "gigabits per second"),
        ["Kbps"] = ("kilobit per second", "kilobits per second"),
        ["GHz"] = ("gigahertz", "gigahertz"),
        ["MHz"] = ("megahertz", "megahertz"),
        ["kHz"] = ("kilohertz", "kilohertz"),
        ["Hz"] = ("hertz", "hertz"),
        ["kWh"] = ("kilowatt hour", "kilowatt hours"),
        ["kW"] = ("kilowatt", "kilowatts"),
        ["W"] = ("watt", "watts"),
        ["V"] = ("volt", "volts"),
        ["mAh"] = ("milliamp hour", "milliamp hours"),
        ["ms"] = ("millisecond", "milliseconds"),
        ["sec"] = ("second", "seconds"),
        ["min"] = ("minute", "minutes"),
        ["mins"] = ("minute", "minutes"),
        ["hr"] = ("hour", "hours"),
        ["hrs"] = ("hour", "hours"),
        ["h"] = ("hour", "hours"),
        ["dB"] = ("decibel", "decibels"),
        ["px"] = ("pixel", "pixels"),
    };

    private static readonly (Regex Find, string Say)[] Abbreviations =
    [
        (new(@"\be\.g\.,?", Any), "for example,"), (new(@"\bi\.e\.,?", Any), "that is,"), (new(@"\betc\.", Any), "et cetera"), (new(@"\bvs\.?(?=\s)", Any), "versus"),
        (new(@"\bapprox\.", Any), "approximately"), (new(@"\bDr\.(?=\s+[A-Z])"), "Doctor"), (new(@"\bMr\.(?=\s)"), "Mister"), (new(@"\bMrs\.(?=\s)"), "Missus"), (new(@"\bMs\.(?=\s)"), "Miz"),
        (new(@"\bw/o\b", Any), "without"), (new(@"\bw/(?=\s)", Any), "with"), (new(@"\bNo\.\s*(?=\d)"), "number "), (new(@"#(?=\d)"), "number "), (new(@"~\s?(?=\d)"), "about "),
        (new(@"\s&\s"), " and "), (new(@"(?<=\d)\s?[x×]\s?(?=\d)"), " by "), (new(@"\s\+\s"), " plus "), (new(@"\s=\s"), " equals "), (new(@"\s×\s"), " times "),
        (new(@"\bWi-?Fi\b", Any), "why fie"),
    ];

    [GeneratedRegex(@"(?<cur>[$€£])\s?(?<n>" + Num + @")(?:\s?(?<big>thousand|million|billion|trillion|[kKMBT])\b)?", RegexOptions.CultureInvariant)] private static partial Regex Money();
    [GeneratedRegex("(?<n>" + Num + @")\s?°\s?(?<u>[CF])?(?![a-zA-Z])", RegexOptions.CultureInvariant)] private static partial Regex Temperature();
    [GeneratedRegex("(?<n>" + Num + @")\s?%", RegexOptions.CultureInvariant)] private static partial Regex Percent();
    [GeneratedRegex(@"\b(?<h>\d{1,2}):(?<m>\d{2})(?::\d{2})?(?:\s?(?<ap>[ap])(?:\.m\.|m\b))?", Any)] private static partial Regex Clock();
    [GeneratedRegex(@"\b(?<h>\d{1,2})\s?(?<ap>[ap])(?:\.m\.|m\b)", Any)] private static partial Regex Hour();
    [GeneratedRegex(@"\b(?<y>\d{4})-(?<m>0[1-9]|1[0-2])-(?<d>0[1-9]|[12]\d|3[01])\b", RegexOptions.CultureInvariant)] private static partial Regex IsoDate();
    [GeneratedRegex(@"\b(?<month>" + MonthNames + @"|Jan|Feb|Mar|Apr|Jun|Jul|Aug|Sept|Sep|Oct|Nov|Dec)\b\.?\s+(?<d>\d{1,2})(?:st|nd|rd|th)?\b(?!:)(?:(?<comma>,?)\s+(?<y>(?:1[5-9]|20)\d{2})\b)?", RegexOptions.CultureInvariant)] private static partial Regex MonthDay();
    [GeneratedRegex(@"\b(?:v|version\s+)(?<v>\d+(?:\.\d+)+)\b|\b(?<v>\d+(?:\.\d+){2,})\b", Any)] private static partial Regex Version();
    [GeneratedRegex("(?<n>" + Num + @")\s?(?<u>km/h|kph|mph|m/s|MB/s|GB/s|Mbps|Gbps|Kbps|km|cm|mm|kg|mg|lbs?|oz|ft|mi|TB|GB|MB|KB|kB|GHz|MHz|kHz|Hz|kWh|kW|mAh|ml|mL|ms|secs?|mins?|hrs?|dB|px|[mgLWVh])(?![\w/])", RegexOptions.CultureInvariant)] private static partial Regex Unit();
    [GeneratedRegex(@"(?<=\d)\s?[-–—]\s?(?=\d)", RegexOptions.CultureInvariant)] private static partial Regex Range();
    [GeneratedRegex(@"\b(?<n>\d{1,4})(?:st|nd|rd|th)\b", Any)] private static partial Regex Ordinal();
    [GeneratedRegex(Minus, RegexOptions.CultureInvariant)] private static partial Regex Negative();
    [GeneratedRegex(@"\b(?:1[5-9]|20)\d{2}\b(?![,.]\d|\s?(?:tokens|people|words|files|times|steps|points))", RegexOptions.CultureInvariant)] private static partial Regex Year();
    [GeneratedRegex(Num, RegexOptions.CultureInvariant)] private static partial Regex Number();
    [GeneratedRegex(@"\s+")] private static partial Regex Whitespace();

    /// <param name="pronunciations">The user's own: a word, and how to write it so that it sounds right.</param>
    public static string Expand(string text, IReadOnlyDictionary<string, string>? pronunciations = null)
    {
        var s = text;
        if (pronunciations is not null)
            foreach (var (word, say) in pronunciations.OrderByDescending(p => p.Key.Length))
                if (word.Trim().Length > 0) s = Regex.Replace(s, $@"(?<!\w){Regex.Escape(word.Trim())}(?!\w)", say.Replace("$", "$$"), Any);

        foreach (var (find, say) in Abbreviations) s = find.Replace(s, say);
        s = IsoDate().Replace(s, m => int.Parse(m.Groups["d"].Value) is var d ? $"{Months[int.Parse(m.Groups["m"].Value) - 1]} {Nth(d)}, {YearWords(m.Groups["y"].Value)}" : "");
        s = MonthDay().Replace(s, m => int.Parse(m.Groups["d"].Value) is >= 1 and <= 31 and var d
            ? $"{Months.First(n => n.StartsWith(m.Groups["month"].Value[..3], StringComparison.Ordinal))} {Nth(d)}" + (m.Groups["y"].Success ? ", " + YearWords(m.Groups["y"].Value) : "") : m.Value);
        s = Clock().Replace(s, m => ClockWords(int.Parse(m.Groups["h"].Value), int.Parse(m.Groups["m"].Value), m.Groups["ap"].Value, m.Value));
        s = Hour().Replace(s, m => ClockWords(int.Parse(m.Groups["h"].Value), 0, m.Groups["ap"].Value, m.Value));
        s = Version().Replace(s, m => (m.Value[0] == 'V' ? "Version " : "version ") + string.Join(" point ", m.Groups["v"].Value.Split('.').Select(Whole)));
        s = Regex.Replace(s, @"\b(version)\s+version\b", "$1", Any);
        s = Range().Replace(s, " to ");
        s = Negative().Replace(s, "minus ");
        s = Money().Replace(s, MoneyWords);
        s = Temperature().Replace(s, m => $"{Say(m.Groups["n"].Value)} {(m.Groups["n"].Value == "1" ? "degree" : "degrees")}{m.Groups["u"].Value switch { "C" => " Celsius", "F" => " Fahrenheit", _ => "" }}");
        s = Percent().Replace(s, m => Say(m.Groups["n"].Value) + " percent");
        s = Unit().Replace(s, m => Units.TryGetValue(m.Groups["u"].Value.TrimEnd('s') is var u && Units.ContainsKey(m.Groups["u"].Value) ? m.Groups["u"].Value : u, out var unit)
            ? $"{Say(m.Groups["n"].Value)} {(m.Groups["n"].Value == "1" ? unit.One : unit.More)}" : m.Value);
        s = Ordinal().Replace(s, m => Nth(int.Parse(m.Groups["n"].Value)));
        s = Year().Replace(s, m => YearWords(m.Value));
        s = Number().Replace(s, m => (m.Index > 0 && char.IsLetter(s[m.Index - 1]) ? " " : "") + Say(m.Value) + (m.Index + m.Length < s.Length && char.IsLetter(s[m.Index + m.Length]) ? " " : ""));
        return Whitespace().Replace(s, " ").Trim();
    }

    private static string ClockWords(int hour, int minute, string half, string asWritten)
    {
        if (hour > 23 || minute > 59) return asWritten;
        var ampm = half.Length == 0 ? "" : half.ToLowerInvariant() == "a" ? " AM" : " PM";
        var minutes = minute == 0 ? (ampm.Length > 0 ? "" : hour is > 12 or 0 ? " hundred" : " o'clock") : minute < 10 ? " oh " + Ones[minute] : " " + Whole(minute.ToString());
        return Whole(hour.ToString()) + minutes + ampm;
    }

    private static string MoneyWords(Match m)
    {
        var (n, big) = (m.Groups["n"].Value.Replace(",", ""), m.Groups["big"].Value);
        var (one, more, cent, cents) = m.Groups["cur"].Value switch { "€" => ("euro", "euros", "cent", "cents"), "£" => ("pound", "pounds", "penny", "pence"), _ => ("dollar", "dollars", "cent", "cents") };
        if (big.Length > 0)
            return $"{Say(n)} {big switch { "k" or "K" => "thousand", "M" => "million", "B" => "billion", "T" => "trillion", _ => big }} {more}";
        var parts = n.Split('.');
        if (parts.Length == 2 && parts[1].Length == 2)
        {
            var small = int.Parse(parts[1]);
            var smallWords = small == 0 ? "" : $"{Whole(small.ToString())} {(small == 1 ? cent : cents)}";
            if (parts[0].TrimStart('0').Length == 0 && small > 0) return smallWords;
            return $"{Whole(parts[0])} {(parts[0] == "1" ? one : more)}" + (small == 0 ? "" : " and " + smallWords);
        }
        return $"{Say(n)} {(n == "1" ? one : more)}";
    }

    /// <summary>A number as written, with commas or a decimal point.</summary>
    private static string Say(string number)
    {
        number = number.Replace(",", "");
        int dot = number.IndexOf('.');
        return dot < 0 ? Whole(number) : Whole(number[..dot]) + " point " + string.Join(' ', number[(dot + 1)..].Select(d => Ones[d - '0']));
    }

    /// <summary>Digits as a number, or one by one when they're a code: starting with a zero, or very long.</summary>
    private static string Whole(string digits)
    {
        if (digits.Length > 1 && digits[0] == '0' || digits.Length > 12) return string.Join(' ', digits.Select(d => Ones[d - '0']));
        long n = long.Parse(digits, CultureInfo.InvariantCulture);
        if (n == 0) return "zero";
        var words = new List<string>();
        foreach (var (size, name) in new[] { (1_000_000_000L, "billion"), (1_000_000L, "million"), (1000L, "thousand"), (1L, "") })
        {
            long part = n / size;
            n %= size;
            if (part == 0) continue;
            if (part >= 100) { words.Add(Ones[(int)(part / 100)] + " hundred"); part %= 100; }
            if (part >= 20) { words.Add(Tens[part / 10] + (part % 10 > 0 ? " " + Ones[part % 10] : "")); }
            else if (part > 0) words.Add(Ones[part]);
            if (name.Length > 0) words.Add(name);
        }
        return string.Join(' ', words);
    }

    private static string Nth(int n)
    {
        var words = Whole(n.ToString()).Split(' ');
        var last = words[^1];
        words[^1] = Ordinals.TryGetValue(last, out var special) ? special : last.EndsWith('y') ? last[..^1] + "ieth" : last + (last.EndsWith('t') ? "h" : "th");
        return string.Join(' ', words);
    }

    private static string YearWords(string year)
    {
        var (first, last) = (year[..2], int.Parse(year[2..]));
        if (last == 0) return first == "20" ? "two thousand" : Whole(first) + " hundred";
        if (first == "20" && last < 10) return "two thousand " + Ones[last];
        return $"{Whole(first)} {(last < 10 ? "oh " + Ones[last] : Whole(last.ToString()))}";
    }

    private const int Comfortable = 90, Shortest = 24;

    /// <summary>
    /// Cuts a long sentence where a speaker would pause anyway, so that the first words are ready sooner.
    /// </summary>
    public static IReadOnlyList<string> Pieces(string sentence, int longest = Comfortable)
    {
        var pieces = new List<string>();
        var rest = sentence.Trim();
        while (rest.Length > longest)
        {
            int cut = -1;
            for (int i = Shortest; i < rest.Length - Shortest; i++)
                if (rest[i] is ',' or ';' or ':' or '.' or '!' or '?' or '—' && rest[i + 1] == ' ') { cut = i + 1; if (i >= longest / 2) break; }
            if (cut < 0) break;
            pieces.Add(rest[..cut].Trim());
            rest = rest[cut..].Trim();
        }
        if (rest.Length > 0) pieces.Add(rest);
        return pieces;
    }

    /// <summary>"Siobhan = Shi vawn", one per line, as in Settings. Lines without both sides are left out.</summary>
    public static IReadOnlyDictionary<string, string> ReadPronunciations(IEnumerable<string> lines)
    {
        var read = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
            if (line.Split('=', 2, StringSplitOptions.TrimEntries) is [{ Length: > 0 } word, { Length: > 0 } say]) read[word] = say;
        return read;
    }
}
