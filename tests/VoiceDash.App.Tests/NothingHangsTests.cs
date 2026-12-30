using System.Reflection;
using System.Reflection.Emit;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Tests;

/// <summary>Whatever a page, a website or a model does: the window goes on, Stop stops it, and every phrase gets an answer.</summary>
public class NothingHangsTests
{
    private readonly ManualResetEventSlim _asked = new(), _answer = new();

    /// <summary>A website that answers when the test lets it.</summary>
    private PageFetcher SlowSite => Site();

    private PageFetcher Site(TimeSpan? longest = null) => ListeningAndPrivacyTests.Pages(_ =>
    {
        _asked.Set();
        _answer.Wait(TimeSpan.FromSeconds(30));
        return $"""<p>{ListeningAndPrivacyTests.LongText}</p><form action="/find"><input type="search" name="q"></form>""";
    }, longest);

    private static readonly (Uri, string, string) Garden = (new Uri("http://garden.test/"), "Tomatoes", "Chrome");

    [Fact]
    public void The_window_goes_on_while_Claude_searches_a_slow_site() => Rig.Run(async rig =>
    {
        rig.Desktop.Page = Garden;
        rig.Code.Actions.Add(new ActionTag("site_search", "tomatoes"));
        await rig.Type("hey claude do it");
        await rig.Until(() => _asked.IsSet, "asking the site");
        await rig.Type("what time is it"); // the tests run on the window's thread, so this alone shows that it's free
        Assert.StartsWith("It's", rig.Last);
        Assert.Empty(rig.Code.Outcomes);
        _answer.Set();
        await rig.Until(() => rig.Code.Outcomes.Count == 1, "the search");
        Assert.False(rig.Code.Outcomes[0].IsError);
        Assert.Equal(["navigate http://garden.test/find?q=tomatoes"], rig.Actions);
    }, pages: SlowSite);

    [Theory]
    [InlineData("search this site for tomatoes")]
    [InlineData("hey claude do it")]
    public void Stop_ends_a_search_that_waits_for_its_site(string phrase) => Rig.Run(async rig =>
    {
        rig.Desktop.Page = Garden;
        rig.Code.Actions.Add(new ActionTag("site_search", "tomatoes"));
        await rig.Type(phrase);
        await rig.Until(() => _asked.IsSet, "asking the site");
        rig.Center.EmergencyStop();
        _answer.Set();
        await rig.Idle(200);
        Assert.Empty(rig.Actions);
        Assert.StartsWith("Stopped.", rig.Last);
    }, pages: SlowSite);

    [Fact]
    public void Stop_ends_typing_that_waits_for_its_turn() => Rig.Run(async rig =>
    {
        rig.Desktop.Page = Garden;
        await rig.Type("search this site for tomatoes");
        await rig.Until(() => _asked.IsSet, "asking the site");
        await rig.Type("type hello");
        rig.Center.EmergencyStop();
        _answer.Set();
        await rig.Until(() => rig.Last.Contains("you pressed Stop"), "leaving it out");
        Assert.Empty(rig.Actions);
        Assert.DoesNotContain(rig.Speaker.Said, s => s.Contains("you pressed Stop")); // it's quiet after Stop
    }, pages: SlowSite);

    [Fact]
    public void Stop_ends_a_step_that_waits_for_a_page_to_load() => Rig.Run(async rig =>
    {
        rig.Center.HandleTyped("go to wikipedia and scroll down");
        await rig.Until(() => rig.Actions.Any(), "opening the page");
        rig.Center.EmergencyStop();
        await rig.Idle(200);
        Assert.StartsWith("open https://", Assert.Single(rig.Actions)); // and no scrolling
        Assert.StartsWith("Stopped.", rig.Last);
    });

    [Fact]
    public void Stop_ends_a_question_whose_page_is_being_read() => Rig.Run(async rig =>
    {
        rig.Desktop.Page = Garden;
        rig.Center.HandleTyped("summarize this page");
        await rig.Until(() => _asked.IsSet, "asking the site");
        rig.Center.EmergencyStop();
        _answer.Set();
        await rig.Idle(200);
        Assert.Empty(rig.Code.Asked);
        Assert.StartsWith("Stopped.", rig.Last);
    }, pages: SlowSite);

