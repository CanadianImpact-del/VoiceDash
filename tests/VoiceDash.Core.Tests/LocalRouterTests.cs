using System.Text.Json.Nodes;
using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

/// <summary>Which phrases the local model gets, and every way they fall back to Claude. No real model involved.</summary>
public class LocalRouterTests
{
    private sealed class FakeModel : ILocalModel
    {
        public bool Enabled { get; set; } = true;
        public bool Ready { get; set; } = true;
        public int Loads, Asks;
        public Func<CancellationToken, Task<string>> Reply = _ => Task.FromResult("""{"kind":"escalate"}""");

        public void BeginLoading() => Loads++;
        public Task<string> CompleteAsync(string system, string phrase, JsonObject schema, CancellationToken ct) { Asks++; return Reply(ct); }
    }

    private static readonly AppEntry[] Apps = [new("Paint", "mspaint.exe")];

    private static Task<RouteDecision> Ask(FakeModel model, string phrase = "I fancy drawing something", bool claude = false,
        double seconds = 5, CancellationToken ct = default) =>
        new LocalRouter(model, TimeSpan.FromSeconds(seconds)).DecideAsync(phrase, claude, Apps, ct);

    private static Task<RouteDecision> Replying(string reply) => Ask(new FakeModel { Reply = _ => Task.FromResult(reply) });

    [Fact]
    public async Task Off_means_unchanged()
    {
        var model = new FakeModel { Enabled = false };
        var decision = Ask(model);
        Assert.True(decision.IsCompletedSuccessfully); // decided on the spot, without giving up the thread
        Assert.Equal(RouteDecision.ToClaude(ClaudeReason.LocalOff), await decision);
        Assert.Equal((0, 0), (model.Loads, model.Asks));
    }

    [Fact]
    public async Task Hey_Claude_and_page_questions_never_reach_the_local_model()
    {
        var model = new FakeModel();
        Assert.Equal(ClaudeReason.Addressed, (await Ask(model, claude: true)).Reason);
        Assert.Equal(ClaudeReason.AboutPage, (await Ask(model, "what does this page say about price")).Reason);
        Assert.Equal(ClaudeReason.TooLong, (await Ask(model, new string('a', LocalRouter.MaxPhraseLength + 1))).Reason);
        Assert.Equal((0, 0), (model.Loads, model.Asks));
    }

    [Fact]
    public Task What_it_would_repeat_goes_to_Claude() => EachAsync(
    [
        ("tell me a joke", ClaudeReason.WantsVariety),
        ("tell me another joke", ClaudeReason.LooksBack),
        ("that's the same joke", ClaudeReason.LooksBack),
        ("that\u2019s wrong", ClaudeReason.LooksBack)
    ], async (phrase, why) =>
    {
        var model = new FakeModel();
        Assert.Equal(why, (await Ask(model, phrase)).Reason);
        Assert.Equal(0, model.Asks);
        await new LocalRouter(model).DecideAsync(phrase, false, Apps, claudeReady: false); // nobody else to ask
        Assert.Equal(1, model.Asks);
    });

    [Fact]
    public void A_complaint_is_not_an_app_to_close() => Each(
    [
        ("stop repeating yourself", CommandKind.AskClaude), ("stop spotify", CommandKind.Close)
    ], (said, kind) => Assert.Equal(kind, new CommandParser("dwayne").Parse(said).Kind));

    [Fact]
    public void And_after_that_means_two_commands() =>
        Assert.Equal([CommandKind.Launch, CommandKind.Launch], new CommandParser("dwayne").ParseAll("Dwayne, open notepad and after that open the calculator").Select(c => c.Kind));

    [Fact]
    public Task The_rest_still_goes_to_the_local_model_first() => EachAsync(
    [
        "who was Ada Lovelace",
        "thank you"
    ], async phrase =>
    {
        var model = new FakeModel();
        await Ask(model, phrase);
        Assert.Equal(1, model.Asks);
    });

    [Fact]
    public async Task A_cold_start_goes_to_Claude_at_once_and_loads_in_the_background()
    {
        var model = new FakeModel { Ready = false };
        var decision = Ask(model);
        Assert.True(decision.IsCompletedSuccessfully);
        Assert.Equal(ClaudeReason.NotReady, (await decision).Reason);
        Assert.Equal((1, 0), (model.Loads, model.Asks));
    }

    [Fact]
    public async Task One_tool_call_is_accepted()
    {
        var decision = await Replying("""{"kind":"tool","name":"launch_app","args":{"target":"Paint"}}""");
        Assert.Equal(new RouteDecision(RouteKind.Tool, new ActionTag("launch_app", "Paint")), decision);
    }

    [Fact]
    public async Task Closing_an_app_needs_confirmation()
    {
        var decision = await Replying("""{"kind":"tool","name":"close_app","args":{"target":"Paint"}}""");
        Assert.Equal(RouteKind.Tool, decision.Kind);
        Assert.True(decision.NeedsConfirmation);
    }

