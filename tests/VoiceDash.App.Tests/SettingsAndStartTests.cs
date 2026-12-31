using System.Diagnostics;
using System.Windows.Automation;
using VoiceDash.App.Services;
using VoiceDash.Core;
using VoiceDash.Core.Tests;

namespace VoiceDash.App.Tests;

public class SettingsAndStartTests
{
    [Fact]
    public void Starts_with_damaged_files() => Rig.Run(async rig =>
    {
        Assert.True(rig.Settings.WakeWordEnabled); // back to the defaults
        Assert.Contains(rig.Texts, t => t.Contains("app list was damaged"));
        Assert.Contains(rig.Center.Apps, a => a.Name == "Notepad");
        Assert.Contains(Directory.EnumerateFiles(AppPaths.Folder, "apps*"), f => f != AppPaths.Apps); // the old one is kept
        Assert.Null(KeyStore.Load());
        await rig.Type("what time is it");
        Assert.StartsWith("It's", rig.Last);
        await rig.Until(() => rig.Center.DatabaseLocked, "the history left alone");
        Assert.StartsWith("{ damaged", File.ReadAllText(AppPaths.History)); // for the owner to decide about
    }, prepare: null, keepFiles: Damage());

    private static bool Damage()
    {
        TestData.Clear();
        foreach (var file in new[] { AppPaths.Settings, AppPaths.Apps, AppPaths.ClaudeKey, AppPaths.History, Path.Combine(AppPaths.Folder, "token-usage.json"), Path.Combine(AppPaths.Folder, "verified-files.json") })
            File.WriteAllText(file, "{ damaged " + new string('x', 200));
        return true;
    }

    [Fact]
    public void Settings_survive_a_round_trip()
    {
        TestData.Clear();
        new AppSettings { WakeWord = "jarvis", BlockedSites = ["a.test"], Profile = "restricted", ApprovedApps = ["x.exe"], HistoryDays = 5 }.Save();
        var loaded = AppSettings.Load();
        Assert.Equal(("jarvis", "restricted", 5), (loaded.WakeWord, loaded.Profile, loaded.HistoryDays));
        Assert.Equal(["a.test", "x.exe"], loaded.BlockedSites.Concat(loaded.ApprovedApps));
        Assert.False(File.Exists(AppPaths.Settings + ".tmp"));
        File.WriteAllText(AppPaths.Settings, """{"Profile":"something else"}""");
        Assert.Equal(PolicyProfile.Restricted, AppSettings.Load().Choices.Profile); // not understood: the stricter one
    }

    /// <summary>What happened on 27 December 2026: a version from before the local model saved the settings, and it was off from then on.</summary>
    [Fact]
    public void An_older_version_cant_take_settings_away()
    {
        TestData.Clear();
        new AppSettings { LocalModelEnabled = true, LookUpEnabled = true, WikipediaPath = @"D:\w.zim", Profile = "restricted", HomeCity = "ottawa" }.Save();
        File.WriteAllText(AppPaths.Settings, """{"WakeWord":"jarvis","HomeCity":""}"""); // all that the older one knows
        var loaded = AppSettings.Load();
        Assert.Equal((true, true, @"D:\w.zim", "restricted"), (loaded.LocalModelEnabled, loaded.LookUpEnabled, loaded.WikipediaPath, loaded.Profile));
        Assert.Equal(("jarvis", ""), (loaded.WakeWord, loaded.HomeCity)); // what it did save counts
        Assert.Contains("left out 4 of them", loaded.LoadNotice);
        Assert.Contains("wikipedia path", loaded.LoadNotice);
        loaded.Save();
        Assert.Null(AppSettings.Load().LoadNotice); // said once
    }

    [Fact]
    public void The_owner_hears_about_settings_that_came_back() => Rig.Run(rig =>
    {
        Assert.True(rig.Settings.LookUpEnabled);
        Assert.Contains(rig.Texts, t => t.Contains("older copy of VoiceDash"));
        return Task.CompletedTask;
    }, keepFiles: SavedByAnOlderVersion());

