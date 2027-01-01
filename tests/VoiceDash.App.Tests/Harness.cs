using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using VoiceDash.App.Services;
using VoiceDash.Core;

[assembly: CollectionBehavior(DisableTestParallelization = true)] // the app has one data folder and one set of rules

namespace VoiceDash.App.Tests;

internal static class TestData
{
    public static string Folder { get; private set; } = "";

    /// <summary>Before anything of the app runs: its data goes to a temporary folder, never to the user's own.</summary>
    [ModuleInitializer]
    internal static void Init()
    {
        Folder = Directory.CreateTempSubdirectory("voicedash-tests").FullName;
        Environment.SetEnvironmentVariable("VOICEDASH_DATA", Folder);
        Environment.SetEnvironmentVariable("VOICEDASH_TEST_WAV", null);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { Directory.Delete(Folder, recursive: true); } catch (Exception) { } };
        Processes.Starter = _ => throw new InvalidOperationException("A test tried to start a program."); // nothing real opens
    }

    /// <summary>The folder with the source text.</summary>
    public static string Repository
    {
        get
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(folder!.FullName, "VoiceDash.sln"))) folder = folder.Parent;
            return folder.FullName;
        }
    }

    /// <summary>The history as it is on disk, with the key the app made.</summary>
    public static Microsoft.Data.Sqlite.SqliteConnection OpenHistory()
    {
        var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={AppPaths.History};Mode=ReadOnly;Pooling=False");
        db.Open();
        SQLitePCL.raw.sqlite3_key(db.Handle, new DatabaseKey(AppPaths.HistoryKey).Load());
        return db;
    }

    /// <summary>Not on the UI thread: a test there that's still finishing needs it to let go of its files. See <see cref="ClearAsync"/>.</summary>
    public static void Clear() => Task.Run(ClearAsync).GetAwaiter().GetResult();

    public static async Task ClearAsync()
    {
        Assert.Equal(Folder, AppPaths.Folder); // never the user's data
        foreach (var file in Directory.EnumerateFiles(Folder)) await DeleteAsync(file);
        if (Directory.Exists(AppPaths.SettingsBackups)) foreach (var file in Directory.EnumerateFiles(AppPaths.SettingsBackups)) await DeleteAsync(file);
        // With this folder there, every question is looked up in it first: a test must not depend on which one ran before.
        var memory = Path.Combine(Folder, "memory");
        if (!Directory.Exists(memory)) return;
        foreach (var file in Directory.EnumerateFiles(memory, "*", SearchOption.AllDirectories)) await DeleteAsync(file);
        Directory.Delete(memory, recursive: true);
    }

    /// <summary>
    /// A virus scanner may hold a new file for a moment, and on a slow disk the last writes take a while. One that
    /// VoiceDash doesn't let go of still fails, and says who has it.
    /// </summary>
    private static async Task DeleteAsync(string file)
    {
        for (int i = 0; ; i++)
            try { File.Delete(file); return; }
            catch (IOException) when (i < 150) { await Task.Delay(100); }
            catch (IOException ex) { throw new IOException($"{Path.GetFileName(file)} is still open after 15 seconds, in: {FileHolders.Of(file)}.", ex); }
    }
}

/// <summary>A list that tells when something is added, so that what several fakes were told can be put in order.</summary>
internal sealed class Notes<T> : Collection<T>
{
    public event Action<T>? Added;
    protected override void InsertItem(int index, T item) { base.InsertItem(index, item); Added?.Invoke(item); }
}

internal sealed class NoPolicy : IPolicySource
{
    public Dictionary<string, object> Values { get; } = [];
    public object? Value(string name) => Values.GetValueOrDefault(name);
    public IReadOnlyList<object?>? List(string name) => (Values.GetValueOrDefault(name) as string[])?.Cast<object?>().ToList();
}

