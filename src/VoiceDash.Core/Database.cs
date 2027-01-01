using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace VoiceDash.Core;

/// <summary>Where the database's key is kept.</summary>
public interface IDatabaseKey
{
    /// <summary>The key, or null when none was ever made. Throws when there is one that can't be read.</summary>
    byte[]? Load();
    /// <summary>Must be safely on disk when this returns.</summary>
    void Save(byte[] key);
    /// <summary>Moves the key aside, so that a new one can be made. The old one is kept.</summary>
    void SetAside(string suffix);
}

/// <summary>The database is there, but can't be opened with the key there is. Nothing was changed.</summary>
public sealed class DatabaseLockedException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>A newer VoiceDash changed the tables, and only such a one can read them. Nothing was changed.</summary>
public sealed class NewerDatabaseException() : Exception("The database was made by a newer version of VoiceDash.");

/// <summary>
/// VoiceDash's database, encrypted as a whole. All work happens in the background, one thing after the other, and a fault
/// never reaches the caller. When it can't be opened, nothing is stored and the files stay as they are, until the owner
/// chooses to start fresh. It's never opened without encryption, except to move an older one across.
/// </summary>
public sealed class Database : IDisposable
{
    private static readonly string[] Extras = ["-journal", "-wal", "-shm"];

    private readonly string _path;
    private readonly IDatabaseKey _key;
    private readonly IReadOnlyList<string> _tables;
    private readonly Action<Exception> _fault;
    private readonly Action<string>? _step;
    private readonly BlockingCollection<Action> _work = [];
    private readonly Thread _worker;
    private SqliteConnection? _db;
    private bool _told;

    /// <param name="tables">What makes the tables. Each entry moves the database one version on, so only ever add to the end.</param>
    /// <param name="fault">Told about the first problem of each run. VoiceDash goes on without the database.</param>
    /// <param name="step">For tests: told before each step of moving an older database, and may throw there.</param>
    public Database(string path, IDatabaseKey key, IReadOnlyList<string> tables, Action<Exception> fault, Action<string>? step = null)
    {
        _path = path;
        _key = key;
        _tables = tables;
        _fault = fault;
        _step = step;
        // A thread of its own, so that closing never has to wait for one of the shared ones to be free.
        _worker = new Thread(() => { foreach (var work in _work.GetConsumingEnumerable()) work(); _db?.Dispose(); }) { IsBackground = true, Name = "Database" };
        _worker.Start();
    }

    /// <summary>True when the database is there but can't be opened. Nothing is stored until <see cref="StartFreshAsync"/>.</summary>
    public bool Locked { get; private set; }

    /// <summary>Does this in the background, later.</summary>
    public void Write(Action<SqliteConnection> work) => _ = RunAsync(db => { work(db); return true; }, false);

    /// <returns>False when it failed.</returns>
    public Task<bool> WriteAsync(Action<SqliteConnection> work) => RunAsync(db => { work(db); return true; }, false);

    /// <summary>Reads something, or gives <paramref name="otherwise"/> when it can't.</summary>
    public Task<T> ReadAsync<T>(Func<SqliteConnection, T> read, T otherwise) => RunAsync(read, otherwise);

    /// <summary>Completes when everything asked for so far has been dealt with.</summary>
    public Task FlushAsync() => Queue(() => true, false);

    private Task<T> RunAsync<T>(Func<SqliteConnection, T> work, T otherwise) => Queue(() =>
    {
        if (Locked) return otherwise;
        try { return work(_db ??= Open()); }
        catch (Exception ex)
        {
            // Try the next one with a fresh connection.
            try { _db?.Dispose(); } catch (SqliteException) { }
            _db = null;
            if (ex is DatabaseLockedException) Locked = true;
            if (!_told) { _told = true; try { _fault(ex); } catch (Exception) { } }
            return otherwise;
        }
    }, otherwise);

