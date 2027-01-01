using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using VoiceDash.App.Services;
using VoiceDash.Core;
using Forms = System.Windows.Forms;

namespace VoiceDash.App;

public partial class App : Application
{
    // A test run with its own data folder is separate from the user's VoiceDash.
    private static readonly string Instance = AppPaths.Override is { } folder ? "." + string.Concat(folder.ToLowerInvariant().Where(char.IsAsciiLetterOrDigit)) : "";
    /// <summary>Exists while the owner's VoiceDash runs. A second one sees it before it opens any file, and ends.</summary>
    internal const string RunningName = @"Local\VoiceDash.SingleInstance";
    private static readonly string MutexName = RunningName + Instance;
    private static readonly string ShowEventName = @"Local\VoiceDash.Show" + Instance;

    private Mutex? _mutex;
    private EventWaitHandle? _showSignal;
    private Forms.NotifyIcon? _tray;
    private CommandCenter? _center;
    private MainWindow? _window;
    private HotkeyManager? _hotkey;
    private AppSettings _settings = new();
    private AutoStartManager? _autoStart;
    private bool _toldAboutTray;

    /// <summary>For tests: only the colors and styles. WPF calls OnStartup by itself for any App object.</summary>
    internal bool ResourcesOnly { get; init; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (ResourcesOnly) return;

        // One copy only: a second launch just brings the first one's window up.
        _mutex = new Mutex(initiallyOwned: true, MutexName, out bool first);
        if (!first)
        {
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch (WaitHandleCannotBeOpenedException) { }
            Shutdown();
            return;
        }
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) => Dispatcher.BeginInvoke(ShowDashboard), null, -1, false);

        DispatcherUnhandledException += (_, args) =>
        {
            AppPaths.LogError("Unhandled", args.Exception);
            args.Handled = true; // stay running in the tray; details go to errors.log
        };

        VoiceLog.Write($"VoiceDash {AppVersion.Current} starts"); // one that doesn't end before the next one starts has crashed, or Windows ended it
        _settings = AppSettings.Load();
        _autoStart = new AutoStartManager(new RegistryRunKey(), Environment.ProcessPath ?? "VoiceDash.exe");
        if (AppPaths.Override is null) _autoStart.RepairIfNeeded();

        _center = new CommandCenter(Dispatcher, _settings);
        _window = new MainWindow(_center, _settings, () => new SettingsWindow(_settings, _center, _autoStart));
        _center.ShowRequested += ShowDashboard;
        _center.HideRequested += () => _window.Hide();
        _center.Listening.NoticeRequested += ShowNotice;
        _center.ExitRequested += ExitApp;
        _center.NotificationRequested += (title, text) => _tray?.ShowBalloonTip(8000, title, text.Length > 200 ? text[..200] + "…" : text, Forms.ToolTipIcon.Info);
        _center.Listening.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(Listening.MicLive)) ShowMicOnTray(); };
        _window.HiddenToTray += TellAboutTray;
        if (AppPaths.Override is not null)
        {
            // A test run ends with its window.
            _window.AllowClose = true;
            _window.Closed += (_, _) => Shutdown();
        }

        // The hotkey needs a window handle even while the window is hidden.
        var handle = new WindowInteropHelper(_window).EnsureHandle();
        _hotkey = new HotkeyManager(handle);
        _hotkey.Pressed += () => _center.Listening.PushToTalk();
        _center.Dashboard.HotkeyAvailable = _hotkey.Registered;
        _window.RefreshHints();

        CreateTray();

        var minimized = e.Args.Contains("--minimized", StringComparer.OrdinalIgnoreCase) && _settings.StartMinimized;
        if (!minimized || !_center.Listening.NoticeAccepted) ShowDashboard();
        if (!_center.Listening.NoticeAccepted) Dispatcher.BeginInvoke(ShowNotice, DispatcherPriority.ApplicationIdle);
    }

    private bool _noticeOpen;

    private void ShowNotice()
    {
        if (_noticeOpen || _center is null || _center.Listening.NoticeAccepted) return;
        ShowDashboard();
        _noticeOpen = true;
        try { if (new NoticeWindow(_settings) { Owner = _window }.ShowDialog() == true) _center.Listening.AcceptNotice(); }
        finally { _noticeOpen = false; }
    }

    private System.Drawing.Icon? _icon, _liveIcon;

    /// <summary>A red dot on the tray icon while the microphone is live, for when the window is hidden.</summary>
    private void ShowMicOnTray()
    {
        if (_tray is null || _center is null) return;
        _tray.Icon = _center.Listening.MicLive ? _liveIcon : _icon;
        _tray.Text = _center.Listening.MicLive ? "VoiceDash: microphone on" : "VoiceDash: microphone off";
    }

    private static System.Drawing.Icon WithDot(System.Drawing.Icon icon)
    {
        using var bitmap = icon.ToBitmap();
        using (var g = System.Drawing.Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            float size = bitmap.Width * 0.5f, at = bitmap.Width - size - 1;
            g.FillEllipse(System.Drawing.Brushes.White, at - 1, at - 1, size + 2, size + 2);
            g.FillEllipse(System.Drawing.Brushes.Red, at, at, size, size);
        }
        return System.Drawing.Icon.FromHandle(bitmap.GetHicon()); // kept until VoiceDash ends
    }

    private void CreateTray()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Show dashboard", null, (_, _) => ShowDashboard());
        menu.Items.Add("Mute / unmute microphone", null, (_, _) => _center?.Listening.ToggleMute());
        menu.Items.Add("Settings", null, (_, _) => { ShowDashboard(); _window?.Dispatcher.BeginInvoke(OpenSettings); });
        if (_center?.CanInstallUpdates == true)
        {
            menu.Items.Add("Check for updates", null, async (_, _) => { ShowDashboard(); await _center.InstallPublishedAsync(previous: false); });
            menu.Items.Add("Go back to the previous version", null, async (_, _) => { ShowDashboard(); await _center.InstallPublishedAsync(previous: true); });
        }
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit VoiceDash", null, (_, _) => ExitApp());

        _icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application;
        _liveIcon = WithDot(_icon);
        _tray = new Forms.NotifyIcon
        {
            Icon = _icon,
            Text = "VoiceDash",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => ShowDashboard();
        ShowMicOnTray();
    }

    private void OpenSettings()
    {
        if (_window is null || _center is null || _autoStart is null) return;
        new SettingsWindow(_settings, _center, _autoStart) { Owner = _window }.ShowDialog();
        _window.RefreshHints();
    }

    private void ShowDashboard()
    {
        if (_window is null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.SetFullScreen(_settings.FullScreen, remember: false);
        _window.Activate();
    }

    private void TellAboutTray()
    {
        if (_toldAboutTray || _tray is null) return;
        _toldAboutTray = true;
        _tray.ShowBalloonTip(4000, "VoiceDash is still running",
            "It's in the system tray, with a red dot while it listens. Right-click the icon to exit.", Forms.ToolTipIcon.Info);
    }

    internal void ExitApp()
    {
        if (_window is not null) { _window.AllowClose = true; _window.Close(); }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _hotkey?.Dispose();
        _center?.Dispose();
        if (_center is not null) VoiceLog.Write("VoiceDash ends");
        if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); }
        _showSignal?.Dispose();
        if (_mutex is not null)
        {
            try { _mutex.ReleaseMutex(); } catch (ApplicationException) { }
            _mutex.Dispose();
        }
        base.OnExit(e);
    }
}
