using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>Windows on the desktop: finding an app's window, bringing it forward, sizing it, typing and keys.</summary>
public static class Desktop
{
    public sealed record AppWindow(IntPtr Hwnd, string Title, string Process, string Description);

    // What people call apps whose process names are cryptic.
    private static readonly Dictionary<string, string> Friendly = new(StringComparer.OrdinalIgnoreCase)
    {
        ["msedge"] = "microsoft edge",
        ["chrome"] = "google chrome",
        ["firefox"] = "mozilla firefox",
        ["code"] = "vs code visual studio code",
        ["explorer"] = "file explorer files",
        ["winword"] = "microsoft word",
        ["excel"] = "microsoft excel",
        ["powerpnt"] = "microsoft powerpoint",
        ["mspaint"] = "paint",
        ["calculatorapp"] = "calculator",
        ["applicationframehost"] = "",
        ["windowsterminal"] = "terminal",
        ["devenv"] = "visual studio",
        ["obs64"] = "obs studio",
        ["steamwebhelper"] = "steam",
    };

    private static readonly Dictionary<int, string> DescriptionCache = [];

    /// <summary>App windows people use, top (most recently used) first. VoiceDash's own windows are left out.</summary>
    public static List<AppWindow> Windows()
    {
        var own = Environment.ProcessId;
        var list = new List<AppWindow>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || GetWindowTextLength(hwnd) == 0) return true;
            if ((GetWindowLong(hwnd, GwlExStyle) & WsExToolWindow) != 0) return true;
            if (DwmGetWindowAttribute(hwnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true; // hidden Store app frames
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == own) return true;
            try
            {
                using var p = System.Diagnostics.Process.GetProcessById((int)pid);
                list.Add(new AppWindow(hwnd, Title(hwnd), p.ProcessName, Description(p)));
            }
            catch (ArgumentException) { } // exited meanwhile
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private static string Description(System.Diagnostics.Process p)
    {
        lock (DescriptionCache)
            if (DescriptionCache.TryGetValue(p.Id, out var cached)) return cached;
        string d = "";
        try { d = p.MainModule?.FileVersionInfo.FileDescription ?? ""; }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { }
        lock (DescriptionCache) DescriptionCache[p.Id] = d;
        return d;
    }

    /// <summary>
    /// The window the spoken name means, top first. The app's own name counts before window titles, so "edge" finds
    /// Microsoft Edge rather than a page titled "Edge detection".
    /// </summary>
    public static AppWindow? Find(string spoken)
    {
        var words = TextNormalizer.Normalize(spoken).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w is not ("the" or "my" or "app" or "window" or "program" or "a")).ToArray();
        if (words.Length == 0) return null;
        var compact = string.Concat(words);
        var windows = Windows();

        bool Matches(string haystack)
        {
            var h = TextNormalizer.Normalize(haystack);
            var hWords = h.Split(' ');
            return words.All(hWords.Contains) || (compact.Length >= 4 && h.Replace(" ", "").Contains(compact));
        }
        return windows.FirstOrDefault(w => Matches($"{w.Process} {Friendly.GetValueOrDefault(w.Process, "")} {w.Description}"))
            ?? windows.FirstOrDefault(w => Matches(w.Title));
    }

