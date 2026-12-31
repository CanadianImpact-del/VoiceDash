using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>"Approve", "choose option 2": the Claude Code window that builds a feature, answered from here.</summary>
internal sealed class CodeWindow(IFeatures features, IDesktop desktop, WindowWork windows, LastRequest lastRequest, Questions questions, Speaking speaking) : IFeature
{
    public IReadOnlyList<Ability> Abilities => [new(CommandKind.CodeWindow, (c, _, r) => AnswerAsync(c.Target!, c.Text, r))];

    private async Task<bool> AnswerAsync(string what, string? words, Ruling ruling)
    {
        if (features.Window() is not { } window) { speaking.Reply("I don't see a Claude Code window that I opened. Ask me to build a feature first."); return false; }
        ruling = Ruling.On(ruling.Request with { Window = desktop.Inspect(window.Hwnd) }); // now that it's known which window
        if (ruling.Refused) throw new InputRefusedException(ruling.Result.Reason);
        var permit = ruling.Given;
        if (permit is null)
        {
            var doing = what switch
            {
                "approve" => "Press Enter in the Claude Code window, which accepts the choice it's showing now.",
                "option" => $"Choose option {words} in the Claude Code window.",
                _ => $"Send Claude Code this message: “{words}”",
            };
            if (await questions.ApproveAsync(ruling.Request.Action, doing) is not { } yes) return false;
            permit = ruling.With(yes);
        }
        return await windows.SayAsync(() =>
        {
            var result = features.Drive(permit, what, words);
            if (result.Ok) lastRequest.Sent("your answer", LastRequest.Claude);
            return result;
        });
    }
}
