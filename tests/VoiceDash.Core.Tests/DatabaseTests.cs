using System.Text;
using Microsoft.Data.Sqlite;
using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

internal sealed class MemoryKey : IDatabaseKey
{
    public byte[]? Value;
    public Exception? Fault;
    public byte[]? Load() => Fault is null ? Value : throw Fault;
    public void Save(byte[] key) => Value = [.. key];
    public void SetAside(string suffix) => (Value, Fault) = (null, null);
}

public sealed class DatabaseTests : IDisposable
{
    private const string Marker = "zebramarker";
    private readonly string _folder = Directory.CreateTempSubdirectory("vd-database").FullName;
    private readonly MemoryKey _key = new();
    private readonly List<Exception> _faults = [];
    private string Db => Path.Combine(_folder, "history.db");

    public void Dispose() => TempFiles.DeleteFolder(_folder);

    private Database Open(Action<string>? step = null) => new(Db, _key, DatabaseTables.All, _faults.Add, step);

    private static byte[] Raw(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var bytes = new byte[stream.Length];
        // SQLite holds locks on a few bytes of this one, which can't be read then. It only has page numbers.
        int locked = file.EndsWith("-shm", StringComparison.Ordinal) ? 136 : 0;
        stream.Position = locked;
        stream.ReadExactly(bytes.AsSpan(locked));
        return bytes;
    }

    private void NothingReadable()
    {
        foreach (var file in Directory.EnumerateFiles(_folder))
        {
            var text = Encoding.Latin1.GetString(Raw(file));
            Assert.False(text.Contains(Marker, StringComparison.OrdinalIgnoreCase) || text.Contains("CREATE TABLE") || text.StartsWith("SQLite format"), Path.GetFileName(file));
        }
    }

    [Theory]
    [InlineData("DELETE", "-journal")]
    [InlineData("WAL", "-wal")]
    public async Task Words_cant_be_found_in_the_files_even_while_writing(string mode, string beside)
    {
        using (var db = Open())
        {
            await db.WriteAsync(c =>
            {
                Database.Scalar(c, "PRAGMA journal_mode = " + mode);
                Database.Run(c, "CREATE VIRTUAL TABLE words USING fts5(t)");
                Database.Run(c, "INSERT INTO words VALUES ($t)", ("t", Marker + " walks home"));
            });
            Assert.True(await db.WriteAsync(c =>
            {
                Database.Run(c, "PRAGMA cache_size = 2"); // so that pages have to go to disk before the end
                using var all = c.BeginTransaction();
                for (int i = 0; i < 400; i++) Database.Run(c, "INSERT INTO words VALUES ($t)", ("t", $"{Marker} number {i} " + new string('x', 300)));
                Assert.True(File.Exists(Db + beside));
                NothingReadable();
                all.Commit();
            }));
            Assert.Equal(401L, await db.ReadAsync(c => Database.Scalar(c, "SELECT count(*) FROM words WHERE words MATCH $w", ("w", Marker)), null));
            Assert.Equal("2", await db.ReadAsync(c => Database.Scalar(c, "PRAGMA temp_store")!.ToString(), null)); // in memory
            NothingReadable();
        }
        Assert.Empty(_faults);
        NothingReadable();
    }

