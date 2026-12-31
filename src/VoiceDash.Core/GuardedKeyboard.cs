namespace VoiceDash.Core;

/// <summary>The windows and keyboard of the PC, as far as typing needs them.</summary>
public interface IKeyboardTarget
{
    /// <summary>The window the user was using before talking to VoiceDash.</summary>
    WindowInfo? Top();
    /// <summary>The window with the keyboard right now.</summary>
    WindowInfo? Foreground();
    /// <summary>Brings a window to the front. False when Windows didn't allow it.</summary>
    bool Focus(Permit permit, WindowInfo window);
    /// <summary>The control with the keyboard right now.</summary>
    FieldInfo Field();
    /// <summary>Types into the window. Throws <see cref="InputRefusedException"/> when it isn't in front anymore, or when the permit is no good any more.</summary>
    void Type(Permit permit, WindowInfo window, string text);
    void Press(Permit permit, WindowInfo window, string key);
}

public enum StepStatus { Done, Failed, Refused, NeedsClick }

/// <param name="Message">For the user. For NeedsClick, exactly what will happen.</param>
/// <param name="Window">For NeedsClick: the window the approval is for.</param>
/// <param name="Secret">The words were meant for a password or code box: remove them from the screen too.</param>
public sealed record StepResult(StepStatus Status, string Message, WindowInfo? Window = null, bool Secret = false, PolicyAction Action = PolicyAction.PressKey);

/// <summary>The owner clicked Approve on the card of a step.</summary>
/// <param name="Window">The window the card was about.</param>
public sealed record ApprovedStep(WindowInfo Window, Approval Yes);

/// <summary>
/// Types and presses keys one step at a time. Each step asks the policy when it runs, about the window and box that
/// have the keyboard at that moment, because an earlier step may have changed them.
/// </summary>
public sealed class GuardedKeyboard(IKeyboardTarget target)
{
    public static readonly IReadOnlyList<string> Keys =
        ["enter", "tab", "escape", "backspace", "space", "delete", "up", "down", "left", "right"];

    /// <param name="approved">When the owner had to click for this step, and did.</param>
    public StepResult Type(string text, Asker by, ApprovedStep? approved = null) =>
        Step(PolicyAction.TypeText, by, text, null, approved, w => $"Type “{text}” in {w.DisplayName}.", $"Typed “{text}”.");

    public StepResult Press(string key, Asker by, ApprovedStep? approved = null)
    {
        if (!Keys.Contains(key)) return new(StepStatus.Failed, $"I don't know the {key} key.");
        var name = char.ToUpperInvariant(key[0]) + key[1..];
        return Step(key == "enter" ? PolicyAction.PressEnter : PolicyAction.PressKey, by, null, key, approved,
            w => $"Press {name} in {w.DisplayName}.", $"Pressed {name}.");
    }

    private StepResult Step(PolicyAction action, Asker by, string? text, string? key, ApprovedStep? approved, Func<WindowInfo, string> describe, string done)
    {
        static StepResult Refuse(PolicyResult why) => new(StepStatus.Refused, why.Reason, Secret: why.Secret);

        var window = approved?.Window ?? target.Top();
        if (window is null) return new(StepStatus.Failed, "I don't see a window to type in.");
        // Before switching to it: a window that's never typed into doesn't need to come forward.
        if (Ruling.On(new(action, by, window, Text: text, Key: key)) is { Refused: true } blocked) return Refuse(blocked.Result);
        if (!target.Focus(Ruling.On(new(PolicyAction.WindowControl, by)).Permit, window)) return new(StepStatus.Failed, $"Windows wouldn't let me switch to {window.DisplayName}. Click it and try again.");

        var field = target.Field();
        // Looked at again after the box was read, which takes a moment.
        var now = target.Foreground();
        if (now is null || now.Handle != window.Handle || !now.Process.Equals(window.Process, StringComparison.OrdinalIgnoreCase))
            return new(StepStatus.Refused, "Another window came to the front, so I stopped.");

        var ruling = Ruling.On(new(action, by, now, field, text, key), approved?.Yes);
        if (ruling.Refused) return Refuse(ruling.Result);
        if (ruling.Given is not { } permit) return new(StepStatus.NeedsClick, $"{describe(now)} {ruling.Result.Reason}", now, Action: action);

        if (text is not null) target.Type(permit, now, text);
        else target.Press(permit, now, key!);
        return new(StepStatus.Done, done);
    }
}
