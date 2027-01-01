using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VoiceDash.Core;

namespace VoiceDash.App.Tests;

/// <summary>The real window, off the screen, with made-up data.</summary>
public class DashboardTests
{
    /// <summary>With VOICEDASH_SHOTS set to a folder, each view is also saved there as a picture.</summary>
    private static void Shoot(Window window, string name)
    {
        window.UpdateLayout();
        if (Environment.GetEnvironmentVariable("VOICEDASH_SHOTS") is not { Length: > 0 } folder) return;
        var content = (FrameworkElement)window.Content;
        var picture = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        picture.Render(content);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        png.Save(file);
    }

    /// <summary>What a window shows, it asks for by name. WPF only tells a debugger when there's nothing by that name.</summary>
    private sealed class WrongNames : TraceListener
    {
        public List<string> Found { get; } = [];
        public WrongNames()
        {
            PresentationTraceSources.Refresh();
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
            PresentationTraceSources.DataBindingSource.Listeners.Add(this);
        }
        public override void Write(string? message) { }
        public override void WriteLine(string? message) => Found.Add(message ?? "");
        protected override void Dispose(bool disposing) => PresentationTraceSources.DataBindingSource.Listeners.Remove(this);
    }

    [Theory]
    [InlineData(1200, 740)]
    [InlineData(1920, 1040)]
    public void Every_view_shows(double width, double height) => Rig.Run(async rig =>
    {
        using var wrong = new WrongNames();
        await rig.Say("Dwayne, remember that the bakery opens at nine");
        rig.Code.Reply = "For the headline, try “Exceptional coffee, imported raw and roasted here for your business.” Would you like more ideas?";
        await rig.Say("Dwayne, suggest a headline for my coffee website");
        await rig.Until(() => rig.Last.EndsWith("ideas?"), "an answer");
        await rig.Say("Dwayne, set a timer for 10 minutes for the pasta");
        foreach (var name in new[] { "File Explorer", "Paint", "Settings", "Google Chrome", "Microsoft Edge", "Discord", "VS Code" }) rig.Center.Apps.Add(new AppEntry(name, name + ".exe"));
        await rig.Say("Dwayne, plan a website for my bakery");
        await rig.Until(() => rig.Card is not null, "a question with buttons");

        var window = new MainWindow(rig.Center, rig.Settings, () => throw new InvalidOperationException()) { AllowClose = true, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000, Top = 0 };
        try
        {
            window.Show();
            window.Width = width;
            window.Height = height;
            await Task.Delay(1300); // the clock ticks every second
            Shoot(window, $"command-{width}");
            foreach (var (tab, name) in new[] { (window.AppsTab, "apps"), (window.SkillsTab, "skills"), (window.MemoryTab, "memory"), (window.HistoryTab, "history") })
            {
                tab.IsChecked = true;
                await Task.Delay(100);
                Shoot(window, $"{name}-{width}");
            }
            rig.Search = (_, pictures) => Task.FromResult(pictures ? CardsTests.Pictures(6) : CardsTests.Pages(6));
            foreach (var (said, name) in new[] { ("search for pictures of cars", "pictures"), ("show the first one", "picture"), ("search for cars", "results") })
            {
                await rig.Say("Dwayne, " + said); // whichever view was open
                await rig.Until(() => rig.Center.Cards.Items.All(c => !c.Waiting), "the pictures");
                await Task.Delay(100);
                Assert.Equal((true, name == "picture"), (window.CommandTab.IsChecked, rig.Center.Cards.Open is not null));
                Shoot(window, $"{name}-{width}");
            }
            rig.Center.Cards.Close();
            rig.Center.EmergencyStop();
            rig.Center.Dashboard.ShowPanel("skills", false);
            rig.Center.Dashboard.ShowPanel("memory", false);
            rig.Center.Dashboard.ShowPanel("brief", false);
            await Task.Delay(200);
            Shoot(window, $"muted-{width}");
        }
        finally { window.Close(); }
        var options = new SettingsWindow(rig.Settings, rig.Center, new AutoStartManager(new SettingsAndStartTests.NoAutoStart(), "VoiceDash.exe")) { ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000, Top = 0 };
        try
        {
            options.Show();
            await Task.Delay(100);
            Shoot(options, $"settings-{width}");
        }
        finally { options.Close(); }
        Assert.Equal([], wrong.Found);
    }, rig => { rig.Settings.FullScreen = false; rig.Settings.SaveConversations = true; }, pages: CardsTests.Offline);

