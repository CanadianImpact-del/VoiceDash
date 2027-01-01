using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>What VoiceDash writes down and sends out, in one place: the secret filter, the logs, and deleting it all.</summary>
public static class Privacy
{
    public const string SecretInQuestion =
        "That sounded like it has a password, key, code or card number in it, so I didn't send it to Claude. Ask again without it.";

    /// <summary>Goes up when the notice shown at first start says something new, so everybody sees it again.</summary>
    public const int NoticeVersion = 2;

    /// <summary>The filter everything passes before it goes to Claude or into a file.</summary>
    public static SecretFilter Filter { get; private set; } = new();

    /// <summary>Also look for VoiceDash's own key. Called when settings change.</summary>
    public static void KnowOwnKey(string? key) => Filter = new SecretFilter([key]);

    public static string Clean(string text) => Filter.Clean(text).Text;

    /// <summary>Takes the words out of the logs older versions wrote.</summary>
    public static void CleanLogs()
    {
        Rewrite(VoiceLog.FilePath, lines => lines.Select(LogCleaner.WithoutWords));
        Rewrite(AppPaths.ErrorLog, lines => [LogCleaner.ForErrorLog(string.Join(Environment.NewLine, lines), Filter)]);
    }

    private static void Rewrite(string path, Func<string[], IEnumerable<string>> change)
    {
        if (!File.Exists(path)) return;
        File.WriteAllLines(path + ".tmp", change(File.ReadAllLines(path)));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    /// <summary>Deletes the logs, feature requests, token counts and VoiceDash's own Claude Code conversations. Returns false when something couldn't be deleted.</summary>
    public static bool DeleteFiles()
    {
        var files = new List<string>
        {
            VoiceLog.FilePath, AppPaths.ErrorLog, AppPaths.RoutingLog, AppPaths.RoutingLog + ".old", AppPaths.History + ".damaged", AppPaths.History + ".new",
            Path.Combine(AppPaths.Folder, "feature-requests.md"), Path.Combine(AppPaths.Folder, "claude-code-request.md"),
        };
        return Delete(files.Concat(SavedConversations())) & DeleteSetAside();
    }

    /// <summary>VoiceDash's own conversations that Claude Code still has on disk.</summary>
    public static IReadOnlyList<string> SavedConversations() =>
        ConversationFolder is { } chats && Directory.Exists(chats) ? [.. Directory.EnumerateFiles(chats, "*.jsonl")] : [];

    /// <summary>Databases that couldn't be opened and were put aside, with their keys.</summary>
    public static bool DeleteSetAside() => !Directory.Exists(AppPaths.Folder) ||
        Delete([.. Directory.EnumerateFiles(AppPaths.Folder, "history.db.locked-*"), .. Directory.EnumerateFiles(AppPaths.Folder, "history.key.locked-*")]);

    public static bool Delete(IEnumerable<string> files)
    {
        bool all = true;
        foreach (var file in files)
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { all = false; }
        return all;
    }

    /// <summary>
    /// Where Claude Code keeps the conversations of VoiceDash's own work folder. It names the folder after the path, with a
    /// dash for everything but letters and digits. Null for a path long enough that Claude Code shortens the name.
    /// </summary>
    public static string? ConversationFolder
    {
        get
        {
            var name = string.Concat(Path.Combine(AppPaths.Folder, "claude-code").Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-'));
            return name.Length > 200 ? null : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects", name);
        }
    }
}

/// <summary>
/// voice.log in %AppData%\VoiceDash: when something was heard and how long that took, and since when the microphone works or doesn't. The words
/// only when Settings asks for them, and never the sound or the name of a microphone.
/// </summary>
public static class VoiceLog
{
    public static string FilePath => Path.Combine(AppPaths.Folder, "voice.log");

    public static void Write(string line)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Folder);
            if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 1_000_000) File.Delete(FilePath);
            File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {Privacy.Clean(line)}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
