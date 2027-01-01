using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>
/// Weather now and for the next week, from Open-Meteo (free, no account or key). Only the place name and its coordinates are sent.
/// </summary>
public static class WeatherService
{
    /// <summary>Follows today's weather when it was asked for by itself.</summary>
    public const string Tip = " Say “weather tomorrow” or “weather this week” for more.";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    static WeatherService() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("VoiceDash/1.0");

    /// <summary>
    /// A spoken weather report, or null when the place isn't found. when: null for now and today, or "tomorrow",
    /// "week", "weekend" or a day name (see WeatherText).
    /// </summary>
    public static async Task<string?> ReportAsync(Permit permit, string place, string? when, CancellationToken ct)
    {
        Policies.Check(permit, PolicyAction.ReadWeather);
        var geoUrl = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(place.Trim())}&count=1&language=en&format=json";
        using var geo = JsonDocument.Parse(await Http.GetStringAsync(geoUrl, ct));
        if (!geo.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0) return null;

        var hit = results[0];
        var name = hit.GetProperty("name").GetString() ?? place;
        var lat = hit.GetProperty("latitude").GetDouble().ToString(CultureInfo.InvariantCulture);
        var lon = hit.GetProperty("longitude").GetDouble().ToString(CultureInfo.InvariantCulture);

        var url = $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}" +
                  "&current=temperature_2m,apparent_temperature,weather_code" +
                  "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max" +
                  $"&timezone=auto&forecast_days={WeatherText.ForecastDays}";
        permit.StillWanted();
        using var wx = JsonDocument.Parse(await Http.GetStringAsync(url, ct));
        var current = wx.RootElement.GetProperty("current");
        var daily = wx.RootElement.GetProperty("daily");

        // Days in the place's own time zone (timezone=auto), so "tomorrow" is tomorrow there.
        var days = new List<DayForecast>();
        var dates = daily.GetProperty("time");
        for (int i = 0; i < dates.GetArrayLength(); i++)
        {
            if (!DateOnly.TryParse(dates[i].GetString(), CultureInfo.InvariantCulture, out var date)) continue;
            days.Add(new DayForecast(date, Int(daily, "weather_code", i) ?? 0,
                Number(daily, "temperature_2m_max", i), Number(daily, "temperature_2m_min", i), Int(daily, "precipitation_probability_max", i)));
        }

        string? now = null;
        if (days.Count > 0)
        {
            double temp = current.GetProperty("temperature_2m").GetDouble();
            double feels = current.GetProperty("apparent_temperature").GetDouble();
            int code = current.GetProperty("weather_code").GetInt32();
            var today = days[0];
            now = $"In {name} it's {WeatherText.Round(temp)} degrees and {WeatherText.Now(code)}";
            if (Math.Abs(feels - temp) >= 3) now += $", feeling like {WeatherText.Round(feels)}";
            now += $". Today's high is {WeatherText.Round(today.High)} and the low is {WeatherText.Round(today.Low)}";
            if (today.RainChance is >= 30) now += $", with a {today.RainChance} percent chance of {(code is >= 71 and <= 77 or 85 or 86 ? "snow" : "rain")}";
            now += "." + Tip;
        }
        return WeatherText.Report(name, when, days, now);
    }

    private static double Number(JsonElement daily, string field, int i) =>
        daily.TryGetProperty(field, out var a) && a[i].ValueKind == JsonValueKind.Number ? a[i].GetDouble() : double.NaN;

    private static int? Int(JsonElement daily, string field, int i) =>
        daily.TryGetProperty(field, out var a) && a[i].ValueKind == JsonValueKind.Number ? (int)Math.Round(a[i].GetDouble()) : null;
}
