using System.Diagnostics;
using VoiceDash.App.Features;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>
/// All that VoiceDash can do, and the way to it: each step of a phrase, and everything a model asks for, is held against the rules here
/// before the feature that does it gets it.
/// </summary>
internal sealed class Abilities
{
    private readonly IFeatureHost _host;
    private readonly History _history;
    private readonly Speaking _speaking;
    private readonly Dictionary<CommandKind, ICommandHandler> _commands;
    private readonly Dictionary<string, IToolHandler> _tools;

    /// <param name="features">Two for the same command or tool are a mistake: this throws then.</param>
    public Abilities(IFeatureHost host, History history, Speaking speaking, IReadOnlyList<IFeature> features)
    {
        (_host, _history, _speaking) = (host, history, speaking);
        _commands = features.OfType<ICommandHandler>().SelectMany(f => f.Kinds.Select(kind => (kind, f))).ToDictionary(x => x.kind, x => x.f);
        _tools = features.OfType<IToolHandler>().SelectMany(f => f.Tools.Select(tool => (tool, f))).ToDictionary(x => x.tool, x => x.f, StringComparer.Ordinal);
    }

    public IReadOnlyCollection<CommandKind> Kinds => _commands.Keys;
    public IReadOnlyCollection<string> Tools => _tools.Keys;

    /// <summary>Carries out one step of a phrase. False when it was refused, so the steps after it must not run.</summary>
    public async Task<bool> RunAsync(VoiceCommand command, Phrase phrase)
    {
        var by = _host.By(phrase.Source);
        // Typing and keys are checked where they happen, against the window that's in front by then.
        var action = ActionPolicy.Of(command);
        if (action is not (PolicyAction.TypeText or PolicyAction.PressKey or PolicyAction.PressEnter or PolicyAction.CodeApprove or PolicyAction.CodeReview)
            && ActionPolicy.Decide(new PolicyRequest(action, by, Text: command.Kind == CommandKind.FindInPage ? command.Target : null,
                Harmless: ActionPolicy.HarmlessChange(command))) is { Decision: PolicyDecision.Block } blocked)
        {
            _speaking.Reply(blocked.Reason);
            return false;
        }
        if (by.FollowUp && !ActionPolicy.FineWithoutName(command)) { _speaking.Reply("Say my name first for that."); return false; }
        return await _commands[command.Kind].RunAsync(command, phrase);
    }

    /// <summary>Carries out what a model asked for in a phrase. Every request is checked, and every destructive one is confirmed by the owner.</summary>
    /// <param name="source">Which model. Claude puts the result into words itself; what comes back for the local one, VoiceDash says.</param>
    /// <param name="followUp">The phrase came without the wake word.</param>
    /// <param name="question">The owner's words that the model is answering.</param>
    public async Task<ToolOutcome> RunAsync(ActionTag requested, CommandSource source, bool followUp, string? question)
    {
        var check = ToolRegistry.Check(requested);
        if (!check.Ok) return new ToolOutcome(check.Error!, IsError: true);
        var action = check.Action!;
        if (ToolRegistry.Facts.Contains(check.Tool)) return new ToolOutcome("Only skills can use that.", IsError: true);
        if (ActionPolicy.Of(action) is not { } kind) return new ToolOutcome($"VoiceDash has no rule for {action.Action}, so it won't do it.", IsError: true);
        var allowed = ActionPolicy.Decide(new PolicyRequest(kind, _host.By(source) with { FollowUp = followUp }, Text: action.Action == "find_in_page" ? action.Target : null,
            Harmless: ActionPolicy.HarmlessChange(action)));
        var started = _history.Current;
        var clock = Stopwatch.StartNew();
        bool ok = false;
        try
        {
            var outcome = await DecidedAsync(new ToolRequest(action, ModelSpeaks: source == CommandSource.Claude, question), allowed);
            ok = !outcome.IsError;
            return outcome;
        }
        finally { _history.ToolCall(started, source, action.Action, allowed.Decision, ok, clock.Elapsed); }
    }

    private async Task<ToolOutcome> DecidedAsync(ToolRequest request, PolicyResult allowed)
    {
        var tool = request.Action.Action;
        if (allowed.Decision == PolicyDecision.Block) return new ToolOutcome(allowed.Reason, IsError: true);
        if (allowed.Decision == PolicyDecision.AskPhysically && tool is not ("offer_feature" or "offer_website" or "offer_work")) return CantConfirm(tool); // those bring their own card
        try { return await CarryOutAsync(request); }
        catch (InputRefusedException ex) { return new ToolOutcome(ex.Message, IsError: true); }
    }

    /// <summary>For what the rules have allowed already, as with the tools of a skill.</summary>
    public async Task<ToolOutcome> CarryOutAsync(ToolRequest request)
    {
        var tool = request.Action.Action;
        // The owner has to say yes to anything destructive, and only closing an app has a question for that.
        if (ConfirmationGate.RequiresConfirmation(ToolRegistry.Find(tool)!) && tool != "close_app") return CantConfirm(tool);
        if (!_tools.TryGetValue(tool, out var feature)) return new ToolOutcome($"VoiceDash doesn't know how to do {tool}.", IsError: true);
        return await feature.RunAsync(request);
    }

    private static ToolOutcome CantConfirm(string tool) => new($"VoiceDash can't confirm {tool}, so it won't do it.", IsError: true);
}
