namespace VoiceDash.Core;

/// <summary>The windows and keyboard of the PC, as far as typing needs them.</summary>
public interface IKeyboardTarget
{
    /// <summary>The window the user was using before talking to VoiceDash.</summary>
    WindowInfo? Top();
    /// <summary>The window with the keyboard right now.</summary>
    WindowInfo? Foreground();
    /// <summary>Brings a window to the front. False when Windows didn't allow it.</summary>
    bool Focus(WindowInfo window);
    /// <summary>The control with the keyboard right now.</summary>
    FieldInfo Field();
    /// <summary>Types into the window. Throws <see cref="InputRefusedException"/> when it isn't in front anymore.</summary>
    void Type(WindowInfo window, string text);
    void Press(WindowInfo window, string key);
}

public enum StepStatus { Done, Failed, Refused, NeedsClick }

/// <param name="Message">For the user. For NeedsClick, exactly what will happen.</param>
/// <param name="Window">For NeedsClick: the window the approval is for.</param>
/// <param name="Secret">The words were meant for a password or code box: remove them from the screen too.</param>
public sealed record StepResult(StepStatus Status, string Message, WindowInfo? Window = null, bool Secret = false, PolicyAction Action = PolicyAction.PressKey);

/// <summary>
/// Types and presses keys one step at a time. Each step asks the policy when it runs, about the window and box that
/// have the keyboard at that moment, because an earlier step may have changed them.
/// </summary>
public sealed class GuardedKeyboard(IKeyboardTarget target)
{
    public static readonly IReadOnlyList<string> Keys =
        ["enter", "tab", "escape", "backspace", "space", "delete", "up", "down", "left", "right"];

    /// <param name="approvedFor">The window the user clicked Approve for, from an earlier NeedsClick.</param>
    /// <param name="stop">Emergency stop. It counts until the moment before the first key.</param>
    public StepResult Type(string text, Asker by, WindowInfo? approvedFor = null, CancellationToken stop = default) =>
        Step(PolicyAction.TypeText, by, text, null, approvedFor, stop, w => $"Type “{text}” in {w.DisplayName}.", $"Typed “{text}”.");

    public StepResult Press(string key, Asker by, WindowInfo? approvedFor = null, CancellationToken stop = default)
    {
        if (!Keys.Contains(key)) return new(StepStatus.Failed, $"I don't know the {key} key.");
        var name = char.ToUpperInvariant(key[0]) + key[1..];
        return Step(key == "enter" ? PolicyAction.PressEnter : PolicyAction.PressKey, by, null, key, approvedFor, stop,
            w => $"Press {name} in {w.DisplayName}.", $"Pressed {name}.");
    }

    private StepResult Step(PolicyAction action, Asker by, string? text, string? key, WindowInfo? approvedFor, CancellationToken stop,
        Func<WindowInfo, string> describe, string done)
    {
        PolicyResult Ask(WindowInfo? window, FieldInfo? field) =>
            ActionPolicy.Decide(new PolicyRequest(action, by, window, field, text, key));
        static StepResult Refuse(PolicyResult why) => new(StepStatus.Refused, why.Reason, Secret: why.Secret);

        var window = approvedFor ?? target.Top();
        if (window is null) return new(StepStatus.Failed, "I don't see a window to type in.");
        // Before switching to it: a window that's never typed into doesn't need to come forward.
        if (Ask(window, null) is { Decision: PolicyDecision.Block } blocked) return Refuse(blocked);
        stop.ThrowIfCancellationRequested();
        if (!target.Focus(window)) return new(StepStatus.Failed, $"Windows wouldn't let me switch to {window.DisplayName}. Click it and try again.");

        var field = target.Field();
        // Looked at again after the box was read, which takes a moment.
        var now = target.Foreground();
        if (now is null || now.Handle != window.Handle || !now.Process.Equals(window.Process, StringComparison.OrdinalIgnoreCase))
            return new(StepStatus.Refused, "Another window came to the front, so I stopped.");

        var decision = Ask(now, field);
        if (decision.Decision == PolicyDecision.Block) return Refuse(decision);
        if (decision.Decision != PolicyDecision.Allow && approvedFor is null)
            return new(StepStatus.NeedsClick, $"{describe(now)} {decision.Reason}", now, Action: action);

        stop.ThrowIfCancellationRequested(); // getting to the window and looking at its box took a moment
        if (text is not null) target.Type(now, text);
        else target.Press(now, key!);
        return new(StepStatus.Done, done);
    }
}
