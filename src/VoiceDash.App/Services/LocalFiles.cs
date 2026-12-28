using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>Files VoiceDash downloads once and keeps. Each is checked against its expected hash before it's used.</summary>
public static class LocalFiles
{
    public static VerifiedDownloader Downloader { get; } = new();
    public static VerifiedFiles Checked { get; } = new(Path.Combine(AppPaths.Folder, "verified-files.json"));

    /// <summary>Something the user should know, such as a damaged file being replaced.</summary>
    public static event Action<string>? Notice;

    public static bool IsGood(string path, DownloadItem item) => Checked.IsGood(path, item);

    /// <summary>Makes sure the right file is there, downloading it when it's missing or isn't what it should be. True when it had to.</summary>
    public static async Task<bool> EnsureAsync(string path, DownloadItem item, Action? downloading, CancellationToken ct = default)
    {
        if (IsGood(path, item)) return false;
        if (File.Exists(path)) Damaged(item.Name);
        else downloading?.Invoke();
        // The old file stays until the new one is complete and checked, but isn't used.
        await Downloader.DownloadAsync(item, path, ct);
        IsGood(path, item); // remembers that it's fine
        return true;
    }

    public static void Damaged(string what) =>
        Notice?.Invoke($"The {what} on this PC isn't the file it should be, so I'm downloading it again. It may have been damaged or changed.");
}