    /// <summary>What the policy needs to know about a window. Null when it has gone; no process name when Windows won't say.</summary>
    public static WindowInfo? Inspect(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return null;
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0) return null;
        string process = "";
        try { using var p = System.Diagnostics.Process.GetProcessById((int)pid); process = p.ProcessName; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return null; } // exited meanwhile
        var name = new StringBuilder(256);
        GetClassName(hwnd, name, name.Capacity);
        return new WindowInfo(hwnd, process, name.ToString(), Title(hwnd), IsElevated(pid), pid == Environment.ProcessId);
    }

    /// <summary>Does the process run as administrator? Null when Windows won't say, as it does for protected ones.</summary>
    private static bool? IsElevated(uint pid)
    {
        const uint queryLimitedInformation = 0x1000, tokenQuery = 0x0008;
        const int tokenElevation = 20;
        var process = OpenProcess(queryLimitedInformation, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            if (!OpenProcessToken(process, tokenQuery, out var token)) return null;
            try { return GetTokenInformation(token, tokenElevation, out int elevated, sizeof(int), out _) ? elevated != 0 : null; }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(process); }
    }

    public static IntPtr Foreground() => GetForegroundWindow();

    /// <summary>The window the user was using before talking to VoiceDash.</summary>
    public static AppWindow? Top() => Windows().FirstOrDefault();

    /// <summary>The app's own name ("Microsoft Edge", "Blender"), else its window title.</summary>
    public static string NameOf(AppWindow w) =>
        w.Description.Length is > 0 and < 40 ? w.Description : PageText.PageTitle(w.Title);

    /// <summary>Brings a window to the front. False when Windows didn't allow it.</summary>
    /// <param name="permit">For whatever needs it there: the caller has checked it. The same goes for the keys and the wheel below.</param>
    public static bool Focus(Permit permit, IntPtr hwnd)
    {
        permit.StillWanted();
        if (IsIconic(hwnd)) ShowWindow(hwnd, SwRestore);
        if (GetForegroundWindow() == hwnd) return true;
        // Windows only lets an app that had the last input hand over focus. A mouse event that does nothing counts,
        // and unlike a key it can't do anything in whichever window is in front.
        Gate.Send(permit, () => SendInput(1, [new Input { Type = InputMouse }], Marshal.SizeOf<Input>()));
        SetForegroundWindow(hwnd);
        Thread.Sleep(150);
        return GetForegroundWindow() == hwnd;
    }

    public static (bool Ok, string Message) BringToFront(Permit permit, AppWindow w)
    {
        Policies.Check(permit, PolicyAction.WindowControl);
        return Focus(permit, w.Hwnd) ? (true, $"{NameOf(w)} is in front.") : (false, $"Windows wouldn't let me bring {NameOf(w)} forward. Click it in the taskbar.");
    }

    /// <summary>"fullscreen", "exit fullscreen", "maximize", "minimize" or "restore".</summary>
    public static (bool Ok, string Message) Size(Permit permit, AppWindow w, string action)
    {
        Policies.Check(permit, PolicyAction.WindowControl);
        var name = NameOf(w);
        switch (action)
        {
            case "minimize":
                ShowWindow(w.Hwnd, SwMinimize);
                return (true, $"Minimized {name}.");
            case "maximize":
            case "restore":
                ShowWindow(w.Hwnd, action == "maximize" ? SwMaximize : SwRestore);
                Focus(permit, w.Hwnd);
                return (true, action == "maximize" ? $"Maximized {name}." : $"{name} is back to its normal size.");
        }

        bool full = IsFullScreen(w.Hwnd);
        if (action == "exit fullscreen" && !full) return (true, $"{name} isn't fullscreen.");
        if (action == "fullscreen" && full) return (true, $"{name} is already fullscreen.");
        if (!Focus(permit, w.Hwnd)) return (false, $"Windows wouldn't let me switch to {name}. Click it and try again.");
        if (ActionPolicy.WindowProblem(Inspect(w.Hwnd)) is not null)
        {
            // Never a key press here, not even F11.
            if (action == "exit fullscreen") return (false, $"I don't press keys in {name}. Press F11 there yourself.");
            ShowWindow(w.Hwnd, SwMaximize);
            return (true, $"Maximized {name}. I don't press keys in it, so for fullscreen press F11 yourself.");
        }
        Press(permit, w.Hwnd, VkF11); // fullscreen on and off in browsers, File Explorer and many other apps
        Thread.Sleep(400);
        if (action == "exit fullscreen")
            return IsFullScreen(w.Hwnd) ? (false, $"{name} is still fullscreen. Try pressing Esc or F11.") : (true, $"{name} is out of fullscreen.");
        if (IsFullScreen(w.Hwnd)) return (true, $"{name} is fullscreen. Say “exit full screen” to go back.");
        ShowWindow(w.Hwnd, SwMaximize); // apps without a fullscreen mode: as big as it gets
        return (true, $"{name} doesn't have a fullscreen mode, so I maximized it.");
    }

    private static bool IsFullScreen(IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out var r)) return false;
        var monitor = MonitorFromWindow(hwnd, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) return false;
        var m = info.Monitor;
        // Fullscreen covers the whole monitor (give or take a pixel); a maximized window stops at the taskbar.
        const int slack = 2;
        return r.Left <= m.Left + slack && r.Top <= m.Top + slack && r.Right >= m.Right - slack && r.Bottom >= m.Bottom - slack;
    }

    /// <summary>
    /// Scrolls the window as a mouse wheel would: brings it forward, puts the pointer in its middle, turns the
    /// wheel, and puts the pointer back. Works in any app, wherever the keyboard focus is.
    /// </summary>
    /// <param name="direction">"down", "up", "top" or "bottom".</param>
    /// <param name="amount">"small", "large", or null for an ordinary flick of the wheel.</param>
    public static (bool Ok, string Message) Scroll(Permit permit, AppWindow w, string direction, string? amount)
    {
        Policies.Check(permit, PolicyAction.BrowserControl);
        if (!Focus(permit, w.Hwnd)) return (false, $"Windows wouldn't let me switch to {NameOf(w)}. Click it and try again.");
        if (!GetWindowRect(w.Hwnd, out var r)) return (false, "I couldn't find that window on the screen.");
        GetCursorPos(out var pointer);
        // A bit below the middle, so the pointer is over the page rather than a browser's toolbar.
        SetCursorPos((r.Left + r.Right) / 2, r.Top + (r.Bottom - r.Top) * 3 / 5);
        try
        {
            Thread.Sleep(30);
            int sign = direction is "down" or "bottom" ? -1 : 1; // the wheel's "down" is a negative turn
            if (direction is "top" or "bottom")
            {
                for (int i = 0; i < 12; i++) { Wheel(permit, w.Hwnd, sign * WheelNotch * 40); Thread.Sleep(15); } // far enough for any page
            }
            else
            {
                int notches = amount switch { "small" => 2, "large" => 12, _ => 5 };
                for (int i = 0; i < notches; i++) { Wheel(permit, w.Hwnd, sign * WheelNotch); Thread.Sleep(25); } // one click at a time, like a real wheel
            }
            Thread.Sleep(60);
        }
        finally { SetCursorPos(pointer.X, pointer.Y); } // also after Stop, or when another window came to the front
        return (true, direction switch { "down" => "Scrolled down.", "up" => "Scrolled up.", "top" => "At the top.", _ => "At the bottom." });
    }

    private const int WheelNotch = 120;

    private static void Wheel(Permit permit, IntPtr hwnd, int delta)
    {
        var input = new Input { Type = InputMouse, U = new InputUnion { Mi = new MouseInput { MouseData = unchecked((uint)delta), Flags = MouseWheel } } };
        SendTo(permit, hwnd, [input]);
    }

    // ---------- folders ----------

    public static string? FolderPath(string folder) => folder switch
    {
        "downloads" => SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out var path) == 0 ? path : null,
        "documents" => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "desktop" => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        "pictures" => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        "music" => Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
        "videos" => Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
        _ => null,
    };

    /// <summary>Only for a file whose kind was checked: Windows would run a program the same way.</summary>
    public static (bool Ok, string Message) OpenFile(Permit permit, string file)
    {
        Policies.Check(permit, PolicyAction.StartWork);
        try
        {
            Processes.Start(permit, new ProcessStartInfo(file) { UseShellExecute = true });
            return (true, "Opened.");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            AppPaths.LogError("Opening a result", ex);
            return (false, "I couldn't open it.");
        }
    }

    public static (bool Ok, string Message) OpenFolder(Permit permit, string folder)
    {
        Policies.Check(permit, PolicyAction.OpenFolder);
        var path = FolderPath(folder);
        if (path is null || !Directory.Exists(path)) return (false, $"I couldn't find your {folder} folder.");
        try
        {
            Processes.Start(permit, new ProcessStartInfo("explorer.exe") { ArgumentList = { path }, UseShellExecute = false });
            return (true, $"Opening your {folder} folder.");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            AppPaths.LogError("Opening a folder", ex);
            return (false, $"I couldn't open your {folder} folder.");
        }
    }

    /// <summary>The newest files in Downloads, said the way a person would ("Blender Installer, 20 minutes ago").</summary>
    public static (bool Ok, string Message) RecentDownloads()
    {
        var path = FolderPath("downloads");
        if (path is null || !Directory.Exists(path)) return (false, "I couldn't find your Downloads folder.");
        var files = new DirectoryInfo(path).EnumerateFiles()
            .Where(f => !f.Attributes.HasFlag(FileAttributes.Hidden) && f.Extension.ToLowerInvariant() is not (".part" or ".crdownload" or ".tmp" or ".partial") && f.Name != "desktop.ini")
            .OrderByDescending(f => f.CreationTimeUtc > f.LastWriteTimeUtc ? f.CreationTimeUtc : f.LastWriteTimeUtc)
            .Take(5).ToList();
        if (files.Count == 0) return (true, "Your Downloads folder is empty.");
        var items = files.Select(f => $"{Path.GetFileNameWithoutExtension(f.Name)}, {Ago(f.CreationTimeUtc > f.LastWriteTimeUtc ? f.CreationTimeUtc : f.LastWriteTimeUtc)}").ToList();
        return (true, (items.Count == 1 ? "Your latest download: " : "Your latest downloads: ") + string.Join("; ", items) + ". Say “open my downloads” to see them.");
    }

    private static string Ago(DateTime utc)
    {
        var span = DateTime.UtcNow - utc;
        return span.TotalMinutes < 2 ? "just now"
            : span.TotalHours < 1 ? $"{(int)span.TotalMinutes} minutes ago"
            : span.TotalHours < 24 ? ((int)span.TotalHours == 1 ? "an hour ago" : $"{(int)span.TotalHours} hours ago")
            : span.TotalDays < 2 ? "yesterday"
            : $"on {utc.ToLocalTime():MMMM d}";
    }

    public static (bool Ok, string Message) StoreSearch(Permit permit, string words)
    {
        Policies.Check(permit, PolicyAction.Launch, app: "ms-windows-store:");
        try
        {
            Processes.Start(permit, new ProcessStartInfo("ms-windows-store://search/?query=" + Uri.EscapeDataString(words)) { UseShellExecute = true });
            return (true, $"Searching the Microsoft Store for {words}.");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            AppPaths.LogError("Microsoft Store search", ex);
            return (false, "I couldn't open the Microsoft Store.");
        }
    }

    // ---------- keyboard ----------

    public const ushort VkBack = 0x08, VkTab = 0x09, VkReturn = 0x0D, VkShift = 0x10, VkControl = 0x11, VkMenu = 0x12, VkEscape = 0x1B,
        VkSpace = 0x20, VkPageUp = 0x21, VkPageDown = 0x22, VkEnd = 0x23, VkHome = 0x24,
        VkLeft = 0x25, VkUp = 0x26, VkRight = 0x27, VkDown = 0x28, VkDelete = 0x2E, VkF11 = 0x7A;

    /// <summary>All simulated keys and mouse input goes through here, so nothing can be sent while a click is being waited for.</summary>
    public static InputGate Gate { get; } = new();

    /// <summary>Sends input to the window in front, which has to be the one it's meant for. Never to VoiceDash itself.</summary>
    private static void SendTo(Permit permit, IntPtr hwnd, Input[] inputs) => Gate.Send(permit, () =>
    {
        var front = GetForegroundWindow();
        GetWindowThreadProcessId(front, out var pid);
        if (pid == Environment.ProcessId) throw new InputRefusedException("I don't press keys in my own window.");
        if (front != hwnd) throw new InputRefusedException("Another window came to the front, so I stopped.");
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
    });

    /// <summary>Presses the keys together in the window, then lets go in reverse order.</summary>
    public static void Press(Permit permit, IntPtr hwnd, params ushort[] keys) =>
        SendTo(permit, hwnd, keys.Select(k => Key(k, 0)).Concat(keys.Reverse().Select(k => Key(k, KeyUp))).ToArray());

    /// <summary>Types text as characters, whatever the keyboard layout.</summary>
    /// <param name="permit">One for words, so that the rules have been asked about the box they go into. No other will do.</param>
    public static void TypeText(Permit permit, IntPtr hwnd, string text)
    {
        if (!permit.ForWords) throw new ArgumentException("Nothing may be typed with a permit for something else.", nameof(permit));
        var inputs = new List<Input>();
        foreach (var c in text)
        {
            inputs.Add(new Input { Type = InputKeyboard, U = new InputUnion { Ki = new KeybdInput { Scan = c, Flags = KeyUnicode } } });
            inputs.Add(new Input { Type = InputKeyboard, U = new InputUnion { Ki = new KeybdInput { Scan = c, Flags = KeyUnicode | KeyUp } } });
        }
        SendTo(permit, hwnd, inputs.ToArray());
    }

    /// <summary>After opening an app: waits until its window is in front, so the next step doesn't act on the old one.</summary>
    public static void WaitForNewTop(IntPtr before, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < timeout && (Top()?.Hwnd ?? IntPtr.Zero) == before) Thread.Sleep(100);
        Thread.Sleep(300);
    }

    private static Input Key(ushort vk, uint flags) => new() { Type = InputKeyboard, U = new InputUnion { Ki = new KeybdInput { Vk = vk, Flags = flags } } };

    private static string Title(IntPtr hwnd)
    {
        var sb = new StringBuilder(512);
        GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    // ---------- Win32 ----------

    private const uint InputMouse = 0, InputKeyboard = 1, KeyUp = 0x0002, KeyUnicode = 0x0004, MouseWheel = 0x0800;
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    private const int GwlStyle = -16, GwlExStyle = -20, WsExToolWindow = 0x80, WsCaption = 0x00C00000, DwmwaCloaked = 14;
    private const int SwMaximize = 3, SwMinimize = 6, SwRestore = 9;

    [StructLayout(LayoutKind.Sequential)] private struct Input { public uint Type; public InputUnion U; }
    [StructLayout(LayoutKind.Explicit)] private struct InputUnion { [FieldOffset(0)] public MouseInput Mi; [FieldOffset(0)] public KeybdInput Ki; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseInput { public int Dx, Dy; public uint MouseData, Flags, Time; public IntPtr ExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct KeybdInput { public ushort Vk, Scan; public uint Flags, Time; public IntPtr ExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }
    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(IntPtr token, int what, out int value, int size, out int needed);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out string path);
}
