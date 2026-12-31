using VoiceDash.Core;
using static VoiceDash.Core.Tests.ActionPolicyTests;

namespace VoiceDash.Core.Tests;

public class GuardedKeyboardTests
{
    /// <summary>A PC whose windows change when a test says so. Input goes through a real gate, as in the app.</summary>
    private sealed class FakePc : IKeyboardTarget
    {
        public InputGate Gate = new();
        public WindowInfo? Current = Notepad;
        public FieldInfo Box = new(FieldKind.Text);
        public List<string> Sent = [];
        public List<WindowInfo> SentTo = [], ToFront = [];
        public Action? WhileReadingField, AfterTyping;
        public WindowInfo? Top() => Current;
        public WindowInfo? Foreground() => Current;
        public bool Focus(Permit permit, WindowInfo window)
        {
            permit.Check(PolicyAction.WindowControl, permit.By.Rules, window);
            ToFront.Add(window);
            Current = window;
            return true;
        }
        public FieldInfo Field() { WhileReadingField?.Invoke(); return Box; }
        public void Type(Permit permit, WindowInfo window, string text)
        {
            permit.Check(PolicyAction.TypeText, permit.By.Rules, window, text);
            Gate.Send(permit, () => { Sent.Add(text); SentTo.Add(window); });
            AfterTyping?.Invoke();
        }
        public void Press(Permit permit, WindowInfo window, string key)
        {
            permit.Check(key == "enter" ? PolicyAction.PressEnter : PolicyAction.PressKey, permit.By.Rules, window, key: key);
            Gate.Send(permit, () => { Sent.Add($"<{key}>"); SentTo.Add(window); });
        }
    }

    [Fact]
    public void The_PowerShell_phrase_does_nothing()
    {
        // As the app runs it: open, type, press Enter.
        var commands = new CommandParser("dwayne").ParseAll("Dwayne, open PowerShell and type whoami and press enter");
        Assert.Contains(commands, c => c.Kind == CommandKind.TypeText);
        var pc = new FakePc { Current = PowerShell };
        var keyboard = new GuardedKeyboard(pc);
        foreach (var source in Enum.GetValues<CommandSource>())
        {
            Assert.Equal(StepStatus.Refused, keyboard.Type("whoami", Asking.By(source)).Status);
            Assert.Equal(StepStatus.Refused, keyboard.Press("enter", Asking.By(source)).Status);
        }
        Assert.Empty(pc.Sent);
        Assert.Empty(pc.ToFront); // it doesn't need to come forward for that
    }

    [Fact]
    public void Typing_runs_and_Enter_waits_for_a_click()
    {
        var pc = new FakePc();
        var keyboard = new GuardedKeyboard(pc);
        Assert.Equal(StepStatus.Done, keyboard.Type("hello", Asking.By(CommandSource.Voice)).Status);
        var enter = keyboard.Press("enter", Asking.By(CommandSource.Voice));
        Assert.Equal(StepStatus.NeedsClick, enter.Status);
        Assert.Contains("Untitled - Notepad", enter.Message);
        Assert.Equal(["hello"], pc.Sent);

        Assert.Equal(StepStatus.Done, keyboard.Press("enter", Asking.By(CommandSource.Voice), Asking.Clicked(enter)).Status);
        Assert.Equal(["hello", "<enter>"], pc.Sent);
    }

    [Fact]
    public void Stop_counts_until_the_first_key()
    {
        using var stop = new CancellationTokenSource();
        var pc = new FakePc { WhileReadingField = stop.Cancel };
        var by = Asking.By(CommandSource.Voice, stop: stop.Token);
        Assert.Contains("you pressed Stop", Assert.Throws<InputRefusedException>(() => new GuardedKeyboard(pc).Type("hello", by)).Message);
        Assert.Empty(pc.Sent);

        pc.Current = PowerShell;
        Assert.Throws<InputRefusedException>(() => new GuardedKeyboard(pc).Press("tab", by, new(Notepad, Asking.Clicked(PolicyAction.PressKey))));
        Assert.Equal(PowerShell, pc.Current); // Notepad doesn't even come to the front
        Assert.Empty(pc.Sent);
    }

