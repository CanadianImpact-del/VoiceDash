using Microsoft.Data.Sqlite;
using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public sealed class HistoryTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("vd-history").FullName;
    private string Db => Path.Combine(_folder, "history.db");
    private readonly List<Exception> _faults = [];

    public void Dispose() => TempFiles.DeleteFolder(_folder);

    private readonly MemoryKey _key = new();

    private sealed class OpenHistory(Database db, int days) : IDisposable
    {
        public History History { get; } = new(db, days);
        public void Dispose() => db.Dispose();
    }

    private OpenHistory Open(int days = 90) => new(new Database(Db, _key, DatabaseTables.All, _faults.Add), days);

    private List<string> Query(string sql)
    {
        using var db = new SqliteConnection($"Data Source={Db};Pooling=False;Foreign Keys=True");
        db.Open();
        SQLitePCL.raw.sqlite3_key(db.Handle, _key.Value);
        using var command = db.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var rows = new List<string>();
        while (reader.Read()) rows.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? "" : reader.GetValue(i).ToString())));
        return rows;
    }

    [Fact]
    public async Task Keeps_what_happened_and_ties_it_together()
    {
        using (var open = Open())
        {
            var history = open.History;
            var id = history.Event(CommandSource.Voice, "command");
            history.ToolCall(id, CommandSource.LocalModel, "close_app", PolicyDecision.AskByVoice, true, TimeSpan.FromMilliseconds(12));
            history.Approval(id, PolicyAction.CloseApp, "yes or no", "Yes", TimeSpan.FromSeconds(2));
            history.Route(id, "local", "close_app (asks first)", TimeSpan.FromMilliseconds(900));
            history.Job(id, JobKind.Update, ok: false);
            await history.FlushAsync();
        }
        Assert.Empty(_faults);
        Assert.Equal(["Voice|command|close_app (asks first)|900"], Query("SELECT source, kind, outcome, ms FROM event"));
        Assert.Equal(["LocalModel|close_app|" + ToolRegistry.Find("close_app")!.Risk + "|AskByVoice|ok|12"], Query("SELECT source, tool, risk, decision, outcome, ms FROM tool_call"));
        Assert.Equal(["CloseApp|yes or no|Yes|2000"], Query("SELECT action, method, outcome, ms FROM approval"));
        Assert.Equal(["Update|failed|"], Query("SELECT kind, outcome, ms FROM job"));
        Assert.Equal(["4"], Query("SELECT count(*) FROM event e JOIN tool_call t ON t.event_id = e.id JOIN approval a ON a.event_id = e.id JOIN route r ON r.event_id = e.id JOIN job j ON j.event_id = e.id CROSS JOIN (SELECT 1 UNION ALL SELECT 2 UNION ALL SELECT 3 UNION ALL SELECT 4)"));
        Assert.Contains(Query("EXPLAIN QUERY PLAN SELECT * FROM tool_call WHERE at < '2026'"), r => r.Contains("tool_call_at", StringComparison.Ordinal));
    }

    [Fact]
    public async Task What_nobody_asked_for_is_kept_too()
    {
        using (var open = Open())
        {
            var history = open.History;
            history.ToolCall(history.Current, CommandSource.Skill, "battery", PolicyDecision.Allow, true, TimeSpan.Zero);
            history.Approval(history.Current, PolicyAction.UpdateSelf, "click", "Approved", TimeSpan.Zero);
            history.Job(history.Current, JobKind.Download, ok: true);
            await history.FlushAsync();
        }
        Assert.Empty(_faults);
        Assert.Equal(["battery|", "UpdateSelf|", "Download|"],
            Query("SELECT tool, event_id FROM tool_call").Concat(Query("SELECT action, event_id FROM approval")).Concat(Query("SELECT kind, event_id FROM job")));
    }

    [Fact]
    public async Task Words_never_get_in()
    {
        using (var open = Open())
        {
            var history = open.History;
            var id = history.Event(CommandSource.Voice, "please open my secret diary now");
            history.Route(id, "Claude", "said: hello, \"world\"", TimeSpan.Zero);
            history.ToolCall(id, CommandSource.Claude, "a tool Claude made up", PolicyDecision.Block, false, TimeSpan.Zero);
            await history.FlushAsync();
        }
        Assert.Equal(["other|other"], Query("SELECT kind, outcome FROM event"));
        Assert.Equal(["unknown"], Query("SELECT tool FROM tool_call"));
        SqliteConnection.ClearAllPools();
        Assert.DoesNotContain("diary", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(Db)));
    }

    [Fact]
    public async Task Old_lines_go_and_clearing_takes_everything()
    {
        using var open = Open();
        var history = open.History;
        var id = history.Event(CommandSource.Typed, "command");
        history.Route(id, "parser", "Time", TimeSpan.Zero);
        history.Trim(90, DateTimeOffset.Now.AddDays(89));
        await history.FlushAsync();
        Assert.Single(Query("SELECT id FROM event"));
        history.Trim(90, DateTimeOffset.Now.AddDays(91));
        await history.FlushAsync();
        Assert.Empty(Query("SELECT id FROM event UNION ALL SELECT id FROM route"));

        history.Event(CommandSource.Typed, "command");
        Assert.True(await history.ClearAsync());
        Assert.Empty(Query("SELECT id FROM event"));
        history.Event(CommandSource.Typed, "command");
        await history.FlushAsync();
        Assert.Single(Query("SELECT id FROM event"));
    }

    [Fact]
    public async Task Takes_over_the_routing_log_without_its_words()
    {
        var log = Path.Combine(_folder, "routing.log");
        File.WriteAllLines(log,
        [
            RoutingLog.Line(DateTime.Now, "local", TimeSpan.FromMilliseconds(420), "search", "what I said"),
            "a broken line",
            RoutingLog.Line(DateTime.Now.AddDays(-200), "Claude", TimeSpan.FromMilliseconds(5), "answered (Escalated)"),
        ]);
        File.WriteAllLines(log + ".old", [RoutingLog.Line(DateTime.Now, "parser", TimeSpan.FromMilliseconds(3), "Launch")]);
        using (var open = Open())
        {
            var history = open.History;
            history.ImportRoutingLog(log);
            await history.FlushAsync();
        }
        Assert.Empty(_faults);
        Assert.Equal(["parser|Launch|3", "local|search|420", "Claude|answered (Escalated)|5"], Query("SELECT route, outcome, ms FROM route ORDER BY id"));
        Assert.False(File.Exists(log) || File.Exists(log + ".old"));
        Assert.Equal(3, Query("SELECT id FROM event").Count);
    }

    [Fact]
    public async Task A_fault_never_reaches_the_caller()
    {
        Directory.CreateDirectory(Db); // can't be a file now
        using (var open = Open())
        {
            var history = open.History;
            for (int i = 0; i < 5; i++) history.Route(history.Event(CommandSource.Voice, "command"), "parser", "Time", TimeSpan.Zero);
            await history.FlushAsync();
            Assert.False(await history.ClearAsync());
        }
        Assert.Single(_faults); // told once
    }

    [Fact]
    public async Task A_newer_database_is_left_alone()
    {
        using (var db = new SqliteConnection($"Data Source={Db};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "PRAGMA user_version = 99";
            command.ExecuteNonQuery();
        }
        using var open = Open();
        var history = open.History;
        history.Event(CommandSource.Voice, "command");
        await history.FlushAsync();
        Assert.Single(_faults);
        Assert.Equal("SQLite format 3", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(Db), 0, 15)); // as it was
    }
}