    [Fact]
    public void Stop_ends_a_question_whose_page_is_being_checked_for_secrets() => Rig.Run(async rig =>
    {
        _answer.Set();
        rig.Desktop.Page = Garden with { Item2 = string.Concat(Enumerable.Repeat("tomatoes ", 1_000_000)) }; // so much that Stop comes in the middle
        rig.Center.HandleTyped("summarize this page");
        await rig.Until(() => _asked.IsSet, "asking the site");
        await rig.Idle(100);
        rig.Center.EmergencyStop();
        await rig.Until(() => rig.Center.LastHandled.Length > 0, "the end of it");
        Assert.Equal("Last request: no model. Left this PC: at most a request for the page, to its website.", rig.Center.LastHandled);
        Assert.Empty(rig.Code.Asked);
        Assert.StartsWith("Stopped.", rig.Last);
    }, pages: SlowSite);

    [Fact]
    public void Stop_ends_a_question_that_waits_for_its_page_to_load() => Rig.Run(async rig =>
    {
        rig.Desktop.Page = Garden;
        _answer.Set();
        rig.Center.HandleTyped("go to wikipedia and summarize the page");
        await rig.Until(() => rig.Actions.Any(), "opening the page");
        rig.Center.EmergencyStop();
        await rig.Idle(300);
        Assert.False(_asked.IsSet);
        Assert.StartsWith("Stopped.", rig.Last);
    }, pages: SlowSite);

    [Fact]
    public void A_page_that_takes_too_long_is_told() => Rig.Run(async rig =>
    {
        rig.Desktop.Page = Garden;
        rig.Center.HandleTyped("summarize this page");
        await rig.Until(() => rig.Last == "That page took too long to load.", "giving up");
        _answer.Set();
        await rig.Idle(200);
        Assert.Empty(rig.Code.Asked);
    }, pages: Site(TimeSpan.FromMilliseconds(300)));

    [Fact]
    public void Stop_ends_an_answer_that_is_still_coming_and_what_it_would_do() => Rig.Run(async rig =>
    {
        rig.Code.Hold = new TaskCompletionSource();
        rig.Code.Actions.Add(new ActionTag("launch_app", "Notepad"));
        await rig.Type("hey claude do it");
        await rig.Until(() => rig.Code.Asked.Count == 1, "asking");
        rig.Center.EmergencyStop();
        rig.Code.Hold.SetResult();
        await rig.Idle();
        Assert.Empty(rig.Actions);
        Assert.DoesNotContain(rig.Code.Reply, rig.Speaker.Said);
    });

    public static TheoryData<string, string> Hostile => new()
    {
        { "scripts that never end", string.Concat(Enumerable.Repeat("<script>", 8_000)) },
        { "tags that never end", string.Concat(Enumerable.Repeat("<meta ", 100_000)) },
        { "only spaces after “password for”", "<p>password for" + string.Concat(Enumerable.Repeat("&nbsp;", 20_000)) },
    };

    [Theory, MemberData(nameof(Hostile))]
    public void A_question_about_a_hostile_page_gets_an_answer(string what, string page) => Rig.Run(async rig =>
    {
        rig.Desktop.Page = Garden;
        await rig.Type("summarize this page");
        await rig.Until(() => rig.Code.Asked.Count == 1 || rig.Last.Contains("almost no text"), what);
    }, pages: ListeningAndPrivacyTests.Pages(_ => page));

    [Fact]
    public void A_failure_nobody_thought_of_is_told() => Rig.Run(async rig =>
    {
        rig.Weather = _ => throw new FormatException("odd weather");
        await rig.Type("what's the weather in Paris");
        Assert.Equal("That didn't work.", rig.Last);
        rig.Code.Fault = new FormatException("odd answer");
        await rig.Type("hey claude hi");
        await rig.Until(() => rig.Last.Contains("went wrong"), "the answer");
        var log = File.ReadAllText(AppPaths.ErrorLog);
        Assert.True(log.Contains("odd weather") && log.Contains("odd answer"), log);
    });

    [Fact]
    public void The_program_begins_with_the_time_limit_for_patterns()
    {
        var main = typeof(Program).GetMethod(nameof(Program.Main))!;
        var code = main.GetMethodBody()!.GetILAsByteArray()!;
        MethodBase? CallAt(int i)
        {
            try { return main.Module.ResolveMethod(BitConverter.ToInt32(code, i + 1)); }
            catch (ArgumentException) { return null; } // a number that only looks like a call
        }
        var calls = Enumerable.Range(0, code.Length - 4).Where(i => code[i] == OpCodes.Call.Value).Select(CallAt);
        // Measuring coverage puts calls of its own in between.
        Assert.Equal(typeof(PatternLimit).GetMethod(nameof(PatternLimit.Set)), calls.First(m => m is not null && m.DeclaringType?.Namespace?.StartsWith("Coverlet") != true));
    }
}
