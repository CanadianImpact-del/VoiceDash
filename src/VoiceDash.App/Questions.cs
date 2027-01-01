using System.Windows.Threading;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>A question whose answer is taken without the wake word. An answer means only that: it approves nothing.</summary>
/// <param name="Understand">What to do with an answer, or null when the words aren't one.</param>
internal sealed record OpenQuestion(Func<string, Action?> Understand, LogEntry Card)
{
    /// <summary>The time for a spoken answer has begun.</summary>
    public bool Heard { get; set; }
    public Action? GivenUp { get; init; }
}

/// <summary>
/// What VoiceDash asks its owner, and how long it waits. There are three kinds: a question that any words may answer, a yes or no
/// before an app is closed, and a card that only a click can approve.
/// </summary>
internal sealed class Questions
{
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(15);

    private readonly Speaking _speaking;
    private readonly History _history;
    private readonly InputGate _clicks;
    private readonly TimeProvider _clock;
    private readonly Func<PolicyRules> _rules;
    private readonly Func<IntPtr, string, Task<string?>> _hello;
    private readonly ConfirmationGate _closing = new(CloseTimeout);
    private readonly DispatcherTimer _closeTimer = new() { Interval = CloseTimeout + TimeSpan.FromMilliseconds(200) };

    /// <param name="clicks">Holds the card that waits for a click, and all simulated input meanwhile.</param>
    /// <param name="hello">Has Windows Hello check who it is. Returns what went wrong, or null.</param>
    public Questions(Speaking speaking, History history, InputGate clicks, TimeProvider clock, Func<PolicyRules> rules, Func<IntPtr, string, Task<string?>> hello)
    {
        (_speaking, _history, _clicks, _clock, _rules, _hello) = (speaking, history, clicks, clock, rules, hello);
        _closeTimer.Tick += (_, _) => DropClosing("Timed out");
    }

    /// <summary>A yes or no counts from now on, or doesn't any more.</summary>
    public event Action? YesNoChanged;
    /// <summary>There's a card to click on, which has to be on screen.</summary>
    public event Action? ClickNeeded;
    /// <summary>"Stop" was the answer. True when that ended the skill that had asked.</summary>
    public Func<bool> StopSkill { get; init; } = () => false;

    private DateTimeOffset Now => _clock.GetLocalNow();

    /// <summary>Something waits for the owner, of whichever kind.</summary>
    public bool Pending => Open is not null || AwaitingYesNo || AwaitingClick;

    // ---------- a question that words answer ----------

    public OpenQuestion? Open { get; private set; }

    /// <param name="buttons">Shows Yes and No, for a question that needs no more than that.</param>
    public OpenQuestion Ask(string question, Func<string, Action?> understand, bool speak = true, bool buttons = false, Action? givenUp = null)
    {
        Drop();
        var card = new LogEntry(Who.VoiceDash, question, speak && _speaking.OutLoud) { AwaitingAnswer = buttons };
        var asked = Open = new OpenQuestion(understand, card) { GivenUp = givenUp };
        _speaking.Reply(card, speak);
        return asked;
    }

    public void Drop() => Drop(Open);

    public void Drop(OpenQuestion? question)
    {
        if (question is null || !ReferenceEquals(Open, question)) return;
        Open = null;
        question.Card.AwaitingAnswer = false;
        question.GivenUp?.Invoke();
    }

    /// <summary>What to do when these words are the answer to the open question. Null: they aren't.</summary>
    /// <param name="words">Without the wake word.</param>
    public Action? AnswerTo(string words) => Open?.Understand(words);

    /// <summary>True when the words were the answer to the open question, and are dealt with.</summary>
    /// <param name="text">As it was said or typed.</param>
    /// <param name="words">The same without the wake word.</param>
    public bool TryAnswer(string text, string words, bool fromVoice)
    {
        if (Open is not { } question) return false;
        if (AnswerTo(words) is not { } act)
        {
            if (FollowUp.IsDone(words))
            {
                _speaking.Show(new LogEntry(Who.You, text.Trim(), spoken: fromVoice));
                // "Stop" ends the whole skill that asked; "that's all" only leaves this question open.
                if (!TextNormalizer.Normalize(text).Contains("stop") || !StopSkill()) _speaking.Reply("Okay.");
                Drop(question);
                return true;
            }
            Drop(question); // something else was said, so the question no longer stands
            return false;
        }
        Open = null;
        question.Card.AwaitingAnswer = false;
        _speaking.Show(new LogEntry(Who.You, text.Trim(), spoken: fromVoice));
        _history.Event(fromVoice ? CommandSource.Voice : CommandSource.Typed, "answer");
        act();
        return true;
    }

    // ---------- a yes or no before an app is closed ----------

    private LogEntry? _closeCard;
    private Ruling? _closeFor;
    private (long? Event, DateTimeOffset At) _closeAsked;

    public bool AwaitingYesNo => _closing.Pending is not null;

