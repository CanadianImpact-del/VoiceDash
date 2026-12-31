using Xunit.Abstractions;

namespace VoiceDash.Core.Tests;

/// <summary>What people wait for, with as much data as there may be after years.</summary>
public sealed class SpeedTests(SpeedTests.Years years, ITestOutputHelper output) : IClassFixture<SpeedTests.Years>
{
    private static readonly string[] Topics = ["coffee", "gardens", "trains", "jazz", "volcanoes", "bread", "bridges", "whales", "chess", "clouds", "maps", "piano", "salt", "robots", "castles", "rivers"];
    private static readonly SecretFilter Secrets = new();
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 14, 30, 0, TimeSpan.Zero);
    private int _turn;
    private string Topic => Topics[_turn++ % Topics.Length];

    public sealed class Years : IAsyncLifetime
    {
        private static readonly int Questions = Speed.Measured ? 50_000 : 50, Notes = Speed.Measured ? 5_000 : 50;
        private readonly string _root = Directory.CreateTempSubdirectory("voicedash-speed").FullName;
        private readonly MemoryKey _key = new();
        private readonly List<Exception> _faults = [];
        internal Database Database { get; private set; } = null!;
        internal Memory Memory { get; private set; } = null!;
        internal Database Open() => new(Path.Combine(_root, "history.db"), _key, DatabaseTables.All, _faults.Add);

        public async Task InitializeAsync()
        {
            Database = Open();
            await Database.WriteAsync(c =>
            {
                using var all = c.BeginTransaction();
                for (int i = 0; i < Questions; i++)
                {
                    var (question, answer) = ($"what is known about {Topics[i % 16]} and {Topics[i / 16 % 16]} number {i}", $"Quite a lot is known about {Topics[i % 16]}. " + string.Concat(Enumerable.Repeat("She wrote 14 letters in 2019, most of them about soup. ", 6)));
                    Database.Insert(c, "exchange", ("at", Database.Time(Now.AddDays(-364.0 * i / Questions))), ("conversation", i / 5), ("model", "Claude"), ("question", question), ("answer", answer), ("key", Reuse.Key(question)), ("can_age", 0));
                    Database.Run(c, "INSERT INTO exchange_text (rowid, question, answer) VALUES (last_insert_rowid(), $q, $a)", ("q", question), ("a", answer));
                }
                all.Commit();
            });
            var folder = new MemoryFolder(Path.Combine(_root, "memory"));
            for (int i = 0; i < Notes; i++) folder.Save($"My note number {i} is about {Topics[i % 16]} and {Topics[i / 16 % 16]}, and where I keep it.", NoteSource.Owner, "", Now.AddMinutes(-7 * i));
            Memory = new Memory(Database, folder);
            await Memory.SyncAsync();
        }

        public Task DisposeAsync()
        {
            Database.Dispose();
            TempFiles.DeleteFolder(_root);
            Assert.Empty(_faults);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public Task Understands_a_phrase()
    {
        string[] phrases =
        [
            "Dwayne, open Notepad", "Dwayne, what's the weather tomorrow?", "Hey Claude, how far away is the moon?", "Dwayne, close this tab", "Dwayne, set a timer for ten minutes for the pasta",
            "Dwayne, open Chrome and go to youtube and search for lo-fi music", "Dwayne, remind me tomorrow at 4 pm to call Sam", "Dwayne, work on my sales spreadsheet and add a pivot table",
            "Dwayne, who was the first person to walk on the moon and when was it?", "Dwayne, what did I ask you yesterday?",
        ];
        var parser = new CommandParser("dwayne");
        return Speed.Within(1, output, () => { foreach (var phrase in phrases) Assert.NotEmpty(parser.ParseAll(phrase)); return Task.CompletedTask; }, phrases.Length);
    }

    [Fact]
    public Task Opens_the_history() => Speed.Within(200, output, async () =>
    {
        using var again = years.Open();
        Assert.NotNull(await again.ReadAsync(c => Database.Scalar(c, "SELECT count(*) FROM exchange"), null));
    });

    /// <summary>This waits until it's really on the disk. GitHub's need ten times as long for that as an SSD in a PC: 40 ms.</summary>
    [Fact]
    public Task Keeps_a_question_and_its_answer() => Speed.Within(200, output, async () =>
        Assert.NotNull(await new Conversations(years.Database).SaveAsync($"what is question {_turn++} about", "An answer of ordinary length, with two sentences. This is the second one.", "Claude", 1, true, Now, Conversations.MostDays, Secrets)));

    [Fact]
    public Task Searches_all_questions() => Speed.Within(200, output, async () => Assert.NotEmpty((await new Conversations(years.Database).SearchAsync(Topic))!));

    [Fact]
    public Task Finds_the_notes_for_a_question() => Speed.Within(100, output, async () => Assert.NotEmpty(await years.Memory.ForQuestionAsync($"what did I say about my {Topic}?", Secrets)));
}