internal sealed class FakeSpeaker : ISpeaker
{
    public Notes<string> Said { get; } = [];
#pragma warning disable CS0067
    public event Action? Started, Finished;
    public event Action<string>? Notice;
#pragma warning restore CS0067
    public bool Enabled { get; set; }
    public bool IsSpeaking { get; set; }
    public IReadOnlyList<string> Voices => ["Test voice"];
    public TaskCompletionSource? Loading; // while a voice is being downloaded
    public bool NaturalVoiceLoading => Loading is { Task.IsCompleted: false };
    public Task WaitUntilReadyAsync() => Loading?.Task ?? Task.CompletedTask;
    public int Stops;
    public Notes<string> Configured { get; } = [];
    public void Configure(string? voice, int rate, int volume) => Configured.Add($"{voice ?? "the first one"}, speed {rate}, volume {volume}{(Enabled ? "" : ", off")}{string.Concat(Pronunciations.Select(p => $", “{p.Key}” as “{p.Value}”"))}");
    /// <summary>Speaks from Say until Speak, as the real voice does. Otherwise it's silent until Speak.</summary>
    public bool Lifelike;
    public void Say(string? text)
    {
        Said.Add(text ?? "");
        if (Lifelike && !IsSpeaking) { IsSpeaking = true; Started?.Invoke(); }
    }
    /// <summary>Everything said so far was spoken out loud, from beginning to end.</summary>
    public void Speak() { if (!IsSpeaking) { IsSpeaking = true; Started?.Invoke(); } IsSpeaking = false; Finished?.Invoke(); }
    public Action Silencing = () => { };
    public void StopAll()
    {
        Stops++;
        Silencing();
        if (Lifelike && IsSpeaking) { IsSpeaking = false; Finished?.Invoke(); }
    }
    public IReadOnlyDictionary<string, string> Pronunciations = new Dictionary<string, string>();
    public void SetPronunciations(IReadOnlyDictionary<string, string> list) => Pronunciations = list;
    public Task PrepareToCompareAsync(string voice, CancellationToken ct) => Task.CompletedTask;
    public Task<VoiceMeasure?> PlayAsync(string voice, string text) { Said.Add($"{voice}: {text}"); return Task.FromResult<VoiceMeasure?>(new(TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3))); }
    public (long Memory, TimeSpan Processor)? Usage(string voice) => null;
    public void EndCompare(string? voice) { }
    public void Dispose() { }
}

/// <summary>The PC's own controls, as numbers.</summary>
internal sealed class FakeWindows : IWindowsControls
{
    public Notes<string> Did { get; } = [];
    public (int Percent, bool Muted)? Sound = (50, false), Mic = (80, false);
    public int? Light = 60;
    public BatteryLevel? Charge = new(80, false, 95);
    public (bool Ok, string Player)? Player = (true, "player");
    public bool Elsewhere;
    public bool Refuses; // Windows doesn't do what it's asked
    public Func<Task> Busy = () => Task.CompletedTask; // Windows takes this long to answer
    public bool Locked { get; set; }
    public bool DoNotDisturb { get; set; }
    public bool MicUsedByOtherApp { get; set; }
    public (int Percent, bool Muted)? Volume() => Sound;
    private bool Do(Permit permit, PolicyAction action, string what, Action act) { Policies.Check(permit, action); Did.Add(what); if (!Refuses) act(); return !Refuses; }
    public bool SetVolume(Permit permit, int percent) => Do(permit, PolicyAction.Media, $"volume {percent}", () => Sound = (percent, false));
    public bool Mute(Permit permit, bool on) => Do(permit, PolicyAction.Media, on ? "mute" : "unmute", () => Sound = (Sound!.Value.Percent, on));
    public async Task<(bool Ok, string Player)?> MediaAsync(Permit permit, string action) { Policies.Check(permit, PolicyAction.Media); Did.Add("media " + action); await Busy(); return Player; }
    public async Task<bool> PlayingElsewhereAsync() { await Busy(); return Elsewhere; }
    public int? Brightness() => Light;
    public bool SetBrightness(Permit permit, int percent) => Do(permit, PolicyAction.System, $"brightness {percent}", () => Light = percent);
    public BatteryLevel? Battery() => Charge;
    public bool Lock(Permit permit) => Do(permit, PolicyAction.System, "lock", () => { });
    public (int Percent, bool Muted)? MicLevel() => Mic;
    public void Chime() => Did.Add("chime");
}

/// <summary>What's "said" is passed along as text instead of sound; <see cref="FakeTranscriber"/> reads it back.</summary>
internal sealed class FakeMic : IMicrophone
{
#pragma warning disable CS0067
    public event Action? PhraseStarted;
    public event Action<byte[]>? PhraseEnded;
    public event Action<int>? Level;
    public event Action<string?>? Changed;
#pragma warning restore CS0067
    public bool Started, Disposed;
    public bool Blocked { get; set; } // by Windows
    public string? Saying; // so far, while someone talks
    public bool InSpeech => Saying is not null;
    public bool Paused { get; set; }
    public byte[]? CurrentPhrase() => Saying is null ? null : Encoding.UTF8.GetBytes(Saying);
    public string? Plugged = "Desk microphone"; // null: there's none
    public Task StartAsync() { Started = true; Changed?.Invoke(Plugged); return Task.CompletedTask; }
    public void Plug(string? name) { Saying = null; Changed?.Invoke(Plugged = name); }
    /// <summary>Also while paused, to show that nothing gets through then.</summary>
    public void Say(string words) { Begin(null); PhraseEnded?.Invoke(Encoding.UTF8.GetBytes(words)); }
    /// <summary>Someone starts to talk.</summary>
    public void Begin(string? words) { Saying = words; PhraseStarted?.Invoke(); }
    public void Loud(int level) => Level?.Invoke(level);
    public void Dispose() => Disposed = true;
}

