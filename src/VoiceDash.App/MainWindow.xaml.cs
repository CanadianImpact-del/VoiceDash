using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

public partial class MainWindow : Window
{
    private readonly CommandCenter _center;
    private readonly Func<SettingsWindow> _openSettings;
    private readonly Services.AppSettings _settings;

    private readonly SystemStats _stats = new();
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private int _ticks;

    public bool AllowClose { get; set; }

    /// <summary>A line in the core panel's readouts.</summary>
    public sealed record Readout(Geometry Icon, string Label, string Note, string Value);

    public event Action? HiddenToTray;

    public MainWindow(CommandCenter center, Services.AppSettings settings, Func<SettingsWindow> openSettings)
    {
        InitializeComponent();
        // Fit the screen (with Windows scaling, 1600 x 940 can be taller than it).
        var area = SystemParameters.WorkArea;
        Width = Math.Min(Width, area.Width - 16);
        Height = Math.Min(Height, area.Height - 16);
        if (settings.FullScreen) SetFullScreen(true, remember: false);
        _center = center;
        _settings = settings;
        _openSettings = openSettings;
        DataContext = center;

        ((INotifyCollectionChanged)center.Log).CollectionChanged += (_, _) => LogScroll.ScrollToEnd();
        center.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CommandCenter.Draft)) ShowDraft(center.Draft);
            if (e.PropertyName == nameof(CommandCenter.State)) UpdateCore();
        };

        SystemPanel.DataContext = _stats;
        NetText.SetBinding(TextBlock.TextProperty, new Binding(nameof(SystemStats.Network)) { Source = _stats });
        VersionText.Text = "v" + AppVersion.Current.Split('+')[0];
        _clock.Tick += (_, _) => Tick();
        // Animate and read the PC only while the window is showing: hidden in the tray, VoiceDash stays idle.
        IsVisibleChanged += (_, _) =>
        {
            bool on = IsVisible && WindowState != WindowState.Minimized;
            _stats.Running = on;
            if (on) { _clock.Start(); Tick(); } else _clock.Stop();
            UpdateCore();
        };
        StateChanged += (_, _) =>
        {
            bool on = WindowState != WindowState.Minimized;
            _stats.Running = on;
            if (on) _clock.Start(); else _clock.Stop();
            UpdateCore();
        };
        RefreshHints();
    }

    private void Tick()
    {
        var now = DateTime.Now;
        DateText.Text = now.ToString("dddd, MMMM d, yyyy").ToUpperInvariant();
        ClockText.Text = now.ToString("h:mm:ss tt");
        if (CommandView.IsVisible) PanelRow.Tick();
        if (_ticks++ % 3 == 0) RefreshReadouts();
    }

    private static readonly Geometry BrainIcon = Geometry.Parse("M9,4 a3,3 0 0 0 -3,3 a3,3 0 0 0 -2,5 a3,3 0 0 0 2,5 a3,3 0 0 0 6,1 V4 a3,3 0 0 0 -3,0 M15,4 a3,3 0 0 1 3,3 a3,3 0 0 1 2,5 a3,3 0 0 1 -2,5 a3,3 0 0 1 -6,1");
    private static readonly Geometry WaveIcon = Geometry.Parse("M2,12 h3 l2,-6 l4,12 l4,-14 l3,8 h4");
    private static readonly Geometry SpeakerIcon = Geometry.Parse("M4,9 h4 l5,-4 v14 l-5,-4 h-4 z M16,9 a4,4 0 0 1 0,6 M18,6 a8,8 0 0 1 0,12");
    private static readonly Geometry WakeIcon = Geometry.Parse("M12,3 l2.5,5 5.5,.8 -4,3.9 1,5.5 -5,-2.6 -5,2.6 1,-5.5 -4,-3.9 5.5,-.8 z");
    private static readonly Geometry GridIcon = Geometry.Parse("M4,4 h6 v6 h-6 z M14,4 h6 v6 h-6 z M4,14 h6 v6 h-6 z M14,14 h6 v6 h-6 z");
    private static readonly Geometry TokenIcon = Geometry.Parse("M12,3 a9,9 0 1 1 -0.01,0 M12,7 a5,5 0 1 1 -0.01,0 M12,10 v4");
    private static readonly Geometry ClockIcon = Geometry.Parse("M12,3 a9,9 0 1 1 -0.01,0 M12,7 v5 l3,2");

    private void RefreshReadouts()
    {
        _center.RefreshReadouts();
        Readouts.ItemsSource = new[]
        {
            new Readout(BrainIcon, "AI MODEL", _center.AiModelState, _center.AiModelText),
            new Readout(BrainIcon, "LOCAL MODEL", _center.LocalModelDetail, _center.LocalModelText),
            new Readout(WaveIcon, "SPEECH", "Recognition", _center.SpeechText),
            new Readout(SpeakerIcon, "VOICE", "Replies", _center.VoiceText),
            new Readout(WakeIcon, "WAKE WORD", _center.WakeWordOn ? "Listening" : "Hotkey only", _center.WakeWordText),
            new Readout(GridIcon, "APPS", "On the dashboard", $"{_center.RunningCount} of {_center.AppCount}"),
            new Readout(ClockIcon, "RUNNING FOR", "Since start", _center.RunningFor),
            new Readout(TokenIcon, "VOICEDASH TOKENS", $"Today · {TokenText.Short(_center.OwnTokens.AllTime)} in all",
                TokenText.Short(_center.OwnTokens.Today)),
            new Readout(TokenIcon, "ALL CLAUDE TOKENS", _center.AllSessionTokens is { } all ? $"Today · {TokenText.Short(all.AllTime)} in all" : "Counting…",
                _center.AllSessionTokens is { } a ? TokenText.Short(a.Today) : "—"),
        };
    }

    // ---------- the core's rings ----------

    /// <summary>The core moves only while VoiceDash is listening and on screen; with the mic off it stops and dims.</summary>
    private void UpdateCore()
    {
        bool micOn = !_center.IsMutedState;
        CoreView.Opacity = micOn ? 1 : 0.3;
        if (micOn && IsVisible && WindowState != WindowState.Minimized) StartRings(); else StopRings();
    }

    private bool _spinning;

    private void StartRings()
    {
        if (_spinning) return;
        _spinning = true;
        Spin(RingA, 0, 360, 90);
        Spin(RingB, 360, 0, 40);
        Spin(RingC, 0, 360, 24);
        Spin(Orbit, -18, 342, 60);
        var breathe = new DoubleAnimation(0.75, 1, TimeSpan.FromSeconds(2.5)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(breathe, 20);
        CoreSphere.BeginAnimation(OpacityProperty, breathe);
    }

    private static void Spin(RotateTransform ring, double from, double to, double seconds)
    {
        var a = new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds)) { RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(a, 24); // smooth enough for a slow spin, light on the processor
        ring.BeginAnimation(RotateTransform.AngleProperty, a);
    }

    private void StopRings()
    {
        _spinning = false;
        foreach (var ring in new[] { RingA, RingB, RingC, Orbit }) ring.BeginAnimation(RotateTransform.AngleProperty, null);
        CoreSphere.BeginAnimation(OpacityProperty, null);
    }

    // ---------- tabs and quick actions ----------

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (CommandView is null || AppsView is null || SkillsView is null || MemoryView is null || HistoryView is null) return; // still loading
        if (sender == SettingsTab)
        {
            Settings_Click(sender, e);
            CommandTab.IsChecked = true;
            return;
        }
        CommandView.Visibility = sender == CommandTab ? Visibility.Visible : Visibility.Collapsed;
        AppsView.Visibility = sender == AppsTab ? Visibility.Visible : Visibility.Collapsed;
        HistoryView.Visibility = sender == HistoryTab ? Visibility.Visible : Visibility.Collapsed;
        MemoryView.Visibility = sender == MemoryTab ? Visibility.Visible : Visibility.Collapsed;
        SkillsView.Visibility = sender == SkillsTab ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ManageApps_Click(object sender, MouseButtonEventArgs e) => AppsTab.IsChecked = true;

    // ---------- full screen ----------

    /// <summary>Covers the whole screen, taskbar included (a borderless maximized window), or goes back to a normal window.</summary>
    public void SetFullScreen(bool on, bool remember = true)
    {
        if (remember && _settings.FullScreen != on) { _settings.FullScreen = on; _settings.Save(); }
        // A borderless window covers the taskbar only if it's maximized after losing its border.
        if (on) { WindowState = WindowState.Normal; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; WindowState = WindowState.Maximized; }
        else { WindowStyle = WindowStyle.SingleBorderWindow; ResizeMode = ResizeMode.CanResize; WindowState = WindowState.Normal; }
        FullScreenButton.Content = on ? "EXIT FULL SCREEN" : "FULL SCREEN";
    }

    private bool IsFullScreen => WindowStyle == WindowStyle.None;

    private void FullScreen_Click(object sender, RoutedEventArgs e) => SetFullScreen(!IsFullScreen);

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.F11) { SetFullScreen(!IsFullScreen); e.Handled = true; }
        else if (e.Key == Key.Escape && IsFullScreen && !CommandBox.IsKeyboardFocused) { SetFullScreen(false); e.Handled = true; }
        base.OnPreviewKeyDown(e);
    }
    private void Talk_Click(object sender, RoutedEventArgs e) => _center.PushToTalk();
    private void Downloads_Click(object sender, RoutedEventArgs e) => _center.HandleTyped("open my downloads");
    private void Stop_Click(object sender, RoutedEventArgs e) { _center.EmergencyStop(); UpdateMuteIcon(); }

    private void Resume_Click(object sender, RoutedEventArgs e)
    {
        if (_center.Muted) _center.ToggleMute();
        UpdateMuteIcon();
    }

    public void RefreshHints()
    {
        var w = _settings.WakeWord.Length == 0 ? "" : char.ToUpperInvariant(_settings.WakeWord[0]) + _settings.WakeWord[1..];
        var start = _center.WakeWordOn ? $"Start with “{w}”: " : "Press Ctrl + Alt + Space, then: ";
        TryHint.Text = $"{start}“open Spotify”   “close Notepad”   “what's the date”   “what's the weather in Toronto”   " +
                       "“search for pancake recipes”   “search this” (what you copied)   “new tab”   “go to YouTube”   “close this tab”   " +
                       "“next tab”   “go to the YouTube tab”   “how many tabs are open”   “how many tokens have I used”   “scroll down”   “summarize this page”   “find pirates on this page”   “click Sign in”   “click the first video”   “search Wikipedia for pirates”   “in the search bar type black holes”   “type hello and press enter”   “do you support setting timers?”   “add a feature to set timers”   “approve”   “show me the changes”   “update yourself”   " +
                       "“on this tab, go to Wikipedia”   “bring Edge to the front”   “make it fullscreen”   “open my downloads”   “play my latest playlist”   “pause the music”   “next song”   " +
                       "“hey Claude, …” for anything else";
        HotkeyHint.Visibility = _center.HotkeyAvailable ? Visibility.Visible : Visibility.Collapsed;
        TalkText.Text = $"TALK TO {w.ToUpperInvariant()}";
        WakeSwitch.Content = $"Hands-free (“{w}”)";
        ExampleList.ItemsSource = new[] { $"{w}, open Spotify", $"{w}, what's the weather tomorrow", $"{w}, search YouTube for cats",
            $"{w}, scroll down", "Hey Claude, …" };
        RefreshReadouts();
        ClaudeBadgeText.Text = _center.ClaudeReady ? "Claude connected" : _settings.ClaudeEnabled ? "Claude not set up" : "Claude off";
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            // The X hides to the tray: VoiceDash keeps listening.
            e.Cancel = true;
            Hide();
            HiddenToTray?.Invoke();
        }
        base.OnClosing(e);
    }

    private void Tile_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AppTile tile) _center.HandleTyped($"open {tile.Name}");
    }

    private void TileOpen_Click(object sender, RoutedEventArgs e) => Tile_Click(sender, e);

    private void TileRemove_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not AppTile tile) return;
        var answer = MessageBox.Show(this, $"Remove {tile.Name} from the dashboard? The app itself stays installed.", "VoiceDash",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Yes) _center.RemoveApp(tile.Entry);
    }

    private void AddApp_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new AddAppWindow { Owner = this };
        if (dialog.ShowDialog() == true && dialog.Result is AppEntry app) _center.AddApp(app);
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        var view = CollectionViewSource.GetDefaultView(_center.Tiles);
        var query = TextNormalizer.Normalize(SearchBox.Text);
        view.Filter = query.Length == 0
            ? null
            : o => o is AppTile t && t.Entry.SpokenNames().Any(n => TextNormalizer.Normalize(n).Contains(query));
    }

    private string _shownDraft = "";

    /// <summary>Types out what's being said. Leaves the box alone if the user is typing something themselves.</summary>
    private void ShowDraft(string draft)
    {
        var userTyping = CommandBox.Text.Length > 0 && CommandBox.Text != _shownDraft;
        if (userTyping) return;
        CommandBox.Text = draft;
        CommandBox.CaretIndex = draft.Length;
        _shownDraft = draft;
    }

    private void Send_Click(object sender, RoutedEventArgs e) => SendTyped();

    private void CommandBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { SendTyped(); e.Handled = true; }
    }

    private void SendTyped()
    {
        var text = CommandBox.Text;
        CommandBox.Clear();
        _shownDraft = "";
        if (!string.IsNullOrWhiteSpace(text)) _center.HandleTyped(text);
    }

    private void NewConversation_Click(object sender, RoutedEventArgs e) => _center.HandleTyped("new conversation");

    private void Mute_Click(object sender, RoutedEventArgs e)
    {
        _center.ToggleMute();
        UpdateMuteIcon();
    }

    private void UpdateMuteIcon()
    {
        MicIcon.Opacity = _center.Muted ? 0.4 : 1;
        MuteButton.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, _center.Muted ? "Unmute microphone" : "Mute microphone");
    }

    private void ConfirmYes_Click(object sender, RoutedEventArgs e) => _center.AnswerConfirmation(true);
    private void ConfirmNo_Click(object sender, RoutedEventArgs e) => _center.AnswerConfirmation(false);

    private void Approve_Click(object sender, RoutedEventArgs e) => Answer(sender, approve: true);
    private void CancelApproval_Click(object sender, RoutedEventArgs e) => Answer(sender, approve: false);

    private void Answer(object sender, bool approve)
    {
        if ((sender as FrameworkElement)?.DataContext is LogEntry card)
            _ = _center.AnswerApprovalAsync(card, approve, new System.Windows.Interop.WindowInteropHelper(this).Handle);
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var window = _openSettings();
        window.Owner = this;
        window.ShowDialog();
        RefreshHints();
    }
}
