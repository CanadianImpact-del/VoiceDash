using System.Windows.Threading;
using VoiceDash.App.Features;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>
/// Makes the parts of VoiceDash, connects them, and shuts them down. What takes all of them is here too: Emergency stop, new settings,
/// and deleting the owner's data. Everything runs on the UI thread; events from other threads are marshalled onto it.
/// </summary>
internal sealed class CommandCenter : IDisposable
{
    private readonly Dispatcher _ui;
    private readonly AppSettings _settings;
    private readonly AppServices _services;
    private readonly ISpeaker _speaker;
    private readonly StopSwitch _stop;
    private readonly WhoAsks _who;
    private readonly Understanding _understanding;
    private readonly Questions _questions;
    private readonly Thinking _thinking = new();
    private readonly ClaudeTalk _claude;
    private readonly IMicrophone? _microphone;
    private readonly TokenCounter _tokens = new();
    private readonly Models _models;
    internal readonly Database _database; // the tests can keep it busy
    private readonly History _history;
    private readonly PageFetcher _pages;
    private readonly ITranscriber _whisper;
    private readonly ILocalServer _local;
    private readonly IWikipedia _wikipedia;
    private readonly SpeechModels _speech;
    private readonly Transcribing _transcribing;
    internal readonly Abilities _abilities; // the tests look at what there is
    private readonly Phrases _phrases;
    private readonly Websites _websites;
    private readonly Jobs _jobs;
    private readonly Builds _builds;
    private readonly TidyNotes _tidy;
    private readonly EarlierAnswers _earlier;
    private readonly SkillRuns _skillRuns;
    private readonly BriefReader _briefReader;
    internal readonly Planner _planner; // the tests wait until it's ready
    private readonly DispatcherTimer _runningTimer = new() { Interval = TimeSpan.FromSeconds(5) }, _clockTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    // For the window and its pages, which show what's in them.
    public LogLines Log { get; } = [];
    public Speaking Speaking { get; }
    public Listening Listening { get; }
    public FollowUpWindow FollowUp { get; }
    public Dashboard Dashboard { get; }
    public Readouts Readouts { get; }
    public AppList Apps { get; }
    public Opener Opener { get; }
    public Timers Timers { get; }
    public IReadOnlyList<ComingUp> Upcoming => Timers.Upcoming;
    public Notebook Notebook { get; }
    public KeptAnswers Kept { get; }
    public SkillList Skills { get; }
    public SkillStarter Starter { get; }
    public MorningBrief Brief { get; }
    public Cards Cards { get; }

    private static PolicyRules Rules => Policies.Current; // the settings with the organization's policy on top

