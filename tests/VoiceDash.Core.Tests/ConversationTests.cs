using System.Text;

namespace VoiceDash.Core.Tests;

/// <summary>A wrong old answer is the worst that can happen here, so most of these are about what is not given again.</summary>
public class ReuseTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("Why is the sky blue?")]
    [InlineData("What is the capital of Peru?")]
    [InlineData("What's a haiku?")]
    [InlineData("Who wrote Moby Dick?")]
    [InlineData("What does ubiquitous mean?")]
    [InlineData("How many ounces are in a gallon?")]
    [InlineData("What is the difference between a crow and a raven?")]
    [InlineData("How does a zipper work?")]
    [InlineData("When did the Titanic sink?")]
    [InlineData("How do you boil an egg?")]
    [InlineData("What is 15 percent of 80?")]
    [InlineData("How many planets are there in the solar system?")]
    public void Lasting_facts_can_be_given_again(string question) => Assert.True(Reuse.Lasts(question, Now));

    [Theory]
    // time, news, weather
    [InlineData("What time is it?")]
    [InlineData("What is the weather?")]
    [InlineData("What is the date today?")]
    [InlineData("Why is it raining?")]
    [InlineData("What are the headlines?")]
    [InlineData("What happened in 2026?")]
    [InlineData("When was the 2025 election?")]
    [InlineData("How many days until Christmas?")]
    [InlineData("How old is the queen?")]
    // who or what is on top now
    [InlineData("Who is the president of France?")]
    [InlineData("Who is the CEO of Apple?")]
    [InlineData("What is the tallest building?")]
    [InlineData("What is the population of Toronto?")]
    [InlineData("Who won the game?")]
    [InlineData("What is the best phone?")]
    // prices, timetables, versions
    [InlineData("How much does a Tesla cost?")]
    [InlineData("What is Bitcoin worth?")]
    [InlineData("What is the price of gold?")]
    [InlineData("When does the store open?")]
    [InlineData("What are the opening hours of the library?")]
    [InlineData("What is the latest version of Python?")]
    [InlineData("How do you install Docker?")]
    [InlineData("How do you update Windows?")]
    // the owner's things, and the PC
    [InlineData("What is my next meeting?")]
    [InlineData("What does my code do?")]
    [InlineData("Why is the build failing?")]
    [InlineData("What does the readme file do?")]
    [InlineData("Why is the computer slow?")]
    [InlineData("How much battery is left?")]
    [InlineData("What are you?")]
    // health, law, money, safety
    [InlineData("How much ibuprofen can a child take?")]
    [InlineData("What is a safe dose of aspirin?")]
    [InlineData("What causes a headache?")]
    [InlineData("How do you treat a burn?")]
    [InlineData("Why does the chest hurt?")]
    [InlineData("How do you mix bleach and ammonia?")]
    [InlineData("What is a legal tint?")]
    [InlineData("How do you sue a landlord?")]
    [InlineData("What is a mortgage?")]
    [InlineData("How do you file taxes?")]
    // leans on what was said
    [InlineData("How do I turn it on?")]
    [InlineData("How do you turn that off?")]
    [InlineData("Why is that?")]
    [InlineData("Who wrote it?")]
    [InlineData("What does that one do?")]
    [InlineData("What is the other one?")]
    [InlineData("When did he die?")]
    [InlineData("How far is the airport from here?")]
    [InlineData("Why is there a hole there?")]
    // no question with a lasting form
    [InlineData("Tell me a joke")]
    [InlineData("Write a poem about snowdrops")]
    [InlineData("Is Pluto a planet?")]
    [InlineData("Should cats eat tuna?")]
    [InlineData("open Notepad")]
    [InlineData("What")]
    [InlineData("")]
    public void When_in_doubt_a_model_is_asked(string question) => Assert.False(Reuse.Lasts(question, Now));

    [Theory]
    [InlineData("What is the capital of Peru?", "Please, what's the capital of Peru")]
    [InlineData("Why is the sky blue?", "okay, can you tell me why is the sky blue, please?")]
    public void Politeness_makes_no_difference(string a, string b) => Assert.Equal(Reuse.Key(a), Reuse.Key(b));

    [Theory]
    [InlineData("How do you turn on a kiln?", "How do you turn off a kiln?")]
    [InlineData("What does US stand for?", "What does us stand for?")]
    [InlineData("What is C?", "What is C#?")]
    [InlineData("What is 1.5 times 3?", "What is 15 times 3?")]
    [InlineData("What is 5 minus 3?", "What is -5 minus 3?")]
    [InlineData("Why can cats see in the dark?", "Why can't cats see in the dark?")]
    [InlineData("Who wrote Emma?", "Who wrote Emmy?")]
    [InlineData("When was Rome founded?", "Where was Rome founded?")]
    public void A_small_difference_is_a_difference(string a, string b)
    {
        Assert.NotEqual(Reuse.Key(a), Reuse.Key(b));
        Assert.False(Reuse.Alike(a, b) && !b.StartsWith("Where", StringComparison.Ordinal)); // and isn't offered either; when or where may be
    }

    [Theory]
    [InlineData("Why is the sky blue?", "Why does the sky look blue?", true)]
    [InlineData("Who wrote Moby Dick?", "Who was it that wrote Moby Dick?", true)]
    [InlineData("How do you boil an egg?", "How do you boil a potato?", false)]
    [InlineData("What is the capital of Peru?", "What is the capital of Chile?", false)]
    [InlineData("How many feet are in 2 miles?", "How many feet are in 3 miles?", false)]
    [InlineData("How do you convert miles to feet?", "How do you convert feet to miles?", true)] // only offered, with the question shown
    public void Offers_what_is_alike(string a, string b, bool offered) => Assert.Equal(offered, Reuse.Alike(a, b));

    [Theory]
    [InlineData("Lima.", true)]
    [InlineData("As of last year it's Lima.", false)]
    [InlineData("I'm not sure, but maybe Lima.", false)]
    [InlineData("Do you mean the country or the town?", false)]
    [InlineData("I've opened it for you.", false)]
    public void An_unsure_answer_isnt_given_again(string answer, bool lasts) => Assert.Equal(lasts, Reuse.AnswerLasts(answer));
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

    public ConversationStoreTests() => _talk = new(_db = new Database(Path.Combine(_root, "a.db"), new MemoryKey(), _faults.Add));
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

    [Theory]
    [InlineData("Dwayne, have I asked this before?", "asked", null)]
    [InlineData("have I asked about Peru before?", "asked", "peru")]
    [InlineData("what did you say about Peru last week?", "said", "Peru last week")]
    [InlineData("forget that answer", "forget", null)]
    [InlineData("clear my history", "clear", null)]
    [InlineData("ask again", "again", null)]
    [InlineData("check again, why is the sky blue", "again", "why is the sky blue")]
    [InlineData("don't save this conversation", "pause", null)]
    public void Knows_the_commands(string said, string does, string? text)
    {
        var c = Assert.Single(Parser.ParseAll(said));
        Assert.Equal((CommandKind.Earlier, does, text), (c.Kind, c.Target, c.Text?.TrimEnd('?')));
    }

    [Theory]
    [InlineData("clear my browser history")]
    [InlineData("what did the president say about Peru")]
    [InlineData("save this page")]
    public void Leaves_other_sentences_alone(string said) => Assert.DoesNotContain(Parser.ParseAll(said), c => c.Kind == CommandKind.Earlier);

    private sealed class Allowed(int value) : IPolicySource
    {
        public object? Value(string name) => name == "AllowConversations" ? value : null;
        public IReadOnlyList<object?>? List(string name) => null;
    }

    [Theory]
    [InlineData(PolicyProfile.Developer, null, true)]
    [InlineData(PolicyProfile.Developer, 0, false)]
    [InlineData(PolicyProfile.Restricted, null, false)]
    [InlineData(PolicyProfile.Restricted, 1, true)]
    [InlineData(PolicyProfile.Restricted, 7, false)]
    public void Policy_decides_where_its_allowed(PolicyProfile profile, int? policy, bool on)
    {
        Assert.Equal(on, PolicyRules.From(new UserChoices { Profile = profile, SaveConversations = true }, policy is { } p ? new Allowed(p) : null).Conversations);
        Assert.False(PolicyRules.From(new UserChoices { Profile = profile }, policy is { } q ? new Allowed(q) : null).Conversations); // never by itself
    }
}
