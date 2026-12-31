using System.Text;

namespace VoiceDash.Core.Tests;

/// <summary>A wrong old answer is the worst that can happen here, so most of these are about what is not given again.</summary>
public class ReuseTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Lasting_facts_can_be_given_again() => Each(["Why is the sky blue?", "How many ounces are in a gallon?"], question =>
        Assert.True(Reuse.Lasts(question, Now)));

    [Fact]
    public void When_in_doubt_a_model_is_asked() => Each(
    [
        // time, news, weather
        "What time is it?",
        // who or what is on top now
        "Who is the president of France?",
        // prices, timetables, versions
        "What is the price of gold?",
        // the owner's things, and the PC
        "What is my next meeting?",
        // health, law, money, safety
        "How much ibuprofen can a child take?",
        "What is a legal tint?",
        // leans on what was said
        "How do I turn it on?",
        // no question with a lasting form
        "Tell me a joke",
        "open Notepad"
    ], question => Assert.False(Reuse.Lasts(question, Now)));

    [Fact]
    public void Politeness_makes_no_difference() => Each(
    [
        ("What is the capital of Peru?", "Please, what's the capital of Peru"),
        ("Why is the sky blue?", "okay, can you tell me why is the sky blue, please?")
    ], (a, b) => Assert.Equal(Reuse.Key(a), Reuse.Key(b)));

    [Fact]
    public void A_small_difference_is_a_difference() => Each(
    [
        ("How do you turn on a kiln?", "How do you turn off a kiln?"), ("What is C?", "What is C#?"),
        ("What is 5 minus 3?", "What is -5 minus 3?"), ("Why can cats see in the dark?", "Why can't cats see in the dark?")
    ], (a, b) =>
    {
        Assert.NotEqual(Reuse.Key(a), Reuse.Key(b));
        Assert.False(Reuse.Alike(a, b) && !b.StartsWith("Where", StringComparison.Ordinal)); // and isn't offered either; when or where may be
    });

    [Fact]
    public void Offers_what_is_alike() => Each(
    [
        ("Why is the sky blue?", "Why does the sky look blue?", true), ("How do you boil an egg?", "How do you boil a potato?", false),
        ("How many feet are in 2 miles?", "How many feet are in 3 miles?", false)
    ], (a, b, offered) => Assert.Equal(offered, Reuse.Alike(a, b)));

    [Fact]
    public void An_unsure_answer_isnt_given_again() => Each(
    [
        ("Lima.", true), ("I'm not sure, but maybe Lima.", false), ("Do you mean the country or the town?", false)
    ], (answer, lasts) => Assert.Equal(lasts, Reuse.AnswerLasts(answer)));
}

