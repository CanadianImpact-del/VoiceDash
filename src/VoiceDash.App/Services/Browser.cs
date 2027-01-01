using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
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
    public static (bool Ok, string Message) NewTab(Permit permit, string? spokenBrowser)
    {
        Policies.Check(permit, PolicyAction.BrowserControl);
        var kind = spokenBrowser is null ? InUse() : Named(spokenBrowser);
        if (kind is null)
            return (false, spokenBrowser is null
                ? "I couldn't tell which browser you use. Say which one, like “new tab in Chrome”."
                : $"I don't know a browser called {spokenBrowser}.");
        // Already open: Ctrl+T in its window, as a person would. (Chrome given chrome://newtab from outside opens a whole new window.)
        if (TopBrowserWindow(kind) is { } open)
            return InFront(permit, open, hwnd => { Desktop.Press(permit, hwnd, Desktop.VkControl, (ushort)'T'); return (true, $"New tab in {kind.Name}."); });
        return Start(permit, kind, kind.NewTabArgs) is { } error ? (false, error) : (true, $"New tab in {kind.Name}.");
    }

    /// <summary>
    /// Opens a web address as a new tab in the named browser, or else in the browser in use. Returns the browser's
    /// name, or an error message.
    /// </summary>
    public static (bool Ok, string Message) Open(Permit permit, Uri uri, string? spokenBrowser)
    {
        if (uri.Scheme is not ("https" or "http")) return (false, "That isn't a web address.");
        Policies.Check(permit, PolicyAction.OpenWebsite, site: uri);
        var kind = spokenBrowser is null ? InUse() : Named(spokenBrowser);
        if (spokenBrowser is not null && kind is null) return (false, $"I don't know a browser called {spokenBrowser}.");
        return Open(permit, kind, uri, "Opening a page on " + PageRules.SiteName(uri));
    }

    /// <summary>Opens a web page that VoiceDash saved. Nothing else on the PC is opened this way.</summary>
    public static (bool Ok, string Message) OpenPage(Permit permit, string file)
    {
        Policies.Check(permit, PolicyAction.MakeWebsite);
        return Open(permit, InUse(), new Uri(Path.GetFullPath(file)), "Opening a website made here");
    }

    private static (bool Ok, string Message) Open(Permit permit, Kind? kind, Uri uri, string doing)
    {
        if (kind is not null && ExePath(kind.Process) is not null)
            return Start(permit, kind, [.. kind.UrlArgs ?? [], uri.AbsoluteUri]) is { } error ? (false, error) : (true, kind.Name);

        try // a browser VoiceDash doesn't know: Windows opens the address in the default one
        {
            Processes.Start(permit, new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            return (true, "your browser");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            AppPaths.LogError(doing, ex);
            return (false, "I couldn't open your browser.");
        }
    }

    /// <summary>Starts the browser with arguments (a running browser takes them as a new tab). Null when it worked.</summary>
    private static string? Start(Permit permit, Kind kind, IEnumerable<string> args)
    {
        var exe = ExePath(kind.Process);
        if (exe is null) return $"{kind.Name} doesn't seem to be installed.";
        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
            // With several profiles and no window open, Chrome would ask "Who's using Chrome?": use the last one.
            if (LastProfile(kind) is { } profile) psi.ArgumentList.Add("--profile-directory=" + profile);
            foreach (var a in args) psi.ArgumentList.Add(a);
            Processes.Start(permit, psi);
            return null;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            AppPaths.LogError("Starting " + kind.Name, ex);
            return $"I couldn't open {kind.Name}.";
        }
    }

    /// <summary>Closes the current tab of the browser window the user used last (Ctrl+W, which Ctrl+Shift+T undoes).</summary>
    public static (bool Ok, string Message) CloseTab(Permit permit, string? spokenBrowser)
    {
        Policies.Check(permit, PolicyAction.BrowserControl);
        return InFront(permit, spokenBrowser, hwnd =>
        {
            Desktop.Press(permit, hwnd, Desktop.VkControl, (ushort)'W');
            return (true, "Closed the tab. Press Ctrl + Shift + T to bring it back.");
        });
    }

    /// <summary>Target is "next", "previous", "last", "1" to "8", or words from a tab's title.</summary>
    public static (bool Ok, string Message) SwitchTab(Permit permit, string target, string? spokenBrowser)
    {
        Policies.Check(permit, PolicyAction.BrowserControl);
        return InFront(permit, spokenBrowser, hwnd =>
        {
            switch (target)
            {
                case "next": Desktop.Press(permit, hwnd, Desktop.VkControl, Desktop.VkTab); break;
                case "previous": Desktop.Press(permit, hwnd, Desktop.VkControl, Desktop.VkShift, Desktop.VkTab); break;
                case "last": Desktop.Press(permit, hwnd, Desktop.VkControl, (ushort)'9'); break;
                case [>= '1' and <= '8']: Desktop.Press(permit, hwnd, Desktop.VkControl, (ushort)target[0]); break;
                default:
                    if (!SelectTabByName(permit, hwnd, target)) return (false, $"I don't see a tab called {target}.");
                    break;
            }
            Thread.Sleep(200);
            return (true, $"Now on {PageText.PageTitle(WindowTitle(hwnd))}.");
        });
    }

    /// <summary>
    /// Loads a web address in the tab the user is on, by typing it into the address bar. Where the rules want no typing, or that box can't
    /// be read, the browser itself is given the address, and opens it in a new tab.
    /// </summary>
    public static (bool Ok, string Message) Navigate(Permit permit, Uri uri, string? spokenBrowser)
    {
        if (uri.Scheme is not ("https" or "http")) return (false, "That isn't a web address.");
        Policies.Check(permit, PolicyAction.OpenWebsite, site: uri);
        var (address, name) = (uri.AbsoluteUri, uri.Host.Replace("www.", ""));
        return InFront(permit, spokenBrowser, hwnd =>
        {
            if (!Ruling.On(new(PolicyAction.TypeText, permit.By, Desktop.Inspect(hwnd), Text: address)).Refused)
            {
                Desktop.Press(permit, hwnd, Desktop.VkControl, (ushort)'L'); // the address bar, with its text selected
                if (Ruling.On(new(PolicyAction.TypeText, permit.By, Desktop.Inspect(hwnd), BoxAfter(150), address)).Given is { } typing)
                {
                    Desktop.TypeText(typing, hwnd, address);
                    Desktop.Press(typing, hwnd, Desktop.VkReturn);
                    return (true, $"Going to {name}.");
                }
            }
            return Open(permit.Again(), uri, spokenBrowser) is { Ok: false } failed ? failed : (true, $"Opening {name} in a new tab.");
        });
    }

    /// <summary>Finds words on the page with the browser's find bar (Ctrl+F).</summary>
    public static (bool Ok, string Message) FindInPage(Permit permit, string words, string? spokenBrowser)
    {
        Policies.Check(permit, PolicyAction.BrowserControl, text: words);
        return InFront(permit, spokenBrowser, hwnd =>
        {
            Desktop.Press(permit, hwnd, Desktop.VkControl, (ushort)'F');
            var typing = permit.Also(PolicyAction.TypeText, Desktop.Inspect(hwnd), BoxAfter(200), words);
            Desktop.Press(typing, hwnd, Desktop.VkControl, (ushort)'A'); // replace whatever was searched before
            Desktop.TypeText(typing, hwnd, words);
            Desktop.Press(typing, hwnd, Desktop.VkReturn);
            return (true, $"Looking for “{words}” on the page. Press Enter for the next one, or Esc to close the find bar.");
        });
    }

    /// <summary>The box that has the keyboard after a key that opens one, which takes the browser a moment.</summary>
    private static FieldInfo BoxAfter(int milliseconds)
    {
        Thread.Sleep(milliseconds);
        var clock = Stopwatch.StartNew();
        while (true)
        {
            var box = FocusedBox.Read();
            if (box.Kind != FieldKind.Unreadable || clock.ElapsedMilliseconds > 800) return box;
            Thread.Sleep(100);
        }
    }

    /// <summary>The titles of the open tabs, in order; with countOnly, just how many there are.</summary>
    public static (bool Ok, string Message) ListTabs(string? spokenBrowser, bool countOnly = false)
    {
        if (FindWindow(spokenBrowser) is not { } w) return (false, NoWindow(spokenBrowser));
        var titles = TabTitles(w.Hwnd);
        if (titles.Count == 0)
            return countOnly
                ? (false, $"I can't count the tabs in {w.Kind.Name}. I can only see the one it's on: {PageText.PageTitle(WindowTitle(w.Hwnd))}.")
                : (true, $"{w.Kind.Name} is on {PageText.PageTitle(WindowTitle(w.Hwnd))}. I can't see its other tabs.");
        if (countOnly)
            return (true, titles.Count == 1 ? $"One tab is open in {w.Kind.Name}." : $"You have {titles.Count} tabs open in {w.Kind.Name}.");
        var named = titles.Take(10).ToList();
        var list = named.Count == 1 ? named[0] : string.Join(", ", named.Take(named.Count - 1)) + " and " + named[^1];
        var more = titles.Count > 10 ? $", and {titles.Count - 10} more" : "";
        return (true, titles.Count == 1 ? $"One tab is open in {w.Kind.Name}: {list}." : $"{titles.Count} tabs are open in {w.Kind.Name}: {list}{more}.");
    }

    /// <summary>The address and title of the page in the browser's current tab, read from its address bar.</summary>
    public static (Uri? Address, string Title, string Browser)? CurrentPage(string? spokenBrowser)
    {
        if (FindWindow(spokenBrowser) is not { } w) return null;
        var title = PageText.PageTitle(WindowTitle(w.Hwnd));
        try
        {
            var window = AutomationElement.FromHandle(w.Hwnd);
            var edits = window.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
            foreach (AutomationElement edit in edits)
            {
                if (!edit.Current.Name.Contains("address", StringComparison.OrdinalIgnoreCase)) continue;
                if (!edit.TryGetCurrentPattern(ValuePattern.Pattern, out var p)) continue;
                var value = ((ValuePattern)p).Current.Value.Trim();
                if (value.Length == 0) continue;
                if (!value.Contains("://", StringComparison.Ordinal)) value = "https://" + value; // Chrome hides "https://"
                return (Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri : null, title, w.Kind.Name);
            }
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException) { }
        return (null, title, w.Kind.Name);
    }

    private static string NoWindow(string? spokenBrowser) =>
        spokenBrowser is null ? "I don't see a browser window open." : $"I don't see {Browsers.Find(spokenBrowser) ?? spokenBrowser} open.";

    private static (IntPtr Hwnd, Kind Kind)? FindWindow(string? spokenBrowser)
    {
        if (spokenBrowser is null) return TopBrowserWindow();
        return Named(spokenBrowser) is { } kind ? TopBrowserWindow(kind) : null;
    }

    /// <summary>The window of the named browser, or of the one used last.</summary>
    internal static (IntPtr Hwnd, string Name)? WindowOf(string? spokenBrowser) => FindWindow(spokenBrowser) is var (hwnd, kind) ? (hwnd, kind.Name) : null;

    private static (bool Ok, string Message) InFront(Permit permit, string? spokenBrowser, Func<IntPtr, (bool Ok, string Message)> act) =>
        FindWindow(spokenBrowser) is { } window ? InFront(permit, window, act) : (false, NoWindow(spokenBrowser));

    /// <summary>Brings a browser's window to the front and does something there. Developer tools and browsers running as administrator are left alone.</summary>
    private static (bool Ok, string Message) InFront(Permit permit, (IntPtr Hwnd, Kind Kind) window, Func<IntPtr, (bool Ok, string Message)> act)
    {
        if (ActionPolicy.WindowProblem(Desktop.Inspect(window.Hwnd)) is { } problem) throw new InputRefusedException(problem);
        return Desktop.Focus(permit, window.Hwnd) ? act(window.Hwnd) : (false, $"I couldn't switch to {window.Kind.Name}. Click on it and try again.");
    }

    private static List<AutomationElement> TabItems(IntPtr hwnd)
    {
        try
        {
            var window = AutomationElement.FromHandle(hwnd);
            return window.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem))
                .Cast<AutomationElement>().ToList();
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException) { return []; }
    }

    private static List<string> TabTitles(IntPtr hwnd) => TabItems(hwnd).Select(t => PageText.TabTitle(t.Current.Name)).ToList();

    private static bool SelectTabByName(Permit permit, IntPtr hwnd, string spoken)
    {
        var tabs = TabItems(hwnd);
        if (tabs.Count > 0)
        {
            int i = PageText.BestTab(tabs.Select(t => PageText.TabTitle(t.Current.Name)).ToList(), spoken);
            if (i < 0) return false;
            permit.StillWanted(); // reading the tabs can take a while
            try
            {
                if (tabs[i].TryGetCurrentPattern(SelectionItemPattern.Pattern, out var s)) { ((SelectionItemPattern)s).Select(); return true; }
                if (tabs[i].TryGetCurrentPattern(InvokePattern.Pattern, out var inv)) { ((InvokePattern)inv).Invoke(); return true; }
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException) { }
            if (i < 8) { Desktop.Press(permit, hwnd, Desktop.VkControl, (ushort)('1' + i)); return true; }
        }

        // The tab strip can't be read: step through the tabs until the window's title matches.
        var start = WindowTitle(hwnd);
        for (int step = 0; step < 40; step++)
        {
            if (PageText.BestTab([PageText.PageTitle(WindowTitle(hwnd))], spoken) == 0) return true;
            Desktop.Press(permit, hwnd, Desktop.VkControl, Desktop.VkTab);
            Thread.Sleep(120);
            if (WindowTitle(hwnd) == start) return false; // back where it started
        }
        return false;
    }

    private static string WindowTitle(IntPtr hwnd)
    {
        var sb = new StringBuilder(512);
        GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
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
    private static (IntPtr Hwnd, Kind Kind)? TopBrowserWindow(Kind? only = null)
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
                if (kind is null || (only is not null && kind != only)) return true;
                found = (hwnd, kind);
                return false; // stop: windows come top first
            }
            catch (ArgumentException) { return true; } // exited meanwhile
        }, IntPtr.Zero);
        return found;
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
}
