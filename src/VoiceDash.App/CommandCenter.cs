using System.Collections.ObjectModel;
using System.Windows.Media;
using System.Windows.Threading;
using VoiceDash.App.Features;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

public enum MicState { NotAccepted, Listening, PushToTalk, AskingClaude, FollowUp, Heard, Thinking, Speaking, Muted, Unavailable }

/// <summary>
/// The app's brain: takes what was heard or typed, decides what it means, acts, and answers out loud and in text.
/// Runs on the UI thread; events from the microphone and speaker are marshalled onto it.
/// </summary>
internal sealed partial class CommandCenter : Observable, IDisposable
{
    private static readonly TimeSpan PushToTalkWindow = TimeSpan.FromSeconds(7);
    private static readonly TimeSpan QuestionWindow = TimeSpan.FromSeconds(8);
    private string _windowPrefix = "";

    private readonly Dispatcher _ui;
    private readonly AppSettings _settings;
    private readonly AppServices _services;
    private readonly IDesktop _desktop;
    private readonly IPrograms _programs;
    private readonly IFeatures _features;
    private readonly ISpeaker _speaker;
    private readonly Speaking _speaking;
    private readonly StopSwitch _stop;
    private readonly WhoAsks _who;
    private readonly Understanding _understanding;
    private readonly Questions _questions;
    private readonly Thinking _thinking = new();
    private readonly UnheardByClaude _unheard;
    private readonly LastRequest _lastRequest;
    private readonly AppList _appList;
    private readonly IMicrophone? _listener;
    private readonly TokenCounter _tokens = new();
    private readonly Models _models;
    internal readonly Database _database; // the tests can keep it busy
    private readonly History _history;
    private readonly PageFetcher _pages;
    private readonly ITranscriber _whisper;
    private readonly ILocalServer _local;
    private readonly IWikipedia _wikipedia;
    private bool _speechMadeRoom;
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _pttTimer, _runningTimer, _resumeTimer, _sendTimer, _questionTimer;
    private string? _pendingSend;
    private string _draft = "";

    private MicState _state = MicState.Listening;
    private string _heardText = "";
    private bool _muted;
    private int _level;

    private static PolicyRules Rules => Policies.Current; // the settings with the organization's policy on top
    private DateTimeOffset Now => _services.Clock.GetLocalNow();
    private CommandParser Parser => _understanding.Parser;