    [Fact]
    public void An_approval_is_for_the_window_on_the_card()
    {
        var pc = new FakePc();
        var keyboard = new GuardedKeyboard(pc);
        var enter = keyboard.Press("enter", Asking.By(CommandSource.Voice));
        pc.Current = Chrome; // on top by the time of the click
        Assert.Equal(StepStatus.Done, keyboard.Press("enter", Asking.By(CommandSource.Voice), Asking.Clicked(enter)).Status);
        Assert.Equal([Notepad], pc.SentTo);
    }

    [Fact]
    public void Each_step_looks_at_the_window_again()
    {
        // The words open a terminal, so the Enter that follows lands there.
        var pc = new FakePc { Current = Chrome };
        pc.AfterTyping = () => pc.Current = PowerShell;
        var keyboard = new GuardedKeyboard(pc);
        Assert.Equal(StepStatus.Done, keyboard.Type("hello", Asking.By(CommandSource.Voice)).Status);
        Assert.Equal(StepStatus.Refused, keyboard.Press("enter", Asking.By(CommandSource.Voice)).Status);
        Assert.Equal(["hello"], pc.Sent);
    }

    [Fact]
    public void A_window_that_changes_just_before_typing_stops_it()
    {
        var pc = new FakePc();
        pc.WhileReadingField = () => pc.Current = Chrome;
        Assert.Equal(StepStatus.Refused, new GuardedKeyboard(pc).Type("hello", Asking.By(CommandSource.Voice)).Status);
        pc.WhileReadingField = () => pc.Current = null;
        pc.Current = Notepad;
        Assert.Equal(StepStatus.Refused, new GuardedKeyboard(pc).Type("hello", Asking.By(CommandSource.Voice)).Status);
        Assert.Empty(pc.Sent);
    }

    [Fact]
    public void An_approval_does_not_lift_a_block()
    {
        var pc = new FakePc { Box = new(FieldKind.Unreadable) };
        var keyboard = new GuardedKeyboard(pc);
        var asked = keyboard.Type("hello", Asking.By(CommandSource.Voice));
        Assert.Equal(StepStatus.NeedsClick, asked.Status);
        pc.Box = new(FieldKind.Password); // by the time of the click
        var result = keyboard.Type("hello", Asking.By(CommandSource.Voice), Asking.Clicked(asked));
        Assert.Equal(StepStatus.Refused, result.Status);
        Assert.True(result.Secret);
        Assert.Empty(pc.Sent);
    }

    [Fact]
    public void A_refusal_for_a_password_box_does_not_repeat_the_words()
    {
        var pc = new FakePc { Box = new(FieldKind.Password) };
        var result = new GuardedKeyboard(pc).Type("hunter2", Asking.By(CommandSource.Typed));
        Assert.Equal(StepStatus.Refused, result.Status);
        Assert.DoesNotContain("hunter2", result.Message);
        Assert.Equal("(typing)", new CommandParser("dwayne").ForLog("Dwayne, type hunter2"));
        Assert.Equal("(typing)", new CommandParser("dwayne").ForLog("Dwayne, open Notepad and type hunter2 and press enter"));
        Assert.Equal("Dwayne, open Notepad", new CommandParser("dwayne").ForLog("Dwayne, open Notepad"));
    }

    [Fact]
    public void Nothing_is_sent_while_a_click_is_awaited()
    {
        var pc = new FakePc();
        var ticket = pc.Gate.Begin(PolicyAction.PressEnter, DateTimeOffset.Now)!;
        Assert.Throws<InputRefusedException>(() => new GuardedKeyboard(pc).Type("hello", Asking.By(CommandSource.Typed)));
        Assert.Throws<InputRefusedException>(() => new GuardedKeyboard(pc).Press("tab", Asking.By(CommandSource.Voice)));
        Assert.Empty(pc.Sent);
        pc.Gate.Cancel(ticket);
        Assert.Equal(StepStatus.Done, new GuardedKeyboard(pc).Type("hello", Asking.By(CommandSource.Typed)).Status);
    }