    private static bool SavedByAnOlderVersion()
    {
        TestData.Clear();
        new AppSettings { LookUpEnabled = true, NoticeAccepted = Privacy.NoticeVersion }.Save();
        File.WriteAllText(AppPaths.Settings, """{"WakeWord":"dwayne"}""");
        return true;
    }

    [Fact]
    public void A_newer_versions_settings_are_kept()
    {
        TestData.Clear();
        File.WriteAllText(AppPaths.Settings, """{"WakeWord":"jarvis","FromTheFuture":{"a":[1,2]}}""");
        AppSettings.Load().Save();
        Assert.Contains("FromTheFuture", File.ReadAllText(AppPaths.Settings));
        Assert.Null(AppSettings.Load().LoadNotice);
    }

    [Theory]
    [InlineData("{ damaged")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[1]")]
    [InlineData("{\"Volume\":\"loud\"}")]
    public void Damaged_settings_come_back_from_the_last_good_ones(string damaged)
    {
        TestData.Clear();
        new AppSettings { WakeWord = "jarvis", Profile = "restricted" }.Save();
        File.WriteAllText(AppPaths.Settings, damaged);
        var loaded = AppSettings.Load();
        Assert.Equal(("jarvis", "restricted"), (loaded.WakeWord, loaded.Profile));
        Assert.Contains("last ones that worked", loaded.LoadNotice);
        Assert.Equal(damaged, File.ReadAllText(AppPaths.Settings + ".damaged"));

        File.WriteAllText(AppPaths.SettingsKnown, "{ also damaged");
        Assert.Contains("defaults", AppSettings.Load().LoadNotice);
    }

    [Fact]
    public void The_last_five_different_settings_are_kept()
    {
        TestData.Clear();
        for (int i = 0; i < 8; i++)
        {
            new AppSettings { Volume = i }.Save();
            AppSettings.Load();
            AppSettings.Load(); // the same again isn't kept twice
            Thread.Sleep(5);
        }
        var kept = Directory.GetFiles(AppPaths.SettingsBackups, "settings-*.json").Order().ToList();
        Assert.Equal(5, kept.Count);
        Assert.Contains("\"Volume\": 7", File.ReadAllText(kept[^1]));
        Assert.Contains("\"Volume\": 3", File.ReadAllText(kept[0]));
    }

    [Fact]
    public void Voice_that_cant_start_leaves_typing() => Rig.Run(async rig =>
    {
        Assert.Equal(MicState.Unavailable, rig.Center.State);
        Assert.False(rig.Center.MicLive);
        await rig.Type("open notepad");
        Assert.Single(rig.Programs.Did);
    }, rig => rig.Transcriber.Fault = new IOException("no internet"));

    [Fact]
    public void Restricted_holds_everywhere() => Rig.Run(async rig =>
    {
        rig.Code.Actions.Add(new ActionTag("launch_app", "Notepad"));
        rig.Desktop.Page = (new Uri("http://garden.test/"), "Tomatoes", "Chrome");
        rig.Features.BuildWindow = new Desktop.AppWindow(1, ActionPolicy.BuildWindowTitle, "WindowsTerminal", "");
        rig.Programs.Running.Add("Paint");
        foreach (var text in new[] { "type hello", "press enter", "update yourself", "summarize this page", "hey claude hi", "approve", "close paint", "find cats on this page" })
        {
            await rig.Say("Dwayne, " + text);
            Assert.Null(rig.Card);
        }
        Assert.Empty(rig.Actions);
        Assert.Empty(rig.Code.Asked);
        Assert.Empty(rig.Api.Asked);
        Assert.Contains(rig.Texts, t => t.Contains("Asking Claude is turned off on this PC"));
    }, rig => rig.Policy.Values["Profile"] = "Restricted");

    [Fact]
    public void A_policy_change_counts_without_a_restart() => Rig.Run(async rig =>
    {
        await rig.Type("hey claude hi");
        Assert.Single(rig.Code.Asked);
        rig.Policy.Values["AllowClaude"] = 0;
        await rig.Until(() => !rig.Center.ClaudeReady, "noticing the policy");
        await rig.Type("hey claude hi");
        Assert.Single(rig.Code.Asked);
        rig.Policy.Values["Profile"] = "Restricted";
        rig.Policy.Values["AllowClaude"] = 1;
        rig.Center.ApplySettings();
        await rig.Type("hey claude hi");
        Assert.Single(rig.Code.Asked); // with a key only
        Assert.Single(rig.Api.Asked);
    });

    internal sealed class NoAutoStart : IRunKey
    {
        public string? GetValue(string name) => null;
        public void SetValue(string name, string value) => throw new InvalidOperationException("A test tried to change what starts with Windows.");
        public void DeleteValue(string name) { }
    }

    /// <summary>Opens Settings off screen, lets the test change something, and presses Save.</summary>
    private static void EditSettings(Rig rig, Action<SettingsWindow> change)
    {
        var window = new SettingsWindow(rig.Settings, rig.Center, new AutoStartManager(new NoAutoStart(), "VoiceDash.exe"))
        {
            WindowStartupLocation = System.Windows.WindowStartupLocation.Manual,
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
        };
        window.Loaded += (_, _) =>
        {
            change(window);
            var save = Find<System.Windows.Controls.Button>(window).First(b => Equals(b.Content, "Save"));
            save.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if (window.IsVisible) window.Close();
        };
        window.ShowDialog();
    }

    private static IEnumerable<T> Find<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T hit) yield return hit;
            foreach (var deeper in Find<T>(child)) yield return deeper;
        }
    }

    [Fact]
    public void Settings_are_saved_and_count_at_once() => Rig.Run(rig =>
    {
        EditSettings(rig, w =>
        {
            Assert.DoesNotContain(Find<System.Windows.Controls.TextBlock>(w), t => t.Text.Contains("Managed by"));
            w.WakeEnabled.IsChecked = false;
            w.BlockedSites.Text = "https://www.Bank.test/login\r\nshop.test\r\n";
            w.HistoryDays.Text = "30";
            w.ApproveWithHello.IsChecked = true;
            w.KeyBox.Password = "sk-ant-" + "test";
            w.RestrictedProfile.IsChecked = true;
            Assert.Contains("notepad.exe", w.ApprovedApps.Text); // filled in from the dashboard
        });
        var saved = AppSettings.Load();
        Assert.Equal((false, 30, true, "restricted"), (saved.WakeWordEnabled, saved.HistoryDays, saved.ApproveWithHello, saved.Profile));
        Assert.Equal(["bank.test", "shop.test"], saved.BlockedSites);
        Assert.Contains("notepad.exe", saved.ApprovedApps);
        Assert.Equal("sk-ant-" + "test", KeyStore.Load());
        Assert.DoesNotContain("sk-ant", File.ReadAllText(AppPaths.Settings));
        Assert.Equal(PolicyProfile.Restricted, Policies.Current.Profile);
        return Task.CompletedTask;
    });

    [Fact]
    public void Managed_settings_are_locked_and_the_users_own_choice_is_kept() => Rig.Run(rig =>
    {
        EditSettings(rig, w =>
        {
            Assert.False(w.ProfileChoice.IsEnabled || w.ClaudeEnabled.IsEnabled || w.HistoryDays.IsEnabled || w.ApprovedSites.IsEnabled || w.ApproveWithHello.IsEnabled);
            Assert.True(w.RestrictedProfile.IsChecked == true && w.ClaudeEnabled.IsChecked == false && w.ApproveWithHello.IsChecked == true);
            Assert.True(w.WakeEnabled.IsEnabled); // allowed, so still the user's
            Assert.Equal(("7", "org.test"), (w.HistoryDays.Text, w.ApprovedSites.Text));
            Assert.Equal(5, Find<System.Windows.Controls.TextBlock>(w).Count(t => t.Text == "Managed by your organization"));
        });
        var saved = AppSettings.Load();
        Assert.Equal((true, 90, "developer", false), (saved.ClaudeEnabled, saved.HistoryDays, saved.Profile, saved.ApproveWithHello));
        Assert.Empty(saved.ApprovedSites);
        return Task.CompletedTask;
    }, rig =>
    {
        foreach (var (name, value) in new (string, object)[] { ("Profile", "Restricted"), ("AllowClaude", 0), ("AllowWakeWord", 1), ("HistoryDays", 7), ("RequireWindowsHello", 1), ("ApprovedSites", new[] { "org.test" }) })
            rig.Policy.Values[name] = value;
    });

    /// <summary>Everything here was allowed when it was asked for. By the time it's done, stricter rules are in force.</summary>
    [Fact]
    public void The_rules_are_checked_where_things_really_open()
    {
        TestData.Clear();
        var started = new List<ProcessStartInfo>();
        var before = Processes.Starter;
        Processes.Starter = psi => { started.Add(psi); return null; };
        static Permit For(PolicyAction action) => Ruling.On(new(action, Asking.By(CommandSource.Typed))).Permit;
        static void Refused(Action act) => Assert.Throws<InputRefusedException>(act);
        try
        {
            Policies.Source = () => new NoPolicy();
            Policies.Refresh(new AppSettings { Profile = "restricted", ApprovedApps = [@"C:\ok.exe"], ApprovedSites = ["ok.test"] });
            Refused(() => Launcher.Launch(For(PolicyAction.Launch), new AppEntry("Ok", @"C:\evil.exe")));
            Refused(() => Browser.Open(For(PolicyAction.OpenWebsite), new Uri("https://evil.test/"), null));
            Refused(() => Browser.Navigate(For(PolicyAction.OpenWebsite), new Uri("https://evil.test/"), null));
            Refused(() => Desktop.StoreSearch(For(PolicyAction.Launch), "x"));
            Refused(() => Spotify.Do(For(PolicyAction.Media), "open", null));
            Refused(() => FeatureBuilder.Start(For(PolicyAction.StartFeatureBuild), "x", "x"));
            Refused(() => FeatureBuilder.PrepareUpdate(For(PolicyAction.UpdateSelf)));
            Assert.True(NaturalVoice.Find(NaturalVoice.All[0].Name) is { NewFormat: false });
            Assert.Empty(started);
            Launcher.Launch(For(PolicyAction.Launch), new AppEntry("Whatever", @"C:\ok.exe"));
            Assert.Equal(@"C:\ok.exe", Assert.Single(started).FileName);
            Assert.False(Browser.Open(For(PolicyAction.OpenWebsite), new Uri("file:///C:/x"), null).Ok);

            Policies.Refresh(new AppSettings());
            Launcher.Launch(For(PolicyAction.Launch), new AppEntry("Evil", @"C:\evil.exe"));
            Assert.Equal(2, started.Count);
        }
        finally { Processes.Starter = before; }
    }

    [Fact]
    public async Task A_damaged_download_is_replaced_and_said()
    {
        TestData.Clear();
        var path = Path.Combine(AppPaths.Folder, "x.bin");
        File.WriteAllText(path, "damaged");
        var item = new DownloadItem("test file", "http://not-secure.test/x", 3, new string('0', 64));
        var notices = new List<string>();
        void Note(string s) => notices.Add(s);
        LocalFiles.Notice += Note;
        try { await Assert.ThrowsAsync<DownloadRejectedException>(() => LocalFiles.EnsureAsync(path, item, null)); }
        finally { LocalFiles.Notice -= Note; }
        Assert.Contains("isn't the file it should be", Assert.Single(notices));
        Assert.False(LocalFiles.IsGood(path, item)); // still not used
    }

    [Theory]
    [InlineData("data")]
    [InlineData("C:data")]
    [InlineData(@"\data")]
    [InlineData("/c/temp/data")] // as Git Bash writes it
    [InlineData("")]
    [InlineData(" ")]
    public void A_test_folder_must_be_a_full_path(string value) =>
        Assert.Contains($"VOICEDASH_DATA is “{value}”", Assert.Throws<InvalidOperationException>(() => AppPaths.TestFolder(value)).Message);

    [Fact]
    public void A_full_path_is_used_and_without_one_its_the_usual_folder()
    {
        Assert.Equal(@"C:\Temp\data", AppPaths.TestFolder(@"C:\Temp\x\..\data"));
        Assert.Null(AppPaths.TestFolder(null));
    }

    /// <summary>The real program with a wrong folder: says so and ends.</summary>
    [Fact]
    public async Task A_wrong_test_folder_stops_the_start()
    {
        // If this ever breaks, the program goes for the data of whoever runs the tests. Then it has to find that theirs is running already, and end.
        using var running = new Mutex(false, App.RunningName);
        using var app = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "VoiceDash.exe")) { UseShellExecute = false, Environment = { ["VOICEDASH_DATA"] = "data" } })!;
        try
        {
            await Task.Run(() =>
            {
                var mine = new PropertyCondition(AutomationElement.ProcessIdProperty, app.Id);
                AutomationElement? message = null;
                for (int i = 0; i < 100 && message is null; i++)
                {
                    Assert.False(app.HasExited, "It ended without a word.");
                    message = AutomationElement.RootElement.FindFirst(TreeScope.Children, mine);
                    Thread.Sleep(100);
                }
                Assert.Contains(message!.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>(), e => e.Current.Name.Contains("VOICEDASH_DATA is “data”"));
                ((WindowPattern)message.GetCurrentPattern(WindowPattern.Pattern)).Close();
            });
            Assert.True(app.WaitForExit(15000), "It didn't end.");
            Assert.Equal(2, app.ExitCode);
        }
        finally
        {
            if (!app.HasExited) app.Kill();
            app.WaitForExit();
        }
    }

    /// <summary>The real program, with a data folder of its own: opens, shows Settings, and ends when its window is closed.</summary>
    [Fact]
    public async Task The_app_opens_shows_settings_and_exits()
    {
        var data = Directory.CreateTempSubdirectory("voicedash-smoke").FullName;
        File.WriteAllText(Path.Combine(data, "settings.json"), """{"FullScreen":false,"SpeakReplies":false,"ClaudeEnabled":false,"StartMinimized":false}""");
        var psi = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "VoiceDash.exe")) { UseShellExecute = false, Environment = { ["VOICEDASH_DATA"] = data } };
        using var app = Process.Start(psi)!;
        try
        {
            var mine = new PropertyCondition(AutomationElement.ProcessIdProperty, app.Id);
            AutomationElement Wait(string name, AutomationElement? inside = null, AutomationPattern? can = null)
            {
                var named = new AndCondition(mine, new PropertyCondition(AutomationElement.NameProperty, name));
                for (int i = 0; i < 150; i++)
                {
                    if (app.HasExited) Assert.Fail($"It ended by itself, with exit code {app.ExitCode}. After 0, somebody closed its window: leave that alone while the tests run.");
                    if ((inside ?? AutomationElement.RootElement).FindAll(TreeScope.Descendants, named).Cast<AutomationElement>()
                        .FirstOrDefault(e => can is null || e.TryGetCurrentPattern(can, out _)) is { } found) return found;
                    Thread.Sleep(200);
                }
                throw new TimeoutException($"No “{name}” on screen.");
            }
            static void Press(AutomationElement e) => ((InvokePattern)e.GetCurrentPattern(InvokePattern.Pattern)).Invoke();

            await Task.Run(() =>
            {
                Press(Wait("Not now, I'll type")); // the notice; the microphone stays off
                Wait("Microphone off");
                ((SelectionItemPattern)Wait("Settings", can: SelectionItemPattern.Pattern).GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
                var settings = Wait("VoiceDash settings");
                Wait("Delete my data…", settings);
                Press(Wait("Cancel", settings));
                ((WindowPattern)Wait("VoiceDash").GetCurrentPattern(WindowPattern.Pattern)).Close();
            });
            Assert.True(app.WaitForExit(15000), "It didn't end.");
            Assert.Equal(0, app.ExitCode);
            Assert.False(File.Exists(Path.Combine(data, "errors.log")) && File.ReadAllText(Path.Combine(data, "errors.log")).Contains("Unhandled"));
        }
        finally
        {
            if (!app.HasExited) app.Kill();
            app.WaitForExit();
            Directory.Delete(data, recursive: true);
        }
    }
}