    private Task<T> Queue<T>(Func<T> work, T otherwise)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        try { _work.Add(() => done.TrySetResult(work())); }
        catch (InvalidOperationException) { done.TrySetResult(otherwise); } // after Dispose
        return done.Task;
    }

    /// <summary>Puts a database that can't be opened aside, with its key, and begins an empty one.</summary>
    /// <returns>False when that failed.</returns>
    public Task<bool> StartFreshAsync() => Queue(() =>
    {
        try
        {
            _db?.Dispose();
            _db = null;
            var suffix = ".locked-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);
            foreach (var extra in Extras) if (File.Exists(_path + extra)) File.Move(_path + extra, _path + suffix + extra);
            if (File.Exists(_path)) File.Move(_path, _path + suffix);
            _key.SetAside(suffix);
            (Locked, _told) = (false, false);
            _db = Open();
            return true;
        }
        catch (Exception ex) { try { _fault(ex); } catch (Exception) { } return false; }
    }, false);

    // ---------- opening ----------

    private SqliteConnection Open()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        bool exists = File.Exists(_path) && new FileInfo(_path).Length > 0, plain = exists && IsPlain(_path);
        var key = Key(mayMake: !exists || plain);
        if (plain) MoveAcross(key);
        var db = Connect(_path, key);
        try { Migrate(db); return db; }
        catch { db.Dispose(); throw; }
    }

    private byte[] Key(bool mayMake)
    {
        byte[]? key;
        try { key = _key.Load(); }
        catch (Exception ex) { throw new DatabaseLockedException("The database's key can't be read.", ex); }
        if (key is { Length: 32 }) return key;
        if (key is not null || !mayMake) throw new DatabaseLockedException("The database's key is missing.");
        key = RandomNumberGenerator.GetBytes(32);
        _key.Save(key);
        // Only a key that can be read back may lock anything up.
        if (_key.Load() is not { } saved || !saved.AsSpan().SequenceEqual(key)) throw new IOException("The database's key wasn't saved.");
        return key;
    }

    private static SqliteConnection Connect(string path, byte[] key)
    {
        SQLitePCL.Batteries_V2.Init();
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        try
        {
            db.Open();
            Run(db, "PRAGMA cipher = 'chacha20'");
            // Straight to SQLite, so the key is in no SQL text that an error could show.
            if (SQLitePCL.raw.sqlite3_key(db.Handle, key) != 0) throw new DatabaseLockedException("The database's key wasn't accepted.");
            Run(db, "PRAGMA temp_store = MEMORY"); // temporary files wouldn't be encrypted
            try { Scalar(db, "SELECT count(*) FROM sqlite_master"); }
            // Damaged, or not a database, which is also what the wrong key looks like.
            catch (SqliteException ex) when (ex.SqliteErrorCode is 11 or 26) { throw new DatabaseLockedException("The database can't be read with this key.", ex); }
            Run(db, "PRAGMA secure_delete = ON; PRAGMA foreign_keys = ON");
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    private void Migrate(SqliteConnection db)
    {
        var version = Version(db, "main");
        for (; version < _tables.Count; version++)
        {
            using var step = db.BeginTransaction();
            Run(db, _tables[version]);
            Run(db, $"PRAGMA user_version = {version + 1}");
            step.Commit();
        }
    }

    private int Version(SqliteConnection db, string schema)
    {
        var version = Convert.ToInt32(Scalar(db, $"PRAGMA {schema}.user_version"), CultureInfo.InvariantCulture);
        return version <= _tables.Count ? version : throw new NewerDatabaseException();
    }

    // ---------- from before it was encrypted ----------

    private static bool IsPlain(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var head = new byte[16];
        return file.ReadAtLeast(head, 16, throwOnEndOfStream: false) == 16 && head.AsSpan().SequenceEqual("SQLite format 3\0"u8);
    }

    /// <summary>
    /// Makes an encrypted copy beside the readable database, checks it, and puts it in its place in one step. Until that step
    /// the old one is whole, so an interruption anywhere only means starting over.
    /// </summary>
    private void MoveAcross(byte[] key)
    {
        var copy = _path + ".new";
        _step?.Invoke("clean");
        foreach (var file in Extras.Select(e => copy + e).Append(copy)) File.Delete(file);
        _step?.Invoke("copy");
        using (var db = Connect(copy, key))
        {
            using (var attach = db.CreateCommand())
            {
                attach.CommandText = "ATTACH $path AS old KEY ''";
                attach.Parameters.AddWithValue("$path", _path);
                attach.ExecuteNonQuery();
            }
            Scalar(db, "PRAGMA old.journal_mode = DELETE"); // takes in what's still in a log beside it
            var version = Version(db, "old");
            Run(db, "PRAGMA foreign_keys = OFF");
            var tables = new List<string>();
            using (var all = db.BeginTransaction())
            {
                var parts = new List<(string Type, string Name, string Sql)>();
                using (var read = db.CreateCommand())
                {
                    read.CommandText = "SELECT type, name, sql FROM old.sqlite_master WHERE sql IS NOT NULL AND name NOT LIKE 'sqlite_%' ORDER BY type = 'table' DESC";
                    using var rows = read.ExecuteReader();
                    while (rows.Read()) parts.Add((rows.GetString(0), rows.GetString(1), rows.GetString(2)));
                }
                foreach (var (type, name, sql) in parts)
                {
                    Run(db, sql);
                    if (type != "table") continue;
                    var quoted = "\"" + name.Replace("\"", "\"\"") + "\"";
                    Run(db, $"INSERT INTO main.{quoted} SELECT * FROM old.{quoted}");
                    tables.Add(quoted);
                }
                Run(db, $"PRAGMA main.user_version = {version}");
                _step?.Invoke("commit");
                all.Commit();
            }
            _step?.Invoke("check");
            foreach (var table in tables)
                if (!Equals(Scalar(db, $"SELECT count(*) FROM main.{table}"), Scalar(db, $"SELECT count(*) FROM old.{table}")))
                    throw new InvalidDataException("The encrypted copy of the database isn't complete.");
            if (Scalar(db, "PRAGMA main.integrity_check") is not "ok") throw new InvalidDataException("The encrypted copy of the database is damaged.");
            Run(db, "DETACH old");
        }
        using (Connect(copy, key)) { } // opens again with the key that was saved
        _step?.Invoke("swap");
        foreach (var extra in Extras) File.Delete(_path + extra); // empty now, and must not be taken for the new one's
        File.Move(copy, _path, overwrite: true);
        _step?.Invoke("done");
    }

    // ---------- SQL ----------

    public static void Run(SqliteConnection db, string sql, params (string Name, object? Value)[] values)
    {
        using var command = Command(db, sql, values);
        command.ExecuteNonQuery();
    }

    public static object? Scalar(SqliteConnection db, string sql, params (string Name, object? Value)[] values)
    {
        using var command = Command(db, sql, values);
        return command.ExecuteScalar();
    }

    public static List<T> Rows<T>(SqliteConnection db, string sql, Func<SqliteDataReader, T> row, params (string Name, object? Value)[] values)
    {
        using var command = Command(db, sql, values);
        using var reader = command.ExecuteReader();
        var all = new List<T>();
        while (reader.Read()) all.Add(row(reader));
        return all;
    }

    public static void Insert(SqliteConnection db, string table, params (string Name, object? Value)[] values) =>
        Run(db, $"INSERT INTO {table} ({string.Join(", ", values.Select(v => v.Name))}) VALUES ({string.Join(", ", values.Select(v => "$" + v.Name))})", values);

    private static SqliteCommand Command(SqliteConnection db, string sql, (string Name, object? Value)[] values)
    {
        var command = db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values) command.Parameters.AddWithValue("$" + name, value ?? DBNull.Value);
        return command;
    }

    public static string Time(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);

    public static DateTimeOffset Moment(string time) =>
        DateTimeOffset.ParseExact(time, "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    public void Dispose()
    {
        _work.CompleteAdding();
        _worker.Join(TimeSpan.FromSeconds(10)); // the last writes; on a busy disk they can take a while
    }
}