    [Fact]
    public async Task Closes_even_when_every_shared_thread_is_busy()
    {
        var folder = Directory.CreateTempSubdirectory("vd-busy").FullName;
        using var release = new ManualResetEventSlim();
        var busy = Enumerable.Range(0, 200).Select(_ => Task.Run(release.Wait)).ToArray();
        try
        {
            var path = Path.Combine(folder, "a.db");
            var db = new Database(path, new MemoryKey(), DatabaseTables.All, _ => { });
            db.Write(c => Database.Run(c, "CREATE TABLE t (a)"));
            db.Dispose();
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } // written, and let go of
        }
        finally { release.Set(); await Task.WhenAll(busy); }
        TempFiles.DeleteFolder(folder);
    }

    [Fact]
    public void Only_one_SQLite_is_there() =>
        Assert.Empty(Directory.EnumerateFiles(AppContext.BaseDirectory, "*e_sqlite3*", SearchOption.AllDirectories));

    public enum Trouble { WrongKey, NoKey, UnreadableKey, ShortKey, Damaged }

    [Theory]
    [InlineData(Trouble.WrongKey)]
    [InlineData(Trouble.NoKey)]
    [InlineData(Trouble.UnreadableKey)]
    [InlineData(Trouble.ShortKey)]
    [InlineData(Trouble.Damaged)]
    public async Task What_cant_be_opened_is_kept_and_nothing_is_stored_until_the_owner_starts_fresh(Trouble trouble)
    {
        using (var db = Open()) await db.WriteAsync(c => Database.Run(c, "CREATE TABLE t (x)"));
        var key = _key.Value;
        if (trouble == Trouble.WrongKey) _key.Value = new byte[32];
        if (trouble == Trouble.NoKey) _key.Value = null;
        if (trouble == Trouble.ShortKey) _key.Value = new byte[5];
        if (trouble == Trouble.UnreadableKey) _key.Fault = new System.Security.Cryptography.CryptographicException("not yours");
        if (trouble == Trouble.Damaged) File.WriteAllBytes(Db, Encoding.ASCII.GetBytes(new string('x', 5000)));
        var before = Raw(Db);

        using var again = Open();
        Assert.False(await again.WriteAsync(c => Database.Run(c, "CREATE TABLE y (x)")));
        Assert.Equal("nothing", await again.ReadAsync(_ => "something", "nothing"));
        Assert.True(again.Locked);
        Assert.IsType<DatabaseLockedException>(Assert.Single(_faults));
        Assert.Equal(before, Raw(Db));
        Assert.Equal([Db], Directory.EnumerateFiles(_folder)); // and no other database was begun

        Assert.True(await again.StartFreshAsync());
        Assert.True(await again.WriteAsync(c => Database.Run(c, "CREATE TABLE y (x)")));
        Assert.False(again.Locked);
        Assert.Equal(before, Raw(Assert.Single(Directory.EnumerateFiles(_folder, "*.locked-*"))));
        Assert.NotEqual(key, _key.Value);
    }

    [Fact]
    public async Task A_key_that_doesnt_reach_the_disk_isnt_used()
    {
        using var db = new Database(Db, new ForgetfulKey(), DatabaseTables.All, _faults.Add);
        Assert.False(await db.WriteAsync(_ => { }));
        Assert.False(File.Exists(Db));
        Assert.DoesNotContain(_faults, f => f.ToString().Contains(Convert.ToHexString(ForgetfulKey.Last!), StringComparison.OrdinalIgnoreCase));
    }

    private sealed class ForgetfulKey : IDatabaseKey
    {
        public static byte[]? Last;
        public byte[]? Load() => null;
        public void Save(byte[] key) => Last = key;
        public void SetAside(string suffix) { }
    }

    // ---------- moving a readable database across ----------

    /// <summary>As version 1 of the hardened VoiceDash wrote it.</summary>
    private void MakePlain(bool withLog = false)
    {
        var db = new SqliteConnection($"Data Source={Db};Pooling=False");
        db.Open();
        if (withLog) Database.Scalar(db, "PRAGMA journal_mode = WAL");
        Database.Run(db, History.Tables1 + "PRAGMA user_version = 1");
        for (int i = 1; i <= 50; i++)
        {
            Database.Insert(db, "event", ("id", i), ("at", "2026-12-27"), ("source", "Voice"), ("kind", Marker));
            Database.Insert(db, "route", ("event_id", i), ("at", "2026-12-27"), ("route", "parser"), ("outcome", "ok"), ("ms", i));
        }
        if (withLog)
        {
            // As after a crash: the last lines are only in the log.
            foreach (var file in new[] { Db, Db + "-wal" }) File.WriteAllBytes(file + ".kept", Raw(file));
            db.Dispose();
            foreach (var file in new[] { Db, Db + "-wal" }) File.Move(file + ".kept", file, overwrite: true);
        }
        else db.Dispose();
    }

    private static string Count(SqliteConnection c) =>
        $"{Database.Scalar(c, "SELECT count(*) FROM event WHERE kind = $k", ("k", Marker))} {Database.Scalar(c, "SELECT sum(ms) FROM route")} {Database.Scalar(c, "PRAGMA integrity_check")}";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_readable_database_becomes_an_encrypted_one(bool withLog)
    {
        MakePlain(withLog);
        using (var db = Open()) Assert.Equal("50 1275 ok", await db.ReadAsync(Count, ""));
        Assert.Empty(_faults);
        Assert.Equal([Db], Directory.EnumerateFiles(_folder));
        NothingReadable();
    }

    [Theory]
    [InlineData("clean")]
    [InlineData("copy")]
    [InlineData("commit")]
    [InlineData("check")]
    [InlineData("swap")]
    [InlineData("done")]
    public async Task Moving_survives_an_interruption_at_every_step(string at)
    {
        MakePlain(withLog: true);
        // Nothing else is tried in this run, as when the PC loses power there.
        using (var db = Open(step => { if (step == at) throw new OperationCanceledException(step); })) await db.WriteAsync(_ => { });
        Assert.IsType<OperationCanceledException>(Assert.Single(_faults));
        using (var db = Open()) Assert.Equal("50 1275 ok", await db.ReadAsync(Count, ""));
        Assert.Equal([Db], Directory.EnumerateFiles(_folder));
        NothingReadable();
    }

    [Fact]
    public async Task A_half_written_copy_is_thrown_away()
    {
        MakePlain();
        File.WriteAllText(Db + ".new", "half a copy");
        File.WriteAllText(Db + ".new-journal", "and its journal");
        using (var db = Open()) Assert.Equal("50 1275 ok", await db.ReadAsync(Count, ""));
        Assert.Equal([Db], Directory.EnumerateFiles(_folder));
    }

    [Fact]
    public async Task A_readable_database_isnt_moved_when_its_key_cant_be_read()
    {
        MakePlain();
        _key.Fault = new System.Security.Cryptography.CryptographicException("not yours");
        var before = Raw(Db);
        using var db = Open();
        Assert.False(await db.WriteAsync(_ => { }));
        Assert.True(db.Locked);
        Assert.Equal(before, Raw(Db));
    }
}
