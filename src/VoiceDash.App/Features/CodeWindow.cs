using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>"Approve", "choose option 2": the Claude Code window that builds a feature, answered from here.</summary>
internal sealed class CodeWindow(IFeatureHost host, IFeatures features, IDesktop desktop, WindowWork windows, Questions questions, Speaking speaking) : ICommandHandler
{
    public IReadOnlyList<CommandKind> Kinds { get; } = [CommandKind.CodeWindow];

    public async Task<bool> RunAsync(VoiceCommand command, Phrase phrase)
    {
        var (what, words) = (command.Target!, command.Text);
        if (features.Window() is not { } window) { speaking.Reply("I don't see a Claude Code window that I opened. Ask me to build a feature first."); return false; }
        var action = what is "reject" or "changes" ? PolicyAction.CodeReview : PolicyAction.CodeApprove;
        var decision = ActionPolicy.Decide(new PolicyRequest(action, host.By(phrase.Source), desktop.Inspect(window.Hwnd)));
        if (decision.Decision == PolicyDecision.Block) { speaking.Reply(decision.Reason); return false; }
        bool approved = false;
        if (decision.Decision != PolicyDecision.Allow)
        {
            var doing = what switch
            {
                "approve" => "Press Enter in the Claude Code window, which accepts the choice it's showing now.",
                "option" => $"Choose option {words} in the Claude Code window.",
                _ => $"Send Claude Code this message: “{words}”",
            };
            if (!await questions.ApproveAsync(PolicyAction.CodeApprove, doing)) return false;
            approved = true;
        }
        return await windows.SayAsync(() => features.Drive(what, words, host.By(phrase.Source), approved));
    }
}
