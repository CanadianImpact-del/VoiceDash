using System.Windows.Threading;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>Starting: it may take a while until the first sound comes. Unavailable: there is none, Windows blocks it, or listening couldn't start.</summary>
public enum MicState { NotAccepted, Starting, Listening, PushToTalk, AskingClaude, FollowUp, Heard, Thinking, Speaking, Muted, Unavailable }

/// <summary>
/// What the microphone is up to: on or off, whom it listens for, and what the screen and the tray icon show of that. Nobody else can
/// change it. What it heard stays on screen for a moment, and then goes to <see cref="Phrases"/> as if it had been typed.
/// </summary>
internal sealed class Listening : Observable
{
    private readonly AppSettings _settings;
    private readonly IMicrophone? _microphone;
    private readonly ISpeaker _speaker;
    private readonly FollowUpWindow _followUp;
    private readonly QuietMic _quiet;
    private readonly Questions _questions;
    private readonly Phrases _phrases;
    private readonly Speaking _speaking;
    private readonly DispatcherTimer _talkTimer = new() { Interval = TimeSpan.FromSeconds(7) }, _windowTimer = new() { Interval = TimeSpan.FromSeconds(8) };
    private readonly DispatcherTimer _resumeTimer, _sendTimer;
    private string? _name = ""; // of the microphone that sound comes from: null when there's none, and empty until that's known
    private bool _pushToTalk;
    private (string Words, bool FollowUp)? _sending;

    /// <param name="microphone">Null when it couldn't be started.</param>
    /// <param name="afterSpeaking">A short gap, so that the tail of VoiceDash's own voice isn't heard.</param>
    /// <param name="beforeSending">How long the final words are on screen before they count.</param>
    public Listening(Dispatcher ui, AppSettings settings, IMicrophone? microphone, ISpeaker speaker, FollowUpWindow followUp, QuietMic quiet, Questions questions, Thinking thinking,
        Phrases phrases, Speaking speaking, TimeSpan afterSpeaking, TimeSpan beforeSending)
    {
        (_settings, _microphone, _speaker, _followUp, _quiet, _questions, _phrases, _speaking) = (settings, microphone, speaker, followUp, quiet, questions, phrases, speaking);
        _talkTimer.Tick += (_, _) => { if (!SomeoneTalks) EndPushToTalk(); };
        _windowTimer.Tick += (_, _) => { if (!SomeoneTalks) CloseWindow(clearDraft: true); };
        _resumeTimer = new DispatcherTimer { Interval = afterSpeaking };
        _resumeTimer.Tick += (_, _) => { _resumeTimer.Stop(); Resume(); };
        // What it starts keeps this priority, which is above that of clicks: a click on Stop comes through only when the phrase
        // waits for something, and Stop is checked after each wait. Otherwise it could come in between any two steps.
        _sendTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = beforeSending };
        _sendTimer.Tick += (_, _) => SendNow();

