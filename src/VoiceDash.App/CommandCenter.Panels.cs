using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>A line in the panel with timers and reminders.</summary>
public sealed record ComingUp(string What, string When);

// The four panels under the command center, and the line above them that says what's running and what left the PC.
public sealed partial class CommandCenter
{
    public static readonly IReadOnlyList<(string Id, string Title)> Panels = [("brief", "Today's brief"), ("timers", "Timers and reminders"), ("skills", "Skills"), ("memory", "Memory")];

    public bool ShowBriefPanel => Shows("brief");
    public bool ShowTimersPanel => Shows("timers");
    public bool ShowSkillsPanel => Shows("skills");
    public bool ShowMemoryPanel => Shows("memory");
    public bool Shows(string panel) => !_settings.HiddenPanels.Contains(panel);

    public void ShowPanel(string panel, bool show)
    {
        if (Shows(panel) == show) return;
        if (show) _settings.HiddenPanels.Remove(panel); else _settings.HiddenPanels.Add(panel);
        _settings.Save();
        foreach (var name in new[] { nameof(ShowBriefPanel), nameof(ShowTimersPanel), nameof(ShowSkillsPanel), nameof(ShowMemoryPanel) }) Raise(name);
    }

    /// <summary>Running timers with what's left, then the next reminders.</summary>
    public IReadOnlyList<ComingUp> Upcoming =>
    [
        .. _alarms.Of(AlarmKind.Timer).Take(4).Select(a => new ComingUp(Wording.Capitalize(a.TimerName), Left(a.Due - Now))),
        .. _alarms.Of(AlarmKind.Reminder).Take(4).Select(a => new ComingUp(a.Text, SpokenTime.Say(a.Due, Now, _services.Clock.LocalTimeZone))),
    ];

    private static string Left(TimeSpan t) => t <= TimeSpan.Zero ? "0:00" : t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : $"{(int)t.TotalMinutes}:{t:ss}";

    /// <summary>What VoiceDash works on now, and with which model.</summary>
    public string RunningNow =>
        _skillRun is { } run ? $"Running: {run.Skill.SpokenName}{(run.Model is { } m ? $", with {m}" : "")}"
        : _preparing ? "Running: morning brief, without a model"
        : _websites.Making ? "Making a website, with Claude"
        : State == MicState.Thinking ? _askingLocal ? "Asking the local model" : _claudeCts is not null ? "Asking Claude" : "Working"
        : "Nothing is running";

    /// <summary>Which model handled the last request, and what left the PC for it.</summary>
    public string LastHandled { get; private set; } = "";

    private void Handled(string by, params IEnumerable<string> sent)
    {
        var all = sent.Distinct().ToList();
        LastHandled = $"Last request: {by}. {(all.Count == 0 ? "Nothing left this PC." : $"Left this PC: {string.Join("; ", all)}.")}";
        Raise(nameof(LastHandled));
        Raise(nameof(RunningNow));
    }

    /// <summary>A build, pull request or headline in the brief. The addresses came from GitHub and CBC, so only pages there are opened.</summary>
    public void OpenLink(string link)
    {
        if (Uri.TryCreate(link, UriKind.Absolute, out var uri) && (uri is { Scheme: "https", Host: "github.com" } || NewsFeed.IsArticle(uri)))
            Open(new(PolicyAction.OpenWebsite, AtTheScreen), permit => _desktop.Open(permit, uri, null));
    }

    /// <summary>One of VoiceDash's own folders, from its page.</summary>
    public void OpenFolder(string path) => Open(new(PolicyAction.OpenFolder, AtTheScreen),
        permit => Processes.Start(permit, new System.Diagnostics.ProcessStartInfo(Directory.CreateDirectory(path).FullName) { UseShellExecute = true }));

    /// <summary>For a button in VoiceDash that opens something outside it. The rules are asked about that like about anything else.</summary>
    private void Open(PolicyRequest request, Action<Permit> open)
    {
        try { open(Ruling.On(request).Permit); }
        catch (InputRefusedException refused) { Reply(refused.Message); }
        catch (Exception ex) { AppPaths.LogError("Opening something from a page", ex); Reply("I couldn't open that."); }
    }

