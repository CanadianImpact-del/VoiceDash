using System.Diagnostics;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

// What CommandCenter needs from the outside world, so tests can run it without a microphone, windows, Claude or the internet.

public interface ISpeaker : IDisposable
{
    event Action? Started;
    event Action? Finished;
    event Action<string>? Notice;
    bool Enabled { get; set; }
    bool IsSpeaking { get; }
    IReadOnlyList<string> Voices { get; }
    bool NaturalVoiceLoading { get; }
    void Configure(string? voice, int rate, int volume);
    Task WaitUntilReadyAsync();
    void Say(string? text);
    void StopAll();
    /// <summary>The user's own list: a word, and how to write it so it sounds right.</summary>
    void SetPronunciations(IReadOnlyDictionary<string, string> list);
    /// <summary>Gets a voice ready next to the chosen one. EndCompare lets go of the others.</summary>
    Task PrepareToCompareAsync(string voice, CancellationToken ct);
    /// <summary>Says something in one voice, without falling back. Null when it was stopped or failed.</summary>
    Task<VoiceMeasure?> PlayAsync(string voice, string text);
    (long Memory, TimeSpan Processor)? Usage(string voice);
    void EndCompare(string? voice);
}

public interface IMicrophone : IDisposable
{
    event Action? PhraseStarted;
    event Action<byte[]>? PhraseEnded;
    event Action<int>? Level;
    /// <summary>The microphone that sound comes from, from now on. Null when there's none, until there is one again.</summary>
    event Action<string?>? Changed;
    bool InSpeech { get; }
    bool Paused { get; set; }
    byte[]? CurrentPhrase();
    Task StartAsync();
}

public interface ITranscriber : IDisposable
{
    bool Ready { get; }
    bool OnGpu { get; }
    bool AccurateReady { get; }
    Task<bool> InitializeAsync(Action downloading, CancellationToken ct);
    Task<bool> LoadAccurateAsync(Action downloading, CancellationToken ct);
    Task UnloadAccurateAsync();
    Task<string?> TranscribeAsync(byte[] wav, string prompt, CancellationToken ct);
    Task<string?> PreviewAsync(byte[] wav, string prompt, CancellationToken ct);
}

/// <summary>One way to reach Claude.</summary>
public interface IClaude
{
    bool IsConfigured { get; }
    void Configure(string? apiKey);
    void Reset();
    Task AskAsync(string question, IReadOnlyList<AppEntry> apps, Func<ActionTag, Task<ToolOutcome>> runTool, Action<string> onText, Action<string> onSentence,
        CancellationToken ct, Action<long>? onTokens = null, bool oneOff = false);
    /// <summary>A session of its own for a skill: no tools, nothing of other conversations, and nothing kept.</summary>
    /// <param name="longReply">A reply may be a whole file, and take minutes.</param>
    ISkillTalk Begin(Action<long> onTokens, bool longReply = false);
}

public interface ILocalServer : ILocalModel, IDisposable
{
    event Action<string>? Problem;
    LocalModelState State { get; }
    Func<IReadOnlyList<LocalRequest>>? WarmUp { get; set; }
    void Configure(bool enabled, string exe, string model, int idleMinutes);
}

public interface IWikipedia : ILookUpSource, IDisposable
{
    event Action<string>? Problem;
    void Configure(bool enabled, string exe, string file, int idleMinutes);
}

/// <summary>Other programs' windows, and the browser's tabs.</summary>
public interface IDesktop
{
    IKeyboardTarget Keyboard { get; }
    IPageTarget Page { get; }
    Desktop.AppWindow? Top();
    Desktop.AppWindow? Find(string spoken);
    WindowInfo? Inspect(IntPtr window);
    void WaitForNewTop(IntPtr before, TimeSpan timeout);
    (bool Ok, string Message) BringToFront(Desktop.AppWindow window);
    (bool Ok, string Message) Size(Desktop.AppWindow window, string action);
    (bool Ok, string Message) Scroll(Desktop.AppWindow window, string direction, string? amount);
    (bool Ok, string Message) OpenFolder(string folder);
    (bool Ok, string Message) RecentDownloads();
    (bool Ok, string Message) StoreSearch(string words);
    (bool Ok, string Message) Open(Uri address, string? browser);
    /// <summary>A page VoiceDash saved itself.</summary>
    (bool Ok, string Message) OpenPage(string file);
    /// <summary>The result of a job, in the program that Windows uses for it.</summary>
    (bool Ok, string Message) OpenFile(string file);
    (bool Ok, string Message) Navigate(Uri address, string? browser);
    (bool Ok, string Message) NewTab(string? browser);
    (bool Ok, string Message) CloseTab(string? browser = null);
    (bool Ok, string Message) SwitchTab(string target, string? browser);
    (bool Ok, string Message) ListTabs(string? browser, bool countOnly);
    (bool Ok, string Message) FindInPage(string words, string? browser);
    (Uri? Address, string Title, string Browser)? CurrentPage(string? browser);
    (bool Ok, string Message) Spotify(string action, string? playlist);
}

