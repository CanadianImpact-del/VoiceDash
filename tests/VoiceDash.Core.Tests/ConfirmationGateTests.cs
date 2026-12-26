using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class ConfirmationGateTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);
    private static readonly VoiceCommand CloseDiscord = new(CommandKind.Close, "discord");
    private static readonly VoiceCommand Yes = new(CommandKind.Confirm);
    private static readonly VoiceCommand No = new(CommandKind.Deny);

    [Fact]
    public void Closing_needs_confirmation_launching_does_not()
    {
        Assert.True(ConfirmationGate.RequiresConfirmation(CloseDiscord));
        Assert.False(ConfirmationGate.RequiresConfirmation(new VoiceCommand(CommandKind.Launch, "chrome")));
    }

    [Fact]
    public void Yes_approves_the_pending_action_once()
    {
        var gate = new ConfirmationGate();
        gate.Request(CloseDiscord, T0);

        var first = gate.Resolve(Yes, T0.AddSeconds(3));
        Assert.Equal(GateOutcome.Approved, first.Outcome);
        Assert.Equal(CloseDiscord, first.Action);

        // A second "yes" must not close it again.
        Assert.Equal(GateOutcome.NothingPending, gate.Resolve(Yes, T0.AddSeconds(4)).Outcome);
    }

    [Fact]
    public void No_cancels()
    {
        var gate = new ConfirmationGate();
        gate.Request(CloseDiscord, T0);
        Assert.Equal(GateOutcome.Cancelled, gate.Resolve(No, T0.AddSeconds(1)).Outcome);
        Assert.Null(gate.Pending);
    }

    [Fact]
    public void Yes_with_nothing_pending_does_nothing()
    {
        Assert.Equal(GateOutcome.NothingPending, new ConfirmationGate().Resolve(Yes, T0).Outcome);
    }

    [Fact]
    public void Late_yes_expires_instead_of_approving()
    {
        var gate = new ConfirmationGate(TimeSpan.FromSeconds(15));
        gate.Request(CloseDiscord, T0);
        Assert.Equal(GateOutcome.Expired, gate.Resolve(Yes, T0.AddSeconds(16)).Outcome);
        Assert.Null(gate.Pending);
    }

    [Fact]
    public void Yes_exactly_at_the_timeout_still_counts()
    {
        var gate = new ConfirmationGate(TimeSpan.FromSeconds(15));
        gate.Request(CloseDiscord, T0);
        Assert.Equal(GateOutcome.Approved, gate.Resolve(Yes, T0.AddSeconds(15)).Outcome);
    }

    [Fact]
    public void Background_noise_keeps_waiting()
    {
        var gate = new ConfirmationGate();
        gate.Request(CloseDiscord, T0);
        gate.Resolve(VoiceCommand.Nothing, T0.AddSeconds(1));
        Assert.Equal(CloseDiscord, gate.Pending);
    }

    [Fact]
    public void A_different_command_drops_the_question()
    {
        var gate = new ConfirmationGate();
        gate.Request(CloseDiscord, T0);
        var result = gate.Resolve(new VoiceCommand(CommandKind.Launch, "chrome"), T0.AddSeconds(2));
        Assert.Equal(GateOutcome.Superseded, result.Outcome);
        Assert.Null(gate.Pending);
    }

    [Fact]
    public void A_new_request_replaces_the_old_one()
    {
        var gate = new ConfirmationGate();
        gate.Request(CloseDiscord, T0);
        var closeSteam = new VoiceCommand(CommandKind.Close, "steam");
        gate.Request(closeSteam, T0.AddSeconds(1));
        Assert.Equal(closeSteam, gate.Resolve(Yes, T0.AddSeconds(2)).Action);
    }

    [Fact]
    public void Clock_going_backwards_does_not_expire()
    {
        var gate = new ConfirmationGate();
        gate.Request(CloseDiscord, T0);
        Assert.Equal(GateOutcome.Approved, gate.Resolve(Yes, T0.AddMinutes(-5)).Outcome);
    }

    [Fact]
    public void Zero_or_negative_timeout_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ConfirmationGate(TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ConfirmationGate(TimeSpan.FromSeconds(-1)));
    }
}