    /// <param name="services">The outside world. The real one when left out.</param>
    public CommandCenter(Dispatcher ui, AppSettings settings, AppServices? services = null)
    {
        _ui = ui;
        _services = services ?? new AppServices();
        var (desktop, programs, features) = (_services.Desktop, _services.Programs, _services.Features);
        (_pages, _whisper, _local, _wikipedia) = (_services.Pages, _services.Transcriber, _services.LocalModel, _services.Wikipedia);
        _settings = settings;
        Policies.Refresh(settings);
        _understanding = new Understanding(settings);
        _database = new Database(AppPaths.History, new DatabaseKey(AppPaths.HistoryKey), DatabaseTables.All, DatabaseFault);
        _history = new History(_database, settings.HistoryDays);
        _history.ImportRoutingLog(AppPaths.RoutingLog);
        var lastRequest = new LastRequest(_history, ui);
        var unheard = new UnheardByClaude(_services.Clock);
        _speaker = _services.Speaker();
        Speaking = new Speaking(Log, _speaker, settings);
        _stop = new StopSwitch(Speaking);
        _who = new WhoAsks(_stop);
        Opener = new Opener(_who, desktop, Speaking);
        Apps = new AppList(programs, Speaking);
        _questions = new Questions(Speaking, _history, Desktop.Gate, _services.Clock, () => Rules, _services.Hello) { StopSkill = () => Starter!.Stop() };
        _questions.ClickNeeded += () => ShowRequested?.Invoke();
        var windows = new WindowWork(_stop, Speaking, _services.Clock);
        var router = new LocalRouter(_local, source: _wikipedia);
        _local.WarmUp = () => router.WarmUp(Apps.All);
        _models = new Models(_services.ClaudeByKey, _services.ClaudeCode, _local, router, _tokens, Apps, _services.Windows, ui);
        Notebook = new Notebook(_database, settings, _who, _understanding, _stop, _questions, Speaking);
        var notes = new NotesForModels(Notebook, _local, router, _who, _thinking, _questions, Speaking, _services.Clock);
        Kept = new KeptAnswers(_database, settings, _who, _thinking, _stop, _questions, Speaking, _services.Clock);
        Kept.Turned += ApplySettings;
        _claude = new ClaudeTalk(_models, unheard, notes, Kept, lastRequest, _who, _thinking, _stop, Speaking, _services.Clock,
            (action, followUp, words, pressed) => _abilities!.RunAsync(action, CommandSource.Claude, followUp, words, pressed));
        _claude.Ended += () => Listening!.AnswerEnded();
        var pages = new PageQuestions(_claude, _models, desktop, _pages, windows, lastRequest, _who, _stop, Speaking);
        var answering = new Answering(_claude, question => pages.AskAsync(question), _models, _understanding, lastRequest, _stop, Speaking);

        var web = new Web(desktop, _pages, windows, lastRequest);
        Cards = new Cards(_pages, Opener, _who, _stop, lastRequest, Speaking, _services.Clock);
        Cards.Wanted += () => ShowRequested?.Invoke();
        var searching = new Searching(settings, _services.Online, Cards, web.Search, _services.Copied, windows, lastRequest, Speaking);
        var apps = new Apps(answering, Apps, programs, desktop, (permit, site) => web.Open(permit, site, null), windows, lastRequest, _questions, Speaking);
        var pc = new PcControls(_services.Windows, desktop, windows, _stop, Speaking);
        var typing = new Typing(desktop, windows, _questions, Speaking);
        typing.SecretFound += () => Listening!.Forget();
        _websites = new Websites(_models, lastRequest, _stop, Speaking, _questions, features, desktop);
        _jobs = new Jobs(_models, lastRequest, _stop, Speaking, _questions, features, desktop, _services.Clock);
        _builds = new Builds(_models, _claude, lastRequest, _stop, Speaking, _questions, _history, features, _services.Updates);
        _builds.Leave += () => ExitRequested?.Invoke();
        Task<(bool, string)> SearchAsync(Asker by, string words) => windows.RunAsync(() => web.Search(Ruling.On(new(PolicyAction.OpenWebsite, by)).Permit, words));
        Timers = new Timers(_database, _services.Windows, _services.Clock, _understanding, _questions, Speaking);
        _tidy = new TidyNotes(Notebook, _models, lastRequest, _thinking, _stop, _questions, Speaking);
        _earlier = new EarlierAnswers(Kept, answering, _who, _understanding, unheard, lastRequest, _stop, _questions, Speaking, _services.Clock);
        var show = new ShowAndHide(Speaking);
        show.Show += () => ShowRequested?.Invoke();
        show.Hide += () => HideRequested?.Invoke();

        var git = new GitSource(_services.Commands);
        var facts = new Facts(settings, _history, lastRequest, _services.Clock, git, new GitHubSource(_services.Commands, git), _services.Online);
        Skills = new SkillList(settings, Apps, _understanding, _history);
        var maker = new SkillMaker(Skills, _models, lastRequest, _thinking, _questions, Speaking);
        var tools = new SkillTools(facts, notes, pc.Battery, maker, _history, _thinking, _questions, Speaking,
            (action, ruling) => _abilities!.CarryOutAsync(new ToolRequest(action, ModelSpeaks: true, Question: null), ruling));
        _skillRuns = new SkillRuns(tools, Skills, _models, Notebook, _history, lastRequest, _thinking, _stop, Speaking, _services.Clock);
        Brief = new MorningBrief(settings, facts, Notebook, Timers.RemindersOn, Skills, _history, lastRequest, _who, _services.Clock);
        _briefReader = new BriefReader(Brief, _services.Windows, _understanding, _thinking, _stop, _questions, Speaking, _services.Clock, () => Idle);
        Starter = new SkillStarter(Skills, _skillRuns, _briefReader, _history, _who, _stop, _questions, Speaking);
        _planner = new Planner(new Schedules(_database), Skills, Starter, _models, Brief, _briefReader, answering, Speaking, settings, _services.Clock, () => Idle);

        _abilities = new Abilities(_who.InPhrase, _history, Speaking,
        [
            answering, pages, _earlier, web, searching, new Headlines(facts, Cards, searching.NewsAsync, Speaking, _services.Clock), apps, pc, typing, _websites, _jobs, _builds, Timers, _planner, show, new SkillCommands(Skills, Starter, maker, Speaking),
            new Folders(desktop, Speaking), new CodeWindow(features, desktop, windows, lastRequest, _questions, Speaking),
            new QuickAnswers(settings, _services.Online, SearchAsync, _tokens, lastRequest, _stop, Speaking, _services.Clock),
            new MemoryNotes(Notebook, _tidy, answering, _understanding, desktop, _stop, Speaking, _services.Clock),
        ]);
        answering.Chain =
        [
            _earlier,
            new LocalAnswers(_models, notes, Kept, unheard, lastRequest, _thinking, Speaking, (action, words, pressed) => _abilities.RunAsync(action, CommandSource.LocalModel, _who.FollowUp, words, pressed)),
            new ClaudeAnswers(unheard, lastRequest),
        ];
        _phrases = new Phrases(_understanding, _questions, Skills, Starter, _briefReader, _websites.Stop, apps.Close, searching.Means,
            new Steps(_abilities, desktop, _history, lastRequest, _who, _stop, Speaking), lastRequest, _history, Speaking);

        if (settings.LoadNotice is { } notice) Speaking.Show(notice);
        Action<string> tell = text => _ui.BeginInvoke(() => Speaking.Show(text));
        _wikipedia.Problem += tell;
        _local.Problem += tell;
        LocalFiles.Notice += tell;
        _speaker.Notice += tell;

        try { _microphone = _services.Microphone(); }
        catch (Exception ex)
        {
            AppPaths.LogError("Starting the microphone", ex);
            Speaking.Show(ex.Message + " You can still type commands below.");
        }
        var quiet = new QuietMic(_services.Windows, _questions, _understanding, Opener);
        _speaker.Finished += () => _ui.BeginInvoke(_briefReader.Silent);
        FollowUp = new FollowUpWindow(settings, _questions, _services.Windows, Speaking, _services.Clock, () => _microphone?.InSpeech == true || _transcribing!.Busy);
        Listening = new Listening(ui, settings, _microphone, _speaker, FollowUp, quiet, _questions, _thinking, _phrases, Speaking, _services.AfterSpeaking, _services.SendDelay);
        _speech = new SpeechModels(_whisper, ui, _history, Speaking);
        _transcribing = new Transcribing(ui, _microphone, _speech, Listening, quiet, _questions, _understanding, Apps, _stop, Speaking, _services.Clock);

        Dashboard = new Dashboard(settings, Listening, FollowUp, _questions, _thinking, _models, _skillRuns, Brief, () => _websites.Making, lastRequest);
        Dashboard.Switched += ApplySettings;
        _websites.Changed += Dashboard.RunningChanged;
        Readouts = new Readouts(settings, _models, _local, _whisper, Apps, _tokens);

        _runningTimer.Tick += (_, _) => { Apps.RefreshRunning(); if (_policy != Policies.Fingerprint()) ApplySettings(); };
        _clockTimer.Tick += (_, _) => ClockTick();
        ApplySettings();
        _transcribing.Start();
        programs.Preload();
        _ = StartClockAsync();
    }

