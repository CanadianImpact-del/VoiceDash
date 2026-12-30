using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>
/// Typing, pressing keys and clicking on a page. The policy is asked where it happens, about the window that's in front by then,
/// and may want a click on Approve first.
/// </summary>
internal sealed class Typing(IFeatureHost host, IDesktop desktop, WindowWork windows, StopSwitch stop, Questions questions, Speaking speaking) : ICommandHandler
{
    private readonly GuardedKeyboard _keyboard = new(desktop.Keyboard);

    /// <summary>The words were meant for a password box, so they may not stay anywhere.</summary>
    public event Action? SecretFound;

    public IReadOnlyList<CommandKind> Kinds { get; } = [CommandKind.TypeText, CommandKind.PressKey, CommandKind.ClickPage];

    public async Task<bool> RunAsync(VoiceCommand command, Phrase phrase)
    {
        Asker By() => host.By(phrase.Source);
        switch (command.Kind)
        {
            case CommandKind.TypeText:
                bool enter = command.Text == "enter";
                if (!await StepAsync(w => _keyboard.Type(command.Target!, By(), w, phrase.Stop), phrase, quiet: enter)) return false;
                return !enter || await StepAsync(w => _keyboard.Press("enter", By(), w, phrase.Stop), phrase);
            case CommandKind.PressKey: return await StepAsync(w => _keyboard.Press(command.Target!, By(), w, phrase.Stop), phrase);
            case CommandKind.ClickPage:
                if (phrase.PageLoads) await stop.UnlessPressed(Moment());
                return await StepAsync(new PageClicker(desktop.Page).Prepare(command, By, phrase.Stop), phrase);
            default: throw new NotSupportedException($"{command.Kind}");
        }

        static async Task<bool> Moment() { await Task.Delay(2500); return true; }
    }

    /// <summary>One step: asks for a click when the policy wants one, then does it if the same window is still right.</summary>
    private async Task<bool> StepAsync(Func<WindowInfo?, StepResult> step, Phrase phrase, bool quiet = false)
    {
        var result = await RunAsync(step, null);
        if (result.Status == StepStatus.NeedsClick)
        {
            phrase.Stop.ThrowIfCancellationRequested();
            if (!await questions.ApproveAsync(result.Action, result.Message)) return false;
            result = await RunAsync(step, result.Window);
        }
        if (result.Secret)
        {
            phrase.Line.Text = "(hidden)";
            SecretFound?.Invoke();
        }
        if (result.Status != StepStatus.Done || !quiet) speaking.Reply(result.Message, phrase.Stop);
        return result.Status == StepStatus.Done;
    }

    private Task<StepResult> RunAsync(Func<WindowInfo?, StepResult> step, WindowInfo? approvedFor) => windows.RunAsync(() =>
    {
        try { return step(approvedFor); }
        catch (OperationCanceledException) { return new StepResult(StepStatus.Refused, "I didn't do that, because you pressed Stop."); }
        catch (InputRefusedException ex) { return new StepResult(StepStatus.Refused, ex.Message); }
    });
}