public sealed class ConversationStoreTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("voicedash-talk").FullName;
    private readonly Database _db;
    private readonly Conversations _talk;
    private readonly List<Exception> _faults = [];
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
    private static readonly SecretFilter Secrets = new();
    private const string Q = "What is the capital of Peru?";

    public ConversationStoreTests() => _talk = new(_db = new Database(Path.Combine(_root, "a.db"), new MemoryKey(), DatabaseTables.All, _faults.Add));
    public void Dispose() { _db.Dispose(); TempFiles.DeleteFolder(_root); Assert.Empty(_faults); }

    private Task<long?> Save(string q, string a, int daysAgo = 0, bool lasting = true, string model = "Claude") => _talk.SaveAsync(q, a, model, 1, lasting, Now.AddDays(-daysAgo), 30, Secrets);
    private Task<EarlierAnswer?> Find(string q, string? model = null) => _talk.FindAsync(q, Now, 30, model);

    [Fact]
    public async Task Gives_the_newest_answer_that_may_be_given()
    {
        Assert.Null(await Find(Q));
        await Save(Q, "Lima, I think.", 5);
        await Save(Q, "Lima.", 2);
        await Save(Q, "Lima, but I opened a map.", 1, lasting: false);
        var hit = await Find("please, what's the capital of Peru");
        Assert.Equal(("Lima.", true), (hit!.Exchange.Answer, hit.Same));
        Assert.Null(await Find(Q, "the local model"));
        Assert.Null(await Find("What is the capital of Chile?"));
        Assert.Null(await _talk.FindAsync(Q, Now.AddDays(-3), 1)); // the clock went back: nothing from the future, and too old

        await Save("What is the weather?", "Sunny.");
        Assert.Null(await Find("What is the weather?"));
        var like = await Find("What is the capital of Peru called?");
        Assert.False(like!.Same);
        await Save("Why does the moon shine?", "Why? \" OR NEAR(x) *");
        Assert.Null(await Find("What is \"NEAR( OR * the?"));
    }

    [Fact]
    public async Task Skips_the_whole_exchange_when_theres_a_secret_in_it()
    {
        Assert.Null(await Save("What does my password is purple monkey 42 mean?", "Nothing."));
        Assert.Null(await Save("What is a key?", "For example password: hunter22xyz"));
        Assert.Null(await Save(Q, new string('x', 4001)));
        Assert.Null(await Save(Q, " "));
        Assert.Empty((await _talk.SearchAsync(""))!);
    }

    [Fact]
    public async Task Expired_and_deleted_words_are_gone_from_the_index_too()
    {
        await Save("What is a zanzibar?", "An island.", 31);
        await Save(Q, "Lima.", 29);
        var id = await Save("What is a quokka?", "A small animal.");
        Assert.Equal(["A small animal.", "Lima."], (await _talk.SearchAsync(""))!.Select(e => e.Answer)); // saving clears out what's too old
        Assert.Single((await _talk.SearchAsync("quokka"))!);
        await _talk.DeleteAsync(id!.Value);
        await _talk.TrimAsync(28, Now);
        var left = await _db.ReadAsync(c => Database.Rows(c, "SELECT hex(block) FROM exchange_text_data", r => r.GetString(0)), ["failed"]);
        Assert.NotEmpty(left);
        foreach (var word in new[] { "zanzibar", "quokka", "lima" }) Assert.DoesNotContain(left, b => b.Contains(Convert.ToHexString(Encoding.UTF8.GetBytes(word)), StringComparison.Ordinal) || b == "failed");
        Assert.Empty((await _talk.SearchAsync(""))!);
        await Save(Q, "Lima.");
        Assert.True(await _talk.ClearAsync());
        Assert.Empty((await _talk.SearchAsync("Lima"))!);
    }

    [Fact]
    public async Task Finds_what_was_said_and_when()
    {
        await Save(Q, "Lima.", 7);
        await Save("Who wrote Moby Dick?", "Herman Melville.");
        var (since, until, about) = Period.Span("the capital of Peru last week", Now);
        Assert.Equal("the capital of peru", about);
        Assert.Equal("Lima.", Assert.Single((await _talk.SearchAsync(about, since, until))!).Answer);
        Assert.Empty((await _talk.SearchAsync("Moby Dick", since, until))!);
        Assert.Equal((7, 1.0), (Now.LocalDateTime.Date.Subtract(Period.Span("on sunday", Now).Since!.Value.DateTime).Days, (Period.Span("on sunday", Now).Until - Period.Span("on sunday", Now).Since)!.Value.TotalDays)); // Now is a Sunday
        Assert.NotNull(await _talk.AskedAsync(Q, 0));
    }
}

public class EarlierCommandTests
{
    private static readonly CommandParser Parser = new("dwayne");

    [Fact]
    public void Knows_the_commands() => Each<string, string, string?>(
    [
        ("have I asked about Peru before?", "asked", "peru"), ("forget that answer", "forget", null), ("clear my history", "clear", null),
        ("don't save this conversation", "pause", null)
    ], (said, does, text) =>
    {
        var c = Assert.Single(Parser.ParseAll(said));
        Assert.Equal((CommandKind.Earlier, does, text), (c.Kind, c.Target, c.Text?.TrimEnd('?')));
    });

    [Fact]
    public void Leaves_other_sentences_alone() => Each(["clear my browser history", "what did the president say about Peru"], said =>
        Assert.DoesNotContain(Parser.ParseAll(said), c => c.Kind == CommandKind.Earlier));

    private sealed class Allowed(int value) : IPolicySource
    {
        public object? Value(string name) => name == "AllowConversations" ? value : null;
        public IReadOnlyList<object?>? List(string name) => null;
    }

    [Fact]
    public void Policy_decides_where_its_allowed() => Each<PolicyProfile, int?, bool>(
    [
        (PolicyProfile.Developer, null, true), (PolicyProfile.Developer, 0, false), (PolicyProfile.Restricted, null, false),
        (PolicyProfile.Restricted, 1, true), (PolicyProfile.Restricted, 7, false)
    ], (profile, policy, on) =>
    {
        Assert.Equal(on, PolicyRules.From(new UserChoices { Profile = profile, SaveConversations = true }, policy is { } p ? new Allowed(p) : null).Conversations);
        Assert.False(PolicyRules.From(new UserChoices { Profile = profile }, policy is { } q ? new Allowed(q) : null).Conversations); // never by itself
    });
}
