using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>The first-run app list: Windows apps everyone has, plus common ones found on this PC.</summary>
public static class DefaultApps
{
    public static List<AppEntry> Create()
    {
        var apps = new List<AppEntry>
        {
            new("Notepad", "notepad.exe"),
            new("Calculator", "calc.exe", ["calc"]),
            new("File Explorer", "explorer.exe", ["files", "explorer"]),
            new("Paint", "mspaint.exe"),
            new("Settings", "ms-settings:", ["windows settings"]),
        };

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        AddFirst(apps, "Google Chrome", ["chrome", "browser"],
            Path.Combine(pf, @"Google\Chrome\Application\chrome.exe"),
            Path.Combine(pf86, @"Google\Chrome\Application\chrome.exe"),
            Path.Combine(local, @"Google\Chrome\Application\chrome.exe"));
        AddFirst(apps, "Microsoft Edge", ["edge"],
            Path.Combine(pf86, @"Microsoft\Edge\Application\msedge.exe"),
            Path.Combine(pf, @"Microsoft\Edge\Application\msedge.exe"));
        AddFirst(apps, "Spotify", ["music"], Path.Combine(roaming, @"Spotify\Spotify.exe"));
        AddFirst(apps, "Discord", [], Path.Combine(local, @"Discord\Update.exe"));
        AddFirst(apps, "Steam", [], Path.Combine(pf86, @"Steam\steam.exe"), Path.Combine(pf, @"Steam\steam.exe"));
        AddFirst(apps, "VS Code", ["code", "visual studio code"],
            Path.Combine(local, @"Programs\Microsoft VS Code\Code.exe"),
            Path.Combine(pf, @"Microsoft VS Code\Code.exe"));

        return apps;
    }

    private static void AddFirst(List<AppEntry> apps, string name, string[] aliases, params string[] candidates)
    {
        var found = candidates.FirstOrDefault(File.Exists);
        if (found is null) return;
        // Discord installs a launcher; it needs this argument to start the app itself.
        string? args = name == "Discord" ? "--processStart Discord.exe" : null;
        apps.Add(new AppEntry(name, found, aliases, args));
    }
}
