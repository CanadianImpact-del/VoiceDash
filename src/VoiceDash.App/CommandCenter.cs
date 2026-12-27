using System.Collections.ObjectModel;
using System.Net.Http;
using System.Windows.Media;
using System.Windows.Threading;
using Anthropic.Exceptions;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

public enum MicState { NotAccepted, Listening, PushToTalk, AskingClaude, FollowUp, Heard, Thinking, Speaking, Muted, Unavailable }

/// <summary>
/// The app's brain: takes what was heard or typed, decides what it means, acts, and answers out loud and in text.
/// Runs on the UI thread; events from the microphone and speaker are marshalled onto it.
/// </summary>
public sealed partial class CommandCenter : Observable, IDisposable
{
    private static readonly TimeSpan ConfirmTimeout = TimeSpan.FromSeconds(15);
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
    private readonly IMicrophone? _listener;
    private readonly IClaude _claude, _claudeCode;
    private readonly TokenCounter _tokens = new();
    private readonly Database _database;
    private readonly History _history;
    private readonly PageFetcher _pages;
    private long _event; // the history's number for what's being handled
    private bool ViaClaudeCode => !Rules.ClaudeOnlyByApiKey;
    private bool ClaudeConfigured => ViaClaudeCode ? _claudeCode.IsConfigured : _claude.IsConfigured;
    private readonly ITranscriber _whisper;
    private readonly ILocalServer _local;
    private readonly IWikipedia _wikipedia;
    private readonly GuardedKeyboard _keyboard;
    private readonly LocalRouter _router;
    private bool _askingLocal, _speechMadeRoom;
    private readonly AppConfigStore _store = new(AppPaths.Apps);
    private readonly ConfirmationGate _gate = new(ConfirmTimeout);
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _pttTimer, _confirmTimer, _runningTimer, _resumeTimer, _sendTimer, _questionTimer;
    private string? _pendingSend;
    private string _draft = "";

    private CommandParser _parser;
    private AppMatcher _matcher = new([]);
    private LogEntry? _confirmCard;
    private CancellationTokenSource? _claudeCts;
    private MicState _state = MicState.Listening;
    private string _heardText = "";
    private bool _muted;
    private int _level;

    private DateTimeOffset Now => _services.Clock.GetLocalNow();

    /// <param name="services">The outside world. The real one when left out.</param>
    public CommandCenter(Dispatcher ui, AppSettings settings, AppServices? services = null)
    {
        _ui = ui;
        _services = services ?? new AppServices();
        (_desktop, _programs, _features, _pages) = (_services.Desktop, _services.Programs, _services.Features, _services.Pages);
        (_claude, _claudeCode, _whisper, _local, _wikipedia) =
            (_services.ClaudeByKey, _services.ClaudeCode, _services.Transcriber, _services.LocalModel, _services.Wikipedia);
        _settings = settings;
        Policies.Refresh(settings);
        _parser = new CommandParser(settings.WakeWord);
        _database = new Database(AppPaths.History, new DatabaseKey(AppPaths.HistoryKey), DatabaseFault);
        _history = new History(_database, settings.HistoryDays);
        _history.ImportRoutingLog(AppPaths.RoutingLog);
        _alarms = new Alarms(_database);
        _conversations = new Conversations(_database);
        _schedules = new Schedules(_database);
        _memory = new Memory(_database, new MemoryFolder(MemoryPath));
        _git = new GitSource(_services.Commands);
        _gitHub = new GitHubSource(_services.Commands, _git);
        _calendar = new CalendarSource(_services.Calendar);
        _keyboard = new GuardedKeyboard(_desktop.Keyboard, () => Rules.Profile);
        _router = new LocalRouter(_local, source: _wikipedia);
        _local.WarmUp = () => _router.WarmUp(Apps);
        _wikipedia.Problem += msg => _ui.BeginInvoke(() => Log.Add(new LogEntry(Who.VoiceDash, msg, spoken: false)));
        _local.Problem += msg => _ui.BeginInvoke(() => Log.Add(new LogEntry(Who.VoiceDash, msg, spoken: false)));

        LocalFiles.Notice += msg => _ui.BeginInvoke(() => Log.Add(new LogEntry(Who.VoiceDash, msg, spoken: false)));
        if (settings.LoadNotice is { } notice) Log.Add(new LogEntry(Who.VoiceDash, notice, spoken: false));
        _speaker = _services.Speaker();
        _speaker.Started += () => _ui.BeginInvoke(OnSpeakingStarted);
        _speaker.Finished += () => _ui.BeginInvoke(OnSpeakingFinished);
        _speaker.Notice += msg => _ui.BeginInvoke(() => Log.Add(new LogEntry(Who.VoiceDash, msg, spoken: false)));

        try
        {
            _listener = _services.Microphone();
            _listener.PhraseStarted += () => _ui.BeginInvoke(OnPhraseStarted);
            _listener.PhraseEnded += wav => _ui.BeginInvoke(() => OnPhraseEnded(wav));
            _listener.Level += l => _ui.BeginInvoke(() => Level = _muted ? 0 : l); // muted: nothing is being heard, so no wave
            _listener.Failed += msg => _ui.BeginInvoke(() => { State = MicState.Unavailable; Reply(msg, speak: false); });
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Starting the microphone", ex);
            _state = MicState.Unavailable;
            Log.Add(new LogEntry(Who.VoiceDash, ex.Message + " You can still type commands below.", spoken: false));
        }

        _pttTimer = new DispatcherTimer { Interval = PushToTalkWindow };
        _pttTimer.Tick += (_, _) => PushToTalkTimeUp();
        _confirmTimer = new DispatcherTimer { Interval = ConfirmTimeout + TimeSpan.FromMilliseconds(200) };
        _confirmTimer.Tick += (_, _) => ExpireConfirmation();
        _runningTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _runningTimer.Tick += (_, _) => { RefreshRunning(); if (_policy != Policies.Fingerprint()) ApplySettings(); };
        _resumeTimer = new DispatcherTimer { Interval = _services.AfterSpeaking };
        _resumeTimer.Tick += (_, _) => { _resumeTimer.Stop(); ResumeListening(); };
        _sendTimer = new DispatcherTimer { Interval = _services.SendDelay };
        _sendTimer.Tick += (_, _) => SendPending();
        _questionTimer = new DispatcherTimer { Interval = QuestionWindow };
        _questionTimer.Tick += (_, _) => QuestionTimeUp();
        _previewTimer.Tick += (_, _) => PreviewTick();
        _followTimer.Tick += (_, _) => FollowUpTick();
        _clockTimer.Tick += (_, _) => ClockTick();

        ApplySettings();
        if (_listener is not null && !NoticeAccepted) _state = MicState.NotAccepted;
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
        if (State == MicState.NotAccepted) State = _muted ? MicState.Muted : MicState.Listening;
        StartListening();
    }

    /// <summary>Starts the microphone, once, and only when the notice was accepted.</summary>
    private void StartListening()
    {
        if (_listener is null || !NoticeAccepted || _voiceStarted) return;
        _voiceStarted = true;
        _ = StartVoiceAsync();
    }

    public ObservableCollection<LogEntry> Log { get; } = [];
    public ObservableCollection<AppTile> Tiles { get; } = [];
    public List<AppEntry> Apps { get; private set; } = [];

    public event Action? ShowRequested;
    public event Action? HideRequested;

    public IReadOnlyList<string> Voices => _speaker.Voices;
    public bool ClaudeReady => Rules.Claude && ClaudeConfigured;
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

