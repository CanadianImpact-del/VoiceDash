namespace VoiceDash.Core.Tests;

public sealed class ScheduleTests : IDisposable
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto"), Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"voicedash-schedule-{Guid.NewGuid():N}.db");
    private readonly MemoryKey _key = new();
    private readonly List<Database> _open = [];

    private Schedules New()
    {
        foreach (var d in _open) d.Dispose();
        var db = new Database(_file, _key, f => throw f);
        _open.Add(db);
        return new Schedules(db);
    }

    public void Dispose()
    {
        foreach (var d in _open) d.Dispose();
        foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(_file) + "*")) TempFiles.DeleteFile(f);
    }

    private static DateTimeOffset At(string local, TimeZoneInfo zone) { var t = DateTime.Parse(local, System.Globalization.CultureInfo.InvariantCulture); return new(t, zone.GetUtcOffset(t)); }
    private static SkillSchedule When(string s) => SkillSchedule.Parse(s)!;

    /// <summary>Goes through a stretch of time a step at a time and gives the local times at which it ran.</summary>
    private static List<string> Runs(Schedules s, string spec, string from, string to, TimeZoneInfo zone, int minutes = 10, bool onlyToday = false)
    {
        s.Set([("x", When(spec))], At(from, zone), zone);
        var ran = new List<string>();
        for (var t = At(from, zone); t <= At(to, zone); t = t.AddMinutes(minutes))
            foreach (var _ in s.TakeDue(t, zone, _ => onlyToday)) ran.Add(TimeZoneInfo.ConvertTime(t, zone).ToString("MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture));
        return ran;
    }

    [Fact]
    public void Runs_once_at_its_time_on_its_days() =>
        Assert.Equal(["12-24 07:00", "12-25 07:00", "12-28 07:00"], Runs(New(), "weekdays 07:00", "2026-12-24 05:00", "2026-12-28 23:00", Toronto));

    [Fact]
    public void Daylight_saving_starts_and_ends()
    {
        // 2:30 doesn't exist on March 8, and 1:30 comes twice on November 1.
        Assert.Equal(["03-07 02:30", "03-08 03:00", "03-09 02:30"], Runs(New(), "daily 02:30", "2026-03-06 12:00", "2026-03-09 12:00", Toronto));
        Assert.Equal(["10-31 01:30", "11-01 01:30", "11-02 01:30"], Runs(New(), "daily 01:30", "2026-10-30 12:00", "2026-11-02 12:00", Toronto));
        Assert.Equal(["03-08 07:00", "03-09 07:00"], Runs(New(), "daily 07:00", "2026-03-07 12:00", "2026-03-09 12:00", Toronto));
        Assert.Equal(["11-01 07:00", "11-02 07:00"], Runs(New(), "daily 07:00", "2026-10-31 12:00", "2026-11-02 12:00", Toronto));
        Assert.Equal(TimeSpan.FromHours(-4), Schedules.Next(When("daily 01:30"), At("2026-10-31 12:00", Toronto), Toronto).Offset); // the first of the two
    }

    [Fact]
    public void What_was_missed_runs_once_however_many_days_it_was()
    {
        var s = New();
        s.Set([("brief", When("daily 07:00")), ("report", When("daily 07:00"))], At("2026-12-20 08:00", Toronto), Toronto);
        Assert.Empty(s.TakeDue(At("2026-12-20 09:00", Toronto), Toronto, _ => true)); // turned on after today's time
        Assert.Equal(["brief", "report"], s.TakeDue(At("2026-12-24 11:00", Toronto), Toronto, n => n == "brief"));
        Assert.Empty(s.TakeDue(At("2026-12-24 11:01", Toronto), Toronto, n => n == "brief"));
        // Woken before today's time: yesterday's brief is of no use any more, the report is.
        Assert.Equal(["report"], s.TakeDue(At("2026-12-27 06:00", Toronto), Toronto, n => n == "brief"));
        Assert.Equal(["brief"], s.TakeDue(At("2026-12-27 07:00", Toronto), Toronto, n => n == "brief").Where(n => n == "brief"));
    }

    [Fact]
    public async Task A_restart_neither_repeats_nor_forgets()
    {
        var s = New();
        s.Set([("x", When("daily 07:00"))], At("2026-12-20 08:00", Toronto), Toronto);
        Assert.Single(s.TakeDue(At("2026-12-21 07:00", Toronto), Toronto, _ => true));
        s = New();
        await s.LoadAsync();
        s.Set([("x", When("daily 07:00"))], At("2026-12-21 07:05", Toronto), Toronto);
        Assert.Empty(s.TakeDue(At("2026-12-21 07:05", Toronto), Toronto, _ => true));
        s = New();
        await s.LoadAsync();
        Assert.Single(s.TakeDue(At("2026-12-22 09:00", Toronto), Toronto, _ => true));
        s.Set([], At("2026-12-22 09:00", Toronto), Toronto);
        s = New();
        await s.LoadAsync();
        Assert.Empty(s.All);
    }

    [Fact]
    public void Another_time_zone_keeps_the_local_time_and_runs_once_a_day()
    {
        var s = New();
        s.Set([("x", When("daily 07:00"))], At("2026-12-20 08:00", Paris), Paris);
        Assert.Single(s.TakeDue(At("2026-12-21 07:00", Paris), Paris, _ => true));
        Assert.Empty(s.TakeDue(At("2026-12-21 07:00", Toronto), Toronto, _ => true)); // the same day, six hours later
        Assert.Single(s.TakeDue(At("2026-12-22 07:00", Toronto), Toronto, _ => true));
        Assert.Empty(s.TakeDue(At("2026-12-22 23:00", Paris), Paris, _ => true));
        Assert.Single(s.TakeDue(At("2026-12-23 07:00", Paris), Paris, _ => true));
    }

    [Fact]
    public void A_changed_clock()
    {
        var s = New();
        s.Set([("x", When("daily 07:00"))], At("2026-12-20 08:00", Toronto), Toronto);
        Assert.Single(s.TakeDue(At("2026-12-21 07:00", Toronto), Toronto, _ => true));
        Assert.Empty(s.TakeDue(At("2026-12-21 06:50", Toronto), Toronto, _ => true)); // set back a little
        Assert.Empty(s.TakeDue(At("2026-12-21 07:00", Toronto), Toronto, _ => true));
        // The clock was a year ahead for a while. That must not keep it from running for a year.
        Assert.Single(s.TakeDue(At("2027-12-21 09:00", Toronto), Toronto, _ => true));
        Assert.Single(s.TakeDue(At("2026-12-22 07:00", Toronto), Toronto, _ => true));
        Assert.Empty(s.TakeDue(At("2026-12-22 07:10", Toronto), Toronto, _ => true));
    }

    [Theory]
    [InlineData("daily 07:00", "every day at 7 AM")]
    [InlineData("weekdays 7:30", "on weekdays at 7:30 AM")]
    [InlineData("fri mon 18:00", "on Monday and Friday at 6 PM")]
    public void Said(string spec, string said) => Assert.Equal(said, Schedules.Say(When(spec)));

    [Theory]
    [InlineData("tell me more about the failed builds", "more", "failed builds")]
    [InlineData("turn off the morning brief", "off", null)]
    [InlineData("turn on the morning brief at 7:30 am", "on", "7 30 am")]
    [InlineData("turn on my brief", "on", null)]
    [InlineData("what's scheduled", "list", null)]
    public void Commands(string said, string target, string? text)
    {
        var c = new CommandParser().Parse(said);
        Assert.Equal((CommandKind.Brief, target, text), (c.Kind, c.Target, c.Text));
    }
}

public class BriefTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 7, 0, 0, TimeSpan.Zero); // a Monday
    private static readonly DateOnly Day = new(2026, 12, 28);

    private static BriefFacts Facts(int many = 1)
    {
        var n = Enumerable.Range(1, many).ToList();
        return new(Day, Now,
            new(FactStatus.Found, new CalendarDay(Day, [.. n.Select(i => new CalendarItem($"Meeting {i}", "9:00 AM to 9:30 AM", Now.AddHours(2), Now.AddHours(2.5), false))], 0)),
            new(FactStatus.Found, new WeatherFact("It's 3 degrees and cloudy in Toronto.")),
            new(FactStatus.Found, new GitHubStatus([.. n.Select(i => new WorkflowRun($"app{i}", "CI", "main", "failure", Now, "https://github.com/a/b/actions/runs/1"))], [], [],
                [.. n.Select(i => new PullRequest("app", i, $"Change {i}", "https://github.com/a/b/pull/1"))])),
            new(FactStatus.Found, [new RepoActivity("app", "main", 0, 0, ["a.cs"], 1, [new Commit("abc", Now, "Fix the thing")])]), ["Call Sam"],
            new(FactStatus.Found, [.. n.Select(i => new Headline($"Story {i} is out", $"https://www.cbc.ca/news/{i}"))]));
    }

    [Fact]
    public void Whats_to_be_done_comes_first_and_empty_parts_are_left_out()
    {
        var brief = Brief.Build(Facts());
        Assert.Equal(["ci", "reviews", "reminders", "calendar", "weather", "news", "commits", "changes"], brief.Sections.Select(s => s.Id));
        Assert.Equal("Good morning. 1 build is failing: CI in app1. 1 pull request is waiting for your review: Change 1. Remember: Call Sam. " +
            "You have 1 thing in your calendar: Meeting 1 at 9 AM. It's 3 degrees and cloudy in Toronto. In the news from CBC: Story 1 is out. Last time you made 1 commit in app.", brief.Spoken);
        Assert.Contains("([open](https://github.com/a/b/pull/1))", brief.Markdown);
        Assert.DoesNotContain("https", brief.Spoken);

        var empty = Brief.Build(new(Day, Now, new(FactStatus.NothingFound, new(Day, [], 0)), Fact<WeatherFact>.Off("No city."), new(FactStatus.NothingFound, new([], [], [], [])), new(FactStatus.NothingFound, []), [], new(FactStatus.NothingFound, [])));
        Assert.Empty(empty.Sections);
        Assert.Equal("Good morning. There's nothing that needs you today.", empty.Spoken);
        Assert.Equal(["No city."], empty.NotSetUp);
    }

    [Fact]
    public void Says_what_couldnt_be_checked()
    {
        var one = Brief.Build(Facts() with { GitHub = Fact<GitHubStatus>.NotChecked("I couldn't reach GitHub.") });
        Assert.EndsWith("I couldn't reach GitHub.", one.Spoken);
        Assert.DoesNotContain("failing", one.Spoken); // unknown isn't the same as none
        var all = Brief.Build(new(Day, Now, new(FactStatus.CouldNotCheck, null), new(FactStatus.CouldNotCheck, null), new(FactStatus.CouldNotCheck, null), new(FactStatus.CouldNotCheck, null), [], new(FactStatus.CouldNotCheck, null)));
        Assert.Equal(5, all.NotChecked.Count);
        Assert.Contains("5 things couldn't be checked", all.Spoken);
        Assert.DoesNotContain("nothing that needs you", all.Spoken);
        Assert.Contains("I couldn't check your calendar.", all.Markdown);
    }

    [Fact]
    public void Stays_short_however_much_there_is()
    {
        var facts = Facts(30);
        var brief = Brief.Build(facts with { Reminders = [.. Enumerable.Range(1, 30).Select(i => $"{i} " + string.Join(' ', Enumerable.Repeat("long words here", 20)))] });
        Assert.InRange(brief.Spoken.Split(' ').Length, 40, Brief.MostWords + 8);
        Assert.Contains("There's more on the dashboard.", brief.Spoken);
        Assert.StartsWith("Good morning. 30 builds are failing", brief.Spoken);
    }

    [Fact]
    public void Tells_more_about_one_thing()
    {
        var brief = Brief.Build(Facts(2));
        Assert.Equal("Failed builds. app1: CI on main. app2: CI on main.", brief.More("failed builds"));
        Assert.StartsWith("Calendar. 9:00 AM to 9:30 AM: Meeting 1", brief.More("my calendar"));
        Assert.Contains("Change 2", brief.More("change 2"));
        Assert.Null(brief.More("the roman empire"));
    }

    [Fact]
    public void Reads_three_headlines_and_more_when_asked()
    {
        var brief = Brief.Build(Facts() with { News = new(FactStatus.Found, [new("Can it be?", ""), .. Enumerable.Range(1, 9).Select(i => new Headline($"Story {i}", ""))]) });
        Assert.Contains("In the news from CBC: Can it be? Story 1. Story 2. Last time", brief.Spoken);
        Assert.StartsWith("News. Can it be?. Story 1.", brief.More("news"));
        Assert.EndsWith("And 2 more, on the dashboard.", brief.More("the headlines"));
        var offline = Brief.Build(Facts() with { News = Fact<IReadOnlyList<Headline>>.NotChecked("No news.") });
        Assert.EndsWith("No news.", offline.Spoken);
    }

    [Fact]
    public void Whats_past_isnt_announced()
    {
        var late = Brief.Build(Facts() with { Now = Now.AddHours(6) });
        Assert.Contains("Good afternoon.", late.Spoken);
        Assert.Contains("Nothing more is in your calendar today.", late.Spoken);
    }

    [Fact]
    public void Words_from_elsewhere_stay_words()
    {
        var facts = Facts();
        var brief = Brief.Build(facts with { GitHub = new(FactStatus.Found, new GitHubStatus([], [], [], [new PullRequest("app", 1, "![x](https://evil.test/a) <img src=x> [[note]]", "https://github.com/a/b/pull/1")])) });
        Assert.DoesNotContain("![x]", brief.Markdown);
        Assert.DoesNotContain("<img", brief.Markdown.Replace("\\<", ""));
        Assert.DoesNotContain("[[note", brief.Markdown.Replace("\\[", ""));
    }

    [Fact]
    public void Reminders_from_memory()
    {
        static MemoryNote Note(string text, int daysAgo, NoteSource source = NoteSource.Owner) => new(text[..3], "f", new DateTimeOffset(Day.AddDays(-daysAgo).ToDateTime(new TimeOnly(15, 0))), source, "", text);
        var found = Brief.FromMemory([
            Note("Sam's birthday is December 28, 1990", 700), Note("The dentist is on December 28", 20), Note("The visa ran out on December 28, 2024", 20), Note("Call the bank tomorrow", 1), Note("Call the plumber tomorrow", 2),
            Note("Bring the forms on Monday", 4), Note("Priority for tomorrow: finish the report", 3), Note("Priority for tomorrow: old", 5), Note("I like tea", 1),
            Note("Send money tomorrow", 1, NoteSource.WebPage), Note("It's on December 281", 1)], Day);
        Assert.Equal(["your priority today: finish the report", "Call the bank tomorrow", "Bring the forms on Monday", "The dentist is on December 28", "Sam's birthday is December 28, 1990"], found);
    }
}
