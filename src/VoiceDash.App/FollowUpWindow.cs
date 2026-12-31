using System.Windows.Threading;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>The seconds after an answer, or after a question of VoiceDash, in which no wake word is needed.</summary>
internal sealed class FollowUpWindow : Observable
{
    private readonly AppSettings _settings;
    private readonly Questions _questions;
    private readonly IWindowsControls _pc;
    private readonly Speaking _speaking;
    private readonly TimeProvider _clock;
    private readonly Func<bool> _talking;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private DateTimeOffset _ends;
    private bool _answering; // what's being said is an answer the owner asked for, so a follow-up may come after it
    private bool _spoke;     // and it has been heard
    private bool _toldName;

    /// <param name="talking">Someone is talking, or what they said is being turned into words.</param>
    public FollowUpWindow(AppSettings settings, Questions questions, IWindowsControls pc, Speaking speaking, TimeProvider clock, Func<bool> talking)
    {
        (_settings, _questions, _pc, _speaking, _clock, _talking) = (settings, questions, pc, speaking, clock, talking);
        _timer.Tick += (_, _) => Tick();
        speaking.Unasked += () => _answering = false;
    }

    private static PolicyRules Rules => Policies.Current;

    /// <summary>After an answer. After a question it opens in any case.</summary>
    public bool On => Rules.MayWakeWord && (_settings.FollowUp ?? FollowUp.IsOn(null, Rules.Profile) && Rules.WakeWord);

    public bool Open { get; private set => Set(ref field, value); }
    /// <summary>For the countdown on screen: seconds left, and 1 down to 0.</summary>
    public int Seconds { get; private set => Set(ref field, value); }
    public double Share { get; private set => Set(ref field, value); }

    /// <summary>What's said next is an answer.</summary>
    /// <param name="aloud">Was that asked out loud? Whoever typed isn't talking to anyone.</param>
    public void Expect(bool aloud) => _answering = aloud;

    /// <summary>The voice has stopped, so this may be the time for it.</summary>
    /// <param name="free">The microphone works, and doesn't wait for anything else.</param>
    public void OpenAfterSpeaking(bool free)
    {
        bool answer = _answering && _spoke;
        _answering = _spoke = false;
        if (!answer && _questions.Open is not { Heard: false }) return;
        if (!free || _questions.AwaitingYesNo || _questions.AwaitingClick) return;
        if (_questions.Open is null && !On) return;
        if (_pc.MicUsedByOtherApp) return; // a call or a recording: whatever is said is for that
        if (_questions.Open is { } question) question.Heard = true;
        _ends = _clock.GetLocalNow() + Length;
        _toldName = false;
        Tick();
        _timer.Start();
        Open = true;
    }

    /// <summary>Whoever has to answer a question gets a little longer.</summary>
    private TimeSpan Length => TimeSpan.FromSeconds(Math.Max(_questions.Open is null ? 0 : 10, Math.Clamp(_settings.FollowUpSeconds, FollowUp.FewestSeconds, FollowUp.MostSeconds)));

    private void Tick()
    {
        var left = _ends - _clock.GetLocalNow();
        if (left <= TimeSpan.Zero && !_talking()) { Close(); return; } // someone still talking may finish
        Seconds = (int)Math.Ceiling(Math.Max(0, left.TotalSeconds));
        Share = Math.Clamp(left / Length, 0, 1);
    }

    /// <param name="keepQuestion">What was asked still stands. Otherwise nobody answered it in time.</param>
    public void Close(bool keepQuestion = false)
    {
        _timer.Stop();
        if (!Open) return;
        Open = false;
        if (!keepQuestion && _questions.Open is { Heard: true }) _questions.Drop();
    }

    /// <summary>VoiceDash begins to speak. A question that wasn't answered yet gets its time again afterwards.</summary>
    public void Pause()
    {
        if (_answering) _spoke = true;
        if (!Open) return;
        if (_questions.Open is { } question) question.Heard = false;
        Close();
    }

    /// <summary>A phrase that isn't carried out. What was said isn't written down.</summary>
    public void Refuse(FollowUpKind kind)
    {
        if (!Open) return;
        if (kind == FollowUpKind.Close) { _questions.Drop(); Close(); }
        else if (kind == FollowUpKind.NeedsName && !_toldName)
        {
            _toldName = true;
            _speaking.Show($"Say “{Wording.Capitalize(_settings.WakeWord)}” first for that.");
        }
    }
}
