namespace VoiceDash.Core.Tests;

/// <summary>Who asks, for tests: somebody on a PC with nothing special set, unless a test says otherwise.</summary>
internal static class Asking
{
    public static readonly PolicyRules Developer = PolicyRules.From(new UserChoices()), Restricted = PolicyRules.From(new UserChoices { Profile = PolicyProfile.Restricted });

    public static Asker By(CommandSource source, PolicyRules? rules = null, bool followUp = false, bool unattended = false, bool untrusted = false, CancellationToken stop = default) =>
        new(source, rules ?? Developer, followUp, unattended, untrusted, stop);

    private static readonly DateTimeOffset T0 = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);

    /// <summary>The owner saw the card for it, and clicked Approve.</summary>
    public static Approval Clicked(PolicyAction action)
    {
        var gate = new InputGate();
        var ticket = gate.Begin(action, T0)!;
        Assert.Equal(ApprovalOutcome.Approved, gate.Click(ticket, approve: true, T0.AddSeconds(2)));
        return ticket.Yes!;
    }

    public static readonly WindowInfo Notepad = new(1, "notepad", "Notepad", "Untitled - Notepad"), ClaudeCode = new(2, "WindowsTerminal", "CASCADIA_HOSTING_WINDOW_CLASS", ActionPolicy.BuildWindowTitle);

    /// <summary>All that the rules want to know, so that they allow it once the owner has clicked.</summary>
    public static PolicyRequest For(PolicyAction action, Asker by) => new(action, by,
        action is PolicyAction.CodeApprove or PolicyAction.CodeReview ? ClaudeCode : Notepad, new FieldInfo(FieldKind.Text), Text: "x", Key: "tab");

    /// <summary>A permit from before the owner pressed Stop.</summary>
    public static Permit Stopped(PolicyAction action) => Ruling.On(For(action, By(CommandSource.Voice, stop: new CancellationToken(canceled: true))), Clicked(action)).Permit;

    /// <summary>The same for a step that said it needs a click.</summary>
    public static ApprovedStep Clicked(StepResult step) => new(step.Window!, Clicked(step.Action));

    /// <summary>The owner was asked whether to close an app, and said yes.</summary>
    public static Approval SaidYes()
    {
        var gate = new ConfirmationGate();
        gate.Request(new VoiceCommand(CommandKind.Close, "Notepad"), T0);
        return gate.Resolve(new VoiceCommand(CommandKind.Confirm), T0.AddSeconds(2)).Yes!;
    }
}