    /// <summary>The window has to come to the front, or go away.</summary>
    public event Action? ShowRequested;
    public event Action? HideRequested;
    /// <summary>Something to show even when the window is hidden: a title and a text.</summary>
    public event Action<string, string>? NotificationRequested { add => Speaking.Notified += value; remove => Speaking.Notified -= value; }

    // ---------- what the window hands over ----------

    public void HandleTyped(string text) => _phrases.Handle(text, fromVoice: false);

    /// <summary>The Yes/No buttons on the card.</summary>
    public void AnswerConfirmation(bool yes) => HandleTyped(yes ? "yes" : "no");

    /// <summary>The Approve and Cancel buttons. Only MainWindow's click handlers call this.</summary>
    public Task AnswerApprovalAsync(LogEntry card, bool approve, IntPtr window) => _questions.ClickAsync(card, approve, window);

    /// <summary>Emergency stop: stops talking at once and turns the microphone off. Unmute to resume.</summary>
    public void EmergencyStop()
    {
        _stop.Press(); // first, so that it counts whatever goes wrong below
        _questions.Drop();
        _questions.DropClosing("Stopped");
        Listening.Drop();
        _speaker.StopAll();
        _skillRuns.Current?.Stop.Cancel(); // also one that runs by itself
        _websites.Stop();
        _thinking.Cancel(); // an answer that's still coming, and what it would do
        _questions.CancelClick("Stopped");
        if (!Listening.Muted) Listening.ToggleMute();
        Speaking.Reply("Stopped. The microphone is off. Press Resume or the mic button to turn it back on.", speak: false);
    }