    /// <summary>The buttons of a question must be in sight without scrolling, also when it comes in while the window is open.</summary>
    [Fact]
    public void A_question_is_in_sight() => Rig.Run(async rig =>
    {
        var window = new MainWindow(rig.Center, rig.Settings, () => throw new InvalidOperationException()) { AllowClose = true, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000, Top = 0 };
        try
        {
            window.Show();
            window.Width = 1200;
            window.Height = 740;
            for (int i = 0; i < 6; i++) await rig.Say("Dwayne, what's the date");
            await rig.Say("Dwayne, plan a website for my bakery");
            await rig.Until(() => rig.Card is not null, "a question with buttons");
            await rig.Idle(200);
            var approve = Assert.Single(Buttons(window), b => b is { Content: "Approve", IsVisible: true });
            var at = approve.TranslatePoint(new Point(0, 0), window.LogScroll);
            Assert.InRange(at.Y, 0, window.LogScroll.ActualHeight - approve.ActualHeight);
            Assert.False(approve.Focusable); // a stray key press can't answer
        }
        finally { window.Close(); }
    }, rig => rig.Settings.FullScreen = false);

    /// <summary>Also when it was muted from the tray menu, or unmuted with the hotkey. Resume is only there when it can do something.</summary>
    [Fact]
    public void The_window_says_whether_the_microphone_is_off() => Rig.Run(async rig =>
    {
        var window = new MainWindow(rig.Center, rig.Settings, () => throw new InvalidOperationException()) { AllowClose = true, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000, Top = 0 };
        try
        {
            window.Show();
            async Task Shows(string button, bool resume)
            {
                await rig.Idle();
                Assert.Equal((button, resume, resume), (System.Windows.Automation.AutomationProperties.GetName(window.MuteButton), window.ResumeButton.IsVisible, window.MicIcon.Opacity < 1));
            }
            await Shows("Mute microphone", resume: false);
            rig.Center.Listening.ToggleMute();
            await Shows("Unmute microphone", resume: true);
            rig.Center.Listening.PushToTalk();
            await Shows("Mute microphone", resume: false);
            rig.Center.EmergencyStop();
            await Shows("Unmute microphone", resume: true);
            window.ResumeButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Shows("Mute microphone", resume: false);
            rig.Mic.Plug(null); // unplugged: nothing here can turn it on
            await Shows("Mute microphone", resume: false);
            Shoot(window, "no-microphone");
        }
        finally { window.Close(); }
    }, rig => rig.Settings.FullScreen = false);

    private static IEnumerable<System.Windows.Controls.Button> Buttons(DependencyObject from)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            if (child is System.Windows.Controls.Button button) yield return button;
            foreach (var deeper in Buttons(child)) yield return deeper;
        }
    }

    [Theory]
    [InlineData("TextBrush", "Panel2Brush", 7)]
    [InlineData("MutedTextBrush", "Panel2Brush", 4.5)]
    [InlineData("WarningBrush", "PanelBrush", 4.5)]
    public void Text_is_easy_to_read(string text, string behind, double least) => Rig.Run(_ =>
    {
        Assert.True(Contrast(Color(text), Color(behind)) >= least, $"{text} on {behind}: {Contrast(Color(text), Color(behind)):0.0}");
        Assert.True(Contrast(Colors.White, Color("DangerBrush")) >= 4.5);
        return Task.CompletedTask;
    });

    private static Color Color(string brush) => ((SolidColorBrush)Application.Current.Resources[brush]).Color;

    private static double Contrast(Color a, Color b)
    {
        static double Light(Color c)
        {
            static double Part(byte v) => v / 255.0 is <= 0.04045 and var low ? low / 12.92 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4);
            return 0.2126 * Part(c.R) + 0.7152 * Part(c.G) + 0.0722 * Part(c.B);
        }
        double x = Light(a), y = Light(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }
}
