using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public sealed class AppConfigStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "VoiceDashTests", Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "apps.json");
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 26, 9, 30, 0, TimeSpan.Zero);

    public AppConfigStoreTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { TempFiles.DeleteFolder(_dir); }

    private AppConfigStore Store() => new(FilePath, () => FixedNow);

    [Fact]
    public void Missing_file_is_an_empty_list_not_an_error()
    {
        var result = Store().Load();
        Assert.Equal(LoadStatus.Missing, result.Status);
        Assert.Empty(result.Apps);
    }

    [Fact]
    public void Empty_content_loads_as_empty() => Each(["", "null"], content =>
    {
        File.WriteAllText(FilePath, content);
        var result = Store().Load();
        Assert.Equal(LoadStatus.Ok, result.Status);
        Assert.Empty(result.Apps);
    });

    [Fact]
    public void Corrupt_file_is_backed_up_and_startup_continues() => Each(
    [
        "{ not json", "[{\"name\": \"Spotify\",",
        "{\"name\": \"Spotify\"}" // object instead of a list
    ], content =>
    {
        File.WriteAllText(FilePath, content);
        var result = Store().Load();

        Assert.Equal(LoadStatus.Corrupt, result.Status);
        Assert.Empty(result.Apps);
        Assert.NotNull(result.BackupPath);
        Assert.True(File.Exists(result.BackupPath));
        Assert.Equal(content, File.ReadAllText(result.BackupPath!));
        Assert.False(File.Exists(FilePath));
    });

    [Fact]
    public void Save_then_load_round_trips_unicode_spaces_and_aliases()
    {
        var apps = new List<AppEntry>
        {
            new("Café Player", @"C:\Program Files (x86)\Café\play.exe", ["musique", "café"], "--fullscreen"),
            new("Notepad++", @"C:\notepad++.exe"),
        };
        Store().Save(apps);
        var loaded = Store().Load().Apps;

        Assert.Equal(2, loaded.Count);
        Assert.Equal(apps[0].Path, loaded[0].Path);
        Assert.Equal(apps[0].Aliases, loaded[0].Aliases);
        Assert.Equal("--fullscreen", loaded[0].Arguments);
    }

    [Fact]
    public void Save_creates_missing_folders_and_leaves_no_temp_file()
    {
        var nested = Path.Combine(_dir, "a", "b", "apps.json");
        new AppConfigStore(nested).Save([new AppEntry("Steam", "steam.exe")]);
        Assert.True(File.Exists(nested));
        Assert.False(File.Exists(nested + ".tmp"));
    }
}
