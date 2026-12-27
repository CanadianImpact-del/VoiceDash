using System.Globalization;
using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>One day of a forecast.</summary>
public sealed record DayForecast(DateOnly Date, int Code, double High, double Low, int? RainChance);

/// <summary>
/// Which day a weather question is about ("tomorrow", "on Saturday", "this week"), and the spoken reports.
/// When values: null (now and today), "tomorrow", "week", "weekend", or a day name like "saturday".
/// </summary>
public static partial class WeatherText
{
    public const int ForecastDays = 7;

    [GeneratedRegex(@"\b(?:(?:for|on|over)\s+)?(?:the\s+)?(?:" +
        @"(?<week>(?:this|the|next)\s+(?:whole\s+|full\s+|entire\s+)?week|(?:whole|full|entire)\s+week|week|weekly|(?:seven|7)\s*-?\s*days?|next\s+(?:few|several|couple(?:\s+of)?)\s+days|rest\s+of\s+the\s+week)" +
        @"|(?<weekend>(?:this|the|next)\s+weekend|weekend)" +
        @"|(?<tomorrow>tomorrow|tomorrows|tomorrow's)(?:\s+(?:morning|afternoon|evening|night))?" +
        @"|(?:this\s+|next\s+|on\s+)?(?<day>monday|tuesday|wednesday|thursday|friday|saturday|sunday)s?" +
        @"|(?<today>today|tonight|right\s+now|now|this\s+(?:morning|afternoon|evening))" +
        @")\b", RegexOptions.CultureInvariant)]
    private static partial Regex WhenWords();

    /// <summary>The day the question is about (see the class summary).</summary>
    public static string? When(string text)
    {
        foreach (Match m in WhenWords().Matches(text))
        {
            if (m.Groups["week"].Success) return "week";
            if (m.Groups["weekend"].Success) return "weekend";
            if (m.Groups["tomorrow"].Success) return "tomorrow";
            if (m.Groups["day"].Success) return m.Groups["day"].Value;
        }
        return null;
    }

    /// <summary>The text with the time words taken out, so "for tomorrow in Toronto" leaves the place.</summary>
    public static string WithoutWhen(string text) =>
        Regex.Replace(WhenWords().Replace(text, " "), @"\s+", " ").Trim();

    /// <summary>The report for the day or days asked about; days[0] is today where the place is.</summary>
    public static string Report(string place, string? when, IReadOnlyList<DayForecast> days, string? currentReport)
    {
        if (days.Count == 0) return currentReport ?? $"I couldn't get the forecast for {place}.";
        var today = days[0].Date;
        switch (when)
        {
            case null:
                return currentReport ?? Day(place, days[0], "Today");
            case "tomorrow":
                return days.Count > 1 ? Day(place, days[1], "Tomorrow") : $"I don't have tomorrow's forecast for {place} yet.";
            case "week":
                {
                    var lines = days.Take(ForecastDays).Select((d, i) => Short(d, i == 0 ? "today" : i == 1 ? "tomorrow" : Name(d.Date)));
                    return $"The week in {place}: " + string.Join("; ", lines) + ".";
                }
            case "weekend":
                {
                    var weekend = days.Where(d => d.Date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday).Take(2).ToList();
                    if (weekend.Count == 0) return $"I don't have the weekend's forecast for {place} yet.";
                    return $"This weekend in {place}: " + string.Join("; ", weekend.Select(d => Short(d, d.Date == today ? "today" : Name(d.Date)))) + ".";
                }
            default:
                {
                    if (!Enum.TryParse<DayOfWeek>(when, ignoreCase: true, out var dow)) return currentReport ?? Day(place, days[0], "Today");
                    // The next one coming up: today counts if it's that day.
                    var match = days.FirstOrDefault(d => d.Date.DayOfWeek == dow);
                    if (match is null) return $"I don't have {Cap(when)}'s forecast for {place} yet.";
                    var label = match.Date == today ? "Today" : match.Date == today.AddDays(1) ? "Tomorrow" : Name(match.Date);
                    return Day(place, match, label);
                }
        }
    }

    /// <summary>"Tomorrow in Toronto: snow showers, a high of minus 2 and a low of minus 9, with a 70 percent chance of snow."</summary>
    private static string Day(string place, DayForecast d, string label)
    {
        var s = $"{label} in {place}: {Describe(d.Code)}, a high of {Round(d.High)} and a low of {Round(d.Low)}";
        if (d.RainChance is >= 30) s += $", with a {d.RainChance} percent chance of {(IsSnow(d.Code) ? "snow" : "rain")}";
        return s + ".";
    }

    /// <summary>"Saturday partly cloudy, 4 and minus 3, rain likely".</summary>
    private static string Short(DayForecast d, string label)
    {
        var s = $"{label} {Describe(d.Code)}, {Round(d.High)} and {Round(d.Low)}";
        if (d.RainChance is >= 50) s += IsSnow(d.Code) ? ", snow likely" : ", rain likely";
        else if (d.RainChance is >= 30) s += IsSnow(d.Code) ? ", maybe snow" : ", maybe rain";
        return s;
    }

    private static bool IsSnow(int code) => code is >= 71 and <= 77 or 85 or 86;
    private static string Name(DateOnly date) => date.DayOfWeek.ToString();
    private static string Cap(string s) => char.ToUpperInvariant(s[0]) + s[1..];

    public static string Round(double d)
    {
        int r = (int)Math.Round(d, MidpointRounding.AwayFromZero); // an int has no "-0"
        return r < 0 ? $"minus {-r}" : r.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>WMO weather code in words, as for a day ("snow showers"); current uses "it's ..." with Now().</summary>
    public static string Describe(int code) => code switch
    {
        0 => "clear",
        1 => "mostly clear",
        2 => "partly cloudy",
        3 => "cloudy",
        45 or 48 => "foggy",
        >= 51 and <= 57 => "drizzle",
        66 or 67 => "freezing rain",
        >= 61 and <= 65 => "rain",
        >= 71 and <= 77 => "snow",
        >= 80 and <= 82 => "showers",
        85 or 86 => "snow showers",
        >= 95 => "thunderstorms",
        _ => "changeable",
    };

    /// <summary>The code as what's happening now: "raining", "snowing".</summary>
    public static string Now(int code) => code switch
    {
        >= 51 and <= 57 => "drizzling",
        >= 61 and <= 65 => "raining",
        >= 71 and <= 77 => "snowing",
        >= 80 and <= 82 => "showery",
        >= 95 => "stormy",
        _ => Describe(code),
    };
}
