using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using VoiceDash.App.Services;
using VoiceDash.Core;
using Forms = System.Windows.Forms;

namespace VoiceDash.App;

public partial class App : Application
{
    private const string MutexName = @"Local\VoiceDash.SingleInstance";
    private const string ShowEventName = @"Local\VoiceDash.Show";

    private Mutex? _mutex;
    private EventWaitHandle? _showSignal;
    private Forms.NotifyIcon? _tray;
    private CommandCenter? _center;
    private MainWindow? _window;
    private HotkeyManager? _hotkey;
    private AppSettings _settings = new();
    private AutoStartManager? _autoStart;
    private bool _toldAboutTray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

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

        _settings = AppSettings.Load();
        _autoStart = new AutoStartManager(new RegistryRunKey(), Environment.ProcessPath ?? "VoiceDash.exe");
        _autoStart.RepairIfNeeded();

        _center = new CommandCenter(Dispatcher, _settings);
        _window = new MainWindow(_center, _settings, () => new SettingsWindow(_settings, _center, _autoStart));
        _center.ShowRequested += ShowDashboard;
        _center.HideRequested += () => _window.Hide();
        _window.HiddenToTray += TellAboutTray;

        // The hotkey needs a window handle even while the window is hidden.
        var handle = new WindowInteropHelper(_window).EnsureHandle();
        _hotkey = new HotkeyManager(handle);
        _hotkey.Pressed += () => _center.PushToTalk();
        _center.HotkeyAvailable = _hotkey.Registered;
        _window.RefreshHints();

        CreateTray();

        var minimized = e.Args.Contains("--minimized", StringComparer.OrdinalIgnoreCase) && _settings.StartMinimized;
        if (!minimized) ShowDashboard();
    }

    private void CreateTray()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Show dashboard", null, (_, _) => ShowDashboard());
        menu.Items.Add("Mute / unmute microphone", null, (_, _) => _center?.ToggleMute());
        menu.Items.Add("Settings", null, (_, _) => { ShowDashboard(); _window?.Dispatcher.BeginInvoke(OpenSettings); });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit VoiceDash", null, (_, _) => ExitApp());

        _tray = new Forms.NotifyIcon
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application,
            Text = "VoiceDash",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => ShowDashboard();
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
        _tray.ShowBalloonTip(4000, "VoiceDash is still listening",
            "It's in the system tray. Right-click the icon to exit.", Forms.ToolTipIcon.Info);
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