    /// <param name="services">The outside world. The real one when left out.</param>
    public CommandCenter(Dispatcher ui, AppSettings settings, AppServices? services = null)
    {
        _ui = ui;
        _services = services ?? new AppServices();
        (_desktop, _programs, _features, _pages) = (_services.Desktop, _services.Programs, _services.Features, _services.Pages);
        (_whisper, _local, _wikipedia) = (_services.Transcriber, _services.LocalModel, _services.Wikipedia);
        _settings = settings;
        Policies.Refresh(settings);
        _understanding = new Understanding(settings);
        _database = new Database(AppPaths.History, new DatabaseKey(AppPaths.HistoryKey), DatabaseTables.All, DatabaseFault);
        _history = new History(_database, settings.HistoryDays);
        _history.ImportRoutingLog(AppPaths.RoutingLog);
        _lastRequest = new LastRequest(_history);
        _lastRequest.Changed += () => { Raise(nameof(LastHandled)); Raise(nameof(RunningNow)); };
        _unheard = new UnheardByClaude(_services.Clock);
        _speaker = _services.Speaker();
        _speaking = new Speaking(Log, _speaker, settings);
        _speaking.Replied += ResetStateSoon;
        _speaking.Unasked += () => _answering = false;
        _stop = new StopSwitch(_speaking);
        _who = new WhoAsks(_stop);
        Opener = new Opener(_who, _desktop, _speaking);
        _thinking.Shown += () => { State = MicState.Thinking; if (_thinking.Local) Raise(nameof(StatusText)); };
        _thinking.Hidden += () => { if (State == MicState.Thinking) State = Resting; };
        _appList = new AppList(_programs, _speaking);
        _questions = new Questions(_speaking, _history, Desktop.Gate, _services.Clock, () => Rules, _services.Hello) { StopSkill = () => _skillStarter!.Stop() };
        _questions.YesNoChanged += UpdateMic;
        _questions.ClickNeeded += () => ShowRequested?.Invoke();
        _windows = new WindowWork(_stop, _speaking, _services.Clock);
        var router = new LocalRouter(_local, source: _wikipedia);
        _local.WarmUp = () => router.WarmUp(Apps);
        _models = new Models(_services.ClaudeByKey, _services.ClaudeCode, _local, router, _tokens, _appList, _services.Windows, ui);
        Notebook = new Notebook(_database, settings, _who, _understanding, _stop, _questions, _speaking);
        var notes = new NotesForModels(Notebook, _local, router, _who, _thinking, _questions, _speaking, _services.Clock);
        Kept = new KeptAnswers(_database, settings, _who, _thinking, _stop, _questions, _speaking, _services.Clock);
        Kept.Turned += ApplySettings;
        var claude = new ClaudeTalk(_models, _unheard, notes, Kept, _lastRequest, _who, _thinking, _stop, _speaking, _services.Clock,
            (action, followUp, words, pressed) => _abilities!.RunAsync(action, CommandSource.Claude, followUp, words, pressed));
        claude.Ended += () => { if (!_speaker.IsSpeaking) _resumeTimer!.Start(); }; // it may have stopped speaking before the last of the answer came
        var pages = new PageQuestions(claude, _models, _desktop, _pages, _windows, _lastRequest, _who, _stop, _speaking);
        var answering = new Answering(claude, question => pages.AskAsync(question), _models, _understanding, _lastRequest, _stop, _speaking);

        var web = new Web(_desktop, _pages, _services.Copied, _windows, _speaking);
        var apps = new Apps(answering, _appList, _programs, _desktop, (permit, site) => web.Open(permit, site, null), _windows, _questions, _speaking);
        var pc = new PcControls(_services.Windows, _desktop, _windows, _stop, _speaking);
        var typing = new Typing(_desktop, _windows, _questions, _speaking);
        typing.SecretFound += () => { _heardText = ""; Raise(nameof(StatusText)); };
        _websites = new Websites(_models, _lastRequest, _stop, _speaking, _questions, _features, _desktop);
        _websites.Changed += () => Raise(nameof(RunningNow));
        _jobs = new Jobs(_models, _lastRequest, _stop, _speaking, _questions, _features, _desktop, _services.Clock);
        _builds = new Builds(_models, claude, _stop, _speaking, _questions, _history, _features, _services.Updates);
        _builds.Leave += () => ExitRequested?.Invoke();
        Task SearchAsync(Asker by, string words) => _windows.RunAsync(() => web.Search(Ruling.On(new(PolicyAction.OpenWebsite, by)).Permit, words));
        Timers = new Timers(_database, _services.Windows, _services.Clock, _questions, _speaking);
        Tidy = new TidyNotes(Notebook, _models, _thinking, _stop, _questions, _speaking);
        _earlier = new EarlierAnswers(Kept, answering, _who, _understanding, _unheard, _lastRequest, _stop, _questions, _speaking, _services.Clock);
        var show = new ShowAndHide(_speaking);
        show.Show += () => ShowRequested?.Invoke();
        show.Hide += () => HideRequested?.Invoke();

        var git = new GitSource(_services.Commands);
        var facts = new Facts(settings, _history, _services.Clock, git, new GitHubSource(_services.Commands, git), _services.Calendar, _services.Weather, _services.News);
        Skills = new SkillList(settings, _appList, _understanding, _history);
        var maker = new SkillMaker(Skills, _models, _who, _thinking, _questions, _speaking);
        var tools = new SkillTools(facts, notes, pc.Battery, maker, _history, _thinking, _questions, _speaking,
            (action, ruling) => _abilities!.CarryOutAsync(new ToolRequest(action, ModelSpeaks: true, _lastRequest.Asked), ruling));
        _skillRuns = new SkillRuns(tools, Skills, _models, Notebook, _history, _lastRequest, _thinking, _stop, _speaking, _services.Clock);
        _skillRuns.Changed += () => Raise(nameof(RunningNow));
        Brief = new MorningBrief(settings, facts, Notebook, Timers.RemindersOn, Skills, _history, _lastRequest, _who, _services.Clock);
        Brief.PropertyChanged += (_, _) => Raise(nameof(RunningNow));
        _briefReader = new BriefReader(Brief, _services.Windows, _understanding, _thinking, _stop, _questions, _speaking, _services.Clock, () => Idle);
        _skillStarter = new SkillStarter(Skills, _skillRuns, _briefReader, _history, _who, _stop, _questions, _speaking);
        _planner = new Planner(new Schedules(_database), Skills, _skillStarter, _models, Brief, _briefReader, answering, _speaking, settings, _services.Clock, () => Idle);

        _abilities = new Abilities(_who.InPhrase, _history, _speaking,
        [
            answering, pages, _earlier, web, apps, pc, typing, _websites, _jobs, _builds, Timers, _planner, show, new SkillCommands(Skills, _skillStarter, maker, _speaking),
            new Folders(_desktop, _speaking), new CodeWindow(_features, _desktop, _windows, _questions, _speaking),
            new QuickAnswers(settings, _services.Weather, SearchAsync, _tokens, _stop, _speaking, _services.Clock),
            new MemoryNotes(Notebook, Tidy, answering, _understanding, _desktop, _stop, _speaking, _services.Clock),
        ]);
        answering.Chain =
        [
            _earlier,
            new LocalAnswers(_models, notes, Kept, _unheard, _lastRequest, _thinking, _speaking, (action, words, pressed) => _abilities.RunAsync(action, CommandSource.LocalModel, _who.FollowUp, words, pressed)),
            new ClaudeAnswers(_unheard, _lastRequest),
        ];
        _phrases = new Phrases(_understanding, _questions, Skills, _skillStarter, _briefReader, _websites.Stop, apps.Close,
            new Steps(_abilities, _desktop, _history, _lastRequest, _who, _stop, _speaking), _lastRequest, _history, _speaking);
        _phrases.Typed += () => EndFollowUp(keepQuestion: true); // the words may be the answer to it
        _phrases.Answering += spoken => _answering = spoken;
        _phrases.Nothing += ResetStateSoon;
        _wikipedia.Problem += msg => _ui.BeginInvoke(() => Show(msg));
        _local.Problem += msg => _ui.BeginInvoke(() => Show(msg));

        LocalFiles.Notice += msg => _ui.BeginInvoke(() => Show(msg));
        if (settings.LoadNotice is { } notice) Show(notice);
        _speaker.Started += () => _ui.BeginInvoke(OnSpeakingStarted);
        _speaker.Finished += () => _ui.BeginInvoke(OnSpeakingFinished);
        _speaker.Notice += msg => _ui.BeginInvoke(() => Show(msg));

        try
        {
            _listener = _services.Microphone();
            _listener.PhraseStarted += () => _ui.BeginInvoke(OnPhraseStarted);
            _listener.PhraseEnded += wav => _ui.BeginInvoke(() => OnPhraseEnded(wav));
            _listener.Level += l => _ui.BeginInvoke(() => Level = _muted ? 0 : l); // muted: nothing is being heard, so no wave
            _listener.Changed += name => _ui.BeginInvoke(() => MicChanged(name));
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Starting the microphone", ex);
            _mic = null;
            Show(ex.Message + " You can still type commands below.");
        }

        _pttTimer = new DispatcherTimer { Interval = PushToTalkWindow };
        _pttTimer.Tick += (_, _) => PushToTalkTimeUp();
        _runningTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _runningTimer.Tick += (_, _) => { _appList.RefreshRunning(); if (_policy != Policies.Fingerprint()) ApplySettings(); };
        _resumeTimer = new DispatcherTimer { Interval = _services.AfterSpeaking };
        _resumeTimer.Tick += (_, _) => { _resumeTimer.Stop(); ResumeListening(); };
        // What it starts keeps this priority, which is above that of clicks: a click on Stop comes through only when the phrase
        // waits for something, and Stop is checked after each wait. Otherwise it could come in between any two steps.
        _sendTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = _services.SendDelay };
        _sendTimer.Tick += (_, _) => SendPending();
        _questionTimer = new DispatcherTimer { Interval = QuestionWindow };
        _questionTimer.Tick += (_, _) => QuestionTimeUp();
        _previewTimer.Tick += (_, _) => PreviewTick();
        _followTimer.Tick += (_, _) => FollowUpTick();
        _clockTimer.Tick += (_, _) => ClockTick();

