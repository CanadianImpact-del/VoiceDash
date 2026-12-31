namespace VoiceDash.Core;

/// <summary>Simulated input that wasn't sent, with the reason in words for the user.</summary>
public sealed class InputRefusedException(string message) : Exception(message);

public enum ApprovalOutcome
{
    Approved,
    Cancelled,
    Expired,
    /// <summary>Another question's button, or one that was answered already.</summary>
    NotPending,
    /// <summary>Clicked within a blink of appearing: the click was meant for something else.</summary>
    TooSoon,
}

/// <summary>A question that only a click can answer.</summary>
/// <param name="Longest">How long the click may take, when there is more to read than usual.</param>
public sealed record ApprovalTicket(Guid Id, PolicyAction Action, DateTimeOffset AskedAt, TimeSpan? Longest = null)
{
    /// <summary>There once the owner has clicked Approve.</summary>
    public Approval? Yes { get; internal set; }
}

/// <summary>
/// Holds the question that waits for a click, and lets no simulated key or mouse input out while there is one,
/// so VoiceDash can't press its own button. All simulated input goes through <see cref="Send"/>.
/// </summary>
public sealed class InputGate(TimeSpan? timeout = null)
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan MinimumShown = TimeSpan.FromMilliseconds(600);
    private readonly TimeSpan _timeout = timeout ?? DefaultTimeout;
    private readonly object _lock = new();
    private ApprovalTicket? _pending;

    public TimeSpan Timeout => _timeout;
    public bool Pending { get { lock (_lock) return _pending is not null; } }

    /// <summary>Starts waiting for a click. Null while another question is open: one at a time, so a button never changes meaning.</summary>
    /// <param name="action">What the click is for. The approval is good for nothing else.</param>
    public ApprovalTicket? Begin(PolicyAction action, DateTimeOffset now, TimeSpan? longest = null)
    {
        lock (_lock) return _pending is not null ? null : _pending = new ApprovalTicket(Guid.NewGuid(), action, now, longest);
    }

    /// <summary>The user clicked a button on the card. The only way to an approval.</summary>
    public ApprovalOutcome Click(ApprovalTicket ticket, bool approve, DateTimeOffset now)
    {
        lock (_lock)
        {
            if (_pending != ticket) return ApprovalOutcome.NotPending;
            var shown = now - ticket.AskedAt;
            if (approve && shown < MinimumShown) return ApprovalOutcome.TooSoon;
            _pending = null;
            if (shown > (ticket.Longest ?? _timeout)) return ApprovalOutcome.Expired;
            if (!approve) return ApprovalOutcome.Cancelled;
            ticket.Yes = new Approval(ticket.Action, PolicyDecision.AskPhysically);
            return ApprovalOutcome.Approved;
        }
    }

    /// <summary>Drops the question without approving it. Saying "no" may do this; nothing said can approve.</summary>
    public bool Cancel(ApprovalTicket? ticket = null)
    {
        lock (_lock)
        {
            if (_pending is null || (ticket is not null && _pending != ticket)) return false;
            _pending = null;
            return true;
        }
    }

    /// <summary>Runs something that sends simulated input, unless a click is being waited for. No question can open while it runs.</summary>
    /// <param name="permit">For what the input does. It's no good any more once the owner has pressed Stop.</param>
    public void Send(Permit permit, Action input)
    {
        lock (_lock)
        {
            permit.StillWanted();
            if (_pending is not null) throw new InputRefusedException("I'm waiting for your click in VoiceDash, so I can't do that yet.");
            input();
        }
    }
}
