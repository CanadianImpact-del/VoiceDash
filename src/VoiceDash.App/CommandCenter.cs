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
    private readonly LocalRouter _router;
    private bool _speechMadeRoom;
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _pttTimer, _runningTimer, _resumeTimer, _sendTimer, _questionTimer;
    private string? _pendingSend;
    private string _draft = "";

    private MicState _state = MicState.Listening;
    private string _heardText = "";
    private bool _muted;
    private int _level;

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
        _models = new Models(_services.ClaudeByKey, _services.ClaudeCode, _local, _tokens, _appList, _services.Windows, ui);
        _questions = new Questions(_speaking, _history, Desktop.Gate, _services.Clock, () => Rules, _services.Hello) { StopSkill = () => _skillStarter!.Stop() };
        _questions.YesNoChanged += UpdateMic;
        _questions.ClickNeeded += () => ShowRequested?.Invoke();
        _windows = new WindowWork(_stop, _speaking, _services.Clock);
        _router = new LocalRouter(_local, source: _wikipedia);
        _local.WarmUp = () => _router.WarmUp(Apps);

        var host = new FeatureHost(this);
        var web = new Web(_desktop, _pages, _services.Copied, _windows, _speaking);
        _apps = new Apps(host, _appList, _programs, _desktop, (permit, site) => web.Open(permit, site, null), _windows, _questions, _speaking);
        var pc = new PcControls(_services.Windows, _desktop, _windows, _stop, _speaking);
        var typing = new Typing(_desktop, _windows, _questions, _speaking);
        typing.SecretFound += () => { _heardText = ""; Raise(nameof(StatusText)); };
        _websites = new Websites(_models, _lastRequest, _stop, _speaking, _questions, _features, _desktop);
        _websites.Changed += () => Raise(nameof(RunningNow));
        _jobs = new Jobs(_models, host, _lastRequest, _stop, _speaking, _questions, _features, _desktop);
        Task SearchAsync(Asker by, string words) => _windows.RunAsync(() => web.Search(Ruling.On(new(PolicyAction.OpenWebsite, by)).Permit, words));
        Timers = new Timers(_database, _services.Windows, _services.Clock, _questions, _speaking);
        var git = new GitSource(_services.Commands);
        var facts = new Facts(settings, _history, _services.Clock, git, new GitHubSource(_services.Commands, git), _services.Calendar, _services.Weather, _services.News);
        Notebook = new Notebook(_database, settings, _who, _understanding, _stop, _questions, _speaking);
        Tidy = new TidyNotes(Notebook, _models, _thinking, _stop, _questions, _speaking);
        _notesForModels = new NotesForModels(Notebook, _local, _router, _who, _thinking, _questions, _speaking, _services.Clock);
        Kept = new KeptAnswers(_database, settings, _who, _thinking, _stop, _questions, _speaking, _services.Clock);
        Kept.Turned += ApplySettings;
        _earlier = new EarlierAnswers(Kept, host, _who, _understanding, _unheard, _lastRequest, _stop, _questions, _speaking);

        _claude = new ClaudeTalk(_models, _unheard, _notesForModels, Kept, _lastRequest, _who, _thinking, _stop, _speaking, _services.Clock,
            (action, followUp, words, pressed) => _abilities!.RunAsync(action, CommandSource.Claude, followUp, words, pressed));
        _claude.Ended += () => { if (!_speaker.IsSpeaking) _resumeTimer!.Start(); }; // it may have stopped speaking before the last of the answer came
        _pageQuestions = new PageQuestions(_claude, _models, _desktop, _pages, _windows, _lastRequest, _who, _stop, _speaking);
        _builds = new Builds(host, _models, _claude, _stop, _speaking, _questions, _history, _features, _services.Updates);

        Skills = new SkillList(settings, _appList, _understanding, _history);
        var maker = new SkillMaker(Skills, _models, _who, _thinking, _questions, _speaking);
        var tools = new SkillTools(facts, _notesForModels, pc.Battery, maker, _history, _thinking, _questions, _speaking,
            (action, ruling) => _abilities!.CarryOutAsync(new ToolRequest(action, ModelSpeaks: true, _lastRequest.Asked), ruling));
        _skillRuns = new SkillRuns(tools, Skills, _models, Notebook, _history, _lastRequest, _thinking, _stop, _speaking, _services.Clock);
        _skillRuns.Changed += () => Raise(nameof(RunningNow));
        Brief = new MorningBrief(settings, facts, Notebook, Timers.RemindersOn, Skills, _history, _lastRequest, _who, _services.Clock);
        Brief.PropertyChanged += (_, _) => Raise(nameof(RunningNow));
        _briefReader = new BriefReader(Brief, _services.Windows, _understanding, _thinking, _stop, _questions, _speaking, _services.Clock, () => Idle);
        _skillStarter = new SkillStarter(Skills, _skillRuns, _briefReader, _history, _who, _stop, _questions, _speaking);
        _planner = new Planner(new Schedules(_database), Skills, _skillStarter, _models, Brief, _briefReader, host, _speaking, settings, _services.Clock, () => Idle);

        _abilities = new Abilities(_who.InPhrase, _history, _speaking,
        [
            web, _apps, pc, typing, _websites, _jobs, _builds, new Folders(_desktop, _speaking), new CodeWindow(_features, _desktop, _windows, _questions, _speaking),
            new QuickAnswers(host, settings, _services.Weather, SearchAsync, _tokens, _stop, _speaking), Timers, new MemoryNotes(Notebook, Tidy, host, _understanding, _desktop, _stop, _speaking), _earlier,
            _pageQuestions, new SkillCommands(Skills, _skillStarter, maker, _speaking), _planner, new Rest(this),
        ]);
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
        Handle(text, fromVoice: true, _pendingFollowUp);
    }

    public void HandleTyped(string text) => Handle(text, fromVoice: false);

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

    // ---------- deciding ----------

    /// <param name="followUp">Said right after an answer, without the wake word: only questions and harmless things then.</param>
    private void Handle(string text, bool fromVoice, bool followUp = false)
    {
        try { HandleNow(text, fromVoice, followUp); }
        catch (InputRefusedException refused) { Reply(refused.Message); }
        catch (Exception ex) { _speaking.DidntWork("Understanding a phrase", ex); }
    }

    private void HandleNow(string text, bool fromVoice, bool followUp)
    {
        if (!fromVoice) EndFollowUp(keepQuestion: true); // the words may be the answer to it
        if (_briefReader.Skip(text)) return;
        if (!_questions.AwaitingYesNo && _questions.TryAnswer(text, Parser.WithoutWakeWord(text), fromVoice)) { _answering = fromVoice; return; }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var commands = Parser.ParseAll(text); // "open Edge and search for..." is several, run in order
        bool asked = _questions.AwaitingYesNo || _questions.AwaitingClick;
        if (!asked && Skills.CommandIn(text) is { } trigger) commands = [trigger];
        var command = commands[0];
        // Only when nothing else is waiting for a "no".
        if (_websites.Making && _skillRuns.Current is null && !asked && TextNormalizer.Normalize(text).Contains("stop", StringComparison.Ordinal)
            && (command.Kind == CommandKind.Deny || FollowUp.IsDone(Parser.WithoutWakeWord(text))) && _websites.Stop())
        {
            Log.Add(new LogEntry(Who.You, text.Trim(), spoken: fromVoice));
            Reply("Okay, I stopped making the website.");
            return;
        }
        if (_skillRuns.Current is not null && (command.Kind == CommandKind.Deny || FollowUp.IsDone(Parser.WithoutWakeWord(text))) && _skillStarter.Stop())
        {
            Log.Add(new LogEntry(Who.You, text.Trim(), spoken: fromVoice));
            return;
        }
        if (commands.Count == 1 && command.Kind == CommandKind.None)
        {
            if (!fromVoice && !string.IsNullOrWhiteSpace(text)) Reply("I didn't catch a command there.");
            ResetStateSoon();
            return;
        }

        _answering = fromVoice;
        var said = new LogEntry(Who.You, text.Trim(), spoken: fromVoice);
        Log.Add(said);
        var source = fromVoice ? CommandSource.Voice : CommandSource.Typed;
        _history.Event(source, "command");

        if (_questions.AnswerClosing(command) is var (yes, app))
        {
            _lastRequest.Route("parser", clock.Elapsed, command.Kind.ToString());
            if (yes is not null) _apps.Close(yes, app);
            else Reply("Okay, leaving it open.");
            return;
        }

        // Nothing said can approve what needs a click; "no" may drop it.
        if (_questions.AwaitingClick && command.Kind is CommandKind.Confirm or CommandKind.Deny)
        {
            _lastRequest.Route("parser", clock.Elapsed, command.Kind.ToString());
            if (command.Kind == CommandKind.Confirm) Reply("I need a click for this one. Press Approve on the card in VoiceDash.");
            else _questions.CancelClick("Cancelled"); // whoever asked says so
            return;
        }

        _ = RunSequenceAsync(commands, text, said, source, clock, followUp);
    }

    private static PolicyRules Rules => Policies.Current; // the settings with the organization's policy on top

    /// <summary>Runs the commands of one sentence in order. Each is checked when its turn comes; when one is refused, the rest don't run.</summary>
    private async Task RunSequenceAsync(IReadOnlyList<VoiceCommand> commands, string text, LogEntry said, CommandSource source, System.Diagnostics.Stopwatch clock, bool followUp)
    {
        _who.Aloud = source == CommandSource.Voice;
        _who.FollowUp = followUp; // for this phrase only: it goes away when this method returns
        var stop = _stop.Token;
        var started = _history.Current;
        _lastRequest.PassedOn = false;
        var outcome = "";
        for (int i = 0; i < commands.Count; i++)
        {
            var c = commands[i];
            bool typesNext = i + 1 < commands.Count && commands[i + 1].Kind is CommandKind.TypeText or CommandKind.PressKey;
            var before = typesNext && c.Kind is CommandKind.Launch or CommandKind.FocusApp ? _desktop.Top()?.Hwnd ?? IntPtr.Zero : IntPtr.Zero;
            bool goOn;
            try
            {
                goOn = await _abilities.RunAsync(c, new Phrase(text, source, said, stop));
                // "open Notepad and type hello": Notepad's window takes a moment.
                if (goOn && typesNext && c.Kind == CommandKind.Launch) await Task.Run(() => _desktop.WaitForNewTop(before, TimeSpan.FromSeconds(5)));
            }
            catch (Exception) when (stop.IsCancellationRequested) { goOn = false; }
            catch (Exception ex) { _speaking.DidntWork($"Command {c.Kind}", ex); goOn = false; }
            if (!goOn || stop.IsCancellationRequested) { outcome = " (stopped)"; break; }
        }
        if (!_lastRequest.PassedOn) _lastRequest.Route("parser", clock.Elapsed, string.Join('+', commands.Select(c => c.Kind)) + outcome, started);
    }

    /// <summary>The Approve and Cancel buttons. Only MainWindow's click handlers call this.</summary>
    public Task AnswerApprovalAsync(LogEntry card, bool approve, IntPtr window) => _questions.ClickAsync(card, approve, window);

    // ---------- the local model ----------

    /// <summary>A phrase the parser didn't know: the local model first when it's on, otherwise (or when it passes) Claude.</summary>
    /// <param name="askClaude">What happens without the local model. Returns how it went, for the log.</param>
    /// <param name="again">Asks a model, whatever was answered before.</param>
    private async Task RouteAsync(string phrase, bool forClaude, Func<Task<string>> askClaude, bool again = false)
    {
        var (started, stop) = (_lastRequest.PassOn(), _stop.Token);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        if (!again && await _earlier.GiveAsync(phrase, forClaude, askClaude, clock, started)) return;
        _earlier.LastAsked = (phrase, forClaude);
        var job = _local.Enabled && !forClaude ? _thinking.Begin() : null;

        RouteDecision decision;
        try
        {
            if (job is not null && await _notesForModels.AnswerAsync(phrase, job.Token) is { } known)
            {
                Reply(known);
                _lastRequest.Route("local", clock.Elapsed, "from memory", started);
                return;
            }
            var deciding = _router.DecideAsync(phrase, forClaude, Apps, job?.Token ?? CancellationToken.None, ClaudeReady);
            if (!deciding.IsCompleted) _thinking.Show(local: true);
            decision = await deciding;
        }
        catch (OperationCanceledException) { _lastRequest.Route("local", clock.Elapsed, "cancelled", started); return; }
        finally
        {
            if (job is not null && _thinking.End(job)) { _thinking.Local = false; _thinking.Hide(); }
        }

        if (decision is { Kind: RouteKind.Answer, LookedUp: false, Text: { } said } && _unheard.Repeats(said) && ClaudeReady)
        {
            _unheard.Answered(phrase, said);
            decision = RouteDecision.ToClaude(ClaudeReason.SaidBefore);
        }

        switch (decision.Kind)
        {
            case RouteKind.Tool:
                _unheard.Over();
                _lastRequest.Asked = phrase;
                ToolOutcome outcome;
                try { outcome = await _abilities.RunAsync(decision.Action!, CommandSource.LocalModel, _who.FollowUp, phrase, stop); }
                catch (Exception ex)
                {
                    AppPaths.LogError($"Tool {decision.Action!.Action}", ex);
                    outcome = new ToolOutcome("That didn't work.", IsError: true);
                }
                if ((outcome.Spoken ?? outcome.Result) is { Length: > 0 } say) Reply(say, stop);
                _lastRequest.Route("local", clock.Elapsed, $"{decision.Action!.Action}{(outcome.IsError ? " failed" : decision.NeedsConfirmation ? " (asks first)" : "")}", started);
                break;
            case RouteKind.Answer:
                Reply(decision.Text!);
                if (decision.LookedUp) Show("From the copy of Wikipedia on this PC.");
                _unheard.Answered(phrase, decision.Text!);
                _lastRequest.Route("local", clock.Elapsed, decision.LookedUp ? "looked up" : "answered", started);
                await Kept.KeepAsync(phrase, decision.Text!, "the local model", lasting: true);
                break;
            case RouteKind.Claude when decision.Reason == ClaudeReason.NotReady && !ClaudeReady && _local.State == LocalModelState.Loading:
                Reply("The local model is still loading. Try again in a moment.");
                _lastRequest.Route("local", clock.Elapsed, "still loading", started);
                break;
            default:
                bool told = _unheard.Tell(phrase, decision.Reason);
                var went = await askClaude();
                _unheard.TakeBefore(); // it was for this question only, whatever became of that
                if (told && went == "answered") went = LastRequest.InContext;
                _lastRequest.Route("Claude", clock.Elapsed, $"{went} ({decision.Reason})", started);
                break;
        }
    }

    /// <summary>The Yes/No buttons on the card.</summary>
    public void AnswerConfirmation(bool yes) => Handle(yes ? "yes" : "no", fromVoice: false);

    /// <summary>A question, for whichever model it's meant for.</summary>
    /// <param name="said">All that was said.</param>
    private void Ask(string question, string said) => _stop.Unwaited(CommandParser.IsAboutPage(question)
        ? _pageQuestions.AskAsync(question) // "Hey Claude, summarize this page"
        : RouteAsync(question, Parser.IsForClaude(said), () => _claude.AskAsync(question)));

    /// <summary>"Open whatever I use for music": no app or website goes by that name, but a model may know what was meant.</summary>
    private void Unknown(string name, string said)
    {
        // The local model gets it only as a whole phrase: one part of several would have it redo the others.
        _stop.Unwaited(Parser.ParseAll(said).Count > 1 ? Otherwise() : RouteAsync(Parser.WithoutWakeWord(said), forClaude: false, Otherwise));

        Task<string> Otherwise()
        {
            if (ClaudeReady) return _claude.AskAsync(said);
            Reply($"I couldn't find {name} on your dashboard. You can add it with the Add app button.");
            return Task.FromResult("not found");
        }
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