    [Fact]
    public async Task A_simple_answer_is_accepted_without_markdown() =>
        Assert.Equal(new RouteDecision(RouteKind.Answer, Text: "You're very welcome."),
            await Replying("""{"kind":"answer","text":"You're **very** welcome."}"""));

    [Fact]
    public Task Anything_unusable_goes_to_Claude() => EachAsync(
    [
        ("Sure, opening Paint!", ClaudeReason.BadReply),
        ("""{"kind":"tool","name":"launch_app","args":{"target":"Pai""", ClaudeReason.BadReply), // cut off
        ("""{"kind":"escalate"} {"kind":"escalate"}""", ClaudeReason.BadReply),
        ("""{"kind":"shell","text":"del"}""", ClaudeReason.BadReply),
        ("""{"kind":"answer"}""", ClaudeReason.BadReply),
        ("""{"kind":"tool","name":"delete_files","args":{"target":"C"}}""", ClaudeReason.UnknownTool),
        ("""{"kind":"tool","name":"launch_app"}""", ClaudeReason.BadArguments),
        ("""{"kind":"tool","name":"launch_app","args":{"target":" "}}""", ClaudeReason.BadArguments),
        ("""{"kind":"tool","name":"scroll","args":{"target":"sideways"}}""", ClaudeReason.BadArguments),
        ("""{"kind":"escalate"}""", ClaudeReason.Escalated)
    ], async (reply, why) =>
        Assert.Equal(RouteDecision.ToClaude(why), await Replying(reply)));

    [Fact]
    public async Task An_endless_answer_goes_to_Claude() =>
        Assert.Equal(ClaudeReason.BadReply, (await Replying($$"""{"kind":"answer","text":"{{new string('a', LocalRouter.MaxAnswerLength + 1)}}"}""")).Reason);

    [Fact]
    public async Task A_server_error_goes_to_Claude() =>
        Assert.Equal(ClaudeReason.ServerError, (await Ask(new FakeModel { Reply = _ => throw new HttpRequestException("500") })).Reason);

    [Fact]
    public async Task A_slow_model_goes_to_Claude()
    {
        var polite = new FakeModel { Reply = async ct => { await Task.Delay(Timeout.Infinite, ct); return ""; } };
        Assert.Equal(ClaudeReason.TimedOut, (await Ask(polite, seconds: 0.05)).Reason);
        var stuck = new FakeModel { Reply = _ => new TaskCompletionSource<string>().Task }; // ignores being cancelled
        Assert.Equal(ClaudeReason.TimedOut, (await Ask(stuck, seconds: 0.05)).Reason);
    }

    [Fact]
    public async Task Being_cancelled_by_a_newer_question_isnt_a_fallback()
    {
        using var cts = new CancellationTokenSource();
        var model = new FakeModel { Reply = async ct => { await Task.Delay(Timeout.Infinite, ct); return ""; } };
        var decision = Ask(model, ct: cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => decision);
    }

    [Fact]
    public void The_model_is_offered_every_tool()
    {
        var choices = LocalRouter.ReplySchema()["oneOf"]!.AsArray();
        var offered = choices.Select(c => c!["properties"]!["name"]?["enum"]![0]!.GetValue<string>()).OfType<string>();
        Assert.Equal(ToolRegistry.All.Select(t => t.Name), offered);
        Assert.Equal(ToolRegistry.All.Count + 2, choices.Count);
        var prompt = LocalRouter.SystemPrompt(Apps);
        Assert.All(ToolRegistry.All, t => Assert.Contains($"- {t.Name}: ", prompt));
        Assert.Contains("Paint", prompt);
    }

    [Fact]
    public void The_examples_in_the_prompt_follow_its_own_rules() =>
        Assert.All(LocalRouter.ExampleReplies, reply => Assert.Contains(LocalRouter.Read(reply, canLookUp: true).Reason, new[] { ClaudeReason.None, ClaudeReason.Escalated }));

    [Fact]
    public void Knows_when_Claude_is_addressed() => Each(
    [
        ("Hey Claude, open Paint", true), ("Dwayne, who is Claude Monet?", false), ("tell me a joke", false)
    ], (text, expected) => Assert.Equal(expected, new CommandParser("dwayne").IsForClaude(text)));

    [Fact]
    public void The_log_has_one_line_per_phrase_and_no_words_unless_asked()
    {
        var when = new DateTime(2026, 1, 2, 3, 4, 5);
        Assert.Equal("2026-01-02 03:04:05\tlocal\t812 ms\ttool launch_app", RoutingLog.Line(when, "local", TimeSpan.FromMilliseconds(812.4), "tool launch_app"));
        Assert.EndsWith("\topen the drawing thing", RoutingLog.Line(when, "local", TimeSpan.Zero, "x", "open\tthe\r\ndrawing thing"));
    }
}
