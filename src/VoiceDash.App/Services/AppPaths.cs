namespace VoiceDash.App.Services;

/// <summary>Everything VoiceDash keeps lives in %AppData%\VoiceDash, or for a test run in the folder VOICEDASH_DATA names.</summary>
public static class AppPaths
{
    /// <summary>The other data folder this copy was started with, or null for the usual one.</summary>
    public static string? Override { get; } =
        Environment.GetEnvironmentVariable("VOICEDASH_DATA") is { Length: > 0 } folder && Path.IsPathFullyQualified(folder) ? Path.GetFullPath(folder) : null;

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