internal sealed class FakeTranscriber : ITranscriber
{
    public List<string> Heard { get; } = [];
    public bool Ready { get; private set; }
    public bool Fast { get; set; } // then it shows the words while they're being said
    public bool AccurateReady => false;
    public Task Busy = Task.CompletedTask;
    public Func<Task> Loading = () => Task.CompletedTask; // and maybe a download before that
    public async Task<bool> InitializeAsync(Action downloading, CancellationToken ct) { await Loading(); Ready = true; return false; }
    public Task WarmUpAsync(CancellationToken ct) => Task.CompletedTask;
    public Task<bool> LoadAccurateAsync(Action downloading, CancellationToken ct) => Task.FromResult(false);
    public Task UnloadAccurateAsync() => Task.CompletedTask;
    public async Task<string?> TranscribeAsync(byte[] wav, string prompt, CancellationToken ct) { var words = Encoding.UTF8.GetString(wav); lock (Heard) Heard.Add(words); await Busy; return words; }
    public Task<string?> PreviewAsync(byte[] wav, string prompt, CancellationToken ct) => Task.FromResult<string?>(Encoding.UTF8.GetString(wav));
    public void Dispose() { }
}

/// <summary>Says what a test tells it to, and asks for the actions the test wants, like a model that obeys an attack.</summary>
internal sealed class FakeClaude : IClaude
{
    public bool IsConfigured { get; set; } = true;
    public string? Key;
    public int Resets;
    public string Reply = "Sure.";
    public List<ActionTag> Actions { get; } = [];
    public Exception? Fault;
    /// <summary>What it wants done comes from a thread that knows nothing of the phrase.</summary>
    public bool FromElsewhere;
    public Notes<(string Question, bool OneOff)> Asked { get; } = [];
    public Notes<ToolOutcome> Outcomes { get; } = [];
    public void Configure(string? apiKey) => Key = apiKey;
    public void Reset() => Resets++;
    /// <summary>What it says while it carries out a skill.</summary>
    public Queue<string> SkillReplies { get; } = new();
    public List<string> SkillHeard { get; } = [];
    public ISkillTalk Begin(Permit permit, Action<long> onTokens, bool longReply = false)
    {
        Policies.Check(permit, PolicyAction.AskClaude);
        return new ScriptedTalk(SkillReplies, SkillHeard);
    }
    public async Task AskAsync(Permit permit, string question, IReadOnlyList<AppEntry> apps, Func<ActionTag, Task<ToolOutcome>> runTool, Action<string> onText, Action<string> onSentence,
        CancellationToken ct, Action<long>? onTokens = null, bool oneOff = false)
    {
        Policies.Check(permit, PolicyAction.AskClaude);
        Asked.Add((question, oneOff));
        await Task.Run(() => { }); // a line of its answer comes from another thread
        if (Fault is not null) throw Fault;
        foreach (var action in Actions) Outcomes.Add(await (FromElsewhere ? Elsewhere(() => runTool(action)) : runTool(action)));
        onText(Reply);
        onSentence(Reply);
        onTokens?.Invoke(10);
    }
    private static Task<T> Elsewhere<T>(Func<Task<T>> call) { using (ExecutionContext.SuppressFlow()) return Task.Run(call); }
}

internal sealed class FakeLocal : ILocalServer
{
#pragma warning disable CS0067
    public event Action<string>? Problem;
#pragma warning restore CS0067
    public bool Enabled { get; private set; }
    public bool Ready { get; set; } = true;
    public LocalModelState State => Ready ? LocalModelState.Ready : LocalModelState.Loading;
    public Func<IReadOnlyList<LocalRequest>>? WarmUp { get; set; }
    public Func<Task<string>> Reply = () => Task.FromResult("""{"kind":"escalate"}""");
    public Notes<string> Asked { get; } = [];
    public void Configure(bool enabled, string exe, string model, int idleMinutes) => Enabled = enabled;
    public void BeginLoading() { }
    public Task<string> CompleteAsync(string system, string phrase, JsonObject schema, CancellationToken ct) { Asked.Add(phrase); return Reply(); }
    public void Dispose() { }
}

internal sealed class FakeWikipedia : IWikipedia
{
#pragma warning disable CS0067
    public event Action<string>? Problem;
#pragma warning restore CS0067
    public bool Enabled { get; private set; }
    public List<Passage> Found { get; } = [];
    public void Configure(bool enabled, string exe, string file, int idleMinutes) => Enabled = enabled;
    public Task<IReadOnlyList<Passage>> FindAsync(string topic, string question, CancellationToken ct) => Task.FromResult<IReadOnlyList<Passage>>(Found);
    public void Dispose() { }
}

/// <summary>Writes down what would have happened to the windows on screen.</summary>
internal sealed class FakeDesktop : IDesktop, IKeyboardTarget, IPageTarget
{
    public Notes<string> Did { get; } = [];
    public WindowInfo Front = new(1, "notepad", "Notepad", "Untitled - Notepad");
    public FieldInfo Box = new(FieldKind.Text);
    public (Uri? Address, string Title, string Browser)? Page;
    public (bool Ok, string Message) Result = (true, "Done.");
    public Exception? Fault;
    public Action NewWindow = () => { }; // what goes on until the window of a new app is there
    public Action Typing = () => { };    // and while words are being typed