/// <summary>Starting and closing apps.</summary>
public interface IPrograms
{
    void Preload();
    AppEntry? FindInstalled(string spoken);
    bool CanTellIfRunning(AppEntry app);
    bool IsRunning(AppEntry app);
    void Launch(AppEntry app);
    CloseOutcome Close(AppEntry app);
}

/// <summary>Having Claude Code build features, and updating from source.</summary>
public interface IFeatures
{
    string? SourceFolder();
    Desktop.AppWindow? Window();
    (bool Ok, string Message) Drive(string what, string? text, Asker by, bool approved);
    (bool Ok, string Message) Start(string feature, string spoken);
    (bool Ok, string Message) PrepareUpdate();
    /// <summary>Makes a project folder for a website and opens Claude Code there, to interview the owner.</summary>
    Task<(bool Ok, string Message)> PlanWebsiteAsync(string wish, string? about, string folder, CancellationToken stop);
    /// <summary>Opens Claude Code in a folder that has the job in it.</summary>
    (bool Ok, string Message) StartWork(string folder);
}

/// <summary>Everything CommandCenter uses. The defaults are the real things.</summary>
public sealed class AppServices
{
    public Func<ISpeaker> Speaker { get; init; } = () => new Speaker();
    public Func<IMicrophone> Microphone { get; init; } = () => new MicListener(new MicInput());
    public ITranscriber Transcriber { get; init; } = new WhisperTranscriber();
    public IClaude ClaudeByKey { get; init; } = new ClaudeAssistant();
    public IClaude ClaudeCode { get; init; } = new ClaudeCodeAssistant();
    // Each of these two has a timer that goes on until it's disposed of, so it's only made when nothing was put in its place.
    public ILocalServer LocalModel { get => field ??= new LocalModelServer(); init; }
    public IWikipedia Wikipedia { get => field ??= new WikipediaServer(); init; }
    public IDesktop Desktop { get; init; } = new RealDesktop();
    public IPrograms Programs { get; init; } = new RealPrograms();
    public IFeatures Features { get; init; } = new RealFeatures();
    public IUpdates Updates { get; init; } = new PublishedReleases();
    public PageFetcher Pages { get; init; } = new();
    public IWindowsControls Windows { get; init; } = new WindowsControls();
    public TimeProvider Clock { get; init; } = TimeProvider.System;
    /// <summary>How long the final words show before they're carried out.</summary>
    public TimeSpan SendDelay { get; init; } = TimeSpan.FromMilliseconds(700);
    /// <summary>How long the microphone waits after the voice stops, so its tail isn't heard.</summary>
    public TimeSpan AfterSpeaking { get; init; } = TimeSpan.FromMilliseconds(400);
    /// <summary>City, "tomorrow" and so on -> a report, or null when there's no such place.</summary>
    public Func<string, string?, CancellationToken, Task<string?>> Weather { get; init; } = WeatherService.ReportAsync;
    /// <summary>The news feed as it comes. Fetched the careful way calendars are: encrypted, without cookies, and only so much.</summary>
    public Func<CancellationToken, Task<string>> News { get; init; } = ct => CalendarDownload.GetAsync(NewsFeed.Address, ct);
    /// <summary>Runs git and gh.</summary>
    public ICommandRunner Commands { get; init; } = new CommandRunner();
    public Func<Uri, CancellationToken, Task<string>> Calendar { get; init; } = CalendarDownload.GetAsync;
    /// <summary>Windows Hello: null when it was the user, otherwise why not.</summary>
    public Func<IntPtr, string, Task<string?>> Hello { get; init; } = HelloPrompt.VerifyAsync;
}

