using VoiceDash.App.Features;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

// The four panels under the command center, and the line above them that says what's running and what left the PC.
internal sealed partial class CommandCenter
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
    public IReadOnlyList<ComingUp> Upcoming => Timers.Upcoming;

    /// <summary>What VoiceDash works on now, and with which model.</summary>
    public string RunningNow =>
        _skillRun is { } run ? $"Running: {run.Skill.SpokenName}{(run.Model is { } m ? $", with {m}" : "")}"
        : _preparing ? "Running: morning brief, without a model"
        : _websites.Making ? "Making a website, with Claude"
        : State == MicState.Thinking ? _thinking.Local ? "Asking the local model" : _thinking.Busy ? "Asking Claude" : "Working"
        : "Nothing is running";

    /// <summary>Which model handled the last request, and what left the PC for it.</summary>
    public string LastHandled => _lastRequest.Text;

    private void SkillHandled(SkillRun run, SkillResult result) =>
        _lastRequest.Handled($"{run.Skill.SpokenName}{(run.Model is { } m ? $", with {m}" : "")}{(result.Outcome == SkillOutcome.Done ? "" : ", not finished")}",
            [.. run.Asked.SelectMany(LastRequest.SentBy), .. run.WentToClaude ? ["what it found, to Claude"] : Array.Empty<string>()]);

    private void BriefHandled(Brief brief)
    {
        var sent = new List<string>();
        if (KeyStore.Calendar.Load() is { Length: > 0 } && WhoAsks.May(PolicyAction.ReadCalendar, _who.ByItself)) sent.Add(ToolRegistry.ToCalendar);
        if (!string.IsNullOrWhiteSpace(_settings.HomeCity) && WhoAsks.May(PolicyAction.ReadWeather, _who.ByItself)) sent.Add(ToolRegistry.ToWeather);
        if (_settings.BriefNews && WhoAsks.May(PolicyAction.ReadNews, _who.ByItself)) sent.Add("a request for the headlines, to CBC");
        if (_settings.ProjectFolders.Count > 0 && WhoAsks.May(PolicyAction.ReadGitHub, _who.ByItself) && !brief.NotChecked.Contains(GitHubSource.Missing)) sent.Add(ToolRegistry.ToGitHub);
        _lastRequest.Handled("morning brief, without a model", sent);
    }
}
