using System.Net.Http;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>
/// What skills and the morning brief may look up: the owner's projects, calendar and history, the weather and the news. Each comes back in the same
/// form, also when it couldn't be checked.
/// </summary>
/// <param name="get">Fetches a calendar.</param>
/// <param name="report">The weather for a city and a time. Null when there's no such place.</param>
/// <param name="feed">Fetches the headlines.</param>
internal sealed class Facts(AppSettings settings, History history, LastRequest lastRequest, TimeProvider clock, GitSource git, GitHubSource gitHub, Func<Uri, CancellationToken, Task<string>> get,
    Func<string, string?, CancellationToken, Task<string?>> report, Func<CancellationToken, Task<string>> feed)
{
    private readonly CalendarSource _calendar = new((link, ct) =>
    {
        lastRequest.Sent("your calendar link", "its own server");
        return get(link, ct);
    });

    private DateTimeOffset Now => clock.GetLocalNow();

    /// <summary>For the tools that only skills have. Null for any other.</summary>
    public async Task<SkillToolResult?> ForSkillAsync(string tool, string about, CancellationToken ct) => tool switch
    {
        "git_activity" => Given(await GitAsync(about, ct)),
        "github_status" => Given(await GitHubAsync(about, ct)),
        "calendar_today" => Given(await CalendarAsync(about == "tomorrow" ? 1 : 0, ct)),
        "weather_today" => Given(await WeatherAsync(about, ct)),
        "history_summary" => Given(await HistoryAsync(about)),
        _ => null,
    };

    /// <summary>Everything from these was, or could be, written by others.</summary>
    public static SkillToolResult Given<T>(Fact<T> fact) where T : class => new(fact.ToJson(), fact.Status is FactStatus.Found or FactStatus.NothingFound, Untrusted: true);

    public Task<Fact<IReadOnlyList<RepoActivity>>> GitAsync(string about, CancellationToken ct)
    {
        var (since, project) = Period.Read(about, Now);
        return git.ActivityAsync(settings.ProjectFolders, project, since, ct);
    }

    public Task<Fact<GitHubStatus>> GitHubAsync(string about, CancellationToken ct) => gitHub.StatusAsync(settings.ProjectFolders, about, ct, () => lastRequest.Sent("your projects' names", "GitHub"));

    public Task<Fact<CalendarDay>> CalendarAsync(int daysOn, CancellationToken ct) =>
        _calendar.DayAsync(KeyStore.Calendar.Load(), DateOnly.FromDateTime(Now.LocalDateTime.Date.AddDays(daysOn)), Now, TimeZoneInfo.Local, ct);

    public async Task<Fact<WeatherFact>> WeatherAsync(string when, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(settings.HomeCity)) return Fact<WeatherFact>.Off("No city is set in Settings.");
        lastRequest.Sent("your city", "the weather service");
        try
        {
            return await report(settings.HomeCity, when.Trim().ToLowerInvariant() is "" or "today" ? null : when.Trim().ToLowerInvariant(), ct) is { } weather
                ? new(FactStatus.Found, new(weather.Replace(WeatherService.Tip, ""))) : Fact<WeatherFact>.NotChecked("The weather service doesn't know the city in Settings.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException && !ct.IsCancellationRequested)
        {
            AppPaths.LogError("Weather", ex);
            return Fact<WeatherFact>.NotChecked("The weather couldn't be checked.");
        }
    }

    public async Task<Fact<IReadOnlyList<Headline>>> NewsAsync(CancellationToken ct)
    {
        if (!settings.BriefNews) return Fact<IReadOnlyList<Headline>>.Off("The news is turned off in Settings.");
        lastRequest.Sent("a request for the headlines", "CBC");
        try { return NewsFeed.Read(await feed(ct)); }
        catch (Exception ex)
        {
            AppPaths.LogError("News", ex);
            return Fact<IReadOnlyList<Headline>>.NotChecked("The news from CBC couldn't be reached.");
        }
    }

    private async Task<Fact<HistoryCounts>> HistoryAsync(string period)
    {
        var (since, _) = Period.Read(period.Length == 0 ? "today" : period, Now);
        return await history.CountsAsync(since, period.Length == 0 ? "today" : period) switch
        {
            null => Fact<HistoryCounts>.NotChecked("The history can't be read."),
            { Requests: 0 } none => new(FactStatus.NothingFound, none),
            var some => new(FactStatus.Found, some),
        };
    }
}