    /// <param name="ruling">What the rules said about closing it. A yes makes that a permit.</param>
    public void AskToClose(AppEntry app, Ruling ruling)
    {
        _closing.Request(new VoiceCommand(CommandKind.Close, app.Name), Now);
        _closeFor = ruling;
        _closeCard = new LogEntry(Who.VoiceDash, $"Close {app.Name}? Say “yes” or “no”, or click below.", _speaking.OutLoud) { ConfirmFor = app, AwaitingAnswer = true };
        _speaking.Show(_closeCard);
        _speaking.Ask($"Close {app.Name}? Say yes or no.");
        _closeTimer.Stop();
        _closeTimer.Start();
        _closeAsked = (_history.Current, Now);
        YesNoChanged?.Invoke();
    }

    /// <summary>What the owner said to closing the app. Null when it was neither yes nor no: then the question no longer stands.</summary>
    /// <returns>With the permit to close it when they said yes, and without when they said no.</returns>
    public (Permit? Yes, AppEntry App)? AnswerClosing(VoiceCommand command)
    {
        var (outcome, _, yes) = _closing.Resolve(command, Now);
        if (outcome == GateOutcome.NothingPending || _closeCard is not { ConfirmFor: { } app }) return null;
        FinishClosing(outcome switch { GateOutcome.Approved => "Yes", GateOutcome.Cancelled => "No", GateOutcome.Expired => "Timed out", _ => "Skipped" });
        return outcome is GateOutcome.Approved or GateOutcome.Cancelled ? (yes is null ? null : _closeFor!.With(yes), app) : null;
    }

    public void DropClosing(string why)
    {
        _closeTimer.Stop();
        if (!AwaitingYesNo) return;
        _closing.Resolve(new VoiceCommand(CommandKind.Deny), Now); // past the timeout this reports Expired
        FinishClosing(why);
    }

    private void FinishClosing(string answer)
    {
        _closeTimer.Stop();
        if (_closeCard is null) return;
        _closeCard.AwaitingAnswer = false;
        _closeCard.Answer = answer;
        _history.Approval(_closeAsked.Event, PolicyAction.CloseApp, "yes or no", answer, Now - _closeAsked.At);
        YesNoChanged?.Invoke();
    }

    // ---------- approvals that need a click ----------

    private LogEntry? _card;
    private TaskCompletionSource<bool>? _clicked;
    private bool _checkingHello;
    private (PolicyAction Action, long? Event, DateTimeOffset Asked) _cardFor;

    public bool AwaitingClick => _clicks.Pending;

    /// <summary>Shows a card saying exactly what will happen and waits for a click on it. Null when it's cancelled or nobody clicks.</summary>
    public async Task<Approval?> ApproveAsync(PolicyAction action, string what, string? noReply = "Okay, I won't.")
    {
        // A whole skill takes a while to read.
        TimeSpan longest = action is PolicyAction.RunSkill or PolicyAction.MakeSkill or PolicyAction.ChangeMemory ? TimeSpan.FromMinutes(3) : _clicks.Timeout;
        if (_clicks.Begin(action, Now, longest) is not { } ticket)
        {
            _speaking.Reply("I'm still waiting for your click on the last question.");
            return null;
        }
        _cardFor = (action, _history.Current, Now);
        var answer = _clicked = new TaskCompletionSource<bool>();
        var card = _card = new LogEntry(Who.VoiceDash, what, _speaking.OutLoud) { Ticket = ticket, AwaitingClick = true };
        _speaking.Show(card);
        ClickNeeded?.Invoke();
        _speaking.Ask("That needs a click. Press Approve in VoiceDash if you want it.");

        while (await Task.WhenAny(answer.Task, Task.Delay(longest, _clock)) != answer.Task)
            if (!_checkingHello) { CancelClick("Timed out"); break; }
        bool approved = await answer.Task;
        if (!approved && card.Answer == "Cancelled" && noReply is not null) _speaking.Reply(noReply);
        return approved ? ticket.Yes : null;
    }

    /// <summary>The Approve and Cancel buttons. Only a real click may lead here.</summary>
    public async Task ClickAsync(LogEntry card, bool approve, IntPtr window)
    {
        if (card.Ticket is not { } ticket || !ReferenceEquals(card, _card) || _checkingHello) return;
        if (approve && _rules().ApproveWithHello)
        {
            if (Now - ticket.AskedAt < InputGate.MinimumShown) return;
            _checkingHello = true;
            string? problem;
            try { problem = await _hello(window, card.Text); }
            finally { _checkingHello = false; }
            if (problem is not null) { CancelClick("Not approved"); _speaking.Reply(problem); return; }
        }
        switch (_clicks.Click(ticket, approve, Now))
        {
            case ApprovalOutcome.Approved: FinishClick("Approved", true); break;
            case ApprovalOutcome.Cancelled: FinishClick("Cancelled", false); break;
            case ApprovalOutcome.Expired: FinishClick("Timed out", false); break;
        }
    }

    public void CancelClick(string why)
    {
        if (_card?.Ticket is { } ticket && _clicks.Cancel(ticket)) FinishClick(why, false);
    }

    private void FinishClick(string answer, bool approved)
    {
        if (_card is not { } card) return;
        _card = null;
        card.AwaitingClick = false;
        card.Answer = answer;
        _history.Approval(_cardFor.Event, _cardFor.Action, _rules().ApproveWithHello ? "click and Windows Hello" : "click", answer, Now - _cardFor.Asked);
        _clicked?.TrySetResult(approved);
    }
}
