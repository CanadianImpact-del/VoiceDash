using System.Windows.Threading;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

// Follow-ups without the wake word, the clock, and a microphone that's turned down.
internal sealed partial class CommandCenter
{
    // ---------- a follow-up without the wake word ----------

    private readonly DispatcherTimer _followTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private DateTimeOffset _followEnds;
    private bool _answering;  // what's being said is an answer the user asked for, so a follow-up may come after it
    private bool _spoke;      // and it has been heard
    private int _deciding;    // phrases being turned into words: the window stays open for them
    /// <summary>Something was said that isn't carried out yet.</summary>
    internal bool Handling => _deciding > 0 || _pendingSend is not null || _thinking.Searching;
    private bool _toldName;

    public bool FollowUpOn => Rules.MayWakeWord && (_settings.FollowUp ?? Core.FollowUp.IsOn(null, Rules.Profile) && Rules.WakeWord);
    private TimeSpan FollowUpTime => TimeSpan.FromSeconds(Math.Clamp(_settings.FollowUpSeconds, Core.FollowUp.FewestSeconds, Core.FollowUp.MostSeconds));

    private bool FollowUpOpen => FollowUp.Open;

    private void SetFollowUp(bool open)
    {
        if (FollowUp.Open == open) return;
        FollowUp.Open = open;
        UpdateMic();
    }

    /// <summary>Called when the voice has stopped and the short pause after it is over.</summary>
    private void OpenFollowUp()
    {
        if (State == MicState.Thinking) return; // more of the answer is coming
        bool answer = _answering && _spoke;
        _answering = _spoke = false;
        if (!answer && _questions.Open is not { Heard: false }) return;
        if (!NoticeAccepted || !MicWorks || Muted || _questions.AwaitingYesNo || _questions.AwaitingClick || InWindow || _pushToTalk) return;
        if (_questions.Open is null && !FollowUpOn) return;
        if (_services.Windows.MicUsedByOtherApp) return; // a call or a recording: whatever is said is for that
        if (_questions.Open is { } question) question.Heard = true;
        _followEnds = Now + (_questions.Open is null ? FollowUpTime : TimeSpan.FromSeconds(Math.Max(10, FollowUpTime.TotalSeconds)));
        _toldName = false;
        SetFollowUp(open: true);
        FollowUpTick();
        _followTimer.Start();
        State = MicState.FollowUp;
    }

    private void FollowUpTick()
    {
        var left = _followEnds - Now;
        if (left <= TimeSpan.Zero && _listener?.InSpeech != true && _deciding == 0) { EndFollowUp(); return; } // someone still talking may finish
        FollowUp.Seconds = (int)Math.Ceiling(Math.Max(0, left.TotalSeconds));
        FollowUp.Share = Math.Clamp(left / (_questions.Open is null ? FollowUpTime : TimeSpan.FromSeconds(Math.Max(10, FollowUpTime.TotalSeconds))), 0, 1);
    }

    /// <param name="keepQuestion">What was asked still stands. Otherwise nobody answered it in time.</param>
    private void EndFollowUp(bool keepQuestion = false)
    {
        _followTimer.Stop();
        if (!FollowUpOpen) return;
        SetFollowUp(open: false);
        if (State == MicState.FollowUp) State = Resting;
        if (!keepQuestion && _questions.Open is { Heard: true }) _questions.Drop();
    }

    /// <summary>VoiceDash begins to speak. A question that wasn't answered yet gets its time again afterwards.</summary>
    private void PauseFollowUp()
    {
        if (_answering) _spoke = true;
        if (!FollowUpOpen) return;
        if (_questions.Open is { } question) question.Heard = false;
        EndFollowUp();
    }

    /// <summary>A phrase in the window that isn't carried out. What was said isn't written down.</summary>
    private void NotAFollowUp(FollowUpKind kind)
    {
        if (kind == FollowUpKind.Close) { _questions.Drop(); EndFollowUp(); }
        else if (kind == FollowUpKind.NeedsName && !_toldName)
        {
            _toldName = true;
            Show($"Say “{Wording.Capitalize(_settings.WakeWord)}” first for that.");
        }
    }

    // ---------- the clock: timers, reminders and what's planned ----------

    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <summary>Something to show even when the window is hidden: a title and a text.</summary>
    public event Action<string, string>? NotificationRequested { add => Speaking.Notified += value; remove => Speaking.Notified -= value; }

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
    private bool Idle => _skillRuns.Current is null && !_thinking.Busy && !_questions.Pending && !InWindow && !_pushToTalk && !FollowUpOpen
        && !_speaker.IsSpeaking && _listener?.InSpeech != true && State is not (MicState.Thinking or MicState.Heard or MicState.Speaking);

    // ---------- a microphone that's turned down ----------

    private readonly QuietMicrophone _quiet = new();

    /// <param name="wav">A phrase with words in it, or null to look at the level set in Windows.</param>
    private void CheckMicLevel(byte[]? wav)
    {
        bool tell = wav is null
            ? _quiet.Input(_services.Windows.MicLevel())
            : wav.Length > 44 + 3200 && _quiet.Heard(WavAudio.SpeechLevel(wav.AsSpan(44)));
        if (!tell) return;
        var level = _services.Windows.MicLevel();
        var why = level is { Muted: true } ? "Windows has your microphone muted." : level is { Percent: < QuietMicrophone.LowInput } low
            ? $"Windows has your microphone turned down to {low.Percent} percent." : "Your microphone is very quiet, so I may miss words.";
        var asked = _questions.Ask(why + " Open the Windows sound settings?", _understanding.YesNo(Opener.SoundSettings), speak: false, buttons: true);
        asked.Heard = true; // answered with a click or by name; nothing listens for it
    }
}