    // ---------- setup ----------

    public void ApplySettings()
    {
        _policy = Policies.Fingerprint();
        Policies.Refresh(_settings);
        _understanding.ApplySettings();
        Speaking.ApplySettings();
        var key = KeyStore.Load();
        Privacy.KnowOwnKey(key);
        TidyLogs();
        _history.Trim(Rules.HistoryDays, _services.Clock.GetLocalNow());
        Kept.ApplySettings();
        _pages.AllowPrivate = Rules.PrivatePages;
        _models.ApplySettings(_settings, key);
        _wikipedia.Configure(Rules.LocalModel && _settings.LookUpEnabled, _settings.KiwixServePath, _settings.WikipediaPath, _settings.LocalModelIdleMinutes);
        _ = _speech.ShareGraphicsMemoryAsync();
        Apps.Load();
        _runningTimer.Start();
        Listening.ApplySettings();
        Dashboard.Refresh();
    }

    private string _policy = "";
    private bool _wordsInLog;

    /// <summary>Takes words out of the logs: once for what older versions wrote, and again when writing them down is turned off.</summary>
    private void TidyLogs()
    {
        bool turnedOff = _wordsInLog && !Rules.LogHeardWords;
        _wordsInLog = Rules.LogHeardWords;
        if (!turnedOff && _settings.OldLogsCleaned) return;
        try
        {
            Privacy.CleanLogs();
            if (_settings.OldLogsCleaned) return;
            _settings.OldLogsCleaned = true;
            _settings.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppPaths.LogError("Cleaning the logs", ex); } // next time
    }

    private void DatabaseFault(Exception ex)
    {
        AppPaths.LogError("The database", ex);
        var text = ex switch
        {
            DatabaseLockedException => DatabaseLockedText + " You can start a new one in Settings, under Privacy.",
            NewerDatabaseException => NewerDatabaseText, // somebody went back a version
            _ => null,
        };
        if (text is not null) _ui.BeginInvoke(() => Speaking.Show(text));
    }

    private const string WithoutDatabase = " Until then I don't keep any history, and a new reminder only lasts until I'm closed. Everything else works.";

    public const string DatabaseLockedText =
        "I can't open my encrypted history and reminders: the key is missing or belongs to another Windows account, or the file is damaged. " +
        "The files are untouched." + WithoutDatabase;

