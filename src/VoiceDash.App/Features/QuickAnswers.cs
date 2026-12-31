using System.Net.Http;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>What VoiceDash can say without a model: the time, the date, the weather, and how many tokens Claude has used.</summary>
/// <param name="report">The weather for a city and a time. Null when there's no such place.</param>
/// <param name="search">Searches the web in the browser, if that's allowed to whoever asked. False when nothing was opened.</param>
internal sealed class QuickAnswers(AppSettings settings, Func<string, string?, CancellationToken, Task<string?>> report, Func<Asker, string, Task<(bool Ok, string Message)>> search,
    TokenCounter tokens, LastRequest lastRequest, StopSwitch stop, Speaking speaking, TimeProvider clock) : IFeature
{
    public IReadOnlyList<Ability> Abilities =>
    [
        new(CommandKind.Time, (_, _, _) => speaking.Reply($"It's {clock.GetLocalNow():h:mm tt}.")),
        new(CommandKind.Date, (_, _, _) => speaking.Reply($"Today is {clock.GetLocalNow():dddd, MMMM d, yyyy}.")),
        new(CommandKind.Weather, (c, _, r) => stop.Unwaited(stop.TellAsync(WeatherAsync(r.By, c.Target, c.Text)))),
        new(CommandKind.TokenUsage, (_, _, _) => stop.Unwaited(stop.TellAsync(TokensAsync()))),
    ];

    private async Task<string> WeatherAsync(Asker by, string? place, string? when)
    {
        var city = string.IsNullOrWhiteSpace(place) ? settings.HomeCity : place;
        if (string.IsNullOrWhiteSpace(city))
        {
            const string noCity = "Add your city in Settings and I'll read you the weather.";
            bool searched = false;
            try { (searched, _) = await search(by, when switch { null => "weather", "week" => "weather this week", "weekend" => "weather this weekend", var w => "weather " + w }); }
            catch (InputRefusedException) { } // a question may be asked without my name, and opening a page may not
            return noCity + (searched ? " Here's a weather search for now." : "");
        }

        lastRequest.Sent("your city", "the weather service");
        try { return await report(city, when, CancellationToken.None) ?? $"I couldn't find a place called {city}."; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
            AppPaths.LogError("Weather", ex);
            return "I couldn't get the weather right now. Check your internet connection.";
        }
    }

    private async Task<string> TokensAsync()
    {
        var own = tokens.Own;
        string Pair(TokenTotals t) => $"{TokenText.Spoken(t.Today)} tokens today and {TokenText.Spoken(t.AllTime)} in all";
        try { await tokens.ScanAsync(force: true); }
        catch (Exception ex) { AppPaths.LogError("Counting tokens", ex); }
        var all = tokens.AllSessions;
        return $"VoiceDash has used {Pair(own)}. " +
            (all is null ? "I couldn't read your Claude Code sessions." : $"All your Claude Code sessions have used {Pair(all)}.");
    }
}