/// <summary>The one place VoiceDash starts apps and opens addresses from. Tests put their own in.</summary>
public static class Processes
{
    public static Func<ProcessStartInfo, Process?> Start { get; set; } = Process.Start;
}

public sealed class RealDesktop : IDesktop
{
    public IKeyboardTarget Keyboard { get; } = new DesktopKeyboard();
    public IPageTarget Page { get; } = new BrowserPage();
    public Desktop.AppWindow? Top() => Services.Desktop.Top();
    public Desktop.AppWindow? Find(string spoken) => Services.Desktop.Find(spoken);
    public WindowInfo? Inspect(IntPtr window) => Services.Desktop.Inspect(window);
    public void WaitForNewTop(IntPtr before, TimeSpan timeout) => Services.Desktop.WaitForNewTop(before, timeout);
    public (bool Ok, string Message) BringToFront(Desktop.AppWindow window) => Services.Desktop.BringToFront(window);
    public (bool Ok, string Message) Size(Desktop.AppWindow window, string action) => Services.Desktop.Size(window, action);
    public (bool Ok, string Message) Scroll(Desktop.AppWindow window, string direction, string? amount) => Services.Desktop.Scroll(window, direction, amount);
    public (bool Ok, string Message) OpenFolder(string folder) => Services.Desktop.OpenFolder(folder);
    public (bool Ok, string Message) RecentDownloads() => Services.Desktop.RecentDownloads();
    public (bool Ok, string Message) StoreSearch(string words) => Services.Desktop.StoreSearch(words);
    public (bool Ok, string Message) Open(Uri address, string? browser) => Browser.Open(address, browser);
    public (bool Ok, string Message) OpenPage(string file) => Browser.OpenPage(file);
    public (bool Ok, string Message) OpenFile(string file) => Services.Desktop.OpenFile(file);
    public (bool Ok, string Message) Navigate(Uri address, string? browser) => Browser.Navigate(address, browser);
    public (bool Ok, string Message) NewTab(string? browser) => Browser.NewTab(browser);
    public (bool Ok, string Message) CloseTab(string? browser = null) => Browser.CloseTab(browser);
    public (bool Ok, string Message) SwitchTab(string target, string? browser) => Browser.SwitchTab(target, browser);
    public (bool Ok, string Message) ListTabs(string? browser, bool countOnly) => Browser.ListTabs(browser, countOnly);
    public (bool Ok, string Message) FindInPage(string words, string? browser) => Browser.FindInPage(words, browser);
    public (Uri? Address, string Title, string Browser)? CurrentPage(string? browser) => Browser.CurrentPage(browser);
    public (bool Ok, string Message) Spotify(string action, string? playlist) => Services.Spotify.Do(action, playlist);
}

public sealed class RealPrograms : IPrograms
{
    public void Preload() => InstalledApps.Preload();
    public AppEntry? FindInstalled(string spoken) => InstalledApps.Find(spoken);
    public bool CanTellIfRunning(AppEntry app) => Launcher.ProcessName(app) is not null;
    public bool IsRunning(AppEntry app) => Launcher.IsRunning(app);
    public void Launch(AppEntry app) => Launcher.Launch(app);
    public CloseOutcome Close(AppEntry app) => Launcher.Close(app);
}

public sealed class RealFeatures : IFeatures
{
    public string? SourceFolder() => FeatureBuilder.SourceFolder();
    public Desktop.AppWindow? Window() => FeatureBuilder.Window();
    public (bool Ok, string Message) Drive(string what, string? text, Asker by, bool approved) => FeatureBuilder.Drive(what, text, by, approved);
    public (bool Ok, string Message) Start(string feature, string spoken) => FeatureBuilder.Start(feature, spoken);
    public (bool Ok, string Message) PrepareUpdate() => FeatureBuilder.PrepareUpdate();
    public Task<(bool Ok, string Message)> PlanWebsiteAsync(string wish, string? about, string folder, CancellationToken stop) => WebsitePlanner.StartAsync(wish, about, folder, stop);
    public (bool Ok, string Message) StartWork(string folder) => WorkStarter.Start(folder);
}