    public Action<string> Doing = _ => { };
    private (bool Ok, string Message) Do(string what) { Doing(what); if (Fault is not null) throw Fault; Did.Add(what); return Result; }
    /// <summary>Like what this stands in for, it wants to see the right permit first.</summary>
    private (bool Ok, string Message) Do(Permit permit, PolicyAction action, string what, string? text = null, string? app = null, Uri? site = null)
    {
        Policies.Check(permit, action, text: text, app: app, site: site);
        return Do(what);
    }
    private static string In(string? browser) => browser is null ? "" : " in " + browser;
    private static string With(string? more) => more is null ? "" : ", " + more;
    private Desktop.AppWindow Window => new((IntPtr)Front.Handle, Front.Title, Front.Process, "");

    public IKeyboardTarget Keyboard => this;
    IPageTarget IDesktop.Page => this;
    public List<PageItem> Items { get; } = [];
    public PageView? Read(string? browser) => new(new WindowInfo(9, "msedge", "Chrome_WidgetWin_1", "Shop - Microsoft Edge"), "Edge", new Uri("https://shop.test/"), [.. Items]);
    public bool Click(Permit permit, PageView page, PageItem item) => Do(permit, PolicyAction.ClickPage, "click " + item.Name, item.IsTitle ? "" : item.Name).Ok;
    WindowInfo? IKeyboardTarget.Top() => Front;
    public WindowInfo? Foreground() => Front;
    public bool Focus(Permit permit, WindowInfo window) { Policies.Check(permit, PolicyAction.WindowControl, window); return true; }
    public FieldInfo Field() => Box;
    public void Type(Permit permit, WindowInfo window, string text) { Policies.Check(permit, PolicyAction.TypeText, window, text); Do("type " + text); Typing(); }
    public void Press(Permit permit, WindowInfo window, string key) { Policies.Check(permit, key == "enter" ? PolicyAction.PressEnter : PolicyAction.PressKey, window, key: key); Do("press " + key); }

    public Desktop.AppWindow? Top() => Window;
    public Desktop.AppWindow? Find(string spoken) => spoken.Length > 0 && Front.Title.Contains(spoken, StringComparison.OrdinalIgnoreCase) ? Window : null;
    public WindowInfo? Inspect(IntPtr window) => Front;
    public void WaitForNewTop(IntPtr before, TimeSpan timeout) => NewWindow();
    public (bool Ok, string Message) BringToFront(Permit permit, Desktop.AppWindow window) => Do(permit, PolicyAction.WindowControl, "front " + window.Process);
    public (bool Ok, string Message) Size(Permit permit, Desktop.AppWindow window, string action) => Do(permit, PolicyAction.WindowControl, "size " + action);
    public (bool Ok, string Message) Scroll(Permit permit, Desktop.AppWindow window, string direction, string? amount) => Do(permit, PolicyAction.BrowserControl, "scroll " + direction + With(amount));
    public (bool Ok, string Message) OpenFolder(Permit permit, string folder) => Do(permit, PolicyAction.OpenFolder, "folder " + folder);
    public (bool Ok, string Message) RecentDownloads() => Do("recent downloads");
    public (bool Ok, string Message) StoreSearch(Permit permit, string words) => Do(permit, PolicyAction.Launch, "store " + words, app: "ms-windows-store:");
    public (bool Ok, string Message) Open(Permit permit, Uri address, string? browser) =>
        Do(permit, PolicyAction.OpenWebsite, "open " + address + In(browser), site: address) is { Ok: false } no ? no : (true, browser ?? "your browser");
    public (bool Ok, string Message) OpenPage(Permit permit, string file) => Do(permit, PolicyAction.MakeWebsite, "page " + file);
    public (bool Ok, string Message) OpenFile(Permit permit, string file) => Do(permit, PolicyAction.StartWork, "file " + file);
    public (bool Ok, string Message) Navigate(Permit permit, Uri address, string? browser) => Do(permit, PolicyAction.OpenWebsite, "navigate " + address + In(browser), site: address);
    public (bool Ok, string Message) NewTab(Permit permit, string? browser) => Do(permit, PolicyAction.BrowserControl, "new tab" + In(browser));
    public (bool Ok, string Message) CloseTab(Permit permit, string? browser) => Do(permit, PolicyAction.BrowserControl, "close tab" + In(browser));
    public (bool Ok, string Message) SwitchTab(Permit permit, string target, string? browser) => Do(permit, PolicyAction.BrowserControl, "tab " + target + In(browser));
    public (bool Ok, string Message) ListTabs(string? browser, bool countOnly) => Do((countOnly ? "count tabs" : "list tabs") + In(browser));
    public (bool Ok, string Message) FindInPage(Permit permit, string words, string? browser) => Do(permit, PolicyAction.BrowserControl, "find " + words + In(browser), text: words);
    public (Uri? Address, string Title, string Browser)? CurrentPage(string? browser) => Page is { } page && (browser is null || browser == page.Browser) ? page : null;
    public (bool Ok, string Message) Spotify(Permit permit, string action, string? playlist) => Do(permit, PolicyAction.Media, "spotify " + action + With(playlist), app: "spotify:");
}