    private const string ToWeather = "your city, to the weather service", ToBrowser = "what you asked for, to a website in your browser", ToGitHub = "your projects' names, to GitHub", ToCalendar = "your calendar link, to its own server", ToNews = "a request for the headlines, to CBC";

    /// <summary>What a command or tool sends out by itself. Both go by their names in the log.</summary>
    private static IEnumerable<string> SentBy(string name) => name.Split([' ', '+'])[0] switch
    {
        "Weather" or "weather_today" => [ToWeather],
        "Search" or "OpenWebsite" or "NavigateTab" or "SiteSearch" or "StoreSearch" or "search" or "open_website" or "navigate_tab" or "site_search" or "store_search" => [ToBrowser],
        "github_status" => [ToGitHub],
        "calendar_today" => [ToCalendar],
        _ => [],
    };

    private void HandledBy(string route, string outcome)
    {
        var words = outcome.Split(' ')[0];
        switch (route)
        {
            case "history": Handled("an earlier answer, without a model"); break;
            case "local": Handled("the local model", SentBy(words)); break;
            case "Claude" when outcome == PageNotSent: Handled("no model", "at most a request for the page, to its website"); break;
            case "Claude":
                bool held = outcome.StartsWith("held back", StringComparison.Ordinal) || outcome.StartsWith("turned off", StringComparison.Ordinal) || outcome.StartsWith("not set up", StringComparison.Ordinal);
                Handled(held ? "no model" : "Claude", held ? [] : [outcome.StartsWith("page question", StringComparison.Ordinal) ? "your question and the page, to Claude" : outcome.StartsWith(InContext, StringComparison.Ordinal) ? "your question and the answer before it, to Claude" : "your question, to Claude"]);
                break;
            // Skills and the brief say it themselves.
            default: if (!words.Contains(nameof(CommandKind.Skill), StringComparison.Ordinal) && !words.Contains(nameof(CommandKind.Brief), StringComparison.Ordinal) && words is not (nameof(CommandKind.MakeWebsite) or nameof(CommandKind.PlanWebsite) or nameof(CommandKind.StartWork))) Handled("a command, without a model", words.Split('+').SelectMany(SentBy)); break;
        }
    }

    private void SkillHandled(SkillRun run, SkillResult result) =>
        Handled($"{run.Skill.SpokenName}{(run.Model is { } m ? $", with {m}" : "")}{(result.Outcome == SkillOutcome.Done ? "" : ", not finished")}",
            [.. run.Asked.SelectMany(SentBy), .. run.WentToClaude ? ["what it found, to Claude"] : Array.Empty<string>()]);

    private void BriefHandled(Brief brief)
    {
        var sent = new List<string>();
        if (KeyStore.Calendar.Load() is { Length: > 0 } && MayRead(PolicyAction.ReadCalendar, ByItself)) sent.Add(ToCalendar);
        if (!string.IsNullOrWhiteSpace(_settings.HomeCity) && MayRead(PolicyAction.ReadWeather, ByItself)) sent.Add(ToWeather);
        if (_settings.BriefNews && MayRead(PolicyAction.ReadNews, ByItself)) sent.Add(ToNews);
        if (_settings.ProjectFolders.Count > 0 && MayRead(PolicyAction.ReadGitHub, ByItself) && !brief.NotChecked.Contains(GitHubSource.Missing)) sent.Add(ToGitHub);
        Handled("morning brief, without a model", sent);
    }

    /// <summary>The brief, which is put together without anybody asking.</summary>
    private Asker ByItself => new(CommandSource.Skill, Rules, FollowUp: false, Unattended: true, Untrusted: false, _stop.Token);

    private static bool MayRead(PolicyAction source, Asker by) => ActionPolicy.Decide(new PolicyRequest(source, by)).Decision == PolicyDecision.Allow;
}
