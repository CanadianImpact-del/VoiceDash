using System.Globalization;
using System.Threading.Channels;
using Microsoft.Data.Sqlite;

namespace VoiceDash.Core;

/// <summary>Work VoiceDash does in the background.</summary>
public enum JobKind { Download, Update, FeatureBuild }

/// <summary>
/// What VoiceDash did, in a small database on this PC: when, from where, what kind, how it went and how long it took.
/// Never what was said, typed or read. Writing happens in the background, and a fault only means that some lines are
/// missing: nothing here may stop VoiceDash from working.
/// </summary>
public sealed class History : IDisposable
{
    public const int DefaultDays = 90;

    // Each entry moves the database one version on. Only ever add to the end.
    private static readonly string[] Migrations =
    [
        """
        CREATE TABLE event (id INTEGER PRIMARY KEY, at TEXT NOT NULL, source TEXT NOT NULL, kind TEXT NOT NULL, outcome TEXT, ms INTEGER);
        CREATE TABLE route (id INTEGER PRIMARY KEY, event_id INTEGER NOT NULL REFERENCES event(id) ON DELETE CASCADE,
            at TEXT NOT NULL, route TEXT NOT NULL, outcome TEXT NOT NULL, ms INTEGER NOT NULL);
        CREATE TABLE tool_call (id INTEGER PRIMARY KEY, event_id INTEGER REFERENCES event(id) ON DELETE CASCADE,
            at TEXT NOT NULL, source TEXT NOT NULL, tool TEXT NOT NULL, risk TEXT NOT NULL, decision TEXT NOT NULL, outcome TEXT NOT NULL, ms INTEGER NOT NULL);
        CREATE TABLE approval (id INTEGER PRIMARY KEY, event_id INTEGER REFERENCES event(id) ON DELETE CASCADE,
            at TEXT NOT NULL, action TEXT NOT NULL, method TEXT NOT NULL, outcome TEXT NOT NULL, ms INTEGER NOT NULL);
        CREATE TABLE job (id INTEGER PRIMARY KEY, event_id INTEGER REFERENCES event(id) ON DELETE CASCADE,
            at TEXT NOT NULL, kind TEXT NOT NULL, outcome TEXT NOT NULL, ms INTEGER);
        CREATE INDEX event_at ON event(at); CREATE INDEX route_at ON route(at); CREATE INDEX tool_call_at ON tool_call(at);
        CREATE INDEX approval_at ON approval(at); CREATE INDEX job_at ON job(at);
        CREATE INDEX route_event ON route(event_id); CREATE INDEX tool_call_event ON tool_call(event_id);
        CREATE INDEX approval_event ON approval(event_id); CREATE INDEX job_event ON job(event_id);
        """,
    ];

    private static readonly string[] Tables = ["event", "route", "tool_call", "approval", "job"];

    private readonly string _path;
    private readonly Action<Exception> _fault;
    private readonly Channel<(Action<SqliteConnection>? Do, TaskCompletionSource<bool>? Done)> _work =
        Channel.CreateUnbounded<(Action<SqliteConnection>?, TaskCompletionSource<bool>?)>(new() { SingleReader = true });
    private readonly Task _writer;
    private SqliteConnection? _db;
    private bool _told;

    /// <param name="fault">Told about the first problem of each run. VoiceDash goes on without the history.</param>
    public History(string path, int keepDays, Action<Exception> fault)
    {
        _path = path;
        _fault = fault;
        _writer = Task.Run(WriteAllAsync);
        Trim(keepDays, DateTimeOffset.Now);
    }

    /// <summary>One thing the user said or typed, or VoiceDash started. The number ties the other lines to it.</summary>
    public long Event(CommandSource source, string kind)
    {
        // The id is chosen here rather than by the database, so the caller needn't wait for it.
        var id = Interlocked.Increment(ref _lastId);
        var at = DateTimeOffset.Now;
        Write(db => Insert(db, "event", ("id", id), ("at", Time(at)), ("source", source.ToString()), ("kind", Word(kind))));
        return id;
    }

    private long _lastId = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1000; // rises from one run to the next

    public void Route(long eventId, string route, string outcome, TimeSpan took)
    {
        var at = Time(DateTimeOffset.Now);
        Write(db =>
        {
            Insert(db, "route", ("event_id", eventId), ("at", at), ("route", Word(route)), ("outcome", Word(outcome)), ("ms", (long)took.TotalMilliseconds));
            Run(db, "UPDATE event SET outcome = $o, ms = $ms WHERE id = $id", ("o", Word(outcome)), ("ms", (long)took.TotalMilliseconds), ("id", eventId));
        });
    }

    public void ToolCall(long? eventId, CommandSource source, string tool, PolicyDecision decision, bool ok, TimeSpan took)
    {
        var known = ToolRegistry.Find(tool);
        var at = Time(DateTimeOffset.Now);
        Write(db => Insert(db, "tool_call", ("event_id", eventId), ("at", at), ("source", source.ToString()), ("tool", known?.Name ?? "unknown"),
            ("risk", known?.Risk.ToString() ?? "unknown"), ("decision", decision.ToString()), ("outcome", ok ? "ok" : "failed"), ("ms", (long)took.TotalMilliseconds)));
    }