internal sealed class FakePrograms : IPrograms
{
    public Notes<string> Did { get; } = [];
    public HashSet<string> Running { get; } = [];
    public Exception? Fault;
    public AppEntry? Installed;
    public void Preload() { }
    public AppEntry? FindInstalled(string spoken) => Installed is { } app && app.Name.Equals(spoken, StringComparison.OrdinalIgnoreCase) ? app : null;
    public bool CanTell = true;
    public bool CanTellIfRunning(AppEntry app) => CanTell;
    public bool IsRunning(AppEntry app) => Running.Contains(app.Name);
    public void Launch(Permit permit, AppEntry app) { Policies.Check(permit, PolicyAction.Launch, app: PolicyRules.AppKey(app)); if (Fault is not null) throw Fault; Did.Add("launch " + app.Name); }
    public CloseOutcome Closing = CloseOutcome.Closed;
    public CloseOutcome Close(Permit permit, AppEntry app) { Policies.Check(permit, PolicyAction.CloseApp, app: PolicyRules.AppKey(app)); Did.Add("close " + app.Name); return Closing; }
}

internal sealed class FakeFeatures : IFeatures
{
    public Notes<string> Did { get; } = [];
    public string? Source = "source";
    public Desktop.AppWindow? BuildWindow;
    public (bool Ok, string Message) Update = (false, "It didn't build.");
    public string? SourceFolder() => Source;
    public Desktop.AppWindow? Window() => BuildWindow;
    private (bool Ok, string Message) Do(Permit permit, PolicyAction action, string what, string message) { Policies.Check(permit, action); Did.Add(what); return (true, message); }
    public (bool Ok, string Message) Drive(Permit permit, string what, string? text) =>
        Do(permit, what is "reject" or "changes" ? PolicyAction.CodeReview : PolicyAction.CodeApprove, $"drive {what} {text}".TrimEnd(), "Told it.");
    public (bool Ok, string Message) Start(Permit permit, string feature, string spoken) => Do(permit, PolicyAction.StartFeatureBuild, $"build {feature}{(spoken == feature ? "" : $", for “{spoken}”")}", "Opening Claude Code.");
    public (bool Ok, string Message) PrepareUpdate(Permit permit) { Do(permit, PolicyAction.UpdateSelf, "update", ""); return Update; }
    public Func<Task> Downloading = () => Task.CompletedTask; // the design helper
    public async Task<(bool Ok, string Message)> PlanWebsiteAsync(Permit permit, string wish, string? about, string folder, CancellationToken stop)
    {
        Policies.Check(permit, PolicyAction.PlanWebsite);
        await Downloading();
        stop.ThrowIfCancellationRequested();
        permit.StillWanted();
        Did.Add($"plan {about}: {wish}");
        return (true, "Claude Code is opening.");
    }
    public (bool Ok, string Message) StartWork(Permit permit, string folder) => Do(permit, PolicyAction.StartWork, "work " + folder, "Claude Code is opening.");
}

internal sealed class FakeUpdates : IUpdates
{
    public Notes<string> Did { get; } = [];
    public bool IsInstalled { get; set; }
    public string? Newer, Older;
    public Exception? Fault;
    public Func<Task> Looking = () => Task.CompletedTask, Downloading = () => Task.CompletedTask;
    public async Task<PublishedVersion?> FindAsync(bool previous) { await Looking(); return (previous ? Older : Newer) is { } v ? new PublishedVersion(v) : null; }
    public Task DownloadAsync(Permit permit, PublishedVersion version) { Policies.Check(permit, PolicyAction.UpdateSelf); if (Fault is not null) throw Fault; Did.Add("download " + version.Version); return Downloading(); }
    public void InstallAfterExit(Permit permit, PublishedVersion version) { Policies.Check(permit, PolicyAction.UpdateSelf); Did.Add("install " + version.Version); }
}

internal sealed class FakeClock : TimeProvider
{
    public DateTimeOffset Time = new(2026, 12, 27, 14, 30, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Time;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    private readonly List<Wait> _waits = [];

    /// <summary>What was waiting for this clock, and not for the PC's, goes on when its time has come.</summary>
    public void Ring() { foreach (var wait in _waits.Where(w => w.Due <= Time).OrderBy(w => w.Due).ToList()) wait.Ring(); }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var wait = new Wait(this, () => callback(state));
        wait.Change(dueTime, period);
        return wait;
    }

    private sealed class Wait(FakeClock clock, Action then) : ITimer
    {
        public DateTimeOffset Due { get; private set; }
        public void Ring() { Dispose(); then(); }
        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            Assert.Equal(Timeout.InfiniteTimeSpan, period); // nothing here waits more than once
            Dispose();
            Due = clock.Time + dueTime;
            clock._waits.Add(this);
            return true;
        }
        public void Dispose() => clock._waits.Remove(this);
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }
}

