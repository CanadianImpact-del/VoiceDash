using System.Text.Json;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>
/// Counts Claude tokens two ways: the ones VoiceDash itself uses (kept in token-usage.json), and the ones every
/// Claude Code session on the PC has used (read from Claude Code's history files in %USERPROFILE%\.claude\projects, plus
/// VoiceDash's own conversations, which are in no file).
/// </summary>
public sealed class TokenCounter
{
    private static readonly TimeSpan ScanEvery = TimeSpan.FromMinutes(1);
    private static string StorePath => Path.Combine(AppPaths.Folder, "token-usage.json");
    private static string ProjectsFolder => // a test never reads the owner's
        Path.Combine(AppPaths.Override ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");

    private sealed class Stored
    {
        public string Day { get; set; } = "";
        public long Today { get; set; }
        public long AllTime { get; set; }
        /// <summary>The part that went through Claude Code without being saved, so that no history file has it.</summary>
        public long UnsavedToday { get; set; }
        public long UnsavedAllTime { get; set; }
    }

    // One history file's totals, kept until the file changes. Seen ids keep a reply that is split across files counted once.
    private sealed record FileScan(string Path, long Length, DateTime Written, long AllTime, Dictionary<DateTime, long> ByDay, HashSet<string> Ids);

    private readonly object _lock = new();
    private readonly Stored _own;
    private readonly Dictionary<string, FileScan> _files = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _lastScan = DateTime.MinValue;
    private int _scanning;

    public TokenCounter() => _own = Load();

    /// <summary>VoiceDash's own tokens, today and in all.</summary>
    public TokenTotals Own
    {
        get { lock (_lock) { RollDay(); return new TokenTotals(_own.Today, _own.AllTime); } }
    }

    /// <summary>Every Claude Code session on the PC, from the last scan (null before the first one finishes).</summary>
    public TokenTotals? AllSessions
    {
        get { lock (_lock) { RollDay(); return _scanned is { } s ? new TokenTotals(s.Today + _own.UnsavedToday, s.AllTime + _own.UnsavedAllTime) : null; } }
    }

    private TokenTotals? _scanned;

    public event Action? Changed;

    /// <param name="unsaved">They went through Claude Code, in a conversation that isn't saved.</param>
    public void Add(long tokens, bool unsaved = false)
    {
        if (tokens <= 0) return;
        lock (_lock)
        {
            RollDay();
            _own.Today += tokens;
            _own.AllTime += tokens;
            if (unsaved) { _own.UnsavedToday += tokens; _own.UnsavedAllTime += tokens; }
            Save();
        }
        Changed?.Invoke();
    }

    /// <summary>Keeps the count of history files that were just deleted.</summary>
    public void KeepCountOf(TokenTotals deleted)
    {
        lock (_lock)
        {
            RollDay();
            _own.UnsavedToday += deleted.Today;
            _own.UnsavedAllTime += deleted.AllTime;
            Save();
        }
    }

    /// <summary>What these history files hold together.</summary>
    public static TokenTotals Count(IEnumerable<string> files) => TokenUsage.Sum(files.SelectMany(SafeLines), DateTime.Now, new HashSet<string>(StringComparer.Ordinal));

    /// <summary>Rescans the history files in the background, at most once a minute unless forced.</summary>
    public Task ScanAsync(bool force = false)
    {
        if (!force && DateTime.UtcNow - _lastScan < ScanEvery) return Task.CompletedTask;
        if (Interlocked.Exchange(ref _scanning, 1) == 1) return Task.CompletedTask;
        _lastScan = DateTime.UtcNow;
        return Task.Run(() =>
        {
            try
            {
                var found = Scan(DateTime.Now);
                lock (_lock) _scanned = found;
                Changed?.Invoke();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppPaths.LogError("Counting Claude Code tokens", ex);
            }
            finally { Interlocked.Exchange(ref _scanning, 0); }
        });
    }

    private TokenTotals Scan(DateTime now)
    {
        if (!Directory.Exists(ProjectsFolder)) return TokenTotals.Zero;
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(ProjectsFolder, "*.jsonl", SearchOption.AllDirectories))
        {
            present.Add(path);
            FileInfo info;
            try { info = new FileInfo(path); } catch (IOException) { continue; }
            if (_files.TryGetValue(path, out var old) && old.Length == info.Length && old.Written == info.LastWriteTimeUtc) continue;
            _files[path] = ReadFile(path, info.Length, info.LastWriteTimeUtc);
        }
        foreach (var gone in _files.Keys.Where(k => !present.Contains(k)).ToList()) _files.Remove(gone);

        // A reply can appear in more than one file (a resumed session copies earlier lines): count each id once.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        long today = 0, all = 0;
        foreach (var scan in _files.Values)
        {
            if (!scan.Ids.Overlaps(seen))
            {
                seen.UnionWith(scan.Ids);
                all += scan.AllTime;
                today += scan.ByDay.GetValueOrDefault(now.Date);
            }
            else
            {
                // Rare: some of its replies were already counted. Count the rest from the file again.
                var part = TokenUsage.Sum(SafeLines(scan.Path), now, seen);
                all += part.AllTime;
                today += part.Today;
            }
        }
        return new TokenTotals(today, all);
    }

    private static FileScan ReadFile(string path, long length, DateTime written)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var byDay = new Dictionary<DateTime, long>();
        long all = 0;
        foreach (var line in SafeLines(path))
        {
            if (TokenUsage.ParseTranscriptLine(line) is not { } u || !ids.Add(u.MessageId)) continue;
            all += u.Tokens;
            if (u.Time is { } t) byDay[t.LocalDateTime.Date] = byDay.GetValueOrDefault(t.LocalDateTime.Date) + u.Tokens;
        }
        return new FileScan(path, length, written, all, byDay, ids);
    }

    // Claude Code may be writing the file: open it shared, and stop quietly if it can't be read.
    private static IEnumerable<string> SafeLines(string path)
    {
        StreamReader reader;
        try { reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { yield break; }
        using (reader)
        {
            while (true)
            {
                string? line;
                try { line = reader.ReadLine(); }
                catch (IOException) { yield break; }
                if (line is null) yield break;
                yield return line;
            }
        }
    }

    private void RollDay()
    {
        var today = DateTime.Now.ToString("yyyy-MM-dd");
        if (_own.Day == today) return;
        _own.Day = today;
        _own.Today = 0;
        _own.UnsavedToday = 0;
    }

    private static Stored Load()
    {
        try
        {
            if (File.Exists(StorePath) && JsonSerializer.Deserialize<Stored>(File.ReadAllText(StorePath)) is { } s) return s;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            AppPaths.LogError("Reading token-usage.json", ex);
        }
        return new Stored { Day = DateTime.Now.ToString("yyyy-MM-dd") };
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Folder);
            var temp = StorePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_own));
            File.Move(temp, StorePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppPaths.LogError("Saving token-usage.json", ex);
        }
    }
}
