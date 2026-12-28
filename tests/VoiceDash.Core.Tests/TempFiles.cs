namespace VoiceDash.Core.Tests;

/// <summary>
/// Clears up after a test. On a slow disk a database's last writes can outlast the ten seconds that closing it waits, and
/// a virus scanner may hold a new file for a moment. A file that's never let go of still fails the test.
/// </summary>
internal static class TempFiles
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    public static void DeleteFolder(string folder) => Patiently(() => { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }, Limit);

    public static void DeleteFile(string file) => Patiently(() => File.Delete(file), Limit);

    internal static void Patiently(Action delete, TimeSpan limit)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (true)
            try { delete(); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && waited.Elapsed < limit) { Thread.Sleep(50); }
    }
}

public class TempFilesTests
{
    [Fact]
    public async Task Waits_for_a_file_thats_still_open_but_not_forever()
    {
        var folder = Directory.CreateTempSubdirectory("vd-temp").FullName;
        var held = File.Create(Path.Combine(folder, "a.db"));
        Assert.Throws<IOException>(() => TempFiles.Patiently(() => Directory.Delete(folder, recursive: true), TimeSpan.FromMilliseconds(200)));
        var letGo = Task.Run(async () => { await Task.Delay(300); held.Dispose(); });
        TempFiles.DeleteFolder(folder);
        await letGo;
        Assert.False(Directory.Exists(folder));
    }
}
