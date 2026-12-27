using System.Windows;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly CommandCenter _center;
    private readonly AutoStartManager _autoStart;
    private bool _removeKey;

    public SettingsWindow(AppSettings settings, CommandCenter center, AutoStartManager autoStart)
    {
        InitializeComponent();
        _settings = settings;
        _center = center;
        _autoStart = autoStart;

        WakeEnabled.IsChecked = settings.WakeWordEnabled;
        WakeWord.Text = settings.WakeWord;
        SpeakReplies.IsChecked = settings.SpeakReplies;
        VoiceBox.ItemsSource = center.Voices;
        VoiceBox.SelectedItem = settings.Voice is not null && center.Voices.Contains(settings.Voice) ? settings.Voice : center.Voices.FirstOrDefault();
        RateSlider.Value = settings.Rate;
        VolumeSlider.Value = settings.Volume;
        ClaudeEnabled.IsChecked = settings.ClaudeEnabled;
        ViaCode.IsChecked = settings.ClaudeVia != "api";
        ViaApi.IsChecked = settings.ClaudeVia == "api";
        var exe = ClaudeCodeAssistant.Find();
        CodeStatus.Text = exe is null
            ? "Claude Code isn't installed. Install it from claude.com/claude-code and sign in with /login, or use an API key."
            : "Found Claude Code. It must be signed in (run claude, then /login). Questions count toward your plan's usage limits.";
        StartWithWindows.IsChecked = autoStart.State != AutoStartState.Off;
        StartMinimized.IsChecked = settings.StartMinimized;
        CityBox.Text = settings.HomeCity;
        ApproveWithHello.IsChecked = settings.ApproveWithHello;
        BlockedSites.Text = string.Join(Environment.NewLine, settings.BlockedSites);
        ReadPrivatePages.IsChecked = settings.ReadPrivatePages;
        LogHeardWords.IsChecked = settings.LogHeardWords;
        HistoryDays.Text = settings.HistoryDays.ToString();
        LocalEnabled.IsChecked = settings.LocalModelEnabled;
        LlamaPath.Text = settings.LlamaServerPath;
        ModelPath.Text = settings.LocalModelPath;
        LookUpEnabled.IsChecked = settings.LookUpEnabled;
        KiwixPath.Text = settings.KiwixServePath;
        WikipediaPath.Text = settings.WikipediaPath;
        IdleMinutes.Text = settings.LocalModelIdleMinutes.ToString();
        UpdateKeyStatus();
        // A voice previewed with Test voice goes back to the saved one if the window closes without saving.
        Closed += (_, _) => { if (DialogResult != true) _center.ApplyVoice(); };

        AutoStartNote.Text = autoStart.State == AutoStartState.NeedsRepair
            ? "VoiceDash moved since auto-start was turned on. Saving will point it at this copy."
            : "Starts after you sign in (not before), from this copy of VoiceDash.";
    }

    private void UpdateKeyStatus()
    {
        var hasKey = !_removeKey && KeyStore.Load() is not null;
        KeyStatus.Text = hasKey ? "Key saved" : "No key saved";
        RemoveKeyButton.IsEnabled = hasKey;
    }

    private void RemoveKey_Click(object sender, RoutedEventArgs e)
    {
        _removeKey = true;
        KeyBox.Clear();
        UpdateKeyStatus();
    }

    private void BrowseLlama_Click(object sender, RoutedEventArgs e) => Browse(LlamaPath, "llama-server.exe|llama-server.exe|Programs|*.exe");
    private void BrowseModel_Click(object sender, RoutedEventArgs e) => Browse(ModelPath, "Models (*.gguf)|*.gguf");

    private void BrowseKiwix_Click(object sender, RoutedEventArgs e) => Browse(KiwixPath, "kiwix-serve.exe|kiwix-serve.exe|Programs|*.exe");
    private void BrowseWikipedia_Click(object sender, RoutedEventArgs e) => Browse(WikipediaPath, "Wikipedia (*.zim)|*.zim");

    private void Browse(System.Windows.Controls.TextBox box, string filter)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = filter };
        if (dialog.ShowDialog(this) == true) box.Text = dialog.FileName;
    }

    private async void DeleteData_Click(object sender, RoutedEventArgs e)
    {
        var sure = MessageBox.Show(this,
            "Delete VoiceDash's history, logs, feature request list and its saved conversations with Claude Code from this PC?\n\n" +
            "Your settings, apps, API key and downloaded voices stay. This can't be undone.",
            "Delete my data", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (sure != MessageBoxResult.Yes) return;
        var all = await _center.DeleteDataAsync();
        MessageBox.Show(this, all ? "Deleted." : "Most of it is deleted, but a file was in use. Close VoiceDash and try again.", "Delete my data", MessageBoxButton.OK,
            all ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void TestVoice_Click(object sender, RoutedEventArgs e)
    {
        // Preview with what's on screen, without saving.
        var saved = (_settings.Voice, _settings.Rate, _settings.Volume, _settings.SpeakReplies);
        _settings.Voice = VoiceBox.SelectedItem as string;
        _settings.Rate = (int)RateSlider.Value;
        _settings.Volume = (int)VolumeSlider.Value;
        _settings.SpeakReplies = true;
        _center.ApplyVoice();
        _center.TestVoice();
        (_settings.Voice, _settings.Rate, _settings.Volume, _settings.SpeakReplies) = saved;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var wake = TextNormalizer.Normalize(WakeWord.Text);
        try
        {
            _ = new CommandParser(wake);
        }
        catch (ArgumentException ex)
        {
            MessageBox.Show(this, ex.Message, "Wake word", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (wake.Length < 3)
        {
            MessageBox.Show(this, "Use a wake word of at least three letters so it isn't triggered by accident.", "Wake word",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var (llama, model) = (LocalModelServer.CleanPath(LlamaPath.Text), LocalModelServer.CleanPath(ModelPath.Text));
        if (LocalEnabled.IsChecked == true && LocalModelServer.PathProblem(llama, model) is { } problem)
        {
            MessageBox.Show(this, problem + " Fix it, or turn the local model off.", "Local model", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var (kiwix, wikipedia) = (LocalModelServer.CleanPath(KiwixPath.Text), LocalModelServer.CleanPath(WikipediaPath.Text));
        if (LocalEnabled.IsChecked == true && LookUpEnabled.IsChecked == true && WikipediaServer.PathProblem(kiwix, wikipedia) is { } missing)
        {
            MessageBox.Show(this, missing + " Fix it, or turn looking up off.", "Wikipedia", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!int.TryParse(IdleMinutes.Text.Trim(), out var idle) || idle is < 1 or > LocalModelServer.MaxIdleMinutes)
        {
            MessageBox.Show(this, $"The minutes before unloading must be a number from 1 to {LocalModelServer.MaxIdleMinutes}.", "Local model",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var sites = BlockedSites.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (sites.FirstOrDefault(s => PageRules.CleanSite(s) is null) is { } bad)
        {
            MessageBox.Show(this, $"“{bad}” isn't a website address. Write it like example.com.", "Privacy", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!int.TryParse(HistoryDays.Text.Trim(), out var days) || days is < 1 or > 3650)
        {
            MessageBox.Show(this, "The days to keep the history must be a number from 1 to 3650.", "Privacy", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var newKey = KeyBox.Password.Trim();
        if (newKey.Length > 0 && !newKey.StartsWith("sk-ant-", StringComparison.Ordinal))
        {
            var go = MessageBox.Show(this, "That doesn't look like a Claude API key (they start with sk-ant-). Save it anyway?",
                "API key", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (go != MessageBoxResult.Yes) return;
        }

        _settings.WakeWord = wake;
        _settings.WakeWordEnabled = WakeEnabled.IsChecked == true;
        _settings.SpeakReplies = SpeakReplies.IsChecked == true;
        _settings.Voice = VoiceBox.SelectedItem as string;
        _settings.Rate = (int)RateSlider.Value;
        _settings.Volume = (int)VolumeSlider.Value;
        _settings.ClaudeEnabled = ClaudeEnabled.IsChecked == true;
        _settings.ClaudeVia = ViaApi.IsChecked == true ? "api" : "code";
        _settings.StartMinimized = StartMinimized.IsChecked == true;
        _settings.HomeCity = CityBox.Text.Trim();
        _settings.ApproveWithHello = ApproveWithHello.IsChecked == true;
        _settings.BlockedSites = [.. sites.Select(s => PageRules.CleanSite(s)!).Distinct()];
        _settings.ReadPrivatePages = ReadPrivatePages.IsChecked == true;
        _settings.LogHeardWords = LogHeardWords.IsChecked == true;
        _settings.HistoryDays = days;
        _settings.LocalModelEnabled = LocalEnabled.IsChecked == true;
        _settings.LlamaServerPath = llama;
        _settings.LocalModelPath = model;
        _settings.LocalModelIdleMinutes = idle;
        _settings.LookUpEnabled = LookUpEnabled.IsChecked == true;
        _settings.KiwixServePath = kiwix;
        _settings.WikipediaPath = wikipedia;

        try
        {
            if (newKey.Length > 0) KeyStore.Save(newKey);
            else if (_removeKey) KeyStore.Delete();

            if (StartWithWindows.IsChecked == true) _autoStart.Enable();
            else _autoStart.Disable();

            _settings.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            AppPaths.LogError("Saving settings", ex);
            MessageBox.Show(this, "Couldn't save settings: " + ex.Message, "VoiceDash", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        _center.ApplySettings();
        DialogResult = true;
    }
}
