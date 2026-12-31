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
    private readonly Func<CommandSource, CancellationToken, Asker> _by;
    private readonly History _history;
    private readonly Speaking _speaking;
    private readonly Dictionary<CommandKind, Func<VoiceCommand, Phrase, Ruling, Task<bool>>> _commands;
    private readonly Dictionary<CommandKind, Func<VoiceCommand, VoiceCommand>> _means;
    private readonly Dictionary<string, Func<ToolRequest, Ruling, Task<ToolOutcome>>> _tools;

    /// <param name="by">Who asks, for the rules. The token is cancelled when the owner presses Emergency stop.</param>
    /// <param name="features">Two for the same command or tool are a mistake: this throws then.</param>
    public Abilities(Func<CommandSource, CancellationToken, Asker> by, History history, Speaking speaking, IReadOnlyList<IFeature> features)
    {
        (_by, _history, _speaking) = (by, history, speaking);
        var all = features.SelectMany(f => f.Abilities).ToList();
        _commands = all.Where(a => a.Command is not null).ToDictionary(a => a.Command!.Value, a => a.ForOwner!);
        _means = all.Where(a => a.Means is not null).ToDictionary(a => a.Command!.Value, a => a.Means!);
        _tools = all.Where(a => a.Tool is not null).ToDictionary(a => a.Tool!, a => a.ForModel!, StringComparer.Ordinal);
    }

    public IReadOnlyCollection<CommandKind> Kinds => _commands.Keys;
    public IReadOnlyCollection<string> Tools => _tools.Keys;

    /// <summary>Carries out one step of a phrase. False when it was refused, so the steps after it must not run.</summary>
    public async Task<bool> RunAsync(VoiceCommand command, Phrase phrase)
    {
        if (_means.TryGetValue(command.Kind, out var means)) command = means(command);
        var ruling = Ruling.On(ActionPolicy.RequestFor(command, _by(phrase.Source, phrase.Stop)));
        // Typing and keys are decided on where they happen, by the window that's in front by then.
        if (ruling.Refused && ruling.Request.Action is not (PolicyAction.TypeText or PolicyAction.PressKey or PolicyAction.PressEnter or PolicyAction.CodeApprove or PolicyAction.CodeReview))
        {
            _speaking.Reply(ruling.Result.Reason);
            return false;
        }
        if (ruling.By.FollowUp && !ActionPolicy.FineWithoutName(command)) { _speaking.Reply("Say my name first for that."); return false; }
        try { return await _commands[command.Kind](command, phrase, ruling); }
        catch (InputRefusedException refused) { _speaking.Reply(refused.Message, phrase.Stop); return false; }
    }

    /// <summary>Carries out what a model asked for in a phrase. Every request is checked, and every destructive one is confirmed by the owner.</summary>
    /// <param name="source">Which model. Claude puts the result into words itself; what comes back for the local one, VoiceDash says.</param>
    /// <param name="followUp">The phrase came without the wake word.</param>
    /// <param name="question">The owner's words that the model is answering.</param>
    /// <param name="stop">Cancelled when the owner has pressed Emergency stop since they asked.</param>
    public async Task<ToolOutcome> RunAsync(ActionTag requested, CommandSource source, bool followUp, string? question, CancellationToken stop)
    {
        var check = ToolRegistry.Check(requested);
        if (!check.Ok) return new ToolOutcome(check.Error!, IsError: true);
        var action = check.Action!;
        if (ToolRegistry.Facts.Contains(check.Tool)) return new ToolOutcome("Only skills can use that.", IsError: true);
        if (ActionPolicy.RequestFor(action, _by(source, stop) with { FollowUp = followUp }) is not { } request) return new ToolOutcome($"VoiceDash has no rule for {action.Action}, so it won't do it.", IsError: true);
        var ruling = Ruling.On(request);
        var started = _history.Current;
        var clock = Stopwatch.StartNew();
        bool ok = false;
        try
        {
            var outcome = await DecidedAsync(new ToolRequest(action, ModelSpeaks: source == CommandSource.Claude, question), ruling);
            ok = !outcome.IsError;
            return outcome;
        }
        finally { _history.ToolCall(started, source, action.Action, ruling.Result.Decision, ok, clock.Elapsed); }
    }

    private async Task<ToolOutcome> DecidedAsync(ToolRequest request, Ruling ruling)
    {
        var tool = request.Action.Action;
        if (ruling.Refused) return new ToolOutcome(ruling.Result.Reason, IsError: true);
        if (ruling.Result.Decision == PolicyDecision.AskPhysically && !ToolRegistry.Find(tool)!.AsksFirst) return CantConfirm(tool);
        try { return await CarryOutAsync(request, ruling); }
        catch (InputRefusedException ex) { return new ToolOutcome(ex.Message, IsError: true); }
    }

    /// <summary>For what the rules have been asked about already, as with the tools of a skill.</summary>
    public async Task<ToolOutcome> CarryOutAsync(ToolRequest request, Ruling ruling)
    {
        var tool = request.Action.Action;
        // The owner has to say yes to anything destructive, and only closing an app has a question for that.
        if (ConfirmationGate.RequiresConfirmation(ToolRegistry.Find(tool)!) && tool != "close_app") return CantConfirm(tool);
        if (!_tools.TryGetValue(tool, out var run)) return new ToolOutcome($"VoiceDash doesn't know how to do {tool}.", IsError: true);
        return await run(request, ruling);
    }

    private static ToolOutcome CantConfirm(string tool) => new($"VoiceDash can't confirm {tool}, so it won't do it.", IsError: true);
}
