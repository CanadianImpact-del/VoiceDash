using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>New tabs, websites and closing tabs in the user's browsers.</summary>
public static class Browser
{
    /// <summary>
    /// Name matches VoiceDash.Core.Browsers. UserData is the browser's profile folder under %LocalAppData%, for
    /// Chromium browsers. UrlArgs go before a web address so it opens as a new tab.
    /// </summary>
    private sealed record Kind(string Process, string Name, string[] NewTabArgs, string? UserData = null, string[]? UrlArgs = null);

    private static readonly Kind[] Known =
    [
        new("chrome", "Chrome", ["chrome://newtab"], @"Google\Chrome\User Data"),
        new("msedge", "Edge", ["edge://newtab"], @"Microsoft\Edge\User Data"),
        new("firefox", "Firefox", ["-new-tab", "about:newtab"], UrlArgs: ["-new-tab"]),
        new("brave", "Brave", ["brave://newtab"], @"BraveSoftware\Brave-Browser\User Data"),
        new("opera", "Opera", ["opera://startpage"]),
        new("vivaldi", "Vivaldi", ["vivaldi://newtab"]),
    ];

    private static Kind? Named(string spoken) => Browsers.Find(spoken) is { } name ? Known.FirstOrDefault(k => k.Name == name) : null;

    /// <summary>The browser to use when none was named: the one the user has open in front, else the default.</summary>
    private static Kind? InUse() => TopBrowserWindow()?.Kind ?? DefaultBrowser();

    /// <summary>Opens a new tab in the named browser, or in the browser in use when none is named.</summary>
    public static (bool Ok, string Message) NewTab(string? spokenBrowser)
    {
        var kind = spokenBrowser is null ? InUse() : Named(spokenBrowser);
        if (kind is null)
            return (false, spokenBrowser is null
                ? "I couldn't tell which browser you use. Say which one, like “new tab in Chrome”."
                : $"I don't know a browser called {spokenBrowser}.");
        return Start(kind, kind.NewTabArgs) is { } error ? (false, error) : (true, $"New tab in {kind.Name}.");
    }

    /// <summary>
    /// Opens a web address as a new tab in the named browser, or else in the browser in use. Returns the browser's
    /// name, or an error message.
    /// </summary>
    public static (bool Ok, string Message) Open(Uri uri, string? spokenBrowser)
    {
        if (uri.Scheme is not ("https" or "http")) return (false, "That isn't a web address.");
        var kind = spokenBrowser is null ? InUse() : Named(spokenBrowser);
        if (spokenBrowser is not null && kind is null) return (false, $"I don't know a browser called {spokenBrowser}.");
        if (kind is not null && ExePath(kind.Process) is not null)
            return Start(kind, [.. kind.UrlArgs ?? [], uri.AbsoluteUri]) is { } error ? (false, error) : (true, kind.Name);

        try // a browser VoiceDash doesn't know: Windows opens the address in the default one
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
            return (true, "your browser");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            AppPaths.LogError("Opening " + uri, ex);
            return (false, "I couldn't open your browser.");
        }
    }

    /// <summary>Starts the browser with arguments (a running browser takes them as a new tab). Null when it worked.</summary>
    private static string? Start(Kind kind, IEnumerable<string> args)
    {
        var exe = ExePath(kind.Process);
        if (exe is null) return $"{kind.Name} doesn't seem to be installed.";
        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
            // With several profiles and no window open, Chrome would ask "Who's using Chrome?": use the last one.
            if (LastProfile(kind) is { } profile) psi.ArgumentList.Add("--profile-directory=" + profile);
            foreach (var a in args) psi.ArgumentList.Add(a);
            Process.Start(psi)?.Dispose();
            return null;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            AppPaths.LogError("Starting " + kind.Name, ex);
            return $"I couldn't open {kind.Name}.";
        }
    }

    /// <summary>Closes the current tab of the browser window the user used last (Ctrl+W, which Ctrl+Shift+T undoes).</summary>
    public static (bool Ok, string Message) CloseTab()
    {
        var window = TopBrowserWindow();
        if (window is null) return (false, "I don't see a browser window open.");
        var (hwnd, kind) = window.Value;

        if (IsIconic(hwnd)) ShowWindow(hwnd, SwRestore);
        // Windows only lets the active app hand over focus; a tap of Alt counts as input and allows it.
        keybd_event(VkMenu, 0, 0, UIntPtr.Zero);
        keybd_event(VkMenu, 0, KeyUp, UIntPtr.Zero);
        SetForegroundWindow(hwnd);
        Thread.Sleep(150);
        if (GetForegroundWindow() != hwnd) return (false, $"I couldn't switch to {kind.Name}. Click on it and try again.");

        keybd_event(VkControl, 0, 0, UIntPtr.Zero);
        keybd_event(VkW, 0, 0, UIntPtr.Zero);
        keybd_event(VkW, 0, KeyUp, UIntPtr.Zero);
        keybd_event(VkControl, 0, KeyUp, UIntPtr.Zero);
        return (true, "Closed the tab. Press Ctrl + Shift + T to bring it back.");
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