    [Fact]
    public void The_restricted_profile_never_types()
    {
        var pc = new FakePc();
        Assert.Equal(StepStatus.Refused, new GuardedKeyboard(pc).Type("hello", Asking.By(CommandSource.Typed, Asking.Restricted)).Status);
        Assert.Empty(pc.Sent);
    }
}

public class InputGateTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Only_a_click_approves_and_only_once()
    {
        var gate = new InputGate();
        var ticket = gate.Begin(PolicyAction.PressEnter, T0)!;
        Assert.Equal(ApprovalOutcome.Approved, gate.Click(ticket, true, T0.AddSeconds(5)));
        Assert.Equal(ApprovalOutcome.NotPending, gate.Click(ticket, true, T0.AddSeconds(6)));
        Assert.False(gate.Pending);
    }

    [Fact]
    public void A_spoken_yes_is_ignored()
    {
        // The spoken gate and this one don't know each other: a yes resolves nothing here.
        var gate = new InputGate();
        gate.Begin(PolicyAction.PressEnter, T0);
        Assert.Equal(GateOutcome.NothingPending, new ConfirmationGate().Resolve(new VoiceCommand(CommandKind.Confirm), T0.AddSeconds(2)).Outcome);
        Assert.True(gate.Pending);
    }

    [Fact]
    public void Times_out() => Assert.Equal(ApprovalOutcome.Expired, Click(true, InputGate.DefaultTimeout + TimeSpan.FromSeconds(1)));

    [Fact]
    public void A_click_on_a_card_that_just_appeared_does_not_count()
    {
        Assert.Equal(ApprovalOutcome.TooSoon, Click(true, TimeSpan.FromMilliseconds(100)));
        Assert.Equal(ApprovalOutcome.Cancelled, Click(false, TimeSpan.FromMilliseconds(100)));
    }

    private static ApprovalOutcome Click(bool approve, TimeSpan after)
    {
        var gate = new InputGate();
        return gate.Click(gate.Begin(PolicyAction.PressEnter, T0)!, approve, T0 + after);
    }

    [Fact]
    public void One_question_at_a_time_and_an_old_button_does_nothing()
    {
        var gate = new InputGate();
        var first = gate.Begin(PolicyAction.PressEnter, T0)!;
        Assert.Null(gate.Begin(PolicyAction.PressEnter, T0.AddSeconds(1)));
        Assert.True(gate.Cancel(first));
        gate.Begin(PolicyAction.PressEnter, T0.AddSeconds(2));
        Assert.Equal(ApprovalOutcome.NotPending, gate.Click(first, true, T0.AddSeconds(3)));
        Assert.Null(first.Yes);
        Assert.False(gate.Cancel(first));
        Assert.True(gate.Pending);
    }

    [Fact]
    public void Only_an_approving_click_in_time_leaves_a_yes()
    {
        foreach (var (approve, after) in from approve in new[] { true, false } from after in new[] { 0.1, 5, 31 } select (approve, TimeSpan.FromSeconds(after)))
        {
            var gate = new InputGate();
            var ticket = gate.Begin(PolicyAction.PressEnter, T0)!;
            Assert.Equal(gate.Click(ticket, approve, T0 + after) == ApprovalOutcome.Approved, ticket.Yes is not null);
        }
    }

    [Fact]
    public void A_card_with_more_to_read_waits_longer()
    {
        ApprovalOutcome After(TimeSpan time)
        {
            var gate = new InputGate();
            return gate.Click(gate.Begin(PolicyAction.RunSkill, T0, longest: TimeSpan.FromMinutes(3))!, true, T0 + time);
        }
        Assert.Equal(ApprovalOutcome.Approved, After(InputGate.DefaultTimeout + TimeSpan.FromSeconds(1)));
        Assert.Equal(ApprovalOutcome.Approved, After(TimeSpan.FromMinutes(3)));
        Assert.Equal(ApprovalOutcome.Expired, After(TimeSpan.FromMinutes(3) + TimeSpan.FromSeconds(1)));
    }
}
