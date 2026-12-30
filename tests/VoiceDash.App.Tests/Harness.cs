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
        Processes.Start = _ => throw new InvalidOperationException("A test tried to start a program."); // nothing real opens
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

internal sealed class NoPolicy : IPolicySource
{
    public Dictionary<string, object> Values { get; } = [];
    public object? Value(string name) => Values.GetValueOrDefault(name);
    public IReadOnlyList<object?>? List(string name) => (Values.GetValueOrDefault(name) as string[])?.Cast<object?>().ToList();
}

internal sealed class FakeSpeaker : ISpeaker
{
    public List<string> Said { get; } = [];
#pragma warning disable CS0067
    public event Action? Started, Finished;
    public event Action<string>? Notice;
#pragma warning restore CS0067
    public bool Enabled { get; set; }
    public bool IsSpeaking { get; set; }
    public IReadOnlyList<string> Voices => ["Test voice"];
    public bool NaturalVoiceLoading => false;
    public int Stops;
    public void Configure(string? voice, int rate, int volume) { }
    public Task WaitUntilReadyAsync() => Task.CompletedTask;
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
    public void StopAll() { Stops++; Silencing(); }
    public IReadOnlyDictionary<string, string> Pronunciations = new Dictionary<string, string>();
    public void SetPronunciations(IReadOnlyDictionary<string, string> list) => Pronunciations = list;
    public Task PrepareToCompareAsync(string voice, CancellationToken ct) => Task.CompletedTask;
    public Task<VoiceMeasure?> PlayAsync(string voice, string text) { Said.Add($"{voice}: {text}"); return Task.FromResult<VoiceMeasure?>(new(TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3))); }
    public (long Memory, TimeSpan Processor)? Usage(string voice) => null;
    public string? Compared;
    public void EndCompare(string? voice) => Compared = voice;
    public void Dispose() { }
}

/// <summary>The PC's own controls, as numbers.</summary>
internal sealed class FakeWindows : IWindowsControls
{
    public List<string> Did { get; } = [];
    public (int Percent, bool Muted)? Sound = (50, false), Mic = (80, false);
    public int? Light = 60;
    public BatteryLevel? Charge = new(80, false, 95);
    public (bool Ok, string Player)? Player = (true, "player");
    public bool Elsewhere;
    public Func<Task> Busy = () => Task.CompletedTask; // Windows takes this long to answer
    public bool Locked { get; set; }
    public bool DoNotDisturb { get; set; }
    public bool MicUsedByOtherApp { get; set; }
    public (int Percent, bool Muted)? Volume() => Sound;
    public bool SetVolume(int percent) { Sound = (percent, false); return true; }
    public bool Mute(bool on) { Sound = (Sound!.Value.Percent, on); return true; }
    public async Task<(bool Ok, string Player)?> MediaAsync(string action) { Did.Add("media " + action); await Busy(); return Player; }
    public async Task<bool> PlayingElsewhereAsync() { await Busy(); return Elsewhere; }
    public int? Brightness() => Light;
    public bool SetBrightness(int percent) { Light = percent; return true; }
    public BatteryLevel? Battery() => Charge;
    public bool Lock() { Did.Add("lock"); return true; }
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
    public string? Saying; // so far, while someone talks
    public bool InSpeech => Saying is not null;
    public bool Paused { get; set; }
    public byte[]? CurrentPhrase() => Saying is null ? null : Encoding.UTF8.GetBytes(Saying);
    public string? Plugged = "Desk microphone"; // null: there's none
    public bool StillOpening; // no sound has come yet
    public Task StartAsync() { Started = true; if (!StillOpening) Changed?.Invoke(Plugged); return Task.CompletedTask; }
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
    public bool OnGpu { get; set; } // then it shows the words while they're being said
    public bool AccurateReady => false;
    public Exception? Fault;
    public Task Busy = Task.CompletedTask;
    public Task<bool> InitializeAsync(Action downloading, CancellationToken ct) { if (Fault is not null) throw Fault; Ready = true; return Task.FromResult(false); }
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
    public TaskCompletionSource? Hold;
    public List<(string Question, bool OneOff)> Asked { get; } = [];
    public List<ToolOutcome> Outcomes { get; } = [];
    public void Configure(string? apiKey) => Key = apiKey;
    public void Reset() => Resets++;
    /// <summary>What it says while it carries out a skill.</summary>
    public Queue<string> SkillReplies { get; } = new();
    public List<string> SkillHeard { get; } = [];
    public ISkillTalk Begin(Action<long> onTokens, bool longReply = false) => new ScriptedTalk(SkillReplies, SkillHeard);
    public async Task AskAsync(string question, IReadOnlyList<AppEntry> apps, Func<ActionTag, Task<ToolOutcome>> runTool, Action<string> onText, Action<string> onSentence,
        CancellationToken ct, Action<long>? onTokens = null, bool oneOff = false)
    {
        Asked.Add((question, oneOff));
        await Task.Run(() => { }); // a line of its answer comes from another thread
        if (Hold is not null) await Hold.Task.WaitAsync(ct);
        if (Fault is not null) throw Fault;
        foreach (var action in Actions) Outcomes.Add(await runTool(action));
        onText(Reply);
        onSentence(Reply);
        onTokens?.Invoke(10);
    }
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
    public List<string> Asked { get; } = [];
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
    public List<string> Did { get; } = [];
    public WindowInfo Front = new(1, "notepad", "Notepad", "Untitled - Notepad");
    public FieldInfo Box = new(FieldKind.Text);
    public (Uri? Address, string Title, string Browser)? Page;
    public (bool Ok, string Message) Result = (true, "Done.");
    public Exception? Fault;
    public Action NewWindow = () => { }; // what goes on until the window of a new app is there
    public Action Typing = () => { };    // and while words are being typed

