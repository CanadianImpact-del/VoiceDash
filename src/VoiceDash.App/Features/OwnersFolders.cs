using System.IO;
using VoiceDash.App.Services;

namespace VoiceDash.App.Features;

/// <summary>Where what VoiceDash makes for the owner goes. It's theirs to keep: "delete my data" leaves it alone.</summary>
internal static class OwnersFolders
{
    // Not in Documents: ransomware protection in Windows keeps VoiceDash and Claude Code out of there, and OneDrive often syncs it.
    public static OwnersFolder Websites { get; } = new("VoiceDash websites", "websites");
    public static OwnersFolder Work { get; } = new("VoiceDash work", "work");
}

/// <param name="name">On the D drive, or in the user's own folder when there is none.</param>
/// <param name="test">In the data folder of a test run.</param>
internal sealed class OwnersFolder(string name, string test)
{
    private const string DataDrive = @"D:\";

    public string Path => AppPaths.Override is { } data ? System.IO.Path.Combine(data, test)
        : System.IO.Path.Combine(HasDataDrive ? DataDrive : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), name);

    /// <summary>Where that is, in words.</summary>
    public string Place => AppPaths.Override is not null ? $"in the {test} folder"
        : $"{(HasDataDrive ? "on your D drive" : "in your user folder")}, under {name}";

    /// <summary>A built-in drive with room, so not a DVD, a USB stick or a small recovery partition.</summary>
    private static bool HasDataDrive
    {
        get
        {
            try { return new DriveInfo(DataDrive) is { DriveType: DriveType.Fixed, IsReady: true, AvailableFreeSpace: > 1L << 30 }; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
    }
}