/// <summary>A whole CommandCenter with a made-up world around it, on a UI thread of its own.</summary>
internal sealed class Rig : IDisposable
{
    public AppSettings Settings { get; }
    public FakeSpeaker Speaker { get; } = new();
    public ISpeaker? Voice; // a real one, instead
    public FakeMic Mic { get; } = new();
    public FakeTranscriber Transcriber { get; } = new();
    public FakeClaude Code { get; } = new();
    public FakeClaude Api { get; } = new();
    public FakeLocal Local { get; } = new();
    public FakeWikipedia Wikipedia { get; } = new();
    public FakeDesktop Desktop { get; } = new();
    public FakePrograms Programs { get; } = new();
    public FakeFeatures Features { get; } = new();
    public FakeUpdates Updates { get; } = new();
    public FakeClock Clock { get; } = new();
    public FakeWindows Windows { get; } = new();
    public NoPolicy Policy { get; } = new();
    public Func<string, Task<string?>> Weather = _ => Task.FromResult<string?>("It's sunny.");
    public Notes<string> LookedUp { get; } = [];
    public Func<Uri, Task<string>> Calendar = _ => throw new HttpRequestException("offline");
    public Func<Task<string>> News = () => Task.FromResult("<rss><channel></channel></rss>");
    public Func<string, bool, Task<string>> Search = (_, _) => throw new HttpRequestException("offline"); // the words, and whether it's for pictures
    public FakeCommands Commands { get; } = new();
    public TimeSpan AfterSpeaking = TimeSpan.FromMilliseconds(20), SendDelay = TimeSpan.FromMilliseconds(20);
    public Func<string> Copied = () => "";
    public string? HelloProblem;
    public int HelloAsked;
    public Action<string> HelloComes = _ => { }; // with what it asks about
    public TaskCompletionSource? HelloOpen; // while Windows Hello waits for the owner
    public PageFetcher Pages { get; set; } = new();
    public CommandCenter Center { get; private set; } = null!;

    private Rig(AppSettings settings) => Settings = settings;