    private (bool, string) Do(string what) { if (Fault is not null) throw Fault; Did.Add(what); return Result; }
    private Desktop.AppWindow Window => new((IntPtr)Front.Handle, Front.Title, Front.Process, "");

    public IKeyboardTarget Keyboard => this;
    IPageTarget IDesktop.Page => this;
    public List<PageItem> Items { get; } = [];
    public PageView? Read(string? browser) => new(new WindowInfo(9, "msedge", "Chrome_WidgetWin_1", "Shop - Microsoft Edge"), "Edge", new Uri("https://shop.test/"), [.. Items]);
    public bool Click(PageView page, PageItem item) { Do("click " + item.Name); return Result.Ok; }
    WindowInfo? IKeyboardTarget.Top() => Front;
    public WindowInfo? Foreground() => Front;
    public bool Focus(WindowInfo window) => true;
    public FieldInfo Field() => Box;
    public void Type(WindowInfo window, string text) { Do("type " + text); Typing(); }
    public void Press(WindowInfo window, string key) => Do("press " + key);

    public Desktop.AppWindow? Top() => Window;
    public Desktop.AppWindow? Find(string spoken) => Front.Title.Contains(spoken, StringComparison.OrdinalIgnoreCase) ? Window : null;
    public WindowInfo? Inspect(IntPtr window) => Front;
    public void WaitForNewTop(IntPtr before, TimeSpan timeout) => NewWindow();
    public (bool Ok, string Message) BringToFront(Desktop.AppWindow window) => Do("front " + window.Process);
    public (bool Ok, string Message) Size(Desktop.AppWindow window, string action) => Do("size " + action);
    public (bool Ok, string Message) Scroll(Desktop.AppWindow window, string direction, string? amount) => Do("scroll " + direction);
    public (bool Ok, string Message) OpenFolder(string folder) => Do("folder " + folder);
    public (bool Ok, string Message) RecentDownloads() => Do("recent downloads");
    public (bool Ok, string Message) StoreSearch(string words) => Do("store " + words);
    public (bool Ok, string Message) Open(Uri address, string? browser) => Do("open " + address);
    public (bool Ok, string Message) OpenPage(string file) => Do("page " + file);
    public (bool Ok, string Message) OpenFile(string file) => Do("file " + file);
    public (bool Ok, string Message) Navigate(Uri address, string? browser) => Do("navigate " + address);
    public (bool Ok, string Message) NewTab(string? browser) => Do("new tab");
    public (bool Ok, string Message) CloseTab(string? browser = null) => Do("close tab");
    public (bool Ok, string Message) SwitchTab(string target, string? browser) => Do("tab " + target);
    public (bool Ok, string Message) ListTabs(string? browser, bool countOnly) => Do("list tabs");
    public (bool Ok, string Message) FindInPage(string words, string? browser) => Do("find " + words);
    public (Uri? Address, string Title, string Browser)? CurrentPage(string? browser) => Page;
    public (bool Ok, string Message) Spotify(string action, string? playlist) => Do("spotify " + action);
}