    public const string NewerDatabaseText =
        "A newer version of me changed how my history and reminders are kept, so I can't read them. They're untouched, and back once you update." + WithoutDatabase;

    public bool DatabaseLocked => _database.Locked;

    /// <summary>Puts a history that can't be opened aside and begins a new one.</summary>
    public Task<bool> StartFreshDatabaseAsync() => _database.StartFreshAsync();

    /// <summary>Conversations that versions before this one had Claude Code save, and the folder they're in. Null when there are none.</summary>
    public static (string Folder, int Count)? SavedConversations() =>
        Privacy.ConversationFolder is { } folder && Privacy.SavedConversations() is { Count: > 0 } files ? (folder, files.Count) : null;

    /// <summary>Deletes them, and goes on counting the tokens they used.</summary>
    public bool DeleteSavedConversations()
    {
        var files = Privacy.SavedConversations();
        var used = TokenCounter.Count(files);
        bool all = Privacy.Delete(files);
        if (all) _tokens.KeepCountOf(used);
        _ = _tokens.ScanAsync(force: true);
        return all;
    }

    /// <summary>Deletes the history, the logs and the conversations.</summary>
    public async Task<bool> DeleteDataAsync()
    {
        _claude.Forget();
        _websites.Stop();
        bool files = Privacy.DeleteFiles() & await Task.Run(() => Privacy.Delete(Notebook.Folder.Own()));
        _ = Notebook.RefreshAsync();
        _ = Kept.RefreshAsync();
        Kept.Last = null;
        _earlier.LastAsked = null;
        Brief.Forget();
        _briefReader.DontOffer();
        Log.Clear();
        Cards.Close();
        Listening.Forget();
        bool history = _database.Locked ? await _database.StartFreshAsync() && Privacy.DeleteSetAside() : await _history.ClearAsync();
        return files && history;
    }

    // ---------- the clock: timers, reminders and what's planned ----------

    private async Task StartClockAsync()
    {
        await Timers.LoadAsync();
        await _planner.LoadAsync();
        ClockTick();
        _clockTimer.Start();
    }

    internal void ClockTick()
    {
        Timers.Tick();
        _planner.Tick();
    }

    /// <summary>Nothing is being said, asked, answered or carried out.</summary>
    private bool Idle => _skillRuns.Current is null && !_thinking.Busy && !_questions.Pending && Listening.Idle;

    /// <summary>Something was said that isn't carried out yet.</summary>
    internal bool Handling => _transcribing.Busy || Listening.Sending || _thinking.Searching;

    // ---------- buttons on the Memory page ----------

    public void TidyNotes() => _stop.Unwaited(_tidy.RunAsync(Ruling.On(new(PolicyAction.ChangeMemory, _who.AtTheScreen))));
    public void Forget(MemoryNote note) => _stop.Unwaited(Notebook.ForgetAsync([note]));

    // ---------- updates, see Builds ----------

    /// <summary>Was this copy installed, so it updates from the published releases instead of from source?</summary>
    public bool CanInstallUpdates => _builds.CanInstall;

    /// <summary>VoiceDash has to quit, so that another version can take its place.</summary>
    public event Action? ExitRequested;

    /// <summary>For the tray menu.</summary>
    public Task<bool> InstallPublishedAsync(bool previous) => _builds.InstallAsync(Ruling.On(new(PolicyAction.UpdateSelf, _who.AtTheScreen)), previous, phrase: null);

    public void Dispose()
    {
        _thinking.Cancel();
        _websites.Stop();
        _jobs.Stop();
        _models.Dispose();
        _wikipedia.Dispose();
        _runningTimer.Stop();
        _clockTimer.Stop();
        FollowUp.Close(keepQuestion: true);
        _microphone?.Dispose();
        _speaker.Dispose();
        _whisper.Dispose();
        _pages.Dispose();
        _database.Dispose();
    }
}
