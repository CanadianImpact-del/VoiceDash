namespace VoiceDash.Core;

public enum GateOutcome { NothingPending, Approved, Cancelled, Expired, Superseded }

/// <param name="Yes">There when it was approved.</param>
public sealed record GateResult(GateOutcome Outcome, VoiceCommand? Action = null, Approval? Yes = null);

/// <summary>Holds a risky action (closing an app, anything Claude wants to run) until the user says yes or no.</summary>
public sealed class ConfirmationGate
{
    private readonly TimeSpan _timeout;
    private VoiceCommand? _pending;
    private DateTimeOffset _askedAt;

    public ConfirmationGate(TimeSpan? timeout = null)
    {
        _timeout = timeout ?? TimeSpan.FromSeconds(15);
        if (_timeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(timeout));
    }

    public VoiceCommand? Pending => _pending;

    public static bool RequiresConfirmation(VoiceCommand command) => command.Kind == CommandKind.Close;

    /// <summary>The same rule for something a model asks for.</summary>
    public static bool RequiresConfirmation(ToolDefinition tool) => tool.Risk == ToolRisk.Destructive;

    /// <summary>Asks about a new action. Replaces any earlier question.</summary>
    public void Request(VoiceCommand action, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(action);
        _pending = action;
        _askedAt = now;
    }

    public GateResult Resolve(VoiceCommand reply, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(reply);
        if (_pending is null) return new GateResult(GateOutcome.NothingPending);

        var action = _pending;
        if (now - _askedAt > _timeout)
        {
            _pending = null;
            return new GateResult(GateOutcome.Expired, action);
        }

        switch (reply.Kind)
        {
            case CommandKind.Confirm:
                _pending = null;
                return new GateResult(GateOutcome.Approved, action, new Approval(ActionPolicy.Of(action), PolicyDecision.AskByVoice));
            case CommandKind.Deny:
                _pending = null;
                return new GateResult(GateOutcome.Cancelled, action);
            case CommandKind.None:
                return new GateResult(GateOutcome.NothingPending); // silence or noise: keep waiting
            default:
                _pending = null; // a new command drops the question; the caller runs the new one
                return new GateResult(GateOutcome.Superseded, action);
        }
    }
}
