using System.Windows;
using System.Windows.Controls;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly CommandCenter _center;
    private readonly AutoStartManager _autoStart;
    private bool _removeKey;
    private readonly bool _followUpShown;

    internal SettingsWindow(AppSettings settings, CommandCenter center, AutoStartManager autoStart)
    {
        InitializeComponent();
        _settings = settings;
        _center = center;
        _autoStart = autoStart;

        WakeWord.Text = settings.WakeWord;
        FollowUpEnabled.IsChecked = _followUpShown = center.FollowUp.On;
        FollowUpEnabled.IsEnabled = Policies.Current.MayWakeWord;
        FollowUpSeconds.Text = settings.FollowUpSeconds.ToString();
        SpeakReplies.IsChecked = settings.SpeakReplies;
        var voices = center.Speaking.Speaker.Voices;
        VoiceBox.ItemsSource = voices;
        VoiceBox.SelectedItem = settings.Voice is not null && voices.Contains(settings.Voice) ? settings.Voice : voices.FirstOrDefault();
        RateSlider.Value = settings.Rate;
        VolumeSlider.Value = settings.Volume;
        BriefOn.IsChecked = settings.BriefOn;
        BriefNews.IsChecked = settings.BriefNews;
        ResultsHere.IsChecked = settings.ResultsHere;
        BriefWhen.Text = settings.BriefSchedule;
        ProjectFolders.Text = string.Join(Environment.NewLine, settings.ProjectFolders);
        UpdateCalendarStatus();
        Pronunciations.Text = string.Join(Environment.NewLine, settings.Pronunciations);
        ViaCode.IsChecked = settings.ClaudeVia != "api";
        ViaApi.IsChecked = settings.ClaudeVia == "api";
        var exe = ClaudeCodeAssistant.Find();
        CodeStatus.Text = exe is null
            ? "Claude Code isn't installed. Install it from claude.com/claude-code and sign in with /login, or use an API key."
            : "Found Claude Code. It must be signed in (run claude, then /login). Questions count toward your plan's usage limits.";
        StartWithWindows.IsChecked = autoStart.State != AutoStartState.Off;
        StartMinimized.IsChecked = settings.StartMinimized;
        CityBox.Text = settings.HomeCity;
        ShowRules(settings);
        VersionNote.Text = $"VoiceDash {AppVersion.Current}. " + (center.CanInstallUpdates
            ? "To update, say “update yourself”. To return to the version before, say “go back to the previous version”. Both ask for a click first."
            : "Built from source on this PC: “update yourself” tests, builds and restarts it, after a click.");
        BlockedSites.Text = string.Join(Environment.NewLine, settings.BlockedSites);
        LlamaPath.Text = settings.LlamaServerPath;
        ModelPath.Text = settings.LocalModelPath;
        LookUpEnabled.IsChecked = settings.LookUpEnabled;
        KiwixPath.Text = settings.KiwixServePath;
        WikipediaPath.Text = settings.WikipediaPath;
        IdleMinutes.Text = settings.LocalModelIdleMinutes.ToString();
        UpdateKeyStatus();
        DiskNote.Text = DiskEncryption.Describe();
        StartFresh.Visibility = center.DatabaseLocked ? Visibility.Visible : Visibility.Collapsed;
        OldChats.Visibility = CommandCenter.SavedConversations() is null ? Visibility.Collapsed : Visibility.Visible;
        // A voice previewed with Test voice goes back to the saved one if the window closes without saving.
        Closed += (_, _) => { if (DialogResult != true) _center.Speaking.ApplySettings(); };

        AutoStartNote.Text = autoStart.State == AutoStartState.NeedsRepair
            ? "VoiceDash moved since auto-start was turned on. Saving will point it at this copy."
            : "Starts after you sign in (not before), from this copy of VoiceDash.";
    }

    /// <summary>The choices an organization can overrule: what counts now, and locked where it was set for the user.</summary>
    private void ShowRules(AppSettings settings)
    {
        var rules = Policies.Current;
        void Show(CheckBox box, bool chosen, bool counts, bool locked)
        {
            box.IsChecked = locked ? counts : chosen;
            if (locked) Lock(box);
        }
        // A policy that only allows something leaves the choice to the user.
        Show(WakeEnabled, settings.WakeWordEnabled, rules.WakeWord, rules.Managed(PolicyRules.AllowWakeWord) && !rules.MayWakeWord);
        Show(ClaudeEnabled, settings.ClaudeEnabled, rules.Claude, rules.Managed(PolicyRules.AllowClaude) && !rules.MayClaude);
        Show(LocalEnabled, settings.LocalModelEnabled, rules.LocalModel, rules.Managed(PolicyRules.AllowLocalModel) && !rules.MayLocalModel);
        Show(ReadPrivatePages, settings.ReadPrivatePages, rules.PrivatePages, rules.Managed(PolicyRules.AllowPrivatePages) && !rules.MayPrivatePages);
        Show(LogHeardWords, settings.LogHeardWords, rules.LogHeardWords, rules.Managed(PolicyRules.AllowLogHeardWords) && !rules.MayLogHeardWords);
        Show(ApproveWithHello, settings.ApproveWithHello, rules.ApproveWithHello, rules.HelloRequired);

        HistoryDays.Text = rules.HistoryDays.ToString();
        if (rules.Managed(PolicyRules.HistoryDaysName)) Lock(HistoryDays);
        (rules.Profile == PolicyProfile.Developer ? DeveloperProfile : RestrictedProfile).IsChecked = true;
        if (rules.Managed(PolicyRules.ProfileName)) Lock(ProfileChoice);
        ApprovedApps.Text = string.Join(Environment.NewLine, rules.ApprovedApps);
        if (rules.Managed(PolicyRules.ApprovedAppsList)) Lock(ApprovedApps);
        ApprovedSites.Text = string.Join(Environment.NewLine, rules.ApprovedSites);
        if (rules.Managed(PolicyRules.ApprovedSitesList)) Lock(ApprovedSites);
        if (rules.Managed(PolicyRules.BlockedSitesList)) Note(BlockedSites, "Your organization blocks more sites than these.");
    }

    private void Lock(FrameworkElement control)
    {
        control.IsEnabled = false;
        Note(control, "Managed by your organization");
    }

    private void Note(FrameworkElement control, string text)
    {
        var panel = (Panel)control.Parent;
        panel.Children.Insert(panel.Children.IndexOf(control) + 1, new TextBlock
        {
            Text = text,
            FontSize = 12,
            Foreground = (System.Windows.Media.Brush)FindResource("PaleGreenBrush"),
            Margin = new Thickness(0, 2, 0, 6),
        });
    }

    /// <summary>Starts the list with what's on the dashboard, so turning this on doesn't stop everything from opening.</summary>
    private void Restricted_Checked(object sender, RoutedEventArgs e)
    {
        if (ApprovedApps.IsEnabled && ApprovedApps.Text.Length == 0 && _center is not null)
            ApprovedApps.Text = string.Join(Environment.NewLine, _center.Apps.All.Select(PolicyRules.AppKey));
    }

    private static string[] Lines(TextBox box) => box.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private void UpdateKeyStatus()
    {
        var hasKey = !_removeKey && KeyStore.Load() is not null;
        KeyStatus.Text = hasKey ? "Key saved" : "No key saved";
        RemoveKeyButton.IsEnabled = hasKey;
    }

    private bool _removeCalendar;

    private void UpdateCalendarStatus()
    {
        bool has = !_removeCalendar && KeyStore.Calendar.Load() is not null;
        CalendarStatus.Text = has ? "Calendar link saved" : "No calendar link";
        RemoveCalendarButton.IsEnabled = has;
    }

    private void RemoveCalendar_Click(object sender, RoutedEventArgs e)
    {
        _removeCalendar = true;
        CalendarBox.Clear();
        UpdateCalendarStatus();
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

    private void Browse(TextBox box, string filter)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = filter };
        if (dialog.ShowDialog(this) == true) box.Text = dialog.FileName;
    }

    private async void StartFresh_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, CommandCenter.DatabaseLockedText + "\n\nStart a new, empty history? The old files stay beside it, renamed.",
                "History", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (await _center.StartFreshDatabaseAsync()) StartFresh.Visibility = Visibility.Collapsed;
        else MessageBox.Show(this, "That didn't work. The details are in errors.log.", "History", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void OldChats_Click(object sender, RoutedEventArgs e)
    {
        if (CommandCenter.SavedConversations() is not var (folder, count)) return;
        if (MessageBox.Show(this,
                $"Earlier versions let Claude Code save what you said to VoiceDash, readable, in this folder:\n\n{folder}\n\n" +
                $"Delete the {(count == 1 ? "conversation" : $"{count} conversations")} in it? Your own Claude Code projects are in other folders and aren't touched. This can't be undone.",
                "Old conversations", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (_center.DeleteSavedConversations()) OldChats.Visibility = Visibility.Collapsed;
        else MessageBox.Show(this, "A file was in use. Try again later.", "Old conversations", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private async void DeleteData_Click(object sender, RoutedEventArgs e)
    {
        var sure = MessageBox.Show(this,
            "Delete VoiceDash's history, saved questions and answers, logs, feature request list, the notes it wrote in your memory folder, and its saved conversations with Claude Code from this PC?\n\n" +
            "Your settings, apps, skills, API key, calendar link and downloaded voices stay, and so do files you wrote in the memory folder yourself. This can't be undone.",
            "Delete my data", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (sure != MessageBoxResult.Yes) return;
        var all = await _center.DeleteDataAsync();
        MessageBox.Show(this, all ? "Deleted." : "Most of it is deleted, but a file was in use. Close VoiceDash and try again.", "Delete my data", MessageBoxButton.OK,
            all ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void VoiceBox_Changed(object sender, SelectionChangedEventArgs e) => VoiceNote.Text = LocalVoice.Find(VoiceBox.SelectedItem as string) is not { } voice ? ""
        : (LocalSpeechEngine.Missing(voice) is > 0 and var missing ? $"Downloads {missing / 1_000_000} MB once when you test or save it. " : "Downloaded. ") +
          $"Speaks on this PC's processor and uses about {(voice.Engine == LocalSpeech.Pocket ? "650" : "750")} MB of memory while it's the chosen voice.";

    private void CompareVoices_Click(object sender, RoutedEventArgs e)
    {
        var window = new CompareVoicesWindow(_center.Speaking.Speaker, _settings.Voice) { Owner = this };
        window.ShowDialog();
        if (window.Picked is not { } picked) return;
        _center.Speaking.Choose(picked);
        VoiceBox.SelectedItem = picked;
    }

    private async void TestVoice_Click(object sender, RoutedEventArgs e)
    {
        // Preview with what's on screen, without saving.
        var saved = (_settings.Voice, _settings.Rate, _settings.Volume, _settings.SpeakReplies);
        _settings.Voice = VoiceBox.SelectedItem as string;
        _settings.Rate = (int)RateSlider.Value;
        _settings.Volume = (int)VolumeSlider.Value;
        _settings.SpeakReplies = true;
        _center.Speaking.ApplySettings();
        var sample = _center.Speaking.TryAsync();
        (_settings.Voice, _settings.Rate, _settings.Volume, _settings.SpeakReplies) = saved;
        await sample;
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

        if (!int.TryParse(FollowUpSeconds.Text.Trim(), out var seconds) || seconds is < FollowUp.FewestSeconds or > FollowUp.MostSeconds)
        {
            MessageBox.Show(this, $"The seconds for a follow-up must be a number from {FollowUp.FewestSeconds} to {FollowUp.MostSeconds}.", "Listening",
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

        var (sites, approvedSites) = (Lines(BlockedSites), Lines(ApprovedSites));
        if (sites.Concat(approvedSites).FirstOrDefault(s => PageRules.CleanSite(s) is null) is { } bad)
        {
            MessageBox.Show(this, $"“{bad}” isn't a website address. Write it like example.com.", "Privacy", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!int.TryParse(HistoryDays.Text.Trim(), out var days) || days is < 1 or > 3650)
        {
            MessageBox.Show(this, "The days to keep the history must be a number from 1 to 3650.", "Privacy", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (SkillSchedule.Parse(BriefWhen.Text) is not { } briefWhen)
        {
            MessageBox.Show(this, "Write when the brief should be ready like: weekdays 07:00", "Morning brief", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var folders = Lines(ProjectFolders).Select(f => Path.TrimEndingDirectorySeparator(f.Trim('"'))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (folders.Find(f => !Path.IsPathFullyQualified(f) || !Path.Exists(Path.Combine(f, ".git"))) is { } wrong)
        {
            MessageBox.Show(this, $"“{wrong}” isn't a folder with a Git project in it.", "Project folders", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var newCalendar = CalendarBox.Password.Trim();
        if (newCalendar.Length > 0 && CalendarSource.Clean(newCalendar) is null)
        {
            MessageBox.Show(this, "That isn't a calendar link. It begins with https:// or webcal://.", "Calendar", MessageBoxButton.OK, MessageBoxImage.Warning);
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
        if (WakeEnabled.IsEnabled) _settings.WakeWordEnabled = WakeEnabled.IsChecked == true;
        if (FollowUpEnabled.IsChecked == true != _followUpShown) _settings.FollowUp = !_followUpShown; // otherwise it goes on following the profile
        _settings.FollowUpSeconds = seconds;
        _settings.SpeakReplies = SpeakReplies.IsChecked == true;
        _settings.Voice = VoiceBox.SelectedItem as string;
        _settings.Rate = (int)RateSlider.Value;
        _settings.Volume = (int)VolumeSlider.Value;
        _settings.ProjectFolders = folders;
        _settings.BriefOn = BriefOn.IsChecked == true;
        _settings.BriefNews = BriefNews.IsChecked == true;
        _settings.ResultsHere = ResultsHere.IsChecked == true;
        _settings.BriefSchedule = briefWhen.ToString();
        _settings.Pronunciations = [.. Lines(Pronunciations)];
        if (ClaudeEnabled.IsEnabled) _settings.ClaudeEnabled = ClaudeEnabled.IsChecked == true;
        _settings.ClaudeVia = ViaApi.IsChecked == true ? "api" : "code";
        _settings.StartMinimized = StartMinimized.IsChecked == true;
        _settings.HomeCity = CityBox.Text.Trim();
        if (ApproveWithHello.IsEnabled) _settings.ApproveWithHello = ApproveWithHello.IsChecked == true;
        if (ProfileChoice.IsEnabled) _settings.Profile = RestrictedProfile.IsChecked == true ? "restricted" : "developer";
        if (ApprovedApps.IsEnabled) _settings.ApprovedApps = [.. Lines(ApprovedApps)];
        if (ApprovedSites.IsEnabled) _settings.ApprovedSites = [.. approvedSites.Select(s => PageRules.CleanSite(s)!).Distinct()];
        _settings.BlockedSites = [.. sites.Select(s => PageRules.CleanSite(s)!).Distinct()];
        if (ReadPrivatePages.IsEnabled) _settings.ReadPrivatePages = ReadPrivatePages.IsChecked == true;
        if (LogHeardWords.IsEnabled) _settings.LogHeardWords = LogHeardWords.IsChecked == true;
        if (HistoryDays.IsEnabled) _settings.HistoryDays = days;
        if (LocalEnabled.IsEnabled) _settings.LocalModelEnabled = LocalEnabled.IsChecked == true;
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
            if (newCalendar.Length > 0) KeyStore.Calendar.Save(newCalendar);
            else if (_removeCalendar) KeyStore.Calendar.Delete();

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
