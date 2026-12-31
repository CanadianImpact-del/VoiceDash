using static VoiceDash.Core.Database;

namespace VoiceDash.Core;

/// <summary>Work VoiceDash does in the background.</summary>
public enum JobKind { Download, Update, FeatureBuild }

/// <summary>
/// What VoiceDash did, in the encrypted database on this PC: when, from where, what kind, how it went and how long it took.
/// Never what was said, typed or read. Writing happens in the background, and a fault only means that some lines are
/// missing: nothing here may stop VoiceDash from working.
/// </summary>
public sealed class History
{
    public const int DefaultDays = 90;

    internal const string Tables1 =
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
        """;

    internal const string Tables3 =
        """
        CREATE TABLE skill_run (id INTEGER PRIMARY KEY, at TEXT NOT NULL, skill TEXT NOT NULL, planned INTEGER NOT NULL, model TEXT, outcome TEXT NOT NULL,
            calls INTEGER NOT NULL, ms INTEGER NOT NULL);
        CREATE INDEX skill_run_at ON skill_run(at);
        """;

    private static readonly string[] Tables = ["event", "route", "tool_call", "approval", "job", "skill_run"];

    private readonly Database _db;

    public History(Database db, int keepDays)
    {
        _db = db;
        Trim(keepDays, DateTimeOffset.Now);
    }

    private void Write(Action<Microsoft.Data.Sqlite.SqliteConnection> work) => _db.Write(work);

    /// <summary>The number of the last <see cref="Event"/>: what's being dealt with now. Null before the first one.</summary>
    public long? Current { get; private set; }

    /// <summary>One thing the user said or typed, or VoiceDash started. The number ties the other lines to it.</summary>
    public long Event(CommandSource source, string kind)
    {
        // The id is chosen here rather than by the database, so the caller needn't wait for it.
        var id = Interlocked.Increment(ref _lastId);
        var at = DateTimeOffset.Now;
        Write(db => Insert(db, "event", ("id", id), ("at", Time(at)), ("source", source.ToString()), ("kind", Word(kind))));
        Current = id;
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

    /// <param name="eventId">What started it. Null when nobody asked for it, as for a download at the start.</param>
    public void Job(long? eventId, JobKind kind, bool ok, TimeSpan? took = null)
    {
        var at = Time(DateTimeOffset.Now);
        Write(db => Insert(db, "job", ("event_id", eventId), ("at", at), ("kind", kind.ToString()), ("outcome", ok ? "ok" : "failed"), ("ms", took is { } t ? (long)t.TotalMilliseconds : null)));
    }

    public void SkillRun(string skill, bool planned, SkillResult result)
    {
        var at = Time(DateTimeOffset.Now);
        Write(db => Insert(db, "skill_run", ("at", at), ("skill", skill), ("planned", planned ? 1 : 0), ("model", result.Model), ("outcome", result.Outcome.ToString()),
            ("calls", result.Calls), ("ms", (long)result.Took.TotalMilliseconds)));
    }

    /// <summary>How much of what since then. Only VoiceDash's own labels, and numbers.</summary>
    public Task<HistoryCounts?> CountsAsync(DateTimeOffset since, string period) => _db.ReadAsync<HistoryCounts?>(db =>
    {
        var from = ("since", (object?)Time(since));
        int Count(string sql) => Convert.ToInt32(Scalar(db, sql, from), System.Globalization.CultureInfo.InvariantCulture);
        Dictionary<string, int> Groups(string sql) => Rows(db, sql, r => (r.GetString(0), r.GetInt32(1)), from).ToDictionary(g => g.Item1, g => g.Item2);
        return new HistoryCounts(period, Count("SELECT count(*) FROM event WHERE at >= $since"), Count("SELECT count(*) FROM event WHERE at >= $since AND source = 'Voice'"),
            Groups("SELECT route, count(*) FROM route WHERE at >= $since GROUP BY route"), Groups("SELECT tool, count(*) FROM tool_call WHERE at >= $since GROUP BY tool ORDER BY 2 DESC LIMIT 12"),
            Count("SELECT count(*) FROM tool_call WHERE at >= $since AND outcome <> 'ok'"), Count("SELECT count(*) FROM approval WHERE at >= $since AND outcome IN ('Approved', 'Yes')"),
            Count("SELECT count(*) FROM approval WHERE at >= $since AND outcome NOT IN ('Approved', 'Yes')"));
    }, null);

    /// <summary>When each skill last ran, and how that went.</summary>
    public Task<Dictionary<string, (DateTimeOffset At, string Outcome)>> LastRunsAsync() => _db.ReadAsync(db =>
        Rows(db, "SELECT skill, max(at), outcome FROM skill_run GROUP BY skill", r => (Skill: r.GetString(0), At: Moment(r.GetString(1)), Outcome: r.GetString(2)))
            .ToDictionary(r => r.Skill, r => (r.At, r.Outcome)), []);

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
    public Task<bool> ClearAsync() => _db.WriteAsync(db => { foreach (var table in Tables.Reverse()) Run(db, $"DELETE FROM {table}"); Run(db, "DELETE FROM memory_text"); Run(db, "DELETE FROM memory_file"); Conversations.Clear(db); });

    /// <summary>Completes when everything written so far has been dealt with.</summary>
    public Task FlushAsync() => _db.FlushAsync();

    /// <summary>Only VoiceDash's own short labels get in. Anything longer or stranger could be what somebody said.</summary>
    private static string Word(string label) =>
        label.Length is > 0 and <= 80 && label.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '+' or ' ' or '(' or ')') && label.Count(c => c == ' ') <= 3 ? label : "other";
}