    public string AiModelText => !Rules.Claude ? "Off" : !ClaudeConfigured ? "Not set up" : ViaClaudeCode ? "Claude · Code" : "Claude · API";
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
    public string WakeWordText => Rules.WakeWord ? Capitalize(_settings.WakeWord) : "Off";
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
        _answering = false;
        DropQuestion(_question);
        EndFollowUp();
        _speaker.StopAll();
        StopSkill();
        StopWebsite();
        _sequence++; // steps still to come don't run
        CancelApproval("Stopped");
        if (!_muted) ToggleMute();
        Reply("Stopped. The microphone is off. Press Resume or the mic button to turn it back on.", speak: false);
    }

    public int Level { get => _level; private set => Set(ref _level, value); }

    /// <summary>What the user is saying right now, shown live in the command box. Empty when they aren't talking.</summary>
    public string Draft { get => _draft; private set => Set(ref _draft, value); }
    public bool Muted => _muted;

    public string StatusText => State switch
    {
        MicState.Listening => Rules.WakeWord ? $"Listening for “{Capitalize(_settings.WakeWord)}”" : "Waiting for the hotkey",
        MicState.PushToTalk => "Listening… say a command",
        MicState.AskingClaude => _windowPrefix.StartsWith("Hey Claude") ? "Listening for your question" : "Go ahead, I'm listening",
        MicState.FollowUp => _question is null ? $"Anything else? {FollowUpSeconds}" : $"I'm listening for your answer. {FollowUpSeconds}",
        MicState.Heard => $"Heard: “{_heardText}”",
        MicState.Thinking => _askingLocal ? "Thinking…" : "Asking Claude…",
        MicState.Speaking => "Speaking",
        MicState.Muted or MicState.NotAccepted => "Mic off",
        _ => "Microphone unavailable",
    };

    public string StatusHint => State switch
    {
        MicState.Listening => HotkeyAvailable ? "Or press Ctrl + Alt + Space and talk" : "Say the wake word, or type",
        MicState.PushToTalk => "No wake word needed for the next few seconds",
        MicState.AskingClaude => "Say it, then pause",
        MicState.FollowUp => _question is null ? "Ask a follow-up without the wake word, or say “stop”" : "No wake word needed",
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
        _parser = new CommandParser(_settings.WakeWord);
        _speaker.Enabled = _settings.SpeakReplies;
        _speaker.SetPronunciations(ClearSpeech.ReadPronunciations(_settings.Pronunciations));
        _speaker.Configure(_settings.Voice, _settings.Rate, _settings.Volume);
        var key = KeyStore.Load();
        Privacy.KnowOwnKey(key);
        TidyLogs();
        _history.Trim(Rules.HistoryDays, Now);
        _ = _conversations.TrimAsync(_settings.ConversationDays, Now);
        Raise(nameof(ConversationsOn));
        Raise(nameof(MaySaveConversations));
        _pages.AllowPrivate = Rules.PrivatePages;
        _claude.Configure(Rules.Claude ? key : null);
        _claudeCode.Configure(null);
        _wikipedia.Configure(Rules.LocalModel && _settings.LookUpEnabled, _settings.KiwixServePath, _settings.WikipediaPath, _settings.LocalModelIdleMinutes);
        _local.Configure(Rules.LocalModel, _settings.LlamaServerPath, _settings.LocalModelPath, _settings.LocalModelIdleMinutes);
        _ = ShareGraphicsMemoryAsync();
        LoadApps();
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
            _ui.BeginInvoke(() => Log.Add(new LogEntry(Who.VoiceDash, DatabaseLockedText + " You can start a new one in Settings, under Privacy.", spoken: false)));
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
        _claudeCts?.Cancel();
        StopWebsite();
        _claude.Reset();
        _claudeCode.Reset();
        bool files = Privacy.DeleteFiles() & await Task.Run(() => Privacy.Delete(_memory.Folder.Own()));
        _ = RefreshMemoryAsync();
        _ = RefreshConversationsAsync();
        _keptLast = null;
        _askedLast = null;
        _answeredHere = null;
        _saidHere.Clear();
        _brief = null;
        _briefWaiting = null;
        Raise(nameof(TodaysBrief));
        Log.Clear();
        _heardText = "";
        bool history = _database.Locked ? await _database.StartFreshAsync() && Privacy.DeleteSetAside() : await _history.ClearAsync();
        return files && history;
    }

    private void LoadApps()
    {
        var result = _store.Load();
        var apps = result.Apps.ToList();
        if (result.Status == LoadStatus.Missing)
        {
            apps = DefaultApps.Create();
            _store.Save(apps);
        }
        else if (result.Status == LoadStatus.Corrupt)
        {
            Reply($"Your app list was damaged, so I started a fresh one. The old file is saved as {Path.GetFileName(result.BackupPath)}.", speak: false);
            apps = DefaultApps.Create();
            _store.Save(apps);
        }
        SetApps(apps);
    }

    private void SetApps(List<AppEntry> apps)
    {
        Apps = apps;
        _matcher = new AppMatcher(apps);
        Tiles.Clear();
        foreach (var app in apps) Tiles.Add(new AppTile(app));
        RefreshRunning();
        _runningTimer.Start();
    }

    public void AddApp(AppEntry app)
    {
        var apps = Apps.Append(app).ToList();
        _store.Save(apps);
        SetApps(apps);
        var conflicts = AppConfigStore.FindConflicts(apps).Where(c => c.Apps.Contains(app)).ToList();
        if (conflicts.Count > 0)
            Reply($"Added {app.Name}. Heads up: “{conflicts[0].Phrase}” now matches more than one app, so I'll ask which you mean.", speak: false);
    }

    public void RemoveApp(AppEntry app)
    {
        var apps = Apps.Where(a => a != app).ToList();
        _store.Save(apps);
        SetApps(apps);
    }

    private void RefreshRunning()
    {
        foreach (var tile in Tiles)
        {
            try { tile.IsRunning = _programs.IsRunning(tile.Entry); }
            catch (InvalidOperationException) { tile.IsRunning = false; }
        }
    }

    // ---------- input ----------

    // Everything said near the mic is transcribed by Whisper; a phrase counts when it starts with the wake word
    // (or "hey Claude"), or when VoiceDash is expecting words: after the wake word on its own, after the
    // push-to-talk hotkey, or while waiting for a yes or no.
    private bool InWindow => _windowPrefix.Length > 0;
    private bool _pushToTalk;
    private bool _previewing;
    private bool Expecting => _pushToTalk || InWindow || _gate.Pending is not null || FollowUpOpen;
    private string WakeDisplay => Hearing.WakePrefix(_settings.WakeWord);

    private Heard Route(string raw) =>
        Hearing.Route(raw, new HearingState(_settings.WakeWord, Rules.WakeWord, _gate.Pending is not null, _pushToTalk, _windowPrefix, FollowUpOpen, FollowUpOpen && _question is not null), _parser);

    private bool Wanted => Listening.ShouldTranscribe(NoticeAccepted, _muted, Rules.WakeWord, Expecting);

    /// <summary>Is sound from the microphone being used right now? For the sign on screen and the tray icon.</summary>
    public bool MicLive { get => _micLive; private set => Set(ref _micLive, value); }
    private bool _micLive, _micStarted;

    /// <summary>
    /// Drops all sound while muted, while VoiceDash talks, and, with the wake word off, while it isn't expecting anything.
    /// Called whenever one of those changes.
    /// </summary>
    private void UpdateMic()
    {
        bool on = Wanted && !_speaker.IsSpeaking;
        if (_listener is not null && _listener.Paused == on) _listener.Paused = !on;
        MicLive = on && _micStarted;
    }

    // Without hints while waiting for yes or no: a list of answers in the hint makes Whisper "hear" them in silence.
    private string PromptNow() => _gate.Pending is not null ? "" : WhisperPrompt();

    private string WhisperPrompt() =>
        $"{WakeDisplay}open Notepad. {WakeDisplay}what's the weather in Toronto? Hey Claude, what time is it? " +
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
        if (routed.FollowUp && _question is not null && AnswerTo(raw) is null) return;
        if ((routed.Send ?? routed.Window) is { } shown) Draft = shown.TrimEnd('.', ' ') + "…";
    }

    private async void OnPhraseEnded(byte[] wav)
    {
        _previewTimer.Stop();
        if (!Wanted) return; // with the wake word off, what's said by the way isn't even turned into words
        var clock = System.Diagnostics.Stopwatch.StartNew();
        string? raw = null;
        _deciding++;
        try { raw = await Task.Run(() => _whisper.TranscribeAsync(wav, PromptNow(), CancellationToken.None)); }
        catch (Exception ex) { AppPaths.LogError("Transcribing speech", ex); } // native code
        finally { _deciding--; }
        var routed = raw is null ? default : Route(raw);
        // Words that aren't an answer to the question asked are nobody's business.
        if (routed.FollowUp && _question is not null && AnswerTo(raw!) is null)
            routed = new Heard(null, null, Judged: FollowUp.Judge(raw!, _parser) == FollowUpKind.Close ? FollowUpKind.Close : FollowUpKind.Ignore);

        // Speech that wasn't for VoiceDash isn't written down anywhere.
        string Words(string said) => Rules.LogHeardWords ? $"\"{_parser.ForLog(said)}\"" : "for VoiceDash";
        VoiceLog.Write(routed.Send is { } s ? $"heard  {clock.ElapsedMilliseconds,5} ms  {Words(s)}"
            : routed.Window is { } w ? $"heard  {clock.ElapsedMilliseconds,5} ms  {Words(w.TrimEnd(',', ' '))} (listening)"
            : $"ignored {clock.ElapsedMilliseconds,4} ms  {(raw is null ? "no words" : "not addressed to me")}");

        if (_muted) { Draft = ""; return; }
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
        if (_pendingSend is null) Draft = InWindow ? _windowPrefix + "…" : "";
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
        if (State == MicState.AskingClaude) State = _muted ? MicState.Muted : MicState.Listening;
    }

    private async Task StartVoiceAsync()
    {
        try
        {
            bool downloaded = await Task.Run(() => _whisper.InitializeAsync(
                () => _ui.BeginInvoke(() => Log.Add(new LogEntry(Who.VoiceDash,
                    "Downloading the speech model (about 150 MB, one time). Voice commands start when it's ready; typing works now.", spoken: false))),
                CancellationToken.None));
            if (downloaded) { _history.Job(JobKind.Download, ok: true); Log.Add(new LogEntry(Who.VoiceDash, "Speech model ready.", spoken: false)); }
            await _listener!.StartAsync();
            _micStarted = State != MicState.Unavailable;
            CheckMicLevel(null);
            UpdateMic();
            _ = Task.Run(() => _whisper.PreviewAsync(SpeechSegmenter.ToWav(new short[24000]), "", CancellationToken.None)); // warm up
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Starting voice", ex);
            State = MicState.Unavailable;
            Log.Add(new LogEntry(Who.VoiceDash, "I couldn't start listening. Check your internet connection (the speech models download once), then restart VoiceDash. Typing still works.", spoken: false));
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
                () => _ui.BeginInvoke(() => Log.Add(new LogEntry(Who.VoiceDash,
                    "Downloading the more accurate speech model (about 515 MB, one time). Voice works meanwhile with the quicker one.", spoken: false))),
                CancellationToken.None));
            if (Rules.LocalModel) { await Task.Run(_whisper.UnloadAccurateAsync); return; } // turned on while this was loading
            if (_whisper.AccurateReady)
                await Task.Run(() => _whisper.TranscribeAsync(SpeechSegmenter.ToWav(new short[24000]), "", CancellationToken.None)); // warm up
            if (downloaded) { _history.Job(JobKind.Download, ok: true); Log.Add(new LogEntry(Who.VoiceDash, "The more accurate speech model is ready.", spoken: false)); }
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Loading the accurate speech model", ex);
            Log.Add(new LogEntry(Who.VoiceDash, "I couldn't load the more accurate speech model, so I'm using the quicker one. Restart VoiceDash to try again.", spoken: false));
        }
    }

    private bool _pendingFollowUp;

    private void SendHeard(string text, bool followUp)
    {
        // The window closes, but a question it was opened for still waits for these words.
        var question = _question;
        _question = null;
        EndFollowUp();
        _question = question;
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
        if (_listener is null) return;
        if (!NoticeAccepted) { NoticeRequested?.Invoke(); return; }
        if (_speaker.IsSpeaking) _speaker.StopAll(); // pressing the hotkey interrupts the voice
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
        if (!keepState && State == MicState.PushToTalk) State = MicState.Listening;
    }

    public void ToggleMute()
    {
        if (!NoticeAccepted && _listener is not null) { NoticeRequested?.Invoke(); return; }
        _muted = !_muted;
        UpdateMic();
        if (_muted)
        {
            EndQuestion(clearDraft: true);
            EndPushToTalk();
            DropQuestion(_question);
            EndFollowUp();
            _previewTimer.Stop();
            if (_pendingSend is null) Draft = "";
        }
        State = _muted ? MicState.Muted : (_listener is null ? MicState.Unavailable : MicState.Listening);
        if (_muted) Level = 0; // the wave goes flat: no sound is being heard
        Raise(nameof(Muted));
    }

    // ---------- deciding ----------

    /// <param name="followUp">Said right after an answer, without the wake word: only questions and harmless things then.</param>
    private void Handle(string text, bool fromVoice, bool followUp = false)
    {
        if (!fromVoice) EndFollowUpQuietly();
        if (SkipBrief(text)) return;
        if (_gate.Pending is null && TryAnswer(text, fromVoice)) { _answering = fromVoice; return; }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var commands = _parser.ParseAll(text); // "open Edge and search for..." is several, run in order
        if (_gate.Pending is null && !Desktop.Gate.Pending && SkillCommand(text) is { } trigger) commands = [trigger];
        var command = commands[0];
        // Only when nothing else is waiting for a "no".
        if (_websiteStop is not null && _skillRun is null && _gate.Pending is null && !Desktop.Gate.Pending && TextNormalizer.Normalize(text).Contains("stop", StringComparison.Ordinal)
            && (command.Kind == CommandKind.Deny || FollowUp.IsDone(_parser.WithoutWakeWord(text))) && StopWebsite())
        {
            Log.Add(new LogEntry(Who.You, text.Trim(), spoken: fromVoice));
            Reply("Okay, I stopped making the website.");
            return;
        }
        if (_skillRun is not null && (command.Kind == CommandKind.Deny || FollowUp.IsDone(_parser.WithoutWakeWord(text))) && StopSkill())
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
        _event = _history.Event(source, "command");

        if (_gate.Pending is not null)
        {
            var result = _gate.Resolve(command, Now);
            switch (result.Outcome)
            {
                case GateOutcome.Approved:
                    FinishConfirmation("Yes");
                    LogRoute("parser", clock.Elapsed, "Confirm");
                    DoClose(_confirmCard?.ConfirmFor);
                    return;
                case GateOutcome.Cancelled:
                    FinishConfirmation("No");
                    LogRoute("parser", clock.Elapsed, "Deny");
                    Reply("Okay, leaving it open.");
                    return;
                case GateOutcome.Expired: FinishConfirmation("Timed out"); break;
                case GateOutcome.Superseded: FinishConfirmation("Skipped"); break;
            }
        }

        // Nothing said can approve what needs a click; "no" may drop it.
        if (Desktop.Gate.Pending && command.Kind is CommandKind.Confirm or CommandKind.Deny)
        {
            LogRoute("parser", clock.Elapsed, command.Kind.ToString());
            if (command.Kind == CommandKind.Confirm) Reply("I need a click for this one. Press Approve on the card in VoiceDash.");
            else CancelApproval("Cancelled"); // whoever asked says so
            return;
        }

        _ = RunSequenceAsync(commands, text, said, source, clock, followUp);
    }

    /// <summary>Typing something ends the time for a follow-up, but the words may be the answer to a question.</summary>
    private void EndFollowUpQuietly()
    {
        var question = _question;
        _question = null;
        EndFollowUp();
        _question = question;
    }

    private static PolicyRules Rules => Policies.Current; // the settings with the organization's policy on top
    private int _sequence; // Stop counts it up, and then no step that was still to come runs

    /// <summary>Runs the commands of one sentence in order. Each is checked when its turn comes; when one is refused, the rest don't run.</summary>
    private async Task RunSequenceAsync(IReadOnlyList<VoiceCommand> commands, string text, LogEntry said, CommandSource source, System.Diagnostics.Stopwatch clock, bool followUp)
    {
        InVoice.Value = source == CommandSource.Voice;
        InFollowUp.Value = followUp; // for this phrase only: it goes away when this method returns
        int mine = _sequence;
        long started = _event;
        // After opening or switching to a page, later steps wait for it to load ("go to wikipedia and summarize the page").
        bool pageChanging = false;
        _routedOn = false;
        var outcome = "";
        for (int i = 0; i < commands.Count; i++)
        {
            var c = commands[i];
            bool typesNext = i + 1 < commands.Count && commands[i + 1].Kind is CommandKind.TypeText or CommandKind.PressKey;
            var before = typesNext && c.Kind is CommandKind.Launch or CommandKind.FocusApp ? _desktop.Top()?.Hwnd ?? IntPtr.Zero : IntPtr.Zero;
            bool goOn;
            try { goOn = await ExecuteAsync(c, text, said, source, pageChanging); }
            catch (InputRefusedException ex) { Reply(ex.Message); goOn = false; }
            catch (Exception ex) { AppPaths.LogError($"Command {c.Kind}", ex); Reply("That didn't work."); goOn = false; }
            if (!goOn || mine != _sequence) { outcome = " (stopped)"; break; }
            // "open Notepad and type hello": Notepad's window takes a moment.
            if (typesNext && c.Kind == CommandKind.Launch) await Task.Run(() => _desktop.WaitForNewTop(before, TimeSpan.FromSeconds(5)));
            pageChanging |= c.Kind is CommandKind.Search or CommandKind.OpenWebsite or CommandKind.NewTab or CommandKind.SwitchTab or CommandKind.NavigateTab
                or CommandKind.ClickPage;
        }
        if (!_routedOn) LogRoute("parser", clock.Elapsed, string.Join('+', commands.Select(c => c.Kind)) + outcome, started);
    }

    // ---------- approvals that need a click ----------

    private LogEntry? _approvalCard;
    private TaskCompletionSource<bool>? _approval;
    private bool _checkingHello;
    private (PolicyAction Action, long Event, DateTimeOffset Asked) _approvalFor;

    /// <summary>Shows a card saying exactly what will happen and waits for a click on it. False when it's cancelled or nobody clicks.</summary>
    private async Task<bool> ApproveAsync(PolicyAction action, string what, string? noReply = "Okay, I won't.")
    {
        // A whole skill takes a while to read.
        TimeSpan longest = action is PolicyAction.RunSkill or PolicyAction.MakeSkill or PolicyAction.ChangeMemory ? TimeSpan.FromMinutes(3) : Desktop.Gate.Timeout;
        if (Desktop.Gate.Begin(Now, longest) is not { } ticket)
        {
            Reply("I'm still waiting for your click on the last question.");
            return false;
        }
        _approvalFor = (action, _event, Now);
        var answer = _approval = new TaskCompletionSource<bool>();
        var card = _approvalCard = new LogEntry(Who.VoiceDash, what, _settings.SpeakReplies) { Ticket = ticket, AwaitingClick = true };
        Log.Add(card);
        ShowRequested?.Invoke(); // the card has to be on screen
        _speaker.Say("That needs a click. Press Approve in VoiceDash if you want it.");

        while (await Task.WhenAny(answer.Task, Task.Delay(longest)) != answer.Task)
            if (!_checkingHello) { CancelApproval("Timed out"); break; }
        bool approved = await answer.Task;
        if (!approved && card.Answer == "Cancelled" && noReply is not null) Reply(noReply);
        return approved;
    }

    /// <summary>The Approve and Cancel buttons. Only MainWindow's click handlers call this.</summary>
    public async Task AnswerApprovalAsync(LogEntry card, bool approve, IntPtr window)
    {
        if (card.Ticket is not { } ticket || !ReferenceEquals(card, _approvalCard) || _checkingHello) return;
        if (approve && Rules.ApproveWithHello)
        {
            if (Now - ticket.AskedAt < InputGate.MinimumShown) return;
            _checkingHello = true;
            string? problem;
            try { problem = await _services.Hello(window, card.Text); }
            finally { _checkingHello = false; }
            if (problem is not null) { CancelApproval("Not approved"); Reply(problem); return; }
        }
        switch (Desktop.Gate.Click(ticket, approve, Now))
        {
            case ApprovalOutcome.Approved: FinishApproval("Approved", true); break;
            case ApprovalOutcome.Cancelled: FinishApproval("Cancelled", false); break;
            case ApprovalOutcome.Expired: FinishApproval("Timed out", false); break;
        }
    }

    private void CancelApproval(string why)
    {
        if (_approvalCard?.Ticket is { } ticket && Desktop.Gate.Cancel(ticket)) FinishApproval(why, false);
    }

    private void FinishApproval(string answer, bool approved)
    {
        if (_approvalCard is not { } card) return;
        _approvalCard = null;
        card.AwaitingClick = false;
        card.Answer = answer;
        _history.Approval(_approvalFor.Event, _approvalFor.Action, Rules.ApproveWithHello ? "click and Windows Hello" : "click", answer, Now - _approvalFor.Asked);
        _approval?.TrySetResult(approved);
    }

    // ---------- the local model ----------

    private bool _routedOn; // the phrase being handled went on to a model, which writes its own log line

    /// <summary>A phrase the parser didn't know: the local model first when it's on, otherwise (or when it passes) Claude.</summary>
    /// <param name="askClaude">What happens without the local model. Returns how it went, for the log.</param>
    /// <param name="again">Asks a model, whatever was answered before.</param>
    private async Task RouteAsync(string phrase, bool forClaude, Func<Task<string>> askClaude, bool again = false)
    {
        _routedOn = true;
        long started = _event;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        if (!again && await FromEarlierAsync(phrase, forClaude, askClaude, clock, started)) return;
        _askedLast = (phrase, forClaude);
        CancellationTokenSource? cts = null;
        if (_local.Enabled && !forClaude)
        {
            _claudeCts?.Cancel();
            cts = _claudeCts = new CancellationTokenSource();
        }

        RouteDecision decision;
        try
        {
            if (cts is not null && await AnswerFromMemoryAsync(phrase, cts.Token) is { } known)
            {
                Reply(known);
                LogRoute("local", clock.Elapsed, "from memory", started);
                return;
            }
            var deciding = _router.DecideAsync(phrase, forClaude, Apps, cts?.Token ?? CancellationToken.None, Rules.Claude && ClaudeConfigured);
            if (!deciding.IsCompleted) { _askingLocal = true; State = MicState.Thinking; Raise(nameof(StatusText)); }
            decision = await deciding;
        }
        catch (OperationCanceledException) { LogRoute("local", clock.Elapsed, "cancelled", started); return; }
        finally
        {
            // A newer question has its own state to show.
            if (cts is not null && ReferenceEquals(_claudeCts, cts))
            {
                _claudeCts = null;
                _askingLocal = false;
                if (State == MicState.Thinking) State = _muted ? MicState.Muted : _listener is null ? MicState.Unavailable : MicState.Listening;
            }
        }

        // The local model says the same thing every time. Short ones ("You're welcome!") may come back.
        if (decision is { Kind: RouteKind.Answer, LookedUp: false, Text: { Length: > 60 } said } && !_saidHere.Add(said) && Rules.Claude && ClaudeConfigured)
        {
            _answeredHere = (phrase, said, Now);
            decision = RouteDecision.ToClaude(ClaudeReason.SaidBefore);
        }

        switch (decision.Kind)
        {
            case RouteKind.Tool:
                _answeredHere = null;
                _lastAsked = phrase;
                ToolOutcome outcome;
                try { outcome = RunTool(decision.Action!, modelSpeaks: false, followUp: InFollowUp.Value); }
                catch (Exception ex)
                {
                    AppPaths.LogError($"Tool {decision.Action!.Action}", ex);
                    outcome = new ToolOutcome("That didn't work.", IsError: true);
                }
                if ((outcome.Spoken ?? outcome.Result) is { Length: > 0 } say) Reply(say);
                LogRoute("local", clock.Elapsed, $"{decision.Action!.Action}{(outcome.IsError ? " failed" : decision.NeedsConfirmation ? " (asks first)" : "")}", started);
                break;
            case RouteKind.Answer:
                Reply(decision.Text!);
                if (decision.LookedUp) Log.Add(new LogEntry(Who.VoiceDash, "From the copy of Wikipedia on this PC.", spoken: false));
                _answeredHere = (phrase, decision.Text!, Now);
                LogRoute("local", clock.Elapsed, decision.LookedUp ? "looked up" : "answered", started);
                await KeepAsync(phrase, decision.Text!, "the local model", lasting: true);
                break;
            case RouteKind.Claude when decision.Reason == ClaudeReason.NotReady && !ClaudeReady && _local.State == LocalModelState.Loading:
                Reply("The local model is still loading. Try again in a moment.");
                LogRoute("local", clock.Elapsed, "still loading", started);
                break;
            default:
                bool told = TellClaude(phrase, decision.Reason);
                var went = await askClaude();
                _before = "";
                if (told && went == "answered") went += ", with the last answer";
                LogRoute("Claude", clock.Elapsed, $"{went} ({decision.Reason})", started);
                break;
        }
    }

    private void LogRoute(string route, TimeSpan took, string outcome, long? handled = null) { _history.Route(handled ?? _event, route, outcome, took); HandledBy(route, outcome); }

    /// <summary>Carries out one command. False when it was refused, so the steps after it must not run.</summary>
    private async Task<bool> ExecuteAsync(VoiceCommand command, string text, LogEntry said, CommandSource source, bool afterPageChange)
    {
        // Without the wake word it's a question like any other: notes aren't read out because somebody nearby said something.
        if (InFollowUp.Value && command is { Kind: CommandKind.Memory, Target: "recall" }) command = new VoiceCommand(CommandKind.AskClaude, Text: _parser.WithoutWakeWord(text));
        // Typing and keys are checked where they happen, against the window that's in front by then.
        var action = ActionPolicy.Of(command);
        if (action is not (PolicyAction.TypeText or PolicyAction.PressKey or PolicyAction.PressEnter or PolicyAction.CodeApprove or PolicyAction.CodeReview)
            && ActionPolicy.Decide(new PolicyRequest(action, source, Text: command.Kind == CommandKind.FindInPage ? command.Target : null, Rules: Rules,
                FollowUp: InFollowUp.Value, Harmless: ActionPolicy.HarmlessChange(command))) is { Decision: PolicyDecision.Block } blocked)
        {
            Reply(blocked.Reason);
            return false;
        }

        if (InFollowUp.Value && !ActionPolicy.FineWithoutName(command)) { Reply("Say my name first for that."); return false; }

        switch (command.Kind)
        {
            case CommandKind.TypeText:
                bool enter = command.Text == "enter";
                if (!await KeyboardStepAsync(w => _keyboard.Type(command.Target!, source, w), said, quiet: enter)) return false;
                return !enter || await KeyboardStepAsync(w => _keyboard.Press("enter", source, w), said);
            case CommandKind.PressKey: return await KeyboardStepAsync(w => _keyboard.Press(command.Target!, source, w), said);
            case CommandKind.ClickPage:
                if (afterPageChange) await Task.Delay(2500); // the page loads
                return await KeyboardStepAsync(new PageClicker(_desktop.Page, () => Rules).Prepare(command, source), said);
            case CommandKind.CodeWindow: return await DriveCodeAsync(command.Target!, command.Text, source);
            case CommandKind.Skill: return await SkillCommandAsync(command, source);
            case CommandKind.PlanWebsite: return await PlanWebsiteAsync(command.Text!, command.Target);
            case CommandKind.MakeWebsite: return MakeWebsite(command.Text);
            case CommandKind.StartWork: return await StartWorkAsync(command.Text!);
            case CommandKind.Brief: return await BriefCommandAsync(command, text);
            case CommandKind.Earlier: return await EarlierAsync(command);
            case CommandKind.Memory: return await MemoryCommandAsync(command, text);
            case CommandKind.UpdateSelf: return await UpdateSelfAsync(command.Target == "previous", source);
            case CommandKind.SwitchTab or CommandKind.ListTabs or CommandKind.Scroll or CommandKind.NavigateTab or CommandKind.FindInPage
                or CommandKind.WindowSize or CommandKind.SiteSearch or CommandKind.Spotify or CommandKind.NewTab or CommandKind.FocusApp:
                Execute(command, text, afterPageChange);
                return await _lastInBrowser; // finish it before the next step; a refusal stops the sentence
            default:
                Execute(command, text, afterPageChange);
                return true;
        }
    }

    /// <summary>One typing or key step: asks for a click when the policy wants one, then does it if the same window is still right.</summary>
    private async Task<bool> KeyboardStepAsync(Func<WindowInfo?, StepResult> step, LogEntry said, bool quiet = false)
    {
        int mine = _sequence;
        var result = await RunStepAsync(step, null);
        if (result.Status == StepStatus.NeedsClick)
        {
            if (!await ApproveAsync(result.Action, result.Message) || mine != _sequence) return false;
            result = await RunStepAsync(step, result.Window);
        }
        if (result.Secret)
        {
            // Never keep on screen what was meant for a password box.
            said.Text = "(hidden)";
            _heardText = "";
            Raise(nameof(StatusText));
        }
        if (result.Status != StepStatus.Done || !quiet) Reply(result.Message);
        return result.Status == StepStatus.Done;
    }

    /// <summary>In line with the other window work, off the UI thread.</summary>
    private Task<StepResult> RunStepAsync(Func<WindowInfo?, StepResult> step, WindowInfo? approvedFor)
    {
        var work = _browserWork.ContinueWith(_ =>
        {
            try { return step(approvedFor); }
            catch (InputRefusedException ex) { return new StepResult(StepStatus.Refused, ex.Message); }
        }, TaskScheduler.Default);
        _browserWork = work.ContinueWith(_ => { }, TaskScheduler.Default);
        return work;
    }

    private async Task<bool> DriveCodeAsync(string what, string? words, CommandSource source)
    {
        if (_features.Window() is not { } window) { Reply("I don't see a Claude Code window that I opened. Ask me to build a feature first."); return false; }
        var action = what is "reject" or "changes" ? PolicyAction.CodeReview : PolicyAction.CodeApprove;
        var decision = ActionPolicy.Decide(new PolicyRequest(action, source, _desktop.Inspect(window.Hwnd), Rules: Rules));
        if (decision.Decision == PolicyDecision.Block) { Reply(decision.Reason); return false; }
        bool approved = false;
        if (decision.Decision != PolicyDecision.Allow)
        {
            var doing = what switch
            {
                "approve" => "Press Enter in the Claude Code window, which accepts the choice it's showing now.",
                "option" => $"Choose option {words} in the Claude Code window.",
                _ => $"Send Claude Code this message: “{words}”",
            };
            if (!await ApproveAsync(PolicyAction.CodeApprove, doing)) return false;
            approved = true;
        }
        InBrowser(() => _features.Drive(what, words, source, approved));
        return await _lastInBrowser;
    }

    private void Execute(VoiceCommand command, string text, bool afterPageChange = false)
    {
        _lastInBrowser = Task.FromResult(true);
        switch (command.Kind)
        {
            case CommandKind.Launch: Launch(command.Target!, text); break;
            case CommandKind.Close: AskToClose(command.Target!); break;
            case CommandKind.ShowDashboard: ShowRequested?.Invoke(); Reply("Here's your dashboard."); break;
            case CommandKind.HideDashboard: HideRequested?.Invoke(); Reply("Hiding the dashboard. I'm still listening."); break;
            case CommandKind.NewConversation:
                _claudeCts?.Cancel();
                _claude.Reset();
                _claudeCode.Reset();
                NewConversation();
                _claudeAsked = null;
                Reply("Started a new conversation.");
                break;
            // "Would you like me to suggest wording?" - "Yes please."
            case CommandKind.Confirm when _claudeAsked is { } at && Now - at < TimeSpan.FromMinutes(2): _ = AskClaudeAsync(_parser.WithoutWakeWord(text)); break;
            case CommandKind.Confirm or CommandKind.Deny: Reply("There's nothing waiting for a yes or no."); break;
            case CommandKind.AskClaude:
                var question = command.Text ?? text;
                if (CommandParser.IsAboutPage(question)) _ = AskAboutPageAsync(question, null, waitForLoad: false); // "Hey Claude, summarize this page"
                else _ = RouteAsync(question, _parser.IsForClaude(text), () => AskClaudeAsync(question));
                break;
            case CommandKind.AskPage: _ = AskAboutPageAsync(command.Text ?? text, command.Browser, afterPageChange); break;
            case CommandKind.SwitchTab:
                var tab = command.Target!;
                InBrowser(() =>
                {
                    var r = _desktop.SwitchTab(tab, command.Browser);
                    bool byName = tab is not ("next" or "previous" or "last") && !tab.All(char.IsDigit);
                    // "switch to Blender": no tab by that name, but an app window.
                    if (r.Ok || !byName || command.Browser is not null || _desktop.Find(tab) is not { } window) return r;
                    return _desktop.BringToFront(window);
                }, afterPageChange);
                break;
            case CommandKind.ListTabs: InBrowser(() => _desktop.ListTabs(command.Browser, countOnly: command.Text == "count"), afterPageChange); break;
            case CommandKind.Scroll: InBrowser(() => ScrollWindow(command.Target!, command.Text, command.Browser), afterPageChange); break;
            case CommandKind.Time: Reply($"It's {Now:h:mm tt}."); break;
            case CommandKind.Date: Reply($"Today is {Now:dddd, MMMM d, yyyy}."); break;
            case CommandKind.Search: Reply(Search(command.Target, command.Browser).Message); break;
            case CommandKind.NewTab:
                int count = int.TryParse(command.Text, out var n) ? Math.Clamp(n, 1, 5) : 1;
                if (count == 1) Reply(_desktop.NewTab(command.Target).Message);
                else InBrowser(() =>
                {
                    for (int i = 0; i < count; i++)
                    {
                        var r = _desktop.NewTab(command.Target);
                        if (!r.Ok) return r;
                        Thread.Sleep(i == 0 ? 1500 : 300); // the first may have to start the browser
                    }
                    return (true, $"Opened {count} new tabs.");
                });
                break;
            case CommandKind.NavigateTab:
                var known = WebSites.Resolve(command.Target!);
                var here = known ?? new Uri("https://duckduckgo.com/?q=" + Uri.EscapeDataString("\\" + command.Target));
                InBrowser(() =>
                {
                    var r = _desktop.Navigate(here, command.Browser);
                    return r.Ok && known is null ? (true, $"Going to the top result for {command.Target}.") : r;
                }, afterPageChange);
                break;
            case CommandKind.FindInPage: InBrowser(() => _desktop.FindInPage(command.Target!, command.Browser), afterPageChange); break;
            case CommandKind.FocusApp: FocusApp(command.Target, text); break;
            case CommandKind.WindowSize: InBrowser(() => SizeWindow(command.Target!, command.Text)); break;
            case CommandKind.OpenFolder: Reply(_desktop.OpenFolder(command.Target!).Message); break;
            case CommandKind.RecentDownloads: Reply(_desktop.RecentDownloads().Message); break;
            case CommandKind.StoreSearch: Reply(_desktop.StoreSearch(command.Target!).Message); break;
            case CommandKind.FeatureCheck: _ = CheckFeatureAsync(command.Target!, command.Text, text); break;
            case CommandKind.FeatureRequest: OfferFeature(command.Target!, text, alreadyAsked: false); break;
            case CommandKind.SiteSearch: InBrowser(() => SearchSite(command.Target!, command.Text, command.Browser), afterPageChange); break;
            case CommandKind.CloseTab: Reply(_desktop.CloseTab().Message); break;
            case CommandKind.OpenWebsite: Reply(OpenWebsite(command.Target!, command.Browser).Message); break;
            case CommandKind.Weather: _ = WeatherAsync(command.Target, command.Text); break;
            case CommandKind.TokenUsage: _ = TokenUsageAsync(); break;
            case CommandKind.Spotify: _lastInBrowser = Finish(SpotifyOrPlayerAsync(command, text)); break;
            case CommandKind.Media: _ = MediaAsync(command.Target!); break;
            case CommandKind.Volume: Reply(ChangeVolume(command.Target!, command.Text).Message); break;
            case CommandKind.Brightness: Reply(ChangeBrightness(command.Target!, command.Text).Message); break;
            case CommandKind.Battery: Reply(BatteryText()); break;
            case CommandKind.LockPc: LockPc(); break;
            case CommandKind.Timer: TimerCommand(command); break;
            case CommandKind.Reminder: ReminderCommand(command); break;
        }
    }

    private void Launch(string target, string originalText)
    {
        var match = _matcher.Match(target);
        switch (match.Status)
        {
            case MatchStatus.Found:
                TryLaunch(match.App!, out var reply);
                Reply(reply);
                break;
            case MatchStatus.Ambiguous:
                Reply($"Did you mean {JoinOr(match.Candidates.Select(a => a.Name))}?");
                break;
            default:
                // Not on the dashboard, but installed: anything in the Start menu.
                if (_programs.FindInstalled(target) is { } installed)
                {
                    TryLaunch(installed, out var installedReply);
                    Reply(installedReply);
                    break;
                }
                // "open youtube": not an app, but a well-known website.
                if (WebSites.IsKnown(target)) { Reply(OpenWebsite(target, null).Message); break; }
                // "open whatever I use for music" isn't an app name; Claude may know what was meant.
                Task<string> Otherwise()
                {
                    if (ClaudeReady) return AskClaudeAsync(originalText);
                    Reply($"I couldn't find {target} on your dashboard. You can add it with the Add app button.");
                    return Task.FromResult("not found");
                }
                // The local model gets it only as a whole phrase: one part of several would have it redo the others.
                if (_parser.ParseAll(originalText).Count > 1) _ = Otherwise();
                else _ = RouteAsync(_parser.WithoutWakeWord(originalText), forClaude: false, Otherwise);
                break;
        }
    }

    private string? _lastOpened; // what "it" means in "bring it to the front"

    private bool TryLaunch(AppEntry app, out string reply)
    {
        try
        {
            _programs.Launch(app);
            _lastOpened = app.Name;
            reply = $"Opening {app.Name}.";
            return true;
        }
        catch (InputRefusedException ex) { reply = ex.Message; return false; }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            AppPaths.LogError($"Launching {app.Name}", ex);
            reply = $"I couldn't open {app.Name}. It may have been moved or uninstalled.";
            return false;
        }
    }

    private void AskToClose(string target)
    {
        var match = _matcher.Match(target);
        if (match.Status == MatchStatus.Ambiguous) { Reply($"Which one: {JoinOr(match.Candidates.Select(a => a.Name))}?"); return; }
        if (match.Status == MatchStatus.NotFound) { Reply($"I couldn't find {target} on your dashboard."); return; }
        RequestClose(match.App!);
    }

    private void RequestClose(AppEntry app)
    {
        if (!_programs.IsRunning(app) && _programs.CanTellIfRunning(app))
        {
            Reply($"{app.Name} isn't running.");
            return;
        }
        if (ActionPolicy.Decide(new PolicyRequest(PolicyAction.CloseApp, CommandSource.Voice, Rules: Rules, App: PolicyRules.AppKey(app))) is { Decision: PolicyDecision.Block } no)
        {
            Reply(no.Reason);
            return;
        }
        _gate.Request(new VoiceCommand(CommandKind.Close, app.Name), Now);
        _confirmCard = new LogEntry(Who.VoiceDash, $"Close {app.Name}? Say “yes” or “no”, or click below.", _settings.SpeakReplies)
        {
            ConfirmFor = app,
            AwaitingAnswer = true,
        };
        Log.Add(_confirmCard);
        _speaker.Say($"Close {app.Name}? Say yes or no.");
        _confirmTimer.Stop();
        _confirmTimer.Start();
        _closeAsked = (_event, Now);
        UpdateMic();
    }

    /// <summary>The Yes/No buttons on the card.</summary>
    public void AnswerConfirmation(bool yes) => Handle(yes ? "yes" : "no", fromVoice: false);

    private (long Event, DateTimeOffset At) _closeAsked;

    private void ExpireConfirmation()
    {
        _confirmTimer.Stop();
        if (_gate.Pending is null) return;
        _gate.Resolve(new VoiceCommand(CommandKind.Deny), Now); // past the timeout this reports Expired
        FinishConfirmation("Timed out");
    }

    private void FinishConfirmation(string answer)
    {
        _confirmTimer.Stop();
        if (_confirmCard is null) return;
        _confirmCard.AwaitingAnswer = false;
        _confirmCard.Answer = answer;
        _history.Approval(_closeAsked.Event, PolicyAction.CloseApp, "yes or no", answer, Now - _closeAsked.At);
        UpdateMic();
    }

    private void DoClose(AppEntry? app)
    {
        if (app is null) return;
        Reply(_programs.Close(app) switch
        {
            CloseOutcome.Closed => $"Closing {app.Name}.",
            CloseOutcome.NotRunning => $"{app.Name} isn't running.",
            CloseOutcome.Refused => $"I won't close {app.Name}, because Windows needs it running.",
            _ => $"I can only close apps added as .exe files, and {app.Name} isn't one.",
        });
        RefreshRunning();
    }

    // ---------- built-in skills ----------

    private (bool Ok, string Message) Search(string? query, string? browser)
    {
        bool fromClipboard = false;
        if (query is null)
        {
            // "search this": whatever the user copied.
            try
            {
                if (System.Windows.Clipboard.ContainsText())
                {
                    var clip = string.Join(' ', System.Windows.Clipboard.GetText().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                    if (clip.Length > 0) { query = clip.Length > 300 ? clip[..300] : clip; fromClipboard = true; }
                }
            }
            catch (System.Runtime.InteropServices.COMException) { /* clipboard busy */ }
        }

        if (query is null)
            return (false, "What should I search for? Copy some text and say “search this”, or say “search for” and the words.");

        var (ok, used) = _desktop.Open(new Uri("https://duckduckgo.com/?q=" + Uri.EscapeDataString(query)), browser);
        if (!ok) return (false, used);
        var where = browser is null ? "" : $" in {used}";
        return (true, fromClipboard ? $"Searching for what you copied{where}." : $"Searching for {query}{where}.");
    }

    private (bool Ok, string Message) OpenWebsite(string spoken, string? browser)
    {
        var uri = WebSites.Resolve(spoken);
        // A name that isn't an address ("my bank"): DuckDuckGo's "\" goes straight to the first result.
        var address = uri ?? new Uri("https://duckduckgo.com/?q=" + Uri.EscapeDataString("\\" + spoken));
        var (ok, used) = _desktop.Open(address, browser);
        if (!ok) return (false, used);
        var where = browser is null ? "" : $" in {used}";
        return (true, uri is null ? $"Opening the top result for {spoken}{where}." : $"Opening {uri.Host.Replace("www.", "")}{where}.");
    }

    private async Task WeatherAsync(string? place, string? when)
    {
        var city = string.IsNullOrWhiteSpace(place) ? _settings.HomeCity : place;
        if (string.IsNullOrWhiteSpace(city))
        {
            Reply("Add your city in Settings and I'll read you the weather. Here's a weather search for now.");
            _desktop.Open(new Uri("https://duckduckgo.com/?q=" + Uri.EscapeDataString(when switch { null => "weather", "week" => "weather this week", "weekend" => "weather this weekend", var w => "weather " + w })), null);
            return;
        }

        try
        {
            var report = await _services.Weather(city, when, CancellationToken.None);
            Reply(report ?? $"I couldn't find a place called {city}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
            AppPaths.LogError("Weather", ex);
            Reply("I couldn't get the weather right now. Check your internet connection.");
        }
    }

    // ---------- token counts ----------

    private async Task TokenUsageAsync()
    {
        var own = _tokens.Own;
        string Pair(TokenTotals t) => $"{TokenText.Spoken(t.Today)} tokens today and {TokenText.Spoken(t.AllTime)} in all";
        try { await _tokens.ScanAsync(force: true); }
        catch (Exception ex) { AppPaths.LogError("Counting tokens", ex); }
        var all = _tokens.AllSessions;
        Reply($"VoiceDash has used {Pair(own)}. " +
              (all is null ? "I couldn't read your Claude Code sessions." : $"All your Claude Code sessions have used {Pair(all)}."));
    }

    // ---------- Claude ----------

    /// <param name="allowActions">False while Claude reads a web page, so text written in a page can't make it act.
    /// Such a question is also kept out of the conversation, or the page would still be there for the next one.</param>
    /// <param name="said">The user's own words, when the question sent is reworded.</param>
    /// <returns>How it went, for the routing log.</returns>
    private async Task<string> AskClaudeAsync(string question, bool allowActions = true, string? said = null)
    {
        if (Privacy.Filter.Clean(said ?? question).Found)
        {
            Reply(SecretInQuestion);
            return "held back";
        }
        var before = allowActions && said is null ? _before : "";
        _before = "";
        _lastAsked = said ?? question;
        _claudeAsked = null;
        bool followUp = InFollowUp.Value;
        if (ActionPolicy.Decide(new PolicyRequest(PolicyAction.AskClaude, CommandSource.Voice, Rules: Rules)) is { Decision: PolicyDecision.Block } off)
        {
            Reply(off.Reason);
            return "turned off";
        }
        if (!ClaudeConfigured)
        {
            Reply("I can open and close apps, tell you the time, date and weather, and search the web. " +
                  (ViaClaudeCode
                      ? "To answer anything else, install Claude Code, or add a Claude API key in Settings."
                      : "To answer anything else, add a Claude API key in Settings."));
            return "not set up";
        }

        _claudeCts?.Cancel();
        var cts = _claudeCts = new CancellationTokenSource();
        var entry = new LogEntry(Who.Claude, "", _settings.SpeakReplies) { IsPending = true };
        Log.Add(entry);
        _askingLocal = false;
        State = MicState.Thinking;

        try
        {
            // What the owner asked to be remembered about it, unless that has to stay on this PC.
            var notes = allowActions && said is null && !_settings.KeepMemoryHere ? await NotesForAsync(question) : [];
            cts.Token.ThrowIfCancellationRequested();
            if (notes.Count > 0) ShowUsed(notes, "Sent to Claude with your question");
            bool acted = false;
            await (ViaClaudeCode ? _claudeCode : _claude).AskAsync(
                AfterReuse(allowActions && said is null) + before + question + (notes.Count > 0 ? Memory.Excerpts(notes) : ""),
                Apps,
                action => { acted = true; return allowActions ? _ui.Invoke(() => RunTool(action, followUp: followUp)) : ActionsOff; },
                text => OnUi(() => entry.Text += text),
                sentence => OnUi(() => _speaker.Say(sentence)),
                cts.Token,
                tokens => _tokens.Add(tokens, unsaved: ViaClaudeCode),
                oneOff: !allowActions);
            // Only in the conversation: an answer about a page isn't remembered there.
            if (allowActions && entry.Text.TrimEnd().EndsWith('?')) _claudeAsked = Now;
            // Never a question about a page, or an answer that has something from memory in it.
            if (allowActions && said is null && notes.Count == 0) await KeepAsync(question, entry.Text, "Claude", lasting: !acted);
            return "answered";
        }
        catch (ClaudeCodeException ex) { ClaudeFailed(entry, ex.Message); }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            entry.Text += entry.Text.Length > 0 ? " (stopped)" : "(stopped)";
            return "cancelled";
        }
        catch (AnthropicUnauthorizedException) { ClaudeFailed(entry, "Claude didn't accept the API key. Check it in Settings."); }
        catch (AnthropicRateLimitException) { ClaudeFailed(entry, "Claude is busy right now. Try again in a minute."); }
        catch (AnthropicBadRequestException ex) when (ex.Message.Contains("credit balance", StringComparison.OrdinalIgnoreCase))
        {
            ClaudeFailed(entry, "Your Claude Console account is out of API credits. Add some under Billing in the Console.");
        }
        catch (AnthropicServiceException ex) { AppPaths.LogError("Claude", ex); ClaudeFailed(entry, "Claude had a problem with that request. The details are in errors.log."); }
        catch (Exception ex) when (ex is AnthropicIOException or HttpRequestException or TaskCanceledException)
        {
            AppPaths.LogError("Reaching Claude", ex);
            ClaudeFailed(entry, "I can't reach Claude. Check your internet connection.");
        }
        finally
        {
            entry.IsPending = false;
            if (ReferenceEquals(_claudeCts, cts)) _claudeCts = null;
            if (State == MicState.Thinking) State = MicState.Listening;
            if (!_speaker.IsSpeaking) _resumeTimer.Start(); // it may have stopped speaking before the last of the answer came
        }
        return "failed";
    }

    private const string SecretInQuestion =
        "That sounded like it has a password, key, code or card number in it, so I didn't send it to Claude. Ask again without it.";

    private void ClaudeFailed(LogEntry entry, string message)
    {
        if (entry.Text.Length == 0) Log.Remove(entry);
        Reply(message);
    }

    /// <summary>Brings an app's window forward; opens the app if it isn't running.</summary>
    private void FocusApp(string? target, string text)
    {
        var name = target ?? _lastOpened;
        if (name is null) { Reply("Which app should I bring to the front?"); return; }
        if (_desktop.Find(name) is { } window) { InBrowser(() => _desktop.BringToFront(window)); return; }
        if (target is null) { Reply($"{name} isn't open anymore."); return; }
        Launch(name, text); // not running: "bring Blender to the front" opens it
    }

    /// <summary>
    /// Uses a website's own search: "search YouTube for cats", or the site you're on ("in the search bar type pirates").
    /// Known sites go straight to their results; any other site gets the address its search form would submit to.
    /// Runs on a background thread (InBrowser), so waiting for the page here is fine.
    /// </summary>
    private (bool Ok, string Message) SearchSite(string words, string? site, string? browser)
    {
        var current = _desktop.CurrentPage(browser);
        if (site is not null)
        {
            if (WebSites.Resolve(site) is not { } home || SiteSearch.ForKnownSite(home, words) is not { } results)
                return (false, $"I don't know how to search {site}.");
            var name = results.Host.Replace("www.", "");
            // Already on that site: search in the same tab. Otherwise open the results in a new one.
            if (current?.Address is { } now && SameSite(now, results))
                return _desktop.Navigate(results, browser) is { Ok: false } failed ? failed : (true, $"Searching {name} for {words}.");
            return _desktop.Open(results, browser) is { Ok: false } error ? error : (true, $"Searching {name} for {words}.");
        }

        if (current is null) return (false, "I don't see a browser window open.");
        if (current.Value.Address is not { } page || page.Scheme is not ("http" or "https"))
            return (false, "That tab isn't a website, so it has no search box. Say “search for …” to search the web instead.");

        var target = SiteSearch.ForKnownSite(page, words);
        if (target is null)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                // Off this thread: when a model asks for this it's the UI thread, and waiting there for work that needs it would hang.
                var html = Task.Run(() => _pages.HtmlAsync(page, timeout.Token)).GetAwaiter().GetResult();
                target = SiteSearch.FromPageForm(html, page, words);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or NotSupportedException or IOException) { }
        }
        if (target is null)
            return (false, $"I couldn't find a search box I can use on {page.Host.Replace("www.", "")}. Click in it, then say “type {words} and press enter”.");
        return _desktop.Navigate(target, browser) is { Ok: false } nav ? nav : (true, $"Searching {page.Host.Replace("www.", "")} for {words}.");
    }

    private static bool SameSite(Uri a, Uri b)
    {
        static string Root(Uri u) => string.Join('.', u.Host.Split('.').TakeLast(2));
        return Root(a).Equals(Root(b), StringComparison.OrdinalIgnoreCase);
    }

    // ---------- features built by Claude Code ----------

    private DateTimeOffset? _claudeAsked; // when Claude ended its answer with a question
    private string? _lastAsked; // the words of the last question to Claude, for a feature it offers to build

    /// <summary>"Do you support X?": yes if VoiceDash understands it; otherwise Claude checks the wider list, then offers to build it.</summary>
    private async Task CheckFeatureAsync(string feature, string? howToSay, string spoken)
    {
        if (howToSay is not null) { Reply($"Yes, I can do that. Just say “Dwayne, {howToSay}”."); return; }
        if (!Rules.Claude || !ClaudeConfigured) { OfferFeature(feature, spoken, alreadyAsked: false); return; }
        await AskClaudeAsync(
            $"Can VoiceDash already do this: “{feature}”? If it can, say yes and exactly what to say. " +
            "If it can't, say so in one short sentence and add the feature tag for it.", said: spoken);
    }

    /// <summary>Asks "send it to Claude Code?"; yes opens Claude Code in plan mode on VoiceDash's source.</summary>
    private (bool Ok, string Message) OfferFeature(string feature, string spoken, bool alreadyAsked)
    {
        feature = feature.Trim().TrimEnd('.', '?');
        if (Privacy.Filter.Clean(feature).Found || Privacy.Filter.Clean(spoken).Found) return (false, SecretInQuestion);
        if (_features.SourceFolder() is null)
        {
            if (!alreadyAsked) Reply("I can't do that yet, and I can't find my source code on this PC to have it built.");
            return (false, "VoiceDash's source code isn't on this PC, so it can't be built here.");
        }
        if (Desktop.Gate.Pending) return (false, "VoiceDash is still waiting for the user to click on an earlier question.");
        _ = AskToBuildAsync();
        return (true, "VoiceDash is now asking the user to click Approve to have it built. Don't ask again.");

        async Task AskToBuildAsync()
        {
            var question = (alreadyAsked ? "" : $"I can't {Lower(feature)} yet. ") + $"Open Claude Code to build this: “{feature}”?";
            if (!await ApproveAsync(PolicyAction.StartFeatureBuild, question)) return;
            try
            {
                var (ok, message) = _features.Start(feature, spoken);
                _history.Job(JobKind.FeatureBuild, ok);
                Reply(message);
            }
            catch (Exception ex) { AppPaths.LogError("Starting a feature build", ex); Reply("I couldn't start Claude Code."); }
        }

        static string Lower(string s) => s.Length > 0 ? char.ToLowerInvariant(s[0]) + s[1..] : s;
    }

    private async Task<bool> UpdateSelfAsync(bool previous, CommandSource source)
    {
        if (CanInstallUpdates) return await InstallPublishedAsync(previous, source);
        if (previous) { Reply("This copy is built from source, so going back is done with Git. An installed copy can do it by itself."); return false; }
        if (ActionPolicy.Decide(new PolicyRequest(PolicyAction.UpdateSelf, source, Rules: Rules)).Decision != PolicyDecision.Allow
            && !await ApproveAsync(PolicyAction.UpdateSelf, "Update VoiceDash: test and build the source code on this PC, then restart with it.")) return false;
        var (ok, message) = _features.PrepareUpdate();
        _history.Job(JobKind.Update, ok);
        if (ok) await _history.FlushAsync(); // VoiceDash is about to quit
        Reply(message);
        if (ok) _ = Task.Delay(2500).ContinueWith(_ => ExitRequested?.Invoke(), TaskScheduler.FromCurrentSynchronizationContext());
        return ok;
    }

    /// <summary>Was this copy installed, so it updates from the published releases instead of from source?</summary>
    public bool CanInstallUpdates => _services.Updates.IsInstalled;

    /// <summary>VoiceDash has to quit, so that another version can take its place.</summary>
    public event Action? ExitRequested;

    /// <summary>Installs the newest published version, or the one before this. Always after a click.</summary>
    public async Task<bool> InstallPublishedAsync(bool previous, CommandSource source = CommandSource.Typed)
    {
        var decision = ActionPolicy.Decide(new PolicyRequest(PolicyAction.UpdateSelf, source, Rules: Rules));
        if (decision.Decision == PolicyDecision.Block) { Reply(decision.Reason); return false; }
        bool ok = false;
        try
        {
            if (await _services.Updates.FindAsync(previous) is not { } found)
            {
                Reply(previous ? "There's no earlier version to go back to." : $"This is the newest version, {AppVersion.Current}.");
                return false;
            }
            var question = (previous ? "Go back" : "Update") + $" from VoiceDash {AppVersion.Current} to {found.Version}, downloaded from its GitHub page, and restart.";
            if (!await ApproveAsync(PolicyAction.UpdateSelf, question)) return false;
            Reply($"Downloading VoiceDash {found.Version}. I'll restart when it's ready.");
            await _services.Updates.DownloadAsync(found);
            _services.Updates.InstallAfterExit(found);
            ok = true;
        }
        catch (Exception ex)
        {
            // Offline, no such release, or a file that isn't what the release says: this version simply stays.
            AppPaths.LogError("Installing another version", ex);
            Reply("That didn't work, so I'm staying on this version. Details are in errors.log.");
        }
        _history.Job(JobKind.Update, ok);
        if (!ok) return false;
        await _history.FlushAsync();
        ExitRequested?.Invoke();
        return true;
    }

    /// <summary>Scrolls the window you were using (or the browser named) like a mouse wheel.</summary>
    private (bool Ok, string Message) ScrollWindow(string direction, string? amount, string? browser)
    {
        var window = browser is null ? _desktop.Top() : _desktop.Find(browser);
        if (window is null) return (false, browser is null ? "I don't see a window to scroll." : $"I don't see {browser} open.");
        return _desktop.Scroll(window, direction, amount);
    }

    /// <summary>Fullscreen, maximize, minimize or restore: the named app's window, or the one in front.</summary>
    private (bool Ok, string Message) SizeWindow(string action, string? app)
    {
        var window = app is null ? _desktop.Top() : _desktop.Find(app);
        if (window is null) return (false, app is null ? "I don't see a window to change." : $"I don't see {app} open.");
        return _desktop.Size(window, action);
    }

    private Task _browserWork = Task.CompletedTask;
    private Task<bool> _lastInBrowser = Task.FromResult(true); // false when the last action was refused

    /// <summary>
    /// Runs browser actions one after another, off the UI thread (they wait for windows to come to the front),
    /// and says the result.
    /// </summary>
    private void InBrowser(Func<(bool Ok, string Message)> action, bool waitForLoad = false)
    {
        _browserWork = _lastInBrowser = _browserWork
            .ContinueWith(_ => { if (waitForLoad) Thread.Sleep(2500); return action(); }, TaskScheduler.Default)
            .ContinueWith(done =>
            {
                if (done.IsCompletedSuccessfully) Reply(done.Result.Message);
                else if (done.Exception!.InnerException is InputRefusedException refused) { Reply(refused.Message); return false; }
                else { AppPaths.LogError("Browser action", done.Exception!); Reply("That didn't work in the browser."); }
                return true;
            }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private static async Task<bool> Finish(Task work) { await work; return true; }

    /// <summary>Page questions always go to Claude, never to the local model.</summary>
    private async Task AskAboutPageAsync(string question, string? browser, bool waitForLoad)
    {
        _routedOn = true;
        long started = _event;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var allowed = ActionPolicy.Decide(new PolicyRequest(PolicyAction.ReadPage, CommandSource.Voice, Rules: Rules));
        if (allowed.Decision != PolicyDecision.Allow) { Reply(allowed.Reason); return; }
        await AskPageAsync(question, browser, waitForLoad);
        LogRoute("Claude", clock.Elapsed, "page question", started);
    }

    /// <summary>A question about the page in the browser: its text goes to Claude with the question.</summary>
    private async Task AskPageAsync(string question, string? browser, bool waitForLoad)
    {
        if (!Rules.Claude || !ClaudeConfigured) { await AskClaudeAsync(question); return; } // explains what's missing
        if (waitForLoad) await Task.Delay(3000);

        var page = await Task.Run(() => _desktop.CurrentPage(browser));
        if (page is null) { Reply("I don't see a browser window open."); return; }
        var (address, windowTitle, browserName) = page.Value;
        if (address is null || address.Scheme is not ("http" or "https"))
        {
            Reply($"I can't read the page in {browserName}. It's one of the browser's own pages rather than a website.");
            return;
        }

        Log.Add(new LogEntry(Who.VoiceDash, $"Reading {PageRules.SiteName(address)}…", spoken: false));
        FetchedPage read;
        try { read = await _pages.ReadAsync(address, Rules.BlockedSites, CancellationToken.None); }
        catch (PageRefusedException ex) { Reply(ex.Message); return; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or NotSupportedException or IOException)
        {
            AppPaths.LogError("Reading a page", ex);
            Reply("I couldn't load that page. It may need you to be signed in.");
            return;
        }
        if (read.Text.Length < 150)
        {
            Reply("That page has almost no text I can read. Pages behind a sign-in, and mostly video pages, often look empty to me.");
            return;
        }

        var prompt = PagePrompt.Build(question, browserName, windowTitle, read, Privacy.Filter, out var removed);
        Log.Add(new LogEntry(Who.VoiceDash, $"Sending the text of {PageRules.SiteName(read.Address)} to Claude" +
            (removed.Count > 0 ? $", without what looked like a {string.Join(" or ", removed)}." : "."), spoken: false));
        await AskClaudeAsync(prompt, allowActions: false, said: question);
    }

    private static readonly ToolOutcome ActionsOff = new("Actions are turned off while answering about a web page. Just answer the question.");

    /// <summary>Carries out what a model asked for. The one way in, so every request is checked and every destructive one is confirmed.</summary>
    /// <param name="modelSpeaks">The model puts the result into words itself, as Claude does. When false, VoiceDash says it.</param>
    private ToolOutcome RunTool(ActionTag requested, bool modelSpeaks = true, bool followUp = false)
    {
        var check = ToolRegistry.Check(requested);
        if (!check.Ok) return new ToolOutcome(check.Error!, IsError: true);
        var action = check.Action!;
        if (ToolRegistry.Facts.Contains(check.Tool)) return new ToolOutcome("Only skills can use that.", IsError: true);
        if (ActionPolicy.Of(action) is not { } kind) return new ToolOutcome($"VoiceDash has no rule for {action.Action}, so it won't do it.", IsError: true);
        var source = modelSpeaks ? CommandSource.Claude : CommandSource.LocalModel;
        var allowed = ActionPolicy.Decide(new PolicyRequest(kind, source, Text: action.Action == "find_in_page" ? action.Target : null, Rules: Rules,
            FollowUp: followUp, Harmless: ActionPolicy.HarmlessChange(action)));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        bool ok = false;
        try
        {
            var outcome = Decided(check.Tool!, action, allowed, modelSpeaks);
            ok = !outcome.IsError;
            return outcome;
        }
        finally { _history.ToolCall(_event, source, action.Action, allowed.Decision, ok, clock.Elapsed); }
    }

    private ToolOutcome Decided(ToolDefinition tool, ActionTag action, PolicyResult allowed, bool modelSpeaks)
    {
        if (allowed.Decision == PolicyDecision.Block) return new ToolOutcome(allowed.Reason, IsError: true);
        if (allowed.Decision == PolicyDecision.AskPhysically && action.Action is not ("offer_feature" or "offer_website" or "offer_work")) // those bring their own card
            return new ToolOutcome($"VoiceDash can't confirm {action.Action}, so it won't do it.", IsError: true);
        try { return CarryOut(tool, action, modelSpeaks); }
        catch (InputRefusedException ex) { return new ToolOutcome(ex.Message, IsError: true); }
    }

    private ToolOutcome CarryOut(ToolDefinition tool, ActionTag action, bool modelSpeaks)
    {
        if (ConfirmationGate.RequiresConfirmation(tool)) return AskFirst(action);

        if (action.Action == "spotify")
        {
            // Opening Spotify can take a while, so it runs in the background and says the result itself.
            var (does, playlist) = SpotifyLibrary.FromTag(action.Target);
            InBrowser(() => _desktop.Spotify(does, playlist));
            return new ToolOutcome("VoiceDash is doing that in Spotify and will say how it went.", Spoken: "");
        }

        if (RunEveryday(action) is { } everyday) return everyday;

        // Web actions: Claude's own words already say what's happening, so only failures are spoken.
        (bool Ok, string Message)? web = action.Action switch
        {
            "search" => Search(action.Target, action.Browser),
            "open_website" => OpenWebsite(action.Target, action.Browser),
            "new_tab" => _desktop.NewTab(action.Browser),
            "close_tab" => _desktop.CloseTab(action.Browser),
            "switch_tab" => _desktop.SwitchTab(action.Target, action.Browser),
            "scroll" => ScrollWindow(action.Target, null, action.Browser),
            "navigate_tab" => _desktop.Navigate(
                WebSites.Resolve(action.Target) ?? new Uri("https://duckduckgo.com/?q=" + Uri.EscapeDataString("\\" + action.Target)), action.Browser),
            "find_in_page" => _desktop.FindInPage(action.Target, action.Browser),
            "focus_app" => _desktop.Find(action.Target) is { } open ? _desktop.BringToFront(open) : (false, $"{action.Target} isn't open."),
            "fullscreen" => SizeWindow("fullscreen", action.Target.Length == 0 ? null : action.Target),
            "exit_fullscreen" => SizeWindow("exit fullscreen", action.Target.Length == 0 ? null : action.Target),
            "maximize" or "minimize" => SizeWindow(action.Action, action.Target.Length == 0 ? null : action.Target),
            "open_folder" => _desktop.OpenFolder(action.Target.ToLowerInvariant() switch
            {
                "download" => "downloads",
                "document" or "docs" => "documents",
                "picture" or "photos" => "pictures",
                "video" => "videos",
                var f => f,
            }),
            "store_search" => _desktop.StoreSearch(action.Target),
            "site_search" => SearchSite(action.Target, null, action.Browser),
            "offer_feature" => OfferFeature(action.Target, _lastAsked ?? action.Target, alreadyAsked: modelSpeaks),
            "offer_website" => OfferWebsite(action.Target),
            "offer_work" => OfferWork(action.Target),
            _ => ((bool Ok, string Message)?)null,
        };
        if (web is { } w) return new ToolOutcome(w.Message, IsError: !w.Ok, Spoken: action.Action is "offer_feature" or "offer_website" or "offer_work" ? "" : null); // it asks out loud itself

        if (action.Action != "launch_app") return new ToolOutcome($"VoiceDash doesn't know how to do {action.Action}.", IsError: true);
        var name = action.Target;
        var match = _matcher.Match(name);
        if (match.Status == MatchStatus.Ambiguous) return SeveralMatch(match);
        if (match.Status == MatchStatus.NotFound)
        {
            if (_programs.FindInstalled(name) is { } installed)
                return TryLaunch(installed, out var launched) ? new ToolOutcome($"Opened {installed.Name}.") : new ToolOutcome(launched, IsError: true);
            return new ToolOutcome($"I couldn't find an app called {name} on this PC.", IsError: true);
        }
        return TryLaunch(match.App!, out var reply) ? new ToolOutcome($"Opened {match.App!.Name}.") : new ToolOutcome(reply, IsError: true);
    }

    /// <summary>A destructive request: puts it to the user through the confirmation gate. Anything without a question to ask is refused.</summary>
    private ToolOutcome AskFirst(ActionTag action)
    {
        if (action.Action != "close_app") return new ToolOutcome($"VoiceDash can't confirm {action.Action}, so it won't do it.", IsError: true);
        var match = _matcher.Match(action.Target);
        if (match.Status == MatchStatus.Ambiguous) return SeveralMatch(match);
        if (match.Status == MatchStatus.NotFound)
            return new ToolOutcome($"I can only close apps on the dashboard, and {action.Target} isn't one.", IsError: true);
        RequestClose(match.App!);
        return new ToolOutcome($"VoiceDash is now asking the user out loud whether to close {match.App!.Name}. Don't ask again or add more.", Spoken: "");
    }

    private static ToolOutcome SeveralMatch(MatchResult match) =>
        new($"Several apps match: {string.Join(", ", match.Candidates.Select(a => a.Name))}. Ask the user which one.",
            Spoken: $"Did you mean {JoinOr(match.Candidates.Select(a => a.Name))}?");

    // ---------- replies & state ----------

    private void Reply(string text, bool speak = true)
    {
        Log.Add(new LogEntry(Who.VoiceDash, text, speak && _settings.SpeakReplies));
        if (speak) _speaker.Say(text);
        ResetStateSoon();
    }

    private void ResetStateSoon()
    {
        if (State == MicState.Heard && !_speaker.IsSpeaking) State = _muted ? MicState.Muted : MicState.Listening;
    }

    private void OnSpeakingStarted()
    {
        _resumeTimer.Stop();
        PauseFollowUp();
        if (_listener is not null) _listener.Paused = true;
        MicLive = false;
        if (State != MicState.Thinking) State = MicState.Speaking;
    }

    private void OnSpeakingFinished() { _readingBrief = false; _resumeTimer.Start(); } // a short gap so the tail of our own voice isn't heard

    private void ResumeListening()
    {
        if (_speaker.IsSpeaking) return;
        UpdateMic();
        if (State is MicState.Speaking or MicState.Heard)
            State = _muted ? MicState.Muted : _listener is null ? MicState.Unavailable : MicState.Listening;
        OpenFollowUp();
    }

    public async void TestVoice()
    {
        _answering = false;
        if (_speaker.NaturalVoiceLoading)
        {
            Log.Add(new LogEntry(Who.VoiceDash, "Getting that voice ready. The sample plays as soon as it's downloaded.", spoken: false));
            await _speaker.WaitUntilReadyAsync();
        }
        _speaker.Say("Hi, I'm your VoiceDash. It's 2 degrees and cloudy right now. Want me to open Spotify?");
    }

    /// <summary>For the page that compares voices.</summary>
    public ISpeaker Speaker => _speaker;

    /// <summary>The voice the user picked there.</summary>
    public void ChooseVoice(string voice)
    {
        _settings.Voice = voice;
        _settings.Save();
        RefreshReadouts();
    }

    /// <summary>Applies only the voice settings (used by Test voice before saving).</summary>
    public void ApplyVoice()
    {
        _speaker.Enabled = _settings.SpeakReplies;
        _speaker.SetPronunciations(ClearSpeech.ReadPronunciations(_settings.Pronunciations));
        _speaker.Configure(_settings.Voice, _settings.Rate, _settings.Volume);
    }

    private void OnUi(Action action)
    {
        if (_ui.CheckAccess()) action();
        else _ui.Invoke(action);
    }

    private static string JoinOr(IEnumerable<string> names)
    {
        var list = names.ToList();
        return list.Count <= 1 ? string.Concat(list) : string.Join(", ", list.Take(list.Count - 1)) + " or " + list[^1];
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    public void Dispose()
    {
        _claudeCts?.Cancel();
        StopWebsite();
        _workStop?.Cancel();
        _local.Dispose();
        _wikipedia.Dispose();
        _runningTimer.Stop();
        _clockTimer.Stop();
        _followTimer.Stop();
        _listener?.Dispose();
        _speaker.Dispose();
        _whisper.Dispose();
        _pages.Dispose();
        (_claude as IDisposable)?.Dispose();
        (_claudeCode as IDisposable)?.Dispose();
        _database.Dispose();
    }
}