    /// <summary>One UI thread for all tests, with the app's colors and styles, because WPF allows one Application only.</summary>
    private static readonly Lazy<Dispatcher> Ui = new(() =>
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            Dispatcher.CurrentDispatcher.Hooks.OperationPosted += (_, _) => Interlocked.Increment(ref _posted);
            new App { ResourcesOnly = true }.InitializeComponent();
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.GetAwaiter().GetResult();
    });

    /// <summary>Runs a test on the UI thread, as the app does.</summary>
    public static void Run(Func<Rig, Task> test, Action<Rig>? prepare = null, PageFetcher? pages = null, bool keepFiles = false)
    {
        var done = Ui.Value.InvokeAsync(async () =>
        {
            if (!keepFiles) await TestData.ClearAsync();
            VoiceDash.App.Services.Desktop.Gate.Cancel();
            var settings = keepFiles ? AppSettings.Load() : new AppSettings { NoticeAccepted = Privacy.NoticeVersion };
            Ours.Value = true;
            using var rig = new Rig(settings) { Pages = pages ?? new PageFetcher() };
            Policies.Source = () => rig.Policy;
            prepare?.Invoke(rig);
            rig.Start(Dispatcher.CurrentDispatcher);
            await rig.Idle();
            await test(rig);
        }).Task.Unwrap();
        Assert.True(((IAsyncResult)done).AsyncWaitHandle.WaitOne(TimeSpan.FromMinutes(2)), "The test didn't finish.");
        done.GetAwaiter().GetResult();
    }

    private void Start(Dispatcher ui) => Center = new CommandCenter(ui, Settings, new AppServices
    {
        Speaker = () => Voice ?? Speaker,
        Microphone = () => Mic,
        Transcriber = Transcriber,
        ClaudeCode = Code,
        ClaudeByKey = Api,
        LocalModel = Local,
        Wikipedia = Wikipedia,
        Desktop = Desktop,
        Programs = Programs,
        Features = Features,
        Updates = Updates,
        Pages = Pages,
        Clock = Clock,
        Windows = Windows,
        Copied = () => Copied(),
        SendDelay = SendDelay,
        AfterSpeaking = AfterSpeaking,
        Online = new FakeOnline((city, when) => { LookedUp.Add($"the weather in {city}{(when is null ? "" : ", " + when)}"); return Weather(city); }, () => News(), link => Calendar(link), (words, pictures) => Search(words, pictures)),
        Commands = Commands,
        Hello = async (_, what) => { HelloAsked++; HelloComes(what); if (HelloOpen is { } open) await open.Task; return HelloProblem; },
    });

    // GitHub's machines are slower, and busy with other tests at the same time.
    private static readonly int Patience = Environment.GetEnvironmentVariable("CI") is null ? 1 : 4;

    /// <summary>
    /// Lets everything that's under way finish. That takes the time, but also turns: when the PC is so busy that VoiceDash
    /// hardly ran meanwhile, it waits for longer.
    /// </summary>
    public async Task Idle(int ms = 60)
    {
        var clock = Stopwatch.StartNew();
        for (int turns = 0; turns < ms / 15 || clock.ElapsedMilliseconds < ms * Patience; turns++)
        {
            await Task.Delay(10);
            await Task.Run(() => { }); // what was waiting for a thread has had one
            await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }
    }

    // Set in everything that a test sets going, on whichever thread it runs.
    private static readonly AsyncLocal<bool> Ours = new(now => { if (Thread.CurrentThread.IsThreadPoolThread) Interlocked.Add(ref _working, now.CurrentValue ? 1 : -1); });
    private static int _working; // other threads that are busy with it
    private static int _posted;  // all that the window's thread was ever given to do
    private static int _others = int.MaxValue; // threads that are always busy with something else, such as the program that runs the tests

    private static int BusyThreads()
    {
        ThreadPool.GetMaxThreads(out int all, out _);
        ThreadPool.GetAvailableThreads(out int free, out _);
        return all - free;
    }

    /// <summary>
    /// Waits until nothing is under way any more: the database has done what it was given, no other thread works on it, and the
    /// window's thread has nothing to do. That takes as long as it takes, on any PC. Timers don't count; see <see cref="Later"/>.
    /// </summary>
    public async Task Quiet()
    {
        Stopwatch limit = Stopwatch.StartNew(), still = Stopwatch.StartNew();
        // More than once, because what is seen here changes one after the other.
        for (int quiet = 0; quiet < 3;)
        {
            Assert.True(limit.ElapsedMilliseconds < 60_000, "It never came to an end.");
            HoldTimers(); // before each time: on a busy PC, one that goes off every moment would never let this come to an end
            var (posted, completed, waiting) = (Volatile.Read(ref _posted), ThreadPool.CompletedWorkItemCount, _waiting.Count);
            Center._database.FlushAsync().Wait();
            await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            // A thread that's done isn't in _working any more when it hands over what came of it. Until it has, it's one busy thread too many.
            int working = Volatile.Read(ref _working), others = BusyThreads() - working;
            // The line with "await" is two of them: what it waits for, and going on after it. Anything more was VoiceDash's.
            bool nothing = Volatile.Read(ref _working) == working && working == waiting && ThreadPool.PendingWorkItemCount == 0
                && ThreadPool.CompletedWorkItemCount == completed && Volatile.Read(ref _posted) == posted + 2;
            if (!nothing) still.Restart();
            else if (others < _others || still.ElapsedMilliseconds > 5000) _others = others;
            nothing &= others == _others;
            quiet = nothing ? quiet + 1 : 0;
            if (!nothing) Thread.Sleep(1);
            else if (quiet == 3 && _waiting.TryDequeue(out var next)) { next.Set(); quiet = 0; }
        }
    }

    private readonly ConcurrentQueue<ManualResetEventSlim> _waiting = new();

    /// <summary>
    /// For what VoiceDash has another thread do while it goes on itself, as with Spotify. Which of the two is done first is chance,
    /// so here it's always VoiceDash: this holds the other thread until <see cref="Quiet"/> finds nothing else under way.
    /// </summary>
    public void LetOthersFinish()
    {
        if (!Thread.CurrentThread.IsThreadPoolThread) return;
        var turn = new ManualResetEventSlim();
        _waiting.Enqueue(turn);
        turn.Wait();
    }

    // WPF's timers only know the PC's own clock.
    private static readonly System.Reflection.FieldInfo Timers = Hidden(typeof(Dispatcher), "_timers"), DueTime = Hidden(typeof(DispatcherTimer), "_dueTimeInTicks");
    private static System.Reflection.FieldInfo Hidden(Type type, string name) =>
        type.GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic) ?? throw new MissingFieldException(type.Name, name);

    private readonly Dictionary<DispatcherTimer, (int Never, DateTimeOffset Due)> _held = [];

    /// <summary>Timers that were started go by the made-up clock from here on, however long the PC takes.</summary>
    private void HoldTimers()
    {
        var timers = (List<DispatcherTimer>)Timers.GetValue(Dispatcher.CurrentDispatcher)!;
        foreach (var stopped in _held.Keys.Except(timers).ToList()) _held.Remove(stopped);
        foreach (var timer in timers)
        {
            if (_held.TryGetValue(timer, out var held) && DueTime.GetValue(timer) is int due && due == held.Never) continue;
            int never = Environment.TickCount + 100_000_000; // more than a day
            DueTime.SetValue(timer, never);
            _held[timer] = (never, Clock.Time + timer.Interval);
        }
    }

    private static async Task RingAsync(DispatcherTimer timer)
    {
        var rang = new TaskCompletionSource();
        void Rang(object? sender, EventArgs e) => rang.TrySetResult();
        timer.Tick += Rang;
        DueTime.SetValue(timer, Environment.TickCount);
        var any = new DispatcherTimer { Interval = TimeSpan.FromDays(1) };
        any.Start(); // makes WPF look again at which one comes next
        any.Stop();
        await rang.Task;
        timer.Tick -= Rang;
    }

    /// <summary>Time goes by. After that every timer whose time has come goes off once, in their order, as on a PC that was busy meanwhile.</summary>
    public async Task Later(TimeSpan time)
    {
        await Quiet();
        Clock.Time += time;
        Clock.Ring();
        await Quiet();
        foreach (var (timer, (never, _)) in _held.Where(h => h.Value.Due <= Clock.Time).OrderBy(h => h.Value.Due).ToList())
        {
            if (!_held.TryGetValue(timer, out var now) || now.Never != never) continue; // one before it stopped it, or started it again
            await RingAsync(timer);
            await Quiet();
        }
    }

    public async Task Until(Func<bool> done, string what)
    {
        for (int i = 0; i < 400 && !done(); i++) await Task.Delay(20);
        Assert.True(done(), $"{what}. On screen: {string.Join(" / ", Texts)}");
    }

    public async Task Type(string text) { Center.HandleTyped(text); await Idle(); await Handled(60); }

    /// <summary>Waits for what VoiceDash itself says it's still busy with, however slow the PC is.</summary>
    private async Task Handled(int ms)
    {
        while (Center.Handling)
        {
            await Until(() => !Center.Handling, "handling what was said");
            await Idle(ms); // one step may lead to the next
        }
    }

    /// <summary>Says something, and waits until it's handled. (The words show for a moment before they count.)</summary>
    public async Task Say(string text)
    {
        Mic.Say(text);
        await Idle(200);
        await Handled(200);
    }

    /// <summary>Lets VoiceDash's voice finish, and waits for the pause after it.</summary>
    public async Task Spoken() { Speaker.Speak(); await Idle(120); for (int i = 0; i < 8 && !Center.FollowUp.Open; i++) await Idle(80); }

    public IEnumerable<string> Texts => Center.Log.Select(e => e.Text);
    public string Last => Center.Log.LastOrDefault()?.Text ?? "";
    public LogEntry? Card => Center.Log.LastOrDefault(e => e.AwaitingClick);

    public async Task Click(bool approve)
    {
        Assert.NotNull(Card);
        Clock.Time += TimeSpan.FromSeconds(1); // a click counts once the card has been there for a moment
        await Center.AnswerApprovalAsync(Card!, approve, IntPtr.Zero);
        await Idle();
    }

    /// <summary>Everything that would have changed something outside VoiceDash.</summary>
    public IEnumerable<string> Actions => Desktop.Did.Concat(Programs.Did).Concat(Features.Did).Concat(Windows.Did);

    public void Dispose()
    {
        Center?.Dispose();
        while (_waiting.TryDequeue(out var turn)) turn.Set();
        foreach (var timer in _held.Keys) DueTime.SetValue(timer, Environment.TickCount + (int)timer.Interval.TotalMilliseconds); // the next test has a clock of its own
        Policies.Source = () => new NoPolicy();
    }
}

