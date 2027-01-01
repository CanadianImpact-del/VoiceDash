using System.Windows.Threading;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>The models there are, and the way to each: Claude, through Claude Code or with the owner's key, and the one on this PC.</summary>
/// <param name="ui">Claude answers on other threads. What it says and wants comes back on this one.</param>
internal sealed class Models(IClaude byKey, IClaude code, ILocalServer local, LocalRouter router, TokenCounter tokens, AppList apps, IWindowsControls pc, Dispatcher ui) : IDisposable
{
    private static PolicyRules Rules => Policies.Current;

    public void ApplySettings(AppSettings settings, string? key)
    {
        byKey.Configure(Rules.Claude ? key : null);
        code.Configure(null);
        local.Configure(Rules.LocalModel, settings.LlamaServerPath, settings.LocalModelPath, settings.LocalModelIdleMinutes);
    }

    public void Dispose()
    {
        local.Dispose();
        (byKey as IDisposable)?.Dispose();
        (code as IDisposable)?.Dispose();
    }

    // ---------- Claude ----------

    private IClaude Claude => ViaClaudeCode ? code : byKey;
    public bool ViaClaudeCode => !Rules.ClaudeOnlyByApiKey;
    /// <summary>It's set up, though maybe not allowed.</summary>
    public bool ClaudeConfigured => Claude.IsConfigured;
    /// <summary>It's allowed and set up, in whichever way.</summary>
    public bool ClaudeReady => Rules.Claude && ClaudeConfigured;
    /// <summary>Claude Code itself may be used, and not only an API key.</summary>
    public bool ClaudeCodeAllowed => Rules.Claude && ViaClaudeCode;

    /// <summary>A question in the owner's conversation.</summary>
    /// <param name="act">Carries out what Claude wants done.</param>
    /// <param name="oneOff">It's kept out of the conversation, and so is the answer.</param>
    public Task AskClaudeAsync(Permit permit, string question, Func<ActionTag, Task<ToolOutcome>> act, Action<string> onText, Action<string> onSentence, bool oneOff, CancellationToken ct)
    {
        var phrase = ExecutionContext.Capture()!; // what it wants done is done for the phrase it answers, whichever thread it says so on
        return Claude.AskAsync(permit, question, apps.All, action => ui.InvokeAsync(() => ActAsync(action)).Task.Unwrap(), text => OnUi(() => onText(text)), sentence => OnUi(() => onSentence(sentence)),
            ct, used => tokens.Add(used, unsaved: ViaClaudeCode), oneOff);

        Task<ToolOutcome> ActAsync(ActionTag action)
        {
            Task<ToolOutcome> doing = null!;
            ExecutionContext.Run(phrase, _ => doing = act(action), null);
            return doing;
        }
    }

    /// <summary>A conversation of its own, apart from the owner's.</summary>
    /// <param name="longReply">A reply may be a whole file, and take minutes.</param>
    public ISkillTalk BeginClaude(Permit permit, bool longReply = false) => Claude.Begin(permit, used => OnUi(() => tokens.Add(used, unsaved: ViaClaudeCode)), longReply);

    /// <summary>The owner's conversation is over.</summary>
    public void EndConversation()
    {
        byKey.Reset();
        code.Reset();
    }

    private void OnUi(Action action)
    {
        if (ui.CheckAccess()) action();
        else ui.Invoke(action);
    }

    // ---------- the one on this PC ----------

    public bool LocalOn => local.Enabled;
    public bool LocalLoading => local.State == LocalModelState.Loading;

    /// <summary>What it makes of a question: an answer, something to do, or that it's for Claude. When it's off that comes at once.</summary>
    public Task<RouteDecision> DecideAsync(string question, bool forClaude, CancellationToken ct) => router.DecideAsync(question, forClaude, apps.All, ct, ClaudeReady);

    public bool LocalAllowed => local.Enabled && Rules.LocalModel;

    /// <summary>It's allowed and can answer right now.</summary>
    /// <param name="load">Begin with loading it when it isn't there. Nobody waits for that.</param>
    public bool LocalReady(bool load = true)
    {
        if (!LocalAllowed) return false;
        if (load && !local.Ready) local.BeginLoading();
        return local.Ready;
    }

    public ISkillTalk BeginLocal() => new LocalSkillTalk(local);

    // ---------- for a skill ----------

    /// <summary>The ones it can run with, best first. Each begins for whoever it's for, if the rules let them ask it.</summary>
    /// <param name="planned">It runs by itself. Then it loads no model, and on battery it only uses one on this PC that's loaded already.</param>
    /// <param name="missing">What to say when there are none.</param>
    public IReadOnlyList<Func<Asker, ISkillTalk>> For(Skill skill, bool planned, out string missing)
    {
        bool onBattery = planned && pc.Battery() is { PluggedIn: false }, claude = ClaudeReady && !onBattery;
        missing = onBattery ? "on battery I only use the local model, when it's loaded already."
            : LocalAllowed ? "The local model is still loading. Try again in a moment."
            : skill.Model == SkillModel.Local ? "That skill needs the local model, which is turned off in Settings." : "That skill needs Claude or the local model, and neither is set up.";
        var models = new List<Func<Asker, ISkillTalk>>();
        if (LocalReady(load: !planned) && (skill.Model == SkillModel.Local || skill.Model == SkillModel.Auto && (SkillRunner.IsSimple(skill) || !claude))) models.Add(_ => BeginLocal());
        if (claude && skill.Model != SkillModel.Local) models.Add(by => BeginClaude(Ruling.On(new(PolicyAction.AskClaude, by)).Permit));
        return models;
    }
}
