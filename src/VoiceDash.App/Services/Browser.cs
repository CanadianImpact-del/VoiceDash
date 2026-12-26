using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace VoiceDash.App.Services;

/// <summary>New tabs, websites and closing tabs in the user's browsers.</summary>
public static class Browser
{
    /// <summary>UserData is the browser's profile folder under %LocalAppData%, for Chromium browsers.</summary>
    private sealed record Kind(string Process, string Name, string[] Aliases, string[] NewTabArgs, string? UserData = null);

    private static readonly Kind[] Known =
    [
        new("chrome", "Chrome", ["chrome", "google chrome", "google"], ["chrome://newtab"], @"Google\Chrome\User Data"),
        new("msedge", "Edge", ["edge", "microsoft edge"], ["edge://newtab"], @"Microsoft\Edge\User Data"),
        new("firefox", "Firefox", ["firefox", "mozilla firefox", "mozilla"], ["-new-tab", "about:newtab"]),
        new("brave", "Brave", ["brave"], ["brave://newtab"], @"BraveSoftware\Brave-Browser\User Data"),
        new("opera", "Opera", ["opera"], ["opera://startpage"]),
        new("vivaldi", "Vivaldi", ["vivaldi"], ["vivaldi://newtab"]),
    ];

    /// <summary>Opens a new tab in the named browser, or in the default browser when none is named.</summary>
    public static string NewTab(string? spokenBrowser)
    {
        Kind? kind;
        if (spokenBrowser is null)
        {
            kind = DefaultBrowser();
            if (kind is null) return "I couldn't tell which browser is your default. Say which one, like “new tab in Chrome”.";
        }
        else
        {
            var b = spokenBrowser.Trim().ToLowerInvariant();
            kind = Known.FirstOrDefault(k => k.Aliases.Contains(b) || k.Aliases.Any(a => b.Contains(a)));
            if (kind is null) return $"I don't know a browser called {spokenBrowser}.";
        }

        var exe = ExePath(kind.Process);
        if (exe is null) return $"{kind.Name} doesn't seem to be installed.";
        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
            // With several profiles and no window open, Chrome would ask "Who's using Chrome?": use the last one.
            if (LastProfile(kind) is { } profile) psi.ArgumentList.Add("--profile-directory=" + profile);
            foreach (var a in kind.NewTabArgs) psi.ArgumentList.Add(a);
            Process.Start(psi)?.Dispose(); // goes to the running browser as a new tab, or starts it
            return $"New tab in {kind.Name}.";
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            AppPaths.LogError("Opening a new tab", ex);
            return $"I couldn't open {kind.Name}.";
        }
    }

    /// <summary>Opens a web address in the default browser (a new tab if it's already open).</summary>
    public static bool Open(Uri uri)
    {
        if (uri.Scheme is not ("https" or "http")) return false;
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            AppPaths.LogError("Opening " + uri, ex);
            return false;
        }
    }

    /// <summary>Closes the current tab of the browser window the user used last (Ctrl+W, which Ctrl+Shift+T undoes).</summary>
    public static string CloseTab()
    {
        var window = TopBrowserWindow();
        if (window is null) return "I don't see a browser window open.";
        var (hwnd, kind) = window.Value;

        if (IsIconic(hwnd)) ShowWindow(hwnd, SwRestore);
        // Windows only lets the active app hand over focus; a tap of Alt counts as input and allows it.
        keybd_event(VkMenu, 0, 0, UIntPtr.Zero);
        keybd_event(VkMenu, 0, KeyUp, UIntPtr.Zero);
        SetForegroundWindow(hwnd);
        Thread.Sleep(150);
        if (GetForegroundWindow() != hwnd) return $"I couldn't switch to {kind.Name}. Click on it and try again.";

        keybd_event(VkControl, 0, 0, UIntPtr.Zero);
        keybd_event(VkW, 0, 0, UIntPtr.Zero);
        keybd_event(VkW, 0, KeyUp, UIntPtr.Zero);
        keybd_event(VkControl, 0, KeyUp, UIntPtr.Zero);
        return "Closed the tab. Press Ctrl + Shift + T to bring it back.";
    }

    private static string? LastProfile(Kind kind)
    {
        if (kind.UserData is null) return null;
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), kind.UserData, "Local State");
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = System.Text.Json.JsonDocument.Parse(stream);
            if (doc.RootElement.TryGetProperty("profile", out var p) && p.TryGetProperty("last_used", out var last)
                && last.GetString() is { Length: > 0 } name && !name.Contains('"') && !name.Contains('\\'))
                return name;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException) { }
        return null;
    }

    private static Kind? DefaultBrowser()
    {
        var progId = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice", "ProgId", null) as string;
        if (progId is null) return null;
        var command = Registry.GetValue($@"HKEY_CLASSES_ROOT\{progId}\shell\open\command", "", null) as string ?? "";
        var exe = command.StartsWith('"') ? command[1..command.IndexOf('"', 1)] : command.Split(' ')[0];
        var name = Path.GetFileNameWithoutExtension(exe).ToLowerInvariant();
        return Known.FirstOrDefault(k => k.Process == name);
    }

    private static string? ExePath(string process)
    {
        foreach (var root in new[] { "HKEY_LOCAL_MACHINE", "HKEY_CURRENT_USER" })
        {
            if (Registry.GetValue($@"{root}\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{process}.exe", "", null) is string path
                && File.Exists(path.Trim('"')))
                return path.Trim('"');
        }
        return null;
    }

    /// <summary>The browser window highest in the stacking order (the one used last), if any.</summary>
    private static (IntPtr Hwnd, Kind Kind)? TopBrowserWindow()
    {
        (IntPtr, Kind)? found = null;
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || GetWindowTextLength(hwnd) == 0) return true;
            GetWindowThreadProcessId(hwnd, out var pid);
            try
            {
                using var p = Process.GetProcessById((int)pid);
                var kind = Known.FirstOrDefault(k => k.Process.Equals(p.ProcessName, StringComparison.OrdinalIgnoreCase));
                if (kind is null) return true;
                found = (hwnd, kind);
                return false; // stop: windows come top first
            }
            catch (ArgumentException) { return true; } // exited meanwhile
        }, IntPtr.Zero);
        return found;
    }

    private const byte VkControl = 0x11, VkMenu = 0x12, VkW = 0x57;
    private const uint KeyUp = 0x0002;
    private const int SwRestore = 9;
    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
}