/// <summary>git and gh, which aren't on this PC unless a test says what they answer.</summary>
public sealed class FakeCommands : ICommandRunner
{
    public Func<string, CommandOutput?> Answer = _ => null;
    /// <summary>Uses the git on this PC, for a repository the test made.</summary>
    public bool RealGit;

    public Task<CommandOutput?> GitAsync(Permit permit, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?> environment, TimeSpan timeout, CancellationToken ct)
    {
        if (RealGit) return new CommandRunner().GitAsync(permit, arguments, environment, timeout, ct);
        Policies.Check(permit, permit.For == PolicyAction.ReadGitHub ? PolicyAction.ReadGitHub : PolicyAction.ReadGit);
        return Task.FromResult(Answer("git.exe " + string.Join(' ', arguments)));
    }

    public Task<CommandOutput?> GitHubAsync(Permit permit, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?> environment, TimeSpan timeout, CancellationToken ct)
    {
        Policies.Check(permit, PolicyAction.ReadGitHub);
        return Task.FromResult(Answer("gh.exe " + string.Join(' ', arguments)));
    }
}

/// <summary>The weather, the news and calendars, as a test wants them.</summary>
internal sealed class FakeOnline(Func<string, string?, Task<string?>> weather, Func<Task<string>> news, Func<Uri, Task<string>> calendar, Func<string, bool, Task<string>> search) : IOnline
{
    public Task<string?> WeatherAsync(Permit permit, string city, string? when, CancellationToken ct) { Policies.Check(permit, PolicyAction.ReadWeather); return weather(city, when); }
    public Task<string> NewsAsync(Permit permit, CancellationToken ct) { Policies.Check(permit, PolicyAction.ReadNews); return news(); }
    public Task<string> CalendarAsync(Permit permit, Uri link, CancellationToken ct) { Policies.Check(permit, PolicyAction.ReadCalendar); return calendar(link); }
    public Task<string> SearchAsync(Permit permit, string words, SearchKind kind, CancellationToken ct) { Policies.Check(permit, PolicyAction.SearchWeb); return search(words, kind == SearchKind.Pictures); }
}
