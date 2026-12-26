using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace VoiceDash.App.Services;

/// <summary>
/// Current weather from Open-Meteo (free, no account or key). Only the place name and its coordinates are sent.
/// </summary>
public static class WeatherService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    static WeatherService() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("VoiceDash/1.0");

    /// <summary>A spoken weather report, or null when the place isn't found.</summary>
    public static async Task<string?> ReportAsync(string place, CancellationToken ct)
    {
        var geoUrl = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(place.Trim())}&count=1&language=en&format=json";
        using var geo = JsonDocument.Parse(await Http.GetStringAsync(geoUrl, ct));
        if (!geo.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0) return null;

        var hit = results[0];
        var name = hit.GetProperty("name").GetString() ?? place;
        var lat = hit.GetProperty("latitude").GetDouble().ToString(CultureInfo.InvariantCulture);
        var lon = hit.GetProperty("longitude").GetDouble().ToString(CultureInfo.InvariantCulture);

        var url = $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}" +
                  "&current=temperature_2m,apparent_temperature,weather_code" +
                  "&daily=temperature_2m_max,temperature_2m_min,precipitation_probability_max" +
                  "&timezone=auto&forecast_days=1";
        using var wx = JsonDocument.Parse(await Http.GetStringAsync(url, ct));
        var current = wx.RootElement.GetProperty("current");
        var daily = wx.RootElement.GetProperty("daily");

        double temp = current.GetProperty("temperature_2m").GetDouble();
        double feels = current.GetProperty("apparent_temperature").GetDouble();
        int code = current.GetProperty("weather_code").GetInt32();
        double high = daily.GetProperty("temperature_2m_max")[0].GetDouble();
        double low = daily.GetProperty("temperature_2m_min")[0].GetDouble();
        int? rain = daily.TryGetProperty("precipitation_probability_max", out var p) && p[0].ValueKind == JsonValueKind.Number
            ? p[0].GetInt32() : null;

        var report = $"In {name} it's {Round(temp)} degrees and {Describe(code)}";
        if (Math.Abs(feels - temp) >= 3) report += $", feeling like {Round(feels)}";
        report += $". Today's high is {Round(high)} and the low is {Round(low)}";
        if (rain is >= 30) report += $", with a {rain} percent chance of {(code is >= 71 and <= 77 or 85 or 86 ? "snow" : "rain")}";
        return report + ".";
    }

    private static string Round(double d)
    {
        int r = (int)Math.Round(d, MidpointRounding.AwayFromZero); // an int has no "-0"
        return r < 0 ? $"minus {-r}" : r.ToString(CultureInfo.InvariantCulture);
    }

    private static string Describe(int code) => code switch
    {
        0 => "clear",
        1 => "mostly clear",
        2 => "partly cloudy",
        3 => "cloudy",
        45 or 48 => "foggy",
        >= 51 and <= 57 => "drizzling",
        66 or 67 => "freezing rain",
        >= 61 and <= 65 => "raining",
        >= 71 and <= 77 => "snowing",
        >= 80 and <= 82 => "showery",
        85 or 86 => "snow showers",
        >= 95 => "stormy",
        _ => "changeable",
    };
}