    /// <param name="method">"voice", "click" or "Windows Hello".</param>
    public void Approval(long? eventId, PolicyAction action, string method, string outcome, TimeSpan took)
    {
        var at = Time(DateTimeOffset.Now);
        Write(db => Insert(db, "approval", ("event_id", eventId), ("at", at), ("action", action.ToString()), ("method", Word(method)), ("outcome", Word(outcome)),
            ("ms", (long)took.TotalMilliseconds)));
    }

    public void Job(JobKind kind, bool ok, TimeSpan? took = null)
    {
        var at = Time(DateTimeOffset.Now);
        Write(db => Insert(db, "job", ("at", at), ("kind", kind.ToString()), ("outcome", ok ? "ok" : "failed"), ("ms", took is { } t ? (long)t.TotalMilliseconds : null)));
    }

    /// <summary>Takes over routing.log from earlier versions, without any words it may hold, and deletes it.</summary>
    public void ImportRoutingLog(string path)
    {
        var id = Interlocked.Add(ref _lastId, 100_000) - 100_000; // room for its lines
        Write(db =>
        {
            foreach (var file in new[] { path + ".old", path })
            {
                if (!File.Exists(file)) continue;
                using (var all = db.BeginTransaction())
                {
                    foreach (var line in File.ReadLines(file))
                    {
                        if (RoutingLog.Parse(line) is not { } r) continue;
                        long mine = id++;
                        var at = Time(r.When);
                        Insert(db, "event", ("id", mine), ("at", at), ("source", "unknown"), ("kind", "imported"), ("outcome", Word(r.Outcome)), ("ms", (long)r.Took.TotalMilliseconds));
                        Insert(db, "route", ("event_id", mine), ("at", at), ("route", Word(r.Route)), ("outcome", Word(r.Outcome)), ("ms", (long)r.Took.TotalMilliseconds));
                    }
                    all.Commit();
                }
                File.Delete(file);
            }
        });
    }

    /// <summary>Deletes what's older than this.</summary>
    public void Trim(int keepDays, DateTimeOffset now)
    {
        var limit = Time(now.AddDays(-Math.Clamp(keepDays, 1, 3650)));
        Write(db => { foreach (var table in Tables) Run(db, $"DELETE FROM {table} WHERE at < $limit", ("limit", limit)); });
    }

    /// <summary>Deletes everything, and the space it took.</summary>
    public Task<bool> ClearAsync() => Queue(db => { foreach (var table in Tables.Reverse()) Run(db, $"DELETE FROM {table}"); Run(db, "VACUUM"); });

    /// <summary>Completes when everything written so far has been dealt with.</summary>
    public Task FlushAsync() => Queue(null);

    /// <returns>False when it failed.</returns>
    private Task<bool> Queue(Action<SqliteConnection>? work)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_work.Writer.TryWrite((work, done))) done.TrySetResult(false);
        return done.Task;
    }

    private void Write(Action<SqliteConnection> work) => _work.Writer.TryWrite((work, null)); // false after Dispose, which is fine

    private async Task WriteAllAsync()
    {
        await foreach (var (work, done) in _work.Reader.ReadAllAsync())
        {
            bool ok = false;
            try { work?.Invoke(_db ??= Open()); ok = true; }
            catch (Exception ex)
            {
                // Try the next one with a fresh connection.
                try { _db?.Dispose(); } catch (SqliteException) { }
                _db = null;
                if (!_told) { _told = true; try { _fault(ex); } catch (Exception) { } }
            }
            done?.TrySetResult(ok);
        }
        _db?.Dispose();
    }

    private SqliteConnection Open()
    {
        try { return OpenAndMigrate(); }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 11 or 26) // damaged, or not a database: start again, keeping the old one
        {
            File.Move(_path, _path + ".damaged", overwrite: true);
            return OpenAndMigrate();
        }
    }

    private SqliteConnection OpenAndMigrate()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _path, ForeignKeys = true, Pooling = false }.ToString());
        try
        {
            db.Open();
            using var read = db.CreateCommand();
            read.CommandText = "PRAGMA user_version";
            var version = Convert.ToInt32(read.ExecuteScalar(), CultureInfo.InvariantCulture);
            if (version > Migrations.Length) throw new InvalidOperationException("The history was made by a newer version of VoiceDash.");
            for (; version < Migrations.Length; version++)
            {
                using var step = db.BeginTransaction();
                Run(db, Migrations[version]);
                Run(db, $"PRAGMA user_version = {version + 1}");
                step.Commit();
            }
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    private static void Insert(SqliteConnection db, string table, params (string Name, object? Value)[] values) =>
        Run(db, $"INSERT INTO {table} ({string.Join(", ", values.Select(v => v.Name))}) VALUES ({string.Join(", ", values.Select(v => "$" + v.Name))})", values);

    private static void Run(SqliteConnection db, string sql, params (string Name, object? Value)[] values)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values) command.Parameters.AddWithValue("$" + name, value ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    private static string Time(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);

    /// <summary>Only VoiceDash's own short labels get in. Anything longer or stranger could be what somebody said.</summary>
    private static string Word(string label) =>
        label.Length is > 0 and <= 80 && label.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '+' or ' ' or '(' or ')') && label.Count(c => c == ' ') <= 3 ? label : "other";

    public void Dispose()
    {
        _work.Writer.TryComplete();
        _writer.Wait(TimeSpan.FromSeconds(3));
    }
}
