using System.Diagnostics;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>Today's brief: the calendar, the weather, the owner's projects, reminders and the news. Code puts it together, without a model.</summary>
/// <param name="reminders">The ones for a day.</param>
internal sealed class MorningBrief(AppSettings settings, Facts facts, Notebook notebook, Func<DateOnly, IEnumerable<string>> reminders, SkillList skills, History history, LastRequest lastRequest,
    WhoAsks who, TimeProvider clock) : Observable
{
    /// <summary>It's on the list of skills under this name.</summary>
    public const string Name = "morning-brief";

    private Brief? _brief;
    private bool _preparing;

    private DateTimeOffset Now => clock.GetLocalNow();
    public DateOnly Day => DateOnly.FromDateTime(Now.DateTime);

    /// <summary>Today's, or null.</summary>
    public Brief? Today => _brief is { } b && b.Day == Day ? b : null;

    /// <summary>One is being put together.</summary>
    public bool Preparing { get => _preparing; private set => Set(ref _preparing, value); }

    public SkillSchedule Schedule => SkillSchedule.Parse(settings.BriefSchedule) ?? SkillSchedule.Parse("daily 07:00")!;

    /// <summary>For the dashboard: when the next one comes.</summary>
    public string NextUp => !settings.BriefOn ? "Off. Say “turn on the morning brief”." : $"Next {SpokenTime.Say(Schedules.Next(Schedule, Now, clock.LocalTimeZone), Now, clock.LocalTimeZone)}.";

    /// <param name="schedule">Null leaves the time as it is.</param>
    public void Turn(bool on, SkillSchedule? schedule = null)
    {
        if (schedule is not null) settings.BriefSchedule = schedule.ToString();
        settings.BriefOn = on;
        if (on) settings.SkillsOff.Remove(Name);
        settings.Save();
        Raise(nameof(NextUp));
    }

    public void Forget()
    {
        _brief = null;
        Raise(nameof(Today));
    }

    /// <summary>Looks everything up, at the same time. Each source is asked only when it's allowed.</summary>
    /// <param name="planned">Its time had come. Otherwise somebody asked for it.</param>
    public async Task<Brief> PrepareAsync(bool planned = false)
    {
        Preparing = true;
        var took = Stopwatch.StartNew();
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            async Task<Fact<T>> From<T>(PolicyAction source, Func<Task<Fact<T>>> ask) where T : class
            {
                if (ActionPolicy.Decide(new PolicyRequest(source, who.ByItself)) is { Decision: not PolicyDecision.Allow } no) return Fact<T>.Off(no.Reason);
                try { return await ask(); }
                catch (Exception ex) { if (ex is not OperationCanceledException) AppPaths.LogError($"Brief: {source}", ex); return new(FactStatus.CouldNotCheck, null); }
            }
            var calendar = From(PolicyAction.ReadCalendar, () => facts.CalendarAsync(0, limit.Token));
            var weather = From(PolicyAction.ReadWeather, () => facts.WeatherAsync("", limit.Token));
            var news = From(PolicyAction.ReadNews, () => facts.NewsAsync(limit.Token));
            var hub = From(PolicyAction.ReadGitHub, () => settings.ProjectFolders.Count == 0 ? Task.FromResult(Fact<GitHubStatus>.Off("No project folders are chosen in Settings.")) : facts.GitHubAsync("", limit.Token));
            var git = From(PolicyAction.ReadGit, () => facts.GitAsync("last working day", limit.Token));
            var folder = notebook.Folder;
            var notes = WhoAsks.May(PolicyAction.ReadMemory, who.ByItself) ? await Task.Run(() => Brief.FromMemory(folder.Notes().Where(n => !Privacy.Filter.Clean(n.Text).Found), Day)) : [];
            var brief = Brief.Build(new(Day, Now, await calendar, await weather, await hub, await git, [.. reminders(Day), .. notes], await news));
            _brief = brief;
            try { await Task.Run(() => folder.SaveOutput($"{brief.Day:yyyy-MM-dd} morning brief", brief.Markdown)); }
            catch (MemoryException ex) { AppPaths.LogError("Saving the brief", ex); }
            history.SkillRun(Name, planned, new SkillResult(SkillOutcome.Done, "", null, 0, took.Elapsed));
            Raise(nameof(Today));
            lastRequest.Handled("morning brief, without a model", SentFor(brief));
            _ = skills.RefreshAsync();
            return brief;
        }
        finally { Preparing = false; }
    }

    private IEnumerable<string> SentFor(Brief brief)
    {
        if (KeyStore.Calendar.Load() is { Length: > 0 } && WhoAsks.May(PolicyAction.ReadCalendar, who.ByItself)) yield return ToolRegistry.ToCalendar;
        if (!string.IsNullOrWhiteSpace(settings.HomeCity) && WhoAsks.May(PolicyAction.ReadWeather, who.ByItself)) yield return ToolRegistry.ToWeather;
        if (settings.BriefNews && WhoAsks.May(PolicyAction.ReadNews, who.ByItself)) yield return "a request for the headlines, to CBC";
        if (settings.ProjectFolders.Count > 0 && WhoAsks.May(PolicyAction.ReadGitHub, who.ByItself) && !brief.NotChecked.Contains(GitHubSource.Missing)) yield return ToolRegistry.ToGitHub;
    }
}