        if (microphone is null) _name = null;
        else
        {
            microphone.Level += loud => ui.BeginInvoke(() => Level = Muted ? 0 : loud); // muted: nothing is being heard, so no wave
            microphone.Changed += name => ui.BeginInvoke(() => MicrophoneChanged(name));
        }
        speaker.Started += () => ui.BeginInvoke(SpeakingStarted);
        speaker.Finished += () => ui.BeginInvoke(_resumeTimer.Start);
        speaking.Replied += HeardIsDone;
        thinking.Shown += () => State = MicState.Thinking;
        thinking.Hidden += () => { if (State == MicState.Thinking) State = Resting; };
        questions.YesNoChanged += UpdateMic;
        phrases.Typed += () => followUp.Close(keepQuestion: true); // the words may be the answer to it
        phrases.Answering += followUp.Expect;
        phrases.Nothing += HeardIsDone;
        followUp.PropertyChanged += (_, change) => { if (change.PropertyName == nameof(FollowUpWindow.Open)) FollowUpChanged(); };
        State = Resting;
    }

    // ---------- what it's up to ----------

    public MicState State { get; private set => Set(ref field, value); }
    /// <summary>Nothing said is heard now, for whatever reason.</summary>
    public bool Off => State is MicState.Starting or MicState.Muted or MicState.Unavailable or MicState.NotAccepted;

    /// <summary>Is sound from the microphone being used right now? For the sign on screen and the tray icon.</summary>
    public bool MicLive { get; private set => Set(ref field, value); }
    public bool Muted { get; private set => Set(ref field, value); }
    public int Level { get; private set => Set(ref field, value); }

    /// <summary>What the user is saying right now, shown live in the command box. Empty when they aren't talking.</summary>
    public string Draft { get; private set => Set(ref field, value); } = "";
    /// <summary>The last words that were for VoiceDash.</summary>
    public string Heard { get; private set => Set(ref field, value); } = "";
    /// <summary>"Dwayne, " or "Hey Claude, " when that was all: the next words belong after it. Otherwise empty.</summary>
    public string Prefix { get; private set; } = "";
    /// <summary>Words are on screen for a moment before they count.</summary>
    public bool Sending => _sending is not null;

    /// <summary>What the next words may be for.</summary>
    public HearingState Expected => new(_settings.WakeWord, Policies.Current.WakeWord, _questions.AwaitingYesNo, _pushToTalk, Prefix, _followUp.Open, _followUp.Open && _questions.Open is not null);

    /// <summary>With the wake word off, what's said by the way isn't even turned into words.</summary>
    public bool Wanted => Hearing.ShouldTranscribe(NoticeAccepted, Muted, Policies.Current.WakeWord, Expected.Expecting);

    /// <summary>Nothing is being said, and nothing is expected.</summary>
    public bool Idle => Prefix.Length == 0 && !_pushToTalk && !_followUp.Open && !_speaker.IsSpeaking && !SomeoneTalks && State is not (MicState.Thinking or MicState.Heard or MicState.Speaking);

    private bool Works => _name is { Length: > 0 };
    private bool SomeoneTalks => _microphone?.InSpeech == true;

    /// <summary>What the screen says when nothing else is going on. Whatever ends goes back to this, so it's never a guess.</summary>
    private MicState Resting => _speaker.IsSpeaking && Able is not (MicState.NotAccepted or MicState.Muted) ? MicState.Speaking : Able;

    /// <summary>Whether it can hear, whatever else is going on.</summary>
    private MicState Able => !NoticeAccepted && _microphone is not null ? MicState.NotAccepted
        : Muted ? MicState.Muted : _name switch { null => MicState.Unavailable, "" => MicState.Starting, _ => MicState.Listening };

    private MicState? _written;

    /// <summary>For voice.log: since when it can hear, and since when it can't.</summary>
    private void WriteDown()
    {
        if (Able == _written) return;
        _written = Able;
        VoiceLog.Write($"microphone {Able}{(Able == MicState.Unavailable && _microphone?.Blocked == true ? ", blocked by Windows" : "")}");
    }

    /// <summary>
    /// Drops all sound while muted, while VoiceDash talks, and, with the wake word off, while it isn't expecting anything.
    /// Called whenever one of those changes.
    /// </summary>
    private void UpdateMic()
    {
        bool on = Wanted && !_speaker.IsSpeaking;
        if (_microphone is not null && _microphone.Paused == on) _microphone.Paused = !on;
        MicLive = on && Works;
        WriteDown();
    }

    public void ApplySettings() => UpdateMic();

    // ---------- the notice, before anything is heard ----------

    public bool NoticeAccepted => _settings.NoticeAccepted >= Privacy.NoticeVersion;

    /// <summary>The user has to see and accept what VoiceDash hears, keeps and sends.</summary>
    public event Action? NoticeRequested;
    /// <summary>They have, just now.</summary>
    public event Action? Accepted;

    public void AcceptNotice()
    {
        _settings.NoticeAccepted = Privacy.NoticeVersion;
        _settings.Save();
        if (State == MicState.NotAccepted) State = Resting;
        WriteDown();
        Accepted?.Invoke();
    }

    /// <summary>False when the notice has to come first.</summary>
    private bool MayListen()
    {
        if (NoticeAccepted || _microphone is null) return true;
        NoticeRequested?.Invoke();
        return false;
    }

    // ---------- the microphone itself ----------

    /// <summary>Sound comes from this microphone from now on, or from none. The microphone's class goes on looking for one.</summary>
    private void MicrophoneChanged(string? name)
    {
        var before = _name;
        Use(name);
        if (name is null && _microphone!.Blocked) _quiet.Blocked();
        else if (name is null)
            _speaking.Show((before is "" ? "I can't find a microphone. " : "The microphone stopped working. ") +
                "Check that it's plugged in. I'll notice when it works, and you can type meanwhile.");
        else if (before is not "" && before != name)
        {
            if (before is not null) VoiceLog.Write("microphone changed"); // it was never without
            _speaking.Show($"The microphone is “{name}” now.");
        }
        if (name is not null) _quiet.Check();
    }

    /// <summary>It couldn't be started.</summary>
    public void DidntStart() => Use(null);
    /// <summary>That's tried again.</summary>
    public void StartsAgain() => Use("");

    private void Use(string? name)
    {
        _name = name;
        if (name is null) StopExpecting();
        else ClearDraft(); // the rest of what was being said isn't coming
        UpdateMic();
        if (State is MicState.Starting or MicState.Listening or MicState.Unavailable) State = Resting;
    }

    /// <summary>Nothing can be heard from now on, so nothing waits for words any more.</summary>
    private void StopExpecting()
    {
        CloseWindow(clearDraft: true);
        EndPushToTalk();
        _followUp.Close(keepQuestion: true); // it can still be answered by typing
        ClearDraft();
        Level = 0; // the wave goes flat
    }

    public void ToggleMute()
    {
        if (!MayListen()) return;
        Muted = !Muted;
        UpdateMic();
        if (Muted)
        {
            StopExpecting();
            _questions.Drop();
        }
        State = Resting;
    }

    // ---------- the hotkey ----------

    public void PushToTalk()
    {
        if (!MayListen()) return;
        if (_speaker.IsSpeaking) _speaker.StopAll(); // pressing the hotkey interrupts the voice
        if (!Works) { _speaking.Reply(_name is null ? "I can't listen at the moment, but you can type." : "I'm still getting ready to listen. You can type meanwhile."); return; }
        if (Muted) ToggleMute();
        _followUp.Close();
        _pushToTalk = true;
        UpdateMic();
        State = MicState.PushToTalk;
        _talkTimer.Stop();
        _talkTimer.Start();
    }

    private void EndPushToTalk(bool keepState = false)
    {
        _talkTimer.Stop();
        if (!_pushToTalk) return;
        _pushToTalk = false;
        UpdateMic();
        if (!keepState && State == MicState.PushToTalk) State = Resting;
    }

    // ---------- the wake word or "hey Claude" on its own ----------

    /// <summary>The next few seconds of speech are the command or question, shown after the prefix ("Hey Claude, …").</summary>
    public void OpenWindow(string prefix)
    {
        if (_speaker.IsSpeaking) _speaker.StopAll();
        _followUp.Close();
        Prefix = prefix;
        UpdateMic();
        Draft = prefix + "…";
        State = MicState.AskingClaude;
        _windowTimer.Stop();
        _windowTimer.Start();
    }

    private void CloseWindow(bool clearDraft)
    {
        _windowTimer.Stop();
        if (Prefix.Length == 0) return;
        Prefix = "";
        UpdateMic();
        if (clearDraft && !Sending) Draft = "";
        if (State == MicState.AskingClaude) State = Resting;
    }

    // ---------- after an answer ----------

    private void FollowUpChanged()
    {
        UpdateMic();
        if (_followUp.Open) State = MicState.FollowUp;
        else if (State == MicState.FollowUp) State = Resting;
    }

    private void SpeakingStarted()
    {
        _resumeTimer.Stop();
        _followUp.Pause();
        if (_microphone is not null) _microphone.Paused = true;
        MicLive = false;
        if (State != MicState.Thinking) State = MicState.Speaking;
    }

    /// <summary>An answer is complete. The voice may have stopped before the last of it came, and then nothing else says that it's over.</summary>
    public void AnswerEnded() { if (!_speaker.IsSpeaking) _resumeTimer.Start(); }

    private void Resume()
    {
        if (_speaker.IsSpeaking) return;
        UpdateMic();
        if (State is MicState.Speaking or MicState.Heard) State = Resting;
        if (State != MicState.Thinking) _followUp.OpenAfterSpeaking(free: NoticeAccepted && Works && !Muted && Prefix.Length == 0 && !_pushToTalk); // else more of the answer is coming
    }

    /// <summary>Nothing more comes of what was heard.</summary>
    private void HeardIsDone()
    {
        if (State == MicState.Heard && !_speaker.IsSpeaking) State = Resting;
    }

    // ---------- words ----------

    private void ClearDraft() { if (!Sending) Draft = Prefix.Length > 0 ? Prefix + "…" : ""; }

    /// <summary>Somebody began to talk.</summary>
    public void TalkBegan() { if (Expected.Expecting && !Sending) Draft = Prefix + "…"; }

    /// <summary>What that seems to be, while they go on.</summary>
    public void Guess(string words) => Draft = words;

    /// <summary>What was said doesn't count any more.</summary>
    public void DropDraft() => Draft = "";

    /// <summary>It wasn't for VoiceDash.</summary>
    public void Ignore(FollowUpKind kind)
    {
        _followUp.Refuse(kind);
        ClearDraft();
    }

    /// <summary>Shows the final words for a moment, then sends them as if typed and sent.</summary>
    /// <param name="followUp">They came without the wake word, after an answer.</param>
    public void Send(string words, bool followUp)
    {
        CloseWindow(clearDraft: false);
        EndPushToTalk(keepState: true);
        _followUp.Close(keepQuestion: true); // it was opened for these words
        Heard = words;
        if (State != MicState.Speaking) State = MicState.Heard;
        SendNow(); // what was said before comes first
        Draft = words;
        _sending = (words, followUp);
        _sendTimer.Start();
    }

    private void SendNow()
    {
        _sendTimer.Stop();
        if (_sending is not var (words, followUp)) return;
        _sending = null;
        Draft = "";
        _phrases.Handle(words, fromVoice: true, followUp);
    }

    /// <summary>For Emergency stop: nothing counts that was said until now.</summary>
    public void Drop()
    {
        _followUp.Expect(aloud: false);
        _followUp.Close();
        _sendTimer.Stop();
        _sending = null;
        Draft = "";
    }

    /// <summary>Takes the last words off the screen.</summary>
    public void Forget() => Heard = "";
}
