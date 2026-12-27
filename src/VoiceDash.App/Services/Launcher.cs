using System.Diagnostics;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

public enum CloseOutcome { Closed, NotRunning, Refused, Unsupported }

public static class Launcher
{
    // Closing these would take Windows itself with them (Explorer is also the taskbar).
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase) { "explorer", "dwm", "winlogon", "csrss" };

    public static string Resolve(string path) => Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));

    /// <summary>Throws <see cref="InputRefusedException"/> for an app that isn't approved on this PC.</summary>
    public static void Launch(AppEntry app)
    {
        if (Policies.AppProblem(PolicyRules.AppKey(app)) is { } problem) throw new InputRefusedException(problem);
        var info = new ProcessStartInfo(Resolve(app.Path))
        {
            UseShellExecute = true,   // lets .lnk shortcuts, URLs and folders open too
            Arguments = app.Arguments ?? string.Empty,
        };
        Processes.Start(info)?.Dispose();
    }

    public static string? ProcessName(AppEntry app)
    {
        var path = Resolve(app.Path);
        return Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileNameWithoutExtension(path)
            : null; // shortcuts, URLs and folders don't name a process
    }

    public static bool IsRunning(AppEntry app)
    {
        var name = ProcessName(app);
        if (name is null) return false;
        var procs = Process.GetProcessesByName(name);
        foreach (var p in procs) p.Dispose();
        return procs.Length > 0;
    }

    /// <summary>Asks the app's windows to close, as clicking X would; never force-kills, so nothing unsaved is lost.</summary>
    public static CloseOutcome Close(AppEntry app)
    {
        var name = ProcessName(app);
        if (name is null) return CloseOutcome.Unsupported;
        if (Protected.Contains(name)) return CloseOutcome.Refused;

        var procs = Process.GetProcessesByName(name);
        if (procs.Length == 0) return CloseOutcome.NotRunning;
        foreach (var p in procs)
        {
            try { p.CloseMainWindow(); }
            catch (InvalidOperationException) { /* already exited */ }
            finally { p.Dispose(); }
        }
        return CloseOutcome.Closed;
    }
}
