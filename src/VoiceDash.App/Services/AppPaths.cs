namespace VoiceDash.App.Services;

/// <summary>
/// Everything VoiceDash keeps lives in %AppData%\VoiceDash, or for a test run in the folder VOICEDASH_DATA names.
/// With a mistake in VOICEDASH_DATA there is no folder at all: whatever asks for one here fails.
/// </summary>
public static class AppPaths
{
    /// <summary>The other data folder this copy was started with, or null for the usual one.</summary>
    public static string? Override { get; } = TestFolder(Environment.GetEnvironmentVariable("VOICEDASH_DATA"));

    /// <summary>The folder for a test run. A mistake must never turn it into a run on the owner's own data.</summary>
    internal static string? TestFolder(string? value) =>
        value is null ? null
        : Path.IsPathFullyQualified(value) ? Path.GetFullPath(value)
        : throw new InvalidOperationException($"VoiceDash didn't start, to keep your own data out of a test. VOICEDASH_DATA is “{value}”, and that isn't a full path such as C:\\Temp\\VoiceDash. " +
            "Correct it, or remove it to use your own data.");

    public static string Folder { get; } = Override ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VoiceDash");

    public static string Apps => Path.Combine(Folder, "apps.json");
    public static string Settings => Path.Combine(Folder, "settings.json");
    /// <summary>The last few settings, and those last saved by a version that knows about this folder.</summary>
    public static string SettingsBackups => Path.Combine(Folder, "settings-backups");
    public static string SettingsKnown => Path.Combine(SettingsBackups, "last-known.json");
    public static string ClaudeKey => Path.Combine(Folder, "claude.key");
    public static string CalendarLink => Path.Combine(Folder, "calendar.key");
    public static string RoutingLog => Path.Combine(Folder, "routing.log");
    public static string History => Path.Combine(Folder, "history.db");
    public static string HistoryKey => Path.Combine(Folder, "history.key");
    public static string ErrorLog => Path.Combine(Folder, "errors.log");

    /// <summary>Writes to errors.log, without secrets, page addresses or quoted words.</summary>
    public static void LogError(string where, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.AppendAllText(ErrorLog, $"[{DateTimeOffset.Now:u}] {AppVersion.Current} {VoiceDash.Core.LogCleaner.ForErrorLog($"{where}: {ex}", Privacy.Filter)}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never take the app down.
        }
    }
}
