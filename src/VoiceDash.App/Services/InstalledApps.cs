using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>
/// Every app in the Start menu, including Store apps like Calculator, so "open X" works for apps that aren't on
/// the dashboard. Read from Windows' Apps folder, refreshed every 10 minutes.
/// </summary>
public static class InstalledApps
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(10);
    private static readonly object Lock = new();
    private static AppMatcher _matcher = new([]);
    private static List<AppEntry> _apps = [];
    private static DateTime _loaded = DateTime.MinValue;

    // Start-menu entries that aren't apps someone means to open.
    private static readonly string[] Skip = ["uninstall", "readme", "read me", "help", "documentation", "release notes", "website", "license"];

    /// <summary>The installed app the spoken name means, or null when none or several match.</summary>
    public static AppEntry? Find(string spoken)
    {
        Refresh();
        if (Match(spoken) is { } app) return app;
        // Not found: maybe it was installed since the list was read ("I just downloaded Blender").
        lock (Lock) if (DateTime.UtcNow - _loaded < TimeSpan.FromSeconds(20)) return null;
        Refresh(force: true);
        return Match(spoken);
    }

    private static AppEntry? Match(string spoken)
    {
        lock (Lock)
        {
            var match = _matcher.Match(spoken);
            return match.Status == MatchStatus.Found ? match.App : null;
        }
    }

    public static IReadOnlyList<string> Names()
    {
        Refresh();
        lock (Lock) return _apps.Select(a => a.Name).ToList();
    }

    /// <summary>Loads the list in the background at startup so the first "open" doesn't wait.</summary>
    public static void Preload() => _ = Task.Run(() => Refresh());

    private static void Refresh(bool force = false)
    {
        if (!force) lock (Lock) if (DateTime.UtcNow - _loaded < MaxAge) return;
        var apps = Load();
        if (apps.Count == 0) return; // keep the old list if Windows didn't answer
        lock (Lock)
        {
            _apps = apps;
            _matcher = new AppMatcher(apps);
            _loaded = DateTime.UtcNow;
        }
    }

    private static List<AppEntry> Load()
    {
        var apps = new List<AppEntry>();
        // The Shell objects want a single-threaded apartment.
        var thread = new Thread(() =>
        {
            try
            {
                var type = Type.GetTypeFromProgID("Shell.Application");
                if (type is null) return;
                dynamic shell = Activator.CreateInstance(type)!;
                dynamic folder = shell.NameSpace("shell:AppsFolder");
                foreach (dynamic item in folder.Items())
                {
                    string name = item.Name;
                    string id = item.Path; // the app's ID, which explorer opens
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id)) continue;
                    if (id.StartsWith("http", StringComparison.OrdinalIgnoreCase) || id.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
                        continue; // web links pinned to Start, not apps
                    var lower = name.ToLowerInvariant();
                    if (Skip.Any(lower.Contains)) continue;
                    // "Blender 5.3.1.0" is said "Blender"; the full name still matches too.
                    var spoken = AppNames.Spoken(name);
                    apps.Add(new AppEntry(spoken, "explorer.exe", spoken == name ? null : [name], "shell:AppsFolder\\" + id));
                }
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException)
            {
                AppPaths.LogError("Listing installed apps", ex);
            }
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return thread.Join(TimeSpan.FromSeconds(15)) ? apps : [];
    }
}
