using System.Security.Cryptography;
using System.Text.Json;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Tests;

public class StorageTests
{
    [Fact]
    public void The_database_key_is_kept_encrypted_and_never_replaced_by_accident()
    {
        TestData.Clear();
        var store = new DatabaseKey(AppPaths.HistoryKey);
        Assert.Null(store.Load());
        var key = RandomNumberGenerator.GetBytes(32);
        store.Save(key);
        Assert.Equal(key, store.Load());
        Assert.Equal(-1, File.ReadAllBytes(AppPaths.HistoryKey).AsSpan().IndexOf(key));
        Assert.Throws<IOException>(() => store.Save(new byte[32]));
        Assert.Equal(key, store.Load());
        File.WriteAllText(AppPaths.HistoryKey, "from another account");
        Assert.ThrowsAny<CryptographicException>(() => store.Load());
        store.SetAside(".old");
        Assert.Null(store.Load());
        TestData.Clear();
    }

    [Fact]
    public void A_history_that_cant_be_opened_is_explained_and_everything_else_works() => Rig.Run(async rig =>
    {
        await rig.Until(() => rig.Texts.Contains(CommandCenter.DatabaseLockedText + " You can start a new one in Settings, under Privacy."), "saying so");
        Assert.True(rig.Center.DatabaseLocked);
        await rig.Say("Dwayne, what time is it");
        Assert.Contains(rig.Speaker.Said, s => s.Contains("2:30"));
        Assert.True(await rig.Center.StartFreshDatabaseAsync());
        Assert.False(rig.Center.DatabaseLocked);
        Assert.Single(Directory.EnumerateFiles(AppPaths.Folder, "history.db.locked-*"));
        Assert.True(await rig.Center.DeleteDataAsync()); // "delete my data" means those too
        Assert.Empty(Directory.EnumerateFiles(AppPaths.Folder, "*.locked-*"));
    }, _ =>
    {
        File.WriteAllBytes(AppPaths.History, new byte[5000]);
        new DatabaseKey(AppPaths.HistoryKey).Save(new byte[32]);
    });

    [Fact]
    public void Tokens_of_conversations_that_arent_saved_are_kept_apart()
    {
        TestData.Clear();
        var counter = new TokenCounter();
        counter.Add(100);
        counter.Add(20, unsaved: true);
        counter.KeepCountOf(new TokenTotals(3, 7));
        Assert.Equal(new TokenTotals(120, 120), counter.Own);
        using var saved = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppPaths.Folder, "token-usage.json")));
        Assert.Equal(23, saved.RootElement.GetProperty("UnsavedToday").GetInt64());
        Assert.Equal(27, saved.RootElement.GetProperty("UnsavedAllTime").GetInt64());
        Assert.Equal(new TokenTotals(120, 120), new TokenCounter().Own);
    }

    [Fact]
    public void The_disk_note_never_fails() => Assert.Contains("disk", DiskEncryption.Describe());
}

public class FileHolderTests
{
    [Fact]
    public void Knows_who_has_a_file_open()
    {
        var file = Path.GetTempFileName();
        using (new FileStream(file, FileMode.Open)) Assert.Equal("these tests", FileHolders.Of(file));
        Assert.Equal("nobody any more", FileHolders.Of(file));
        File.Delete(file);
    }
}
