using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>
/// Typing, pressing keys and clicking on a page. The rules are asked where it happens, about the window that's in front by then,
/// and may want a click on Approve first.
/// </summary>
internal sealed class Typing(IDesktop desktop, WindowWork windows, Questions questions, Speaking speaking) : IFeature
{
    private readonly GuardedKeyboard _keyboard = new(desktop.Keyboard);

    /// <summary>The words were meant for a password box, so they may not stay anywhere.</summary>
    public event Action? SecretFound;

    public IReadOnlyList<Ability> Abilities =>
    [
        new(CommandKind.TypeText, (c, phrase, r) => TypeAsync(c.Target!, enter: c.Text == "enter", r.By, phrase)),
        new(CommandKind.PressKey, (c, phrase, r) => StepAsync(approved => _keyboard.Press(c.Target!, r.By, approved), phrase)),
        new(CommandKind.ClickPage, (c, phrase, r) => StepAsync(new PageClicker(desktop.Page).Prepare(c, r.By), phrase, onPage: true)),
    ];

    private async Task<bool> TypeAsync(string words, bool enter, Asker by, Phrase phrase)
    {
        if (!await StepAsync(approved => _keyboard.Type(words, by, approved), phrase, quiet: enter)) return false;
        return !enter || await StepAsync(approved => _keyboard.Press("enter", by, approved), phrase);
    }

    /// <summary>One step: asks for a click when the policy wants one, then does it if the same window is still right.</summary>
    private async Task<bool> StepAsync(Func<ApprovedStep?, StepResult> step, Phrase phrase, bool quiet = false, bool onPage = false)
    {
        var result = await RunAsync(step, null, onPage);
        if (result.Status == StepStatus.NeedsClick)
        {
            phrase.Stop.ThrowIfCancellationRequested();
            if (await questions.ApproveAsync(result.Action, result.Message) is not { } yes) return false;
            result = await RunAsync(step, new(result.Window!, yes), onPage);
        }
        if (result.Secret)
        {
            phrase.Line.Text = "(hidden)";
            SecretFound?.Invoke();
        }
        if (result.Status != StepStatus.Done || !quiet) speaking.Reply(result.Message, phrase.Stop);
        return result.Status == StepStatus.Done;
    }

    private Task<StepResult> RunAsync(Func<ApprovedStep?, StepResult> step, ApprovedStep? approved, bool onPage) => windows.RunAsync(() =>
    {
        var result = step(approved);
        if (onPage && result.Status == StepStatus.Done) windows.PageOpened(); // where a click leads, a new page may load
        return result;
    }, onPage);
}
