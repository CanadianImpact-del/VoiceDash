using System.Diagnostics;
using System.Net.Http;
using System.Windows.Threading;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>
/// Turns everything said near the microphone into words, on this PC. A phrase counts when it starts with the wake word (or "hey Claude"),
/// or when VoiceDash is expecting words: after the wake word on its own, after the hotkey, or while waiting for an answer.
/// </summary>
internal sealed class Transcribing
{
    private readonly IMicrophone? _microphone;
    private readonly SpeechModels _models;
    private readonly Listening _listening;
    private readonly QuietMic _quiet;
    private readonly Questions _questions;
    private readonly Understanding _understanding;
    private readonly AppList _apps;
    private readonly StopSwitch _stop;
    private readonly Speaking _speaking;
    private readonly TimeProvider _clock;
    private readonly DispatcherTimer _guessTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool _started, _guessing;
    private int _phrases;

    public Transcribing(Dispatcher ui, IMicrophone? microphone, SpeechModels models, Listening listening, QuietMic quiet, Questions questions, Understanding understanding, AppList apps, StopSwitch stop, Speaking speaking, TimeProvider clock)
    {
        (_microphone, _models, _listening, _quiet, _questions, _understanding, _apps, _stop, _speaking, _clock) = (microphone, models, listening, quiet, questions, understanding, apps, stop, speaking, clock);
        _guessTimer.Tick += (_, _) => Guess();
        listening.Accepted += Start;
        if (microphone is null) return;
        microphone.PhraseStarted += () => ui.BeginInvoke(PhraseStarted);
        microphone.PhraseEnded += wav => ui.BeginInvoke(() => PhraseEnded(wav));
    }

    /// <summary>A phrase is being turned into words.</summary>
    public bool Busy => _phrases > 0;

    /// <summary>Starts the microphone, once, and only when the notice was accepted.</summary>
    public void Start()
    {
        if (_microphone is null || !_listening.NoticeAccepted || _started) return;
        _started = true;
        _ = StartAsync(_microphone);
    }

    private async Task StartAsync(IMicrophone microphone)
    {
        // Longer each time, and then every hour: a download begins at the beginning again, and the connection may cost something.
        int[] minutes = [1, 2, 5, 15, 60];
        for (int failed = 0; ; failed++)
            try
            {
                await _models.LoadAsync();
                await microphone.StartAsync();
                break;
            }
            catch (Exception ex)
            {
                AppPaths.LogError("Starting voice", ex);
                _listening.DidntStart();
                // A file that isn't what it should be won't be the next time either, and neither will anything that isn't the connection.
                if (ex is DownloadRejectedException or not (HttpRequestException or IOException))
                {
                    var why = ex is DownloadRejectedException or MissingInWindowsException ? ex.Message + " " : "";
                    _speaking.Show($"I couldn't start listening. {why}Restart VoiceDash to try again. Typing still works.");
                    return;
                }
                if (failed == 0) _speaking.Show("I couldn't start listening. Check your internet connection: the speech models download once. I'll keep trying, and you can type meanwhile.");
                await Task.Delay(TimeSpan.FromMinutes(minutes[Math.Min(failed, minutes.Length - 1)]), _clock);
                _listening.StartsAgain();
            }
        await _models.WarmUpAsync();
        await _models.LoadAccurateAsync();
    }

    // Without hints while waiting for yes or no: a list of answers in the hint makes Whisper "hear" them in silence.
    private string Hint => _questions.AwaitingYesNo ? "" :
        $"{_understanding.Name}open Notepad. {_understanding.Name}what's the weather in Toronto? Hey Claude, what time is it? " +
        "Apps: " + string.Join(", ", _apps.All.Select(a => a.Name)) + ".";

    private Heard Route(string raw) => Hearing.Route(raw, _listening.Expected, _understanding.Parser);

    /// <summary>VoiceDash asked something, and this is no answer to that.</summary>
    private bool BesidesTheQuestion(Heard routed, string raw) => routed.FollowUp && _questions.Open is not null && _questions.AnswerTo(_understanding.WithoutName(raw)) is null;

    private void PhraseStarted()
    {
        if (!_listening.Wanted) return;
        _listening.TalkBegan();
        if (_models.Fast) _guessTimer.Start(); // on a slower PC, this would hold up the final words
    }

    /// <summary>While someone talks, shows a quick guess at the words, if they're for VoiceDash.</summary>
    private async void Guess()
    {
        if (_microphone is not { InSpeech: true } || !_listening.MicLive) { _guessTimer.Stop(); return; }
        if (_guessing || _listening.Sending || _microphone.CurrentPhrase() is not { } wav) return;
        _guessing = true;
        var raw = await _models.GuessAsync(wav, Hint);
        _guessing = false;

        if (raw is null || _listening.Muted || _listening.Sending || !_microphone.InSpeech) return;
        var routed = Route(raw);
        if (BesidesTheQuestion(routed, raw)) return;
        if ((routed.Send ?? routed.Window) is { } shown) _listening.Guess(shown.TrimEnd('.', ' ') + "…");
    }

    private async void PhraseEnded(byte[] wav)
    {
        _guessTimer.Stop();
        if (!_listening.Wanted) return; // with the wake word off, what's said by the way isn't even turned into words
        var stop = _stop.Token;
        var clock = Stopwatch.StartNew();
        _phrases++;
        var raw = await _models.WordsAsync(wav, Hint);
        _phrases--;
        var routed = raw is null ? default : Route(raw);
        // Words that aren't an answer to the question asked are nobody's business.
        if (raw is not null && BesidesTheQuestion(routed, raw))
            routed = new Heard(null, null, Judged: FollowUp.Judge(raw, _understanding.Parser) == FollowUpKind.Close ? FollowUpKind.Close : FollowUpKind.Ignore);
        Log(routed, raw, clock.ElapsedMilliseconds, (wav.Length - 44) / (2.0 * SpeechSegmenter.SampleRate));

        if (_listening.Muted || stop.IsCancellationRequested) { _listening.DropDraft(); return; }
        if (raw is not null && !Transcript.IsPhantom(raw)) _quiet.Check(wav);
        if (routed.Window is { } prefix) _listening.OpenWindow(prefix);
        else if (routed.Send is { } words) _listening.Send(words, routed.FollowUp);
        else _listening.Ignore(routed.Judged);
    }

    /// <summary>
    /// Speech that wasn't for VoiceDash isn't written down anywhere, only whether it was a command by itself: then the name may have been
    /// missed. Most talk isn't one, and would be a question for Claude.
    /// </summary>
    /// <param name="length">Of the phrase, in seconds, with a moment before and after it.</param>
    private void Log(Heard routed, string? raw, long time, double length)
    {
        bool IsCommand(string said) => _understanding.Parser.Parse(said).Kind is not (CommandKind.None or CommandKind.AskClaude or CommandKind.Confirm or CommandKind.Deny);
        string Words(string said) => Policies.Current.LogHeardWords ? $"\"{_understanding.Parser.ForLog(said)}\"" : "for VoiceDash";
        var took = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{time,5} ms for {length:0.0} s");
        VoiceLog.Write(routed.Send is { } s ? $"heard   {took}  {Words(s)}{(routed.FollowUp ? " (without the name)" : "")}"
            : routed.Window is { } w ? $"heard   {took}  {Words(w.TrimEnd(',', ' '))} (listening)"
            : $"ignored {took}  {(raw is null ? "no words" : IsCommand(raw) ? "a command, without my name" : "not addressed to me")}");
    }
}