internal sealed class FakePrograms : IPrograms
{
    public List<string> Did { get; } = [];
    public HashSet<string> Running { get; } = [];
    public Exception? Fault;
    public AppEntry? Installed;
    public void Preload() { }
    public AppEntry? FindInstalled(string spoken) => Installed is { } app && app.Name.Equals(spoken, StringComparison.OrdinalIgnoreCase) ? app : null;
    public bool CanTellIfRunning(AppEntry app) => true;
    public bool IsRunning(AppEntry app) => Running.Contains(app.Name);
    public void Launch(AppEntry app) { if (Fault is not null) throw Fault; Did.Add("launch " + app.Name); }
    public CloseOutcome Close(AppEntry app) { Did.Add("close " + app.Name); return CloseOutcome.Closed; }
}

internal sealed class FakeFeatures : IFeatures
{
    public List<string> Did { get; } = [];
    public string? Source = "source";
    public Desktop.AppWindow? BuildWindow;
    public (bool Ok, string Message) Update = (false, "It didn't build.");
    public string? SourceFolder() => Source;
    public Desktop.AppWindow? Window() => BuildWindow;
    public (bool Ok, string Message) Drive(string what, string? text, Asker by, bool approved) { Did.Add($"drive {what} {text} {approved}"); return (true, "Told it."); }
    public (bool Ok, string Message) Start(string feature, string spoken) { Did.Add("build " + feature); return (true, "Opening Claude Code."); }
    public (bool Ok, string Message) PrepareUpdate() { Did.Add("update"); return Update; }
    public Func<Task> Downloading = () => Task.CompletedTask; // the design helper
    public async Task<(bool Ok, string Message)> PlanWebsiteAsync(string wish, string? about, string folder, CancellationToken stop)
    {
        await Downloading();
        stop.ThrowIfCancellationRequested();
        Did.Add($"plan {about}: {wish}");
        return (true, "Claude Code is opening.");
    }
    public (bool Ok, string Message) StartWork(string folder) { Did.Add("work " + folder); return (true, "Claude Code is opening."); }
}

internal sealed class FakeUpdates : IUpdates
{
    public List<string> Did { get; } = [];
    public bool IsInstalled { get; set; }
    public string? Newer, Older;
    public Exception? Fault;
    public Func<Task> Looking = () => Task.CompletedTask, Downloading = () => Task.CompletedTask;
    public async Task<PublishedVersion?> FindAsync(bool previous) { await Looking(); return (previous ? Older : Newer) is { } v ? new PublishedVersion(v) : null; }
    public Task DownloadAsync(PublishedVersion version) { if (Fault is not null) throw Fault; Did.Add("download " + version.Version); return Downloading(); }
    public void InstallAfterExit(PublishedVersion version) => Did.Add("install " + version.Version);
}

internal sealed class FakeClock : TimeProvider
{
    public DateTimeOffset Time = new(2026, 12, 27, 14, 30, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Time;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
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
    public Func<Uri, Task<string>> Calendar = _ => throw new HttpRequestException("offline");
    public Func<Task<string>> News = () => Task.FromResult("<rss><channel></channel></rss>");
    public FakeCommands Commands { get; } = new();
    public TimeSpan AfterSpeaking = TimeSpan.FromMilliseconds(20), SendDelay = TimeSpan.FromMilliseconds(20);
    public string? HelloProblem;
    public int HelloAsked;
    public PageFetcher Pages { get; init; } = new();
    public CommandCenter Center { get; private set; } = null!;

    private Rig(AppSettings settings) => Settings = settings;

    /// <summary>One UI thread for all tests, with the app's colors and styles, because WPF allows one Application only.</summary>
    private static readonly Lazy<Dispatcher> Ui = new(() =>
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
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
        SendDelay = SendDelay,
        AfterSpeaking = AfterSpeaking,
        Weather = (city, _, _) => Weather(city),
        News = _ => News(),
        Commands = Commands,
        Calendar = (link, _) => Calendar(link),
        Hello = (_, _) => { HelloAsked++; return Task.FromResult(HelloProblem); },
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
    public async Task Spoken() { Speaker.Speak(); await Idle(120); for (int i = 0; i < 8 && !Center.FollowUpOpen; i++) await Idle(80); }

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

    public void Dispose() { Center?.Dispose(); Policies.Source = () => new NoPolicy(); }
}

/// <summary>git and gh, which aren't on this PC unless a test says what they answer.</summary>
public sealed class FakeCommands : ICommandRunner
{
    public Func<string, CommandOutput?> Answer = _ => null;
    public Task<CommandOutput?> RunAsync(string program, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?> environment, TimeSpan timeout, CancellationToken ct) =>
        program == "git.exe" && RealGit ? new CommandRunner().RunAsync(program, arguments, environment, timeout, ct) : Task.FromResult(Answer(program + " " + string.Join(' ', arguments)));
    /// <summary>Uses the git on this PC, for a repository the test made.</summary>
    public bool RealGit;
}
