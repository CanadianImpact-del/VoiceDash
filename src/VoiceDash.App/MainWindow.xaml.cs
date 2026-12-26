using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using VoiceDash.Core;

namespace VoiceDash.App;

public partial class MainWindow : Window
{
    private readonly CommandCenter _center;
    private readonly Func<SettingsWindow> _openSettings;
    private readonly Services.AppSettings _settings;

    public bool AllowClose { get; set; }
    public event Action? HiddenToTray;

    public MainWindow(CommandCenter center, Services.AppSettings settings, Func<SettingsWindow> openSettings)
    {
        InitializeComponent();
        _center = center;
        _settings = settings;
        _openSettings = openSettings;
        DataContext = center;

        ((INotifyCollectionChanged)center.Log).CollectionChanged += (_, _) => LogScroll.ScrollToEnd();
        center.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(CommandCenter.Draft)) ShowDraft(center.Draft); };
        RefreshHints();
    }

    public void RefreshHints()
    {
        var w = _settings.WakeWord.Length == 0 ? "" : char.ToUpperInvariant(_settings.WakeWord[0]) + _settings.WakeWord[1..];
        var start = _settings.WakeWordEnabled ? $"Start with “{w}”: " : "Press Ctrl + Alt + Space, then: ";
        TryHint.Text = $"{start}“open Spotify”   “close Notepad”   “what's the date”   “what's the weather in Toronto”   " +
                       "“search for pancake recipes”   “search this” (what you copied)   “new tab”   “go to YouTube”   “close this tab”   " +
                       "“next tab”   “go to the YouTube tab”   “how many tabs are open”“scroll down”   “summarize this page”   “find pirates on this page”   “search Wikipedia for pirates”   “in the search bar type black holes”   “type hello and press enter”   “do you support setting timers?”   “add a feature to set timers”   “approve”   “show me the changes”   “update yourself”   " +
                       "“on this tab, go to Wikipedia”   “bring Edge to the front”   “make it fullscreen”   “open my downloads”   " +
                       "“hey Claude, …” for anything else";
        HotkeyHint.Visibility = _center.HotkeyAvailable ? Visibility.Visible : Visibility.Collapsed;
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
        MicIcon.Opacity = _center.Muted ? 0.4 : 1;
        MuteButton.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, _center.Muted ? "Unmute microphone" : "Mute microphone");
    }

    private void ConfirmYes_Click(object sender, RoutedEventArgs e) => _center.AnswerConfirmation(true);
    private void ConfirmNo_Click(object sender, RoutedEventArgs e) => _center.AnswerConfirmation(false);

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var window = _openSettings();
        window.Owner = this;
        window.ShowDialog();
        RefreshHints();
    }
}