        ApplySettings();
        _state = Resting;
        StartListening();
        _programs.Preload();
        _ = StartClockAsync();
    }

    public bool NoticeAccepted => _settings.NoticeAccepted >= Privacy.NoticeVersion;
    private bool _voiceStarted;

    /// <summary>The user has to see and accept what VoiceDash hears, keeps and sends.</summary>
    public event Action? NoticeRequested;

    public void AcceptNotice()
    {
        _settings.NoticeAccepted = Privacy.NoticeVersion;
        _settings.Save();
        if (State == MicState.NotAccepted) State = Resting;
        StartListening();
    }

    /// <summary>Starts the microphone, once, and only when the notice was accepted.</summary>
    private void StartListening()
    {
        if (_listener is null || !NoticeAccepted || _voiceStarted) return;
        _voiceStarted = true;
        _ = StartVoiceAsync();
    }

    public LogLines Log { get; } = [];
    public ObservableCollection<AppTile> Tiles => _appList.Tiles;
    public List<AppEntry> Apps => _appList.All;
    public void AddApp(AppEntry app) => _appList.Add(app);
    public void RemoveApp(AppEntry app) => _appList.Remove(app);

    public event Action? ShowRequested;
    public event Action? HideRequested;

    public IReadOnlyList<string> Voices => _speaker.Voices;
    public bool ClaudeReady => _models.ClaudeReady;
    public bool HotkeyAvailable { get; set; } = true;

    public MicState State
    {
        get => _state;
        private set
        {
            if (!Set(ref _state, value)) return;
            foreach (var name in new[] { nameof(StatusText), nameof(StatusHint), nameof(StatusBrush),
                         nameof(IsMutedState), nameof(SystemStatus), nameof(RunningNow) })
                Raise(name);
        }
    }

    // ---------- readouts for the dashboard ----------

    public bool IsMutedState => State is MicState.Muted or MicState.Unavailable or MicState.NotAccepted;
    public string SystemStatus => State switch
    {
        MicState.Muted or MicState.NotAccepted => "Microphone off",
        MicState.Unavailable => "No microphone",
        _ => ClaudeReady ? "Ready" : "Ready, without Claude",
    };

    public string AiModelText => !Rules.Claude ? "Off" : !_models.ClaudeConfigured ? "Not set up" : _models.ViaClaudeCode ? "Claude · Code" : "Claude · API";
    public string AiModelState => ClaudeReady ? "Connected" : "Offline";
    public string LocalModelText => _local.State.ToString();
    public string LocalModelDetail => _local.State switch
    {
        LocalModelState.Off => Rules.LocalModel ? "Loads when needed" : "Turned off",
        LocalModelState.Loading => "Claude answers meanwhile",
        LocalModelState.Ready => "Answers first",
        _ => "Check Settings",
    };
    public string SpeechText => !_whisper.Ready ? "Loading" : _whisper.AccurateReady ? (_whisper.OnGpu ? "Whisper · GPU" : "Whisper · CPU") : "Whisper · fast";
    public string VoiceText => !_settings.SpeakReplies ? "Muted" : _settings.Voice is { } v ? (v.IndexOf(" (") is > 0 and var cut ? v[..cut] : v) : "Default";
    public string WakeWordText => Rules.WakeWord ? Wording.Capitalize(_settings.WakeWord) : "Off";
    public int AppCount => Apps.Count;
    public int RunningCount => Tiles.Count(t => t.IsRunning);
    public string RunningFor
    {
        get
        {
            var up = DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime;
            return up.TotalDays >= 1 ? $"{(int)up.TotalDays}d {up.Hours}h" : up.TotalHours >= 1 ? $"{(int)up.TotalHours}h {up.Minutes}m" : $"{up.Minutes}m";
        }
    }

    /// <summary>Claude tokens VoiceDash has used, and all Claude Code sessions on the PC (null until counted).</summary>
    public TokenTotals OwnTokens => _tokens.Own;
    public TokenTotals? AllSessionTokens => _tokens.AllSessions;

    /// <summary>Raised every few seconds so the readouts stay current.</summary>
    public void RefreshReadouts()
    {
        _ = _tokens.ScanAsync();
        foreach (var name in new[] { nameof(AiModelText), nameof(AiModelState), nameof(SpeechText), nameof(VoiceText), nameof(WakeWordText),
                     nameof(AppCount), nameof(RunningCount), nameof(RunningFor), nameof(SystemStatus), nameof(SpeakReplies), nameof(WakeWordOn) })
            Raise(name);
    }

    /// <summary>Speak replies out loud (the bottom bar's switch).</summary>
    public bool SpeakReplies
    {
        get => _settings.SpeakReplies;
        set { if (_settings.SpeakReplies == value) return; _settings.SpeakReplies = value; _settings.Save(); ApplySettings(); RefreshReadouts(); }
    }

    /// <summary>Listen for the wake word (the bottom bar's switch).</summary>
    public bool WakeWordOn
    {
        get => Rules.WakeWord;
        set { if (Rules.WakeWord == value) return; _settings.WakeWordEnabled = value; _settings.Save(); ApplySettings(); RefreshReadouts(); }
    }

    /// <summary>Emergency stop: stops talking at once and turns the microphone off. Unmute to resume.</summary>
    public void EmergencyStop()
    {
        _stop.Press(); // first, so that it counts whatever goes wrong below
        _answering = false;
        _questions.Drop();
        _questions.DropClosing("Stopped");
        EndFollowUp();
        _speaker.StopAll();
        _sendTimer.Stop(); // words that are on screen for a moment before they count
        _pendingSend = null;
        Draft = "";
        _skillRuns.Current?.Stop.Cancel(); // also one that runs by itself
        _websites.Stop();
        _thinking.Cancel(); // an answer that's still coming, and what it would do
        _questions.CancelClick("Stopped");
        if (!_muted) ToggleMute();
        Reply("Stopped. The microphone is off. Press Resume or the mic button to turn it back on.", speak: false);
    }

    public int Level { get => _level; private set => Set(ref _level, value); }

    /// <summary>What the user is saying right now, shown live in the command box. Empty when they aren't talking.</summary>
    public string Draft { get => _draft; private set => Set(ref _draft, value); }
    public bool Muted => _muted;

    public string StatusText => State switch
    {
        MicState.Listening => Rules.WakeWord ? $"Listening for “{Wording.Capitalize(_settings.WakeWord)}”" : "Waiting for the hotkey",
        MicState.PushToTalk => "Listening… say a command",
        MicState.AskingClaude => _windowPrefix.StartsWith("Hey Claude") ? "Listening for your question" : "Go ahead, I'm listening",
        MicState.FollowUp => _questions.Open is null ? $"Anything else? {FollowUpSeconds}" : $"I'm listening for your answer. {FollowUpSeconds}",
        MicState.Heard => $"Heard: “{_heardText}”",
        MicState.Thinking => _thinking.Local ? "Thinking…" : "Asking Claude…",
        MicState.Speaking => "Speaking",
        MicState.Muted or MicState.NotAccepted => "Mic off",
        _ => "Microphone unavailable",
    };

    public string StatusHint => State switch
    {
        MicState.Listening => HotkeyAvailable ? "Or press Ctrl + Alt + Space and talk" : "Say the wake word, or type",
        MicState.PushToTalk => "No wake word needed for the next few seconds",
        MicState.AskingClaude => "Say it, then pause",
        MicState.FollowUp => _questions.Open is null ? "Ask a follow-up without the wake word, or say “stop”" : "No wake word needed",
        MicState.Speaking => "Mic paused so it doesn’t hear itself",
        MicState.Thinking => "The reply will be spoken as it arrives",
        MicState.NotAccepted => "Press the mic button to turn it on",
        MicState.Muted => "Unmute to use your voice; typing still works",
        MicState.Unavailable => "Type commands instead",
        _ => "",
    };

    public Brush StatusBrush => (Brush)System.Windows.Application.Current.Resources[State switch
    {
        MicState.Muted or MicState.Unavailable or MicState.NotAccepted => "DimGreenBrush",
        MicState.Heard => "PaleGreenBrush",
        _ => "NeonBrush",
    }];

    // ---------- setup ----------

    public void ApplySettings()
    {
        _policy = Policies.Fingerprint();
        Policies.Refresh(_settings);
        _understanding.ApplySettings();
        _speaking.ApplySettings();
        var key = KeyStore.Load();
        Privacy.KnowOwnKey(key);
        TidyLogs();
        _history.Trim(Rules.HistoryDays, Now);
        Kept.ApplySettings();
        _pages.AllowPrivate = Rules.PrivatePages;
        _models.ApplySettings(_settings, key);
        _wikipedia.Configure(Rules.LocalModel && _settings.LookUpEnabled, _settings.KiwixServePath, _settings.WikipediaPath, _settings.LocalModelIdleMinutes);
        _ = ShareGraphicsMemoryAsync();
        _appList.Load();
        _runningTimer.Start();
        UpdateMic();
        Raise(nameof(StatusText));
        Raise(nameof(StatusHint));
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
        if (ex is DatabaseLockedException)
            _ui.BeginInvoke(() => Show(DatabaseLockedText + " You can start a new one in Settings, under Privacy."));
    }

    public const string DatabaseLockedText =
        "I can't open my encrypted history: its key is missing or belongs to another Windows account, or the file is damaged. " +
        "The files are untouched and I'm not keeping any history. Everything else works.";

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
        _thinking.Cancel();
        _websites.Stop();
        _models.EndConversation();
        bool files = Privacy.DeleteFiles() & await Task.Run(() => Privacy.Delete(Notebook.Folder.Own()));
        _ = Notebook.RefreshAsync();
        _ = Kept.RefreshAsync();
        Kept.Last = null;
        _earlier.LastAsked = null;
        _unheard.Forget();
        Brief.Forget();
        _briefReader.DontOffer();
        Log.Clear();
        _heardText = "";
        bool history = _database.Locked ? await _database.StartFreshAsync() && Privacy.DeleteSetAside() : await _history.ClearAsync();
        return files && history;
    }

    // ---------- input ----------

    // Everything said near the mic is transcribed by Whisper; a phrase counts when it starts with the wake word
    // (or "hey Claude"), or when VoiceDash is expecting words: after the wake word on its own, after the
    // push-to-talk hotkey, or while waiting for a yes or no.
    private bool InWindow => _windowPrefix.Length > 0;
    private bool _pushToTalk;
    private bool _previewing;
    private bool Expecting => _pushToTalk || InWindow || _questions.AwaitingYesNo || FollowUpOpen;

    private Heard Route(string raw) =>
        Hearing.Route(raw, new HearingState(_settings.WakeWord, Rules.WakeWord, _questions.AwaitingYesNo, _pushToTalk, _windowPrefix, FollowUpOpen, FollowUpOpen && _questions.Open is not null), Parser);

    private bool Wanted => Listening.ShouldTranscribe(NoticeAccepted, _muted, Rules.WakeWord, Expecting);

    /// <summary>Is sound from the microphone being used right now? For the sign on screen and the tray icon.</summary>
    public bool MicLive { get => _micLive; private set => Set(ref _micLive, value); }
    private bool _micLive;
    private string? _mic = ""; // where sound comes from: null when there's no microphone, and empty until that's known
    private bool MicWorks => _mic is { Length: > 0 };

    /// <summary>What the screen says when nothing else is going on. Whatever ends goes back to this, so it's never a guess.</summary>
    private MicState Resting => !NoticeAccepted && _listener is not null ? MicState.NotAccepted
        : _muted ? MicState.Muted : _speaker.IsSpeaking ? MicState.Speaking : _mic is null ? MicState.Unavailable : MicState.Listening;

    /// <summary>Sound comes from this microphone from now on, or from none. The listener itself goes on looking for one.</summary>
    private void MicChanged(string? name)
    {
        var before = _mic;
        SetMic(name);
        if (name is null)
            Show((before is "" ? "I can't find a microphone. " : "The microphone stopped working. ") +
                "Check that it's plugged in. I'll notice when it works, and you can type meanwhile.");
        else if (before is not "" && before != name) Show($"The microphone is “{name}” now.");
        if (name is not null) CheckMicLevel(null);
    }

    private void SetMic(string? name)
    {
        _mic = name;
        if (name is null) StopExpecting();
        else ClearDraft(); // the rest of what was being said isn't coming
        UpdateMic();
        if (State is MicState.Listening or MicState.Unavailable) State = Resting;
    }

    /// <summary>Nothing can be heard from now on, so nothing waits for words any more.</summary>
    private void StopExpecting()
    {
        EndQuestion(clearDraft: true);
        EndPushToTalk();
        EndFollowUp(keepQuestion: true); // it can still be answered by typing
        _previewTimer.Stop();
        ClearDraft();
        Level = 0; // the wave goes flat
    }

    private void ClearDraft() { if (_pendingSend is null) Draft = InWindow ? _windowPrefix + "…" : ""; }

    /// <summary>
    /// Drops all sound while muted, while VoiceDash talks, and, with the wake word off, while it isn't expecting anything.
    /// Called whenever one of those changes.
    /// </summary>
    private void UpdateMic()
    {
        bool on = Wanted && !_speaker.IsSpeaking;
        if (_listener is not null && _listener.Paused == on) _listener.Paused = !on;
        MicLive = on && MicWorks;
    }

    // Without hints while waiting for yes or no: a list of answers in the hint makes Whisper "hear" them in silence.
    private string PromptNow() => _questions.AwaitingYesNo ? "" : WhisperPrompt();

    private string WhisperPrompt() =>
        $"{_understanding.Name}open Notepad. {_understanding.Name}what's the weather in Toronto? Hey Claude, what time is it? " +
        "Apps: " + string.Join(", ", Apps.Select(a => a.Name)) + ".";

    private void OnPhraseStarted()
    {
        if (!Wanted) return;
        if (Expecting && _pendingSend is null) Draft = (InWindow ? _windowPrefix : "") + "…";
        if (_whisper.OnGpu) _previewTimer.Start(); // on the processor alone, previews would slow down the final words
    }

    /// <summary>While someone talks, shows a quick guess at the words, if they're for VoiceDash.</summary>
    private async void PreviewTick()
    {
        if (_listener is null || !_listener.InSpeech) { _previewTimer.Stop(); return; }
        if (_previewing || !Wanted || _pendingSend is not null || _listener.CurrentPhrase() is not { } wav) return;
        _previewing = true;
        string? raw = null;
        try { raw = await Task.Run(() => _whisper.PreviewAsync(wav, PromptNow(), CancellationToken.None)); }
        catch (Exception ex) { AppPaths.LogError("Previewing speech", ex); } // native code
        finally { _previewing = false; }

        if (raw is null || _muted || _pendingSend is not null || !_listener.InSpeech) return;
        var routed = Route(raw);
        if (routed.FollowUp && _questions.Open is not null && _questions.AnswerTo(Parser.WithoutWakeWord(raw)) is null) return;
        if ((routed.Send ?? routed.Window) is { } shown) Draft = shown.TrimEnd('.', ' ') + "…";
    }

    private async void OnPhraseEnded(byte[] wav)
    {
        _previewTimer.Stop();
        if (!Wanted) return; // with the wake word off, what's said by the way isn't even turned into words
        var stop = _stop.Token;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        string? raw = null;
        _deciding++;
        try { raw = await Task.Run(() => _whisper.TranscribeAsync(wav, PromptNow(), CancellationToken.None)); }
        catch (Exception ex) { AppPaths.LogError("Transcribing speech", ex); } // native code
        finally { _deciding--; }
        var routed = raw is null ? default : Route(raw);
        // Words that aren't an answer to the question asked are nobody's business.
        if (routed.FollowUp && _questions.Open is not null && _questions.AnswerTo(Parser.WithoutWakeWord(raw!)) is null)
            routed = new Heard(null, null, Judged: FollowUp.Judge(raw!, Parser) == FollowUpKind.Close ? FollowUpKind.Close : FollowUpKind.Ignore);

        // Speech that wasn't for VoiceDash isn't written down anywhere.
        string Words(string said) => Rules.LogHeardWords ? $"\"{Parser.ForLog(said)}\"" : "for VoiceDash";
        VoiceLog.Write(routed.Send is { } s ? $"heard  {clock.ElapsedMilliseconds,5} ms  {Words(s)}"
            : routed.Window is { } w ? $"heard  {clock.ElapsedMilliseconds,5} ms  {Words(w.TrimEnd(',', ' '))} (listening)"
            : $"ignored {clock.ElapsedMilliseconds,4} ms  {(raw is null ? "no words" : "not addressed to me")}");

        if (_muted || stop.IsCancellationRequested) { Draft = ""; return; }
        if (raw is not null && !Transcript.IsPhantom(raw)) CheckMicLevel(wav);
        if (routed.Window is { } prefix) { StartListeningWindow(prefix); return; }
        if (routed.Send is { } text)
        {
            EndQuestion(clearDraft: false);
            EndPushToTalk(keepState: true);
            SendHeard(text, routed.FollowUp);
            return;
        }
        if (FollowUpOpen) NotAFollowUp(routed.Judged);
        ClearDraft();
    }

    /// <summary>
    /// The wake word or "hey Claude" on its own: the next few seconds of speech are the command or question,
    /// shown after the prefix ("Hey Claude, …").
    /// </summary>
    private void StartListeningWindow(string prefix)
    {
        if (_listener is null) return;
        if (_speaker.IsSpeaking) _speaker.StopAll();
        EndFollowUp();
        _windowPrefix = prefix;
        UpdateMic();
        Draft = prefix + "…";
        State = MicState.AskingClaude;
        _questionTimer.Stop();
        _questionTimer.Start();
    }

    private void QuestionTimeUp()
    {
        if (_listener?.InSpeech == true) return; // still talking: the window stays open until they finish
        EndQuestion(clearDraft: true);
    }

    private void EndQuestion(bool clearDraft)
    {
        _questionTimer.Stop();
        if (!InWindow) return;
        _windowPrefix = "";
        UpdateMic();
        if (clearDraft && _pendingSend is null) Draft = "";
        if (State == MicState.AskingClaude) State = Resting;
    }

    private async Task StartVoiceAsync()
    {
        try
        {
            bool downloaded = await Task.Run(() => _whisper.InitializeAsync(
                () => _ui.BeginInvoke(() => Show("Downloading the speech model (about 150 MB, one time). Voice commands start when it's ready; typing works now.")),
                CancellationToken.None));
            if (downloaded) { _history.Job(null, JobKind.Download, ok: true); Show("Speech model ready."); }
            await _listener!.StartAsync();
            _ = Task.Run(() => _whisper.PreviewAsync(SpeechSegmenter.ToWav(new short[24000]), "", CancellationToken.None)); // warm up
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Starting voice", ex);
            SetMic(null);
            Show("I couldn't start listening. Check your internet connection (the speech models download once), then restart VoiceDash. Typing still works.");
            return;
        }
        if (Rules.LocalModel) _speechMadeRoom = true; // loaded if the local model is turned off later
        else await LoadAccurateSpeechAsync();
    }

    /// <summary>The local model and the accurate speech model don't both fit on a small graphics card, so only one is loaded.</summary>
    private async Task ShareGraphicsMemoryAsync()
    {
        if (!_whisper.Ready || Rules.LocalModel == _speechMadeRoom) return;
        _speechMadeRoom = Rules.LocalModel;
        if (!Rules.LocalModel) { await LoadAccurateSpeechAsync(); return; }
        try { await Task.Run(_whisper.UnloadAccurateAsync); }
        catch (Exception ex) { AppPaths.LogError("Unloading the accurate speech model", ex); }
    }

    private Task _accurateSpeech = Task.CompletedTask;

    private Task LoadAccurateSpeechAsync() => _accurateSpeech = LoadAccurateSpeechAfterAsync(_accurateSpeech);

    private async Task LoadAccurateSpeechAfterAsync(Task earlier)
    {
        await earlier; // never two loads at once
        if (Rules.LocalModel || _whisper.AccurateReady) return;
        try
        {
            bool downloaded = await Task.Run(() => _whisper.LoadAccurateAsync(
                () => _ui.BeginInvoke(() => Show("Downloading the more accurate speech model (about 515 MB, one time). Voice works meanwhile with the quicker one.")),
                CancellationToken.None));
            if (Rules.LocalModel) { await Task.Run(_whisper.UnloadAccurateAsync); return; } // turned on while this was loading
            if (_whisper.AccurateReady)
                await Task.Run(() => _whisper.TranscribeAsync(SpeechSegmenter.ToWav(new short[24000]), "", CancellationToken.None)); // warm up
            if (downloaded) { _history.Job(null, JobKind.Download, ok: true); Show("The more accurate speech model is ready."); }
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Loading the accurate speech model", ex);
            Show("I couldn't load the more accurate speech model, so I'm using the quicker one. Restart VoiceDash to try again.");
        }
    }

    private bool _pendingFollowUp;

    private void SendHeard(string text, bool followUp)
    {
        EndFollowUp(keepQuestion: true); // it was opened for these words
        _heardText = text;
        if (State != MicState.Speaking) State = MicState.Heard;

        // Show the final words for a moment, then send them as if typed and sent.
        SendPending();
        Draft = text;
        _pendingSend = text;
        _pendingFollowUp = followUp;
        _sendTimer.Start();
    }

    private void SendPending()
    {
        _sendTimer.Stop();
        if (_pendingSend is not { } text) return;
        _pendingSend = null;
        Draft = "";
        _phrases.Handle(text, fromVoice: true, _pendingFollowUp);
    }

    public void HandleTyped(string text) => _phrases.Handle(text, fromVoice: false);

    /// <summary>The Yes/No buttons on the card.</summary>
    public void AnswerConfirmation(bool yes) => HandleTyped(yes ? "yes" : "no");

    /// <summary>The Approve and Cancel buttons. Only MainWindow's click handlers call this.</summary>
    public Task AnswerApprovalAsync(LogEntry card, bool approve, IntPtr window) => _questions.ClickAsync(card, approve, window);

    public void PushToTalk()
    {
        if (!NoticeAccepted && _listener is not null) { NoticeRequested?.Invoke(); return; }
        if (_speaker.IsSpeaking) _speaker.StopAll(); // pressing the hotkey interrupts the voice
        if (_mic is null) { Reply("I can't listen at the moment, but you can type."); return; }
        if (_muted) ToggleMute();
        EndFollowUp();
        _pushToTalk = true;
        UpdateMic();
        State = MicState.PushToTalk;
        _pttTimer.Stop();
        _pttTimer.Start();
    }

    private void PushToTalkTimeUp()
    {
        if (_listener?.InSpeech == true) return; // still talking
        EndPushToTalk();
    }

    private void EndPushToTalk(bool keepState = false)
    {
        _pttTimer.Stop();
        if (!_pushToTalk) return;
        _pushToTalk = false;
        UpdateMic();
        if (!keepState && State == MicState.PushToTalk) State = Resting;
    }

    public void ToggleMute()
    {
        if (!NoticeAccepted && _listener is not null) { NoticeRequested?.Invoke(); return; }
        _muted = !_muted;
        UpdateMic();
        if (_muted)
        {
            StopExpecting();
            _questions.Drop();
        }
        State = Resting;
        Raise(nameof(Muted));
    }

    // ---------- updates, see Builds ----------

    /// <summary>Was this copy installed, so it updates from the published releases instead of from source?</summary>
    public bool CanInstallUpdates => _builds.CanInstall;

    /// <summary>VoiceDash has to quit, so that another version can take its place.</summary>
    public event Action? ExitRequested;

    /// <summary>For the tray menu.</summary>
    public Task<bool> InstallPublishedAsync(bool previous) => _builds.InstallAsync(Ruling.On(new(PolicyAction.UpdateSelf, _who.AtTheScreen)), previous, phrase: null);

    // ---------- replies & state ----------

    private void Reply(string text, bool speak = true) => _speaking.Reply(text, speak);
    private void Reply(string text, CancellationToken stop) => _speaking.Reply(text, stop);
    private void Show(string text) => _speaking.Show(text);

    private void ResetStateSoon()
    {
        if (State == MicState.Heard && !_speaker.IsSpeaking) State = Resting;
    }

    private void OnSpeakingStarted()
    {
        _resumeTimer.Stop();
        PauseFollowUp();
        if (_listener is not null) _listener.Paused = true;
        MicLive = false;
        if (State != MicState.Thinking) State = MicState.Speaking;
    }

    private void OnSpeakingFinished() { _briefReader.Silent(); _resumeTimer.Start(); } // a short gap so the tail of our own voice isn't heard

    private void ResumeListening()
    {
        if (_speaker.IsSpeaking) return;
        UpdateMic();
        if (State is MicState.Speaking or MicState.Heard) State = Resting;
        OpenFollowUp();
    }

    public async void TestVoice() => await _speaking.TryAsync();

    /// <summary>For the page that compares voices.</summary>
    public ISpeaker Speaker => _speaker;

    /// <summary>The voice the user picked there.</summary>
    public void ChooseVoice(string voice)
    {
        _speaking.Choose(voice);
        RefreshReadouts();
    }

    /// <summary>Applies only the voice settings (used by Test voice before saving).</summary>
    public void ApplyVoice() => _speaking.ApplySettings();

    public void Dispose()
    {
        _thinking.Cancel();
        _websites.Stop();
        _jobs.Stop();
        _models.Dispose();
        _wikipedia.Dispose();
        _runningTimer.Stop();
        _clockTimer.Stop();
        _followTimer.Stop();
        _listener?.Dispose();
        _speaker.Dispose();
        _whisper.Dispose();
        _pages.Dispose();
        _database.Dispose();
    }
}
