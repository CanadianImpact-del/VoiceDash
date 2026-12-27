namespace VoiceDash.App.Services;

/// <summary>Everything VoiceDash keeps lives in %AppData%\VoiceDash.</summary>
public static class AppPaths
{
    public static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VoiceDash");

    public static string Apps => Path.Combine(Folder, "apps.json");
    public static string Settings => Path.Combine(Folder, "settings.json");
    public static string ClaudeKey => Path.Combine(Folder, "claude.key");
    public static string RoutingLog => Path.Combine(Folder, "routing.log");
    public static string ErrorLog => Path.Combine(Folder, "errors.log");

    public static void LogError(string where, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.AppendAllText(ErrorLog, $"[{DateTimeOffset.Now:u}] {where}: {ex}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never take the app down.
        }
    }
}
