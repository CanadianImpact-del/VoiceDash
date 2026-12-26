using System.Text.Json;

namespace VoiceDash.Core;

public enum LoadStatus { Ok, Missing, Corrupt }

public sealed record LoadResult(IReadOnlyList<AppEntry> Apps, LoadStatus Status, int SkippedEntries = 0, string? BackupPath = null);

public sealed record AliasConflict(string Phrase, IReadOnlyList<AppEntry> Apps);

/// <summary>Reads and writes apps.json. A broken file is set aside, never lost, and never crashes startup.</summary>
public sealed class AppConfigStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly string _filePath;
    private readonly Func<DateTimeOffset> _clock;

    public AppConfigStore(string filePath, Func<DateTimeOffset>? clock = null)
    {
        if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("A file path is required.", nameof(filePath));
        _filePath = filePath;
        _clock = clock ?? (() => DateTimeOffset.Now);
    }

    public LoadResult Load()
    {
        if (!File.Exists(_filePath)) return new LoadResult([], LoadStatus.Missing);

        var json = File.ReadAllText(_filePath);
        if (string.IsNullOrWhiteSpace(json)) return new LoadResult([], LoadStatus.Ok);

        List<AppEntry?>? raw;
        try
        {
            raw = JsonSerializer.Deserialize<List<AppEntry?>>(json, Options);
        }
        catch (JsonException)
        {
            var backup = $"{_filePath}.corrupt-{_clock():yyyyMMdd-HHmmss}.json";
            File.Move(_filePath, backup, overwrite: true);
            return new LoadResult([], LoadStatus.Corrupt, BackupPath: backup);
        }

        raw ??= [];
        var valid = raw
            .Where(a => a is not null && !string.IsNullOrWhiteSpace(a.Name) && !string.IsNullOrWhiteSpace(a.Path))
            .Select(a => a!)
            .ToList();
        return new LoadResult(valid, LoadStatus.Ok, raw.Count - valid.Count);
    }

    public void Save(IEnumerable<AppEntry> apps)
    {
        ArgumentNullException.ThrowIfNull(apps);
        var dir = Path.GetDirectoryName(Path.GetFullPath(_filePath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        // Write to a temp file then swap, so a crash mid-save can't leave a half-written config.
        var temp = _filePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(apps.ToList(), Options));
        File.Move(temp, _filePath, overwrite: true);
    }

    /// <summary>Phrases that would launch more than one app.</summary>
    public static IReadOnlyList<AliasConflict> FindConflicts(IEnumerable<AppEntry> apps) => apps
        .SelectMany(a => a.SpokenNames().Select(n => (Phrase: TextNormalizer.Compact(n), App: a)))
        .Where(x => x.Phrase.Length > 0)
        .GroupBy(x => x.Phrase)
        .Select(g => new AliasConflict(g.Key, g.Select(x => x.App).Distinct().ToList()))
        .Where(c => c.Apps.Count > 1)
        .ToList();
}
