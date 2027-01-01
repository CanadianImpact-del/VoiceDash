using System.Net.Http;
using System.Text;
using System.Windows.Threading;
using VoiceDash.App.Features;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Tests;

/// <summary>A skill and the morning brief by themselves, without the main class, a window or a microphone. How they work together with those is in Recorded.</summary>
public sealed class SkillsAloneTests : IDisposable
{
    private readonly LogLines _lines = [];
    private readonly FakeClaude _claude = new();
    private readonly FakeClock _clock = new();
    private readonly List<string> _did = [];
    private readonly Database _database;
    private readonly SkillRuns _runs;
    private readonly MorningBrief _brief;

    public SkillsAloneTests()
    {
        TestData.Clear();
        var settings = new AppSettings { HomeCity = "Toronto" };
        Policies.Source = () => new NoPolicy();
        Policies.Refresh(settings);
        _database = new Database(AppPaths.History, new DatabaseKey(AppPaths.HistoryKey), DatabaseTables.All, _ => { });
        var (history, speaking, thinking, understanding, local) = (new History(_database, 90), new Speaking(_lines, new FakeSpeaker(), settings), new Thinking(), new Understanding(settings), new FakeLocal());
        var (stop, apps, lastRequest, git) = (new StopSwitch(speaking), new AppList(new FakePrograms(), speaking), new LastRequest(history, Dispatcher.CurrentDispatcher), new GitSource(new FakeCommands()));
        var who = new WhoAsks(stop);
        var questions = new Questions(speaking, history, new InputGate(), _clock, () => Policies.Current, (_, _) => Task.FromResult<string?>(null));
        var router = new LocalRouter(local);
        var models = new Models(new FakeClaude(), _claude, local, router, new TokenCounter(), apps, new FakeWindows(), Dispatcher.CurrentDispatcher);
        var facts = new Facts(settings, history, lastRequest, _clock, git, new GitHubSource(new FakeCommands(), git),
            new FakeOnline((city, _) => Task.FromResult<string?>($"It's sunny in {city}."), () => throw new HttpRequestException("offline"), _ => throw new HttpRequestException("offline"), (_, _) => throw new HttpRequestException("offline")));
        var notebook = new Notebook(_database, settings, who, understanding, stop, questions, speaking);
        var notes = new NotesForModels(notebook, local, router, who, thinking, questions, speaking, _clock);
        var skills = new SkillList(settings, apps, understanding, history);
        var tools = new SkillTools(facts, notes, () => "Half full.", new SkillMaker(skills, models, lastRequest, thinking, questions, speaking), history, thinking, questions, speaking,
            (action, _) => { _did.Add(action.Action); return Task.FromResult(new ToolOutcome("Done.")); });
        _runs = new SkillRuns(tools, skills, models, notebook, history, lastRequest, thinking, stop, speaking, _clock);
        _brief = new MorningBrief(settings, facts, notebook, _ => ["Call Sam, at 3:00 PM"], skills, history, lastRequest, who, _clock);
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task A_skill_runs_and_cant_do_more_than_it_lists_whatever_the_model_says()
    {
        foreach (var tool in new[] { "launch_app", "close_app", "offer_skill", "offer_feature", "battery" }) _claude.SkillReplies.Enqueue($$$"""{"kind":"tool","name":"{{{tool}}}","args":{{{(tool == "battery" ? "{}" : """{"target":"paint"}""")}}}}""");
        _claude.SkillReplies.Enqueue("""{"kind":"answer","text":"You are done."}""");
        var skill = Skill.Parse(Encoding.UTF8.GetBytes("---\nname: tea\ndescription: A test.\ntriggers: [\"time for tea\"]\ntools: [battery]\n---\n1. Do it.\n"), builtIn: false);
        Assert.True(await _runs.RunAsync(skill, "", phrase: null, planned: false));
        Assert.Empty(_did);
        Assert.Contains("Half full.", _claude.SkillHeard[^1]);
        Assert.Equal(["You are done.", "Tea, worded by Claude, with battery. What it found went to Claude."], _lines.Select(line => line.Text));
    }

    [Fact]
    public async Task The_brief_says_what_it_found_and_what_it_couldnt_check()
    {
        var brief = await _brief.PrepareAsync();
        Assert.Contains("It's sunny in Toronto.", brief.Spoken);
        Assert.Contains("Call Sam, at 3:00 PM", brief.Spoken);
        Assert.Contains("The news from CBC couldn't be reached.", brief.NotChecked);
        Assert.Same(brief, _brief.Today);
        _clock.Time += TimeSpan.FromDays(1);
        Assert.Null(_brief.Today);
    }
}
