using System.Text.Json.Nodes;
using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

/// <summary>Answering from the copy of Wikipedia on this PC, with stand-ins for the model and the encyclopedia.</summary>
public class LookUpTests
{
    private sealed class FakeModel(params string[] replies) : ILocalModel
    {
        public List<string> Asked = [];
        public bool Enabled => true;
        public bool Ready => true;
        public void BeginLoading() { }
        public Task<string> CompleteAsync(string system, string phrase, JsonObject schema, CancellationToken ct)
        {
            Asked.Add(phrase);
            return Task.FromResult(replies[Asked.Count - 1]);
        }
    }

    private sealed class FakeSource : ILookUpSource
    {
        public bool Enabled { get; set; } = true;
        public string? Topic;
        public Func<CancellationToken, Task<IReadOnlyList<Passage>>> Find = _ => Task.FromResult<IReadOnlyList<Passage>>([new("Moon", "The Moon is 4.5 billion years old.")]);
        public Task<IReadOnlyList<Passage>> FindAsync(string topic, string question, CancellationToken ct) { Topic = topic; return Find(ct); }
    }

    private const string LookUpMoon = """{"kind":"look_up","topic":"Moon"}""";
    private const string Found = """{"found":true,"answer":"The Moon is 4.5 billion years old."}""";

    private static Task<RouteDecision> Ask(FakeModel model, FakeSource source, CancellationToken ct = default) =>
        new LocalRouter(model, TimeSpan.FromSeconds(0.3), source).DecideAsync("how old is the moon", false, [], ct);

    [Fact]
    public async Task An_answer_found_is_given_and_marked()
    {
        var (model, source) = (new FakeModel(LookUpMoon, Found), new FakeSource());
        Assert.Equal(new RouteDecision(RouteKind.Answer, Text: "The Moon is 4.5 billion years old.", LookedUp: true), await Ask(model, source));
        Assert.Equal("Moon", source.Topic);
        Assert.Contains("4.5 billion", model.Asked[1]);
        Assert.EndsWith("Question: how old is the moon", model.Asked[1]);
    }

    [Fact]
    public Task No_clear_answer_goes_to_Claude() => EachAsync(
    [
        """{"found":false,"answer":""}""",
        """{"found":true,"answer":" "}""",
        "It is old."
    ], async reply =>
        Assert.Equal(RouteDecision.ToClaude(ClaudeReason.NotFound), await Ask(new FakeModel(LookUpMoon, reply), new FakeSource())));

    [Fact]
    public async Task No_article_goes_to_Claude_without_asking_the_model_again()
    {
        var model = new FakeModel(LookUpMoon);
        Assert.Equal(ClaudeReason.NotFound, (await Ask(model, new FakeSource { Find = _ => Task.FromResult<IReadOnlyList<Passage>>([]) })).Reason);
        Assert.Single(model.Asked);
    }

    [Fact]
    public async Task A_broken_or_slow_search_goes_to_Claude()
    {
        Assert.Equal(ClaudeReason.LookUpFailed, (await Ask(new FakeModel(LookUpMoon), new FakeSource { Find = _ => throw new HttpRequestException() })).Reason);
        Assert.Equal(ClaudeReason.LookUpFailed, (await Ask(new FakeModel(LookUpMoon),
            new FakeSource { Find = _ => new TaskCompletionSource<IReadOnlyList<Passage>>().Task })).Reason);
    }

    [Fact]
    public async Task Turned_off_it_is_never_offered_or_accepted()
    {
        var source = new FakeSource { Enabled = false };
        Assert.Equal(ClaudeReason.BadReply, (await Ask(new FakeModel(LookUpMoon), source)).Reason);
        Assert.Null(source.Topic);
        Assert.DoesNotContain("look_up", LocalRouter.SystemPrompt([]) + LocalRouter.ReplySchema().ToJsonString());
        Assert.Contains("look_up", LocalRouter.SystemPrompt([], canLookUp: true));
        Assert.Contains("look_up", LocalRouter.ReplySchema(canLookUp: true).ToJsonString());
    }

    [Fact]
    public void A_topic_is_needed() => Each(["""{"kind":"look_up"}""", """{"kind":"look_up","topic":"a\nb"}"""], reply =>
        Assert.Equal(ClaudeReason.BadArguments, LocalRouter.Read(reply, canLookUp: true).Reason));

    [Fact]
    public void Article_text_is_its_paragraphs_only()
    {
        const string html = "<title>X</title><table><tr><td><p>box</p></td></tr></table><style>p{}</style><p>Marie&nbsp;<b>Curie</b><sup>[1]</sup> was\n a physicist.</p><div>menu</div><p> </p><p>She won.</p>";
        Assert.Equal("Marie Curie was a physicist. She won.", LookUp.ArticleText(html));
        Assert.Equal("H2O is wet. So is rain.", LookUp.ArticleText("<p>H<sub>2</sub>O is wet.<p>So is rain.</p> Not this")); // the next <p> ends one too
        var cut = LookUp.ArticleText("<p>" + string.Concat(Enumerable.Repeat("One more sentence. ", 200)) + "</p>");
        Assert.InRange(cut.Length, LookUp.MaxPassageLength / 2, LookUp.MaxPassageLength);
        Assert.EndsWith("sentence.", cut);
    }

    [Fact]
    public void The_name_of_the_file_comes_from_the_catalog()
    {
        Assert.Equal("wiki_2026-09", LookUp.BookName("""<entry><link rel="x" href="/catalog/v2/illustration/1"/><link type="text/html" href="/content/wiki_2026-09" /></entry>"""));
        Assert.Null(LookUp.BookName("<feed></feed>"));
    }
}
