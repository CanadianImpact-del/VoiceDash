using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public sealed class AppConfigStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "VoiceDashTests", Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "apps.json");
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 26, 9, 30, 0, TimeSpan.Zero);

    public AppConfigStoreTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }

    private AppConfigStore Store() => new(FilePath, () => FixedNow);

    [Fact]
    public void Missing_file_is_an_empty_list_not_an_error()
    {
        var result = Store().Load();
        Assert.Equal(LoadStatus.Missing, result.Status);
        Assert.Empty(result.Apps);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \r\n")]
    [InlineData("null")]
    [InlineData("[]")]
    public void Empty_content_loads_as_empty(string content)
    {
        File.WriteAllText(FilePath, content);
        var result = Store().Load();
        Assert.Equal(LoadStatus.Ok, result.Status);
        Assert.Empty(result.Apps);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[{\"name\": \"Spotify\",")]
    [InlineData("{\"name\": \"Spotify\"}")] // object instead of a list
    public void Corrupt_file_is_backed_up_and_startup_continues(string content)
    {
        File.WriteAllText(FilePath, content);
        var result = Store().Load();

        Assert.Equal(LoadStatus.Corrupt, result.Status);
        Assert.Empty(result.Apps);
        Assert.NotNull(result.BackupPath);
        Assert.True(File.Exists(result.BackupPath));
        Assert.Equal(content, File.ReadAllText(result.BackupPath!));
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void Entries_without_name_or_path_are_skipped()
    {
        File.WriteAllText(FilePath, """
            [
              { "name": "Spotify", "path": "spotify.exe" },
              { "name": "", "path": "x.exe" },
              { "name": "No path" },
              null
            ]
            """);
        var result = Store().Load();
        Assert.Single(result.Apps);
        Assert.Equal(3, result.SkippedEntries);
    }

    [Fact]
    public void Hand_edited_file_with_comments_and_trailing_commas_loads()
    {
        File.WriteAllText(FilePath, """
            [
              // my music app
              { "Name": "Spotify", "PATH": "spotify.exe", },
            ]
            """);
        Assert.Single(Store().Load().Apps);
    }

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

    [Fact]
    public void Save_overwrites_an_existing_file()
    {
        Store().Save([new AppEntry("A", "a.exe"), new AppEntry("B", "b.exe")]);
        Store().Save([new AppEntry("C", "c.exe")]);
        var apps = Store().Load().Apps;
        Assert.Equal("C", Assert.Single(apps).Name);
    }

    [Fact]
    public void Conflicting_phrases_are_reported()
    {
        var conflicts = AppConfigStore.FindConflicts([
            new AppEntry("Spotify", "a.exe", ["music"]),
            new AppEntry("iTunes", "b.exe", ["Music"]),
            new AppEntry("VS Code", "c.exe"),
            new AppEntry("VSCode Insiders", "d.exe", ["vs code"]),
            new AppEntry("Steam", "e.exe"),
        ]);
        Assert.Equal(2, conflicts.Count);
        Assert.Contains(conflicts, c => c.Phrase == "music");
        Assert.Contains(conflicts, c => c.Phrase == "vscode");
    }

    [Fact]
    public void An_app_repeating_its_own_name_as_alias_is_not_a_conflict() =>
        Assert.Empty(AppConfigStore.FindConflicts([new AppEntry("Steam", "s.exe", ["steam", "STEAM"])]));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Blank_path_is_rejected(string path) =>
        Assert.Throws<ArgumentException>(() => new AppConfigStore(path));
}
