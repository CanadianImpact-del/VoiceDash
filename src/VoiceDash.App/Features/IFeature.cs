using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>What was said or typed, for the steps it's made of.</summary>
/// <param name="Text">All of the words.</param>
/// <param name="Line">Where the conversation shows them.</param>
/// <param name="Stop">Cancelled when the owner presses Emergency stop.</param>
internal sealed record Phrase(string Text, CommandSource Source, LogEntry Line, CancellationToken Stop);

/// <summary>Things VoiceDash can do that belong together, in a class of their own.</summary>
internal interface IFeature
{
    IReadOnlyList<Ability> Abilities { get; }
}

/// <summary>
/// One thing VoiceDash can do, for the owner who says it and for a model that asks for it. What the rules don't allow never gets here, except typing
/// and keys: those are decided on by the window that's in front.
/// </summary>
/// <param name="Command">Null when it's no command, such as one of several tools for the same one.</param>
/// <param name="ForOwner">
/// Carries out a step of a phrase. The ruling has the permit that everything outside VoiceDash asks for. False when it wasn't done, so the steps after
/// it must not run. An <see cref="InputRefusedException"/> means that too, and is said.
/// </param>
/// <param name="Tool">Its name in <see cref="ToolRegistry"/>, where all the rest is that's to know about it. Null when no model can ask for it.</param>
internal sealed record Ability(CommandKind? Command, Func<VoiceCommand, Phrase, Ruling, Task<bool>>? ForOwner, string? Tool, Func<ToolRequest, Ruling, Task<ToolOutcome>>? ForModel)
{
    // Only for the owner.
    public Ability(CommandKind command, Func<VoiceCommand, Phrase, Ruling, Task<bool>> forOwner) : this(command, forOwner, null, null) { }
    public Ability(CommandKind command, Action<VoiceCommand, Phrase, Ruling> forOwner) : this(command, Done(forOwner)) { }

    // For both.
    public Ability(string tool, Func<VoiceCommand, Phrase, Ruling, Task<bool>> forOwner, Func<ToolRequest, Ruling, Task<ToolOutcome>> forModel)
        : this(ToolRegistry.Find(tool)!.Spoken, forOwner, tool, forModel) { }
    public Ability(string tool, Func<VoiceCommand, Phrase, Ruling, Task<bool>> forOwner, Func<ToolRequest, Ruling, ToolOutcome> forModel)
        : this(tool, forOwner, (request, ruling) => Task.FromResult(forModel(request, ruling))) { }
    public Ability(string tool, Action<VoiceCommand, Phrase, Ruling> forOwner, Func<ToolRequest, Ruling, ToolOutcome> forModel) : this(tool, Done(forOwner), forModel) { }

    // Only for a model.
    public Ability(string tool, Func<ToolRequest, Ruling, Task<ToolOutcome>> forModel) : this(null, null, tool, forModel) { }

    private static Func<VoiceCommand, Phrase, Ruling, Task<bool>> Done(Action<VoiceCommand, Phrase, Ruling> act) => (command, phrase, ruling) =>
    {
        act(command, phrase, ruling);
        return Task.FromResult(true);
    };
}

/// <summary>Something a model asks for.</summary>
/// <param name="ModelSpeaks">The model puts the result into words itself, as Claude does. When false, VoiceDash says it.</param>
/// <param name="Question">The owner's words that the model is answering.</param>
internal sealed record ToolRequest(ActionTag Action, bool ModelSpeaks, string? Question)
{
    public string Target => Action.Target;
}

internal static class ToolOutcomes
{
    /// <param name="spoken">What VoiceDash says itself, whichever model asked. Left out, it's up to the model.</param>
    public static ToolOutcome ForModel(this (bool Ok, string Message) result, string? spoken = null) => new(result.Message, IsError: !result.Ok, spoken);

    /// <summary>For work that's done except for this last bit: a refusal is then one more thing to say about it.</summary>
    public static (bool Ok, string Message) OrRefusal(Func<(bool Ok, string Message)> act)
    {
        try { return act(); }
        catch (InputRefusedException refused) { return (false, refused.Message); }
    }
}

/// <summary>What a feature may ask of the rest of VoiceDash, besides the parts it's given. It never gets the CommandCenter itself.</summary>
internal interface IFeatureHost
{
    DateTimeOffset Now { get; }
    /// <summary>Claude is allowed and set up, in whichever way.</summary>
    bool ClaudeReady { get; }
    /// <summary>Claude Code itself may be used, and not only an API key.</summary>
    bool ClaudeCodeAllowed { get; }

    /// <summary>What's running has changed.</summary>
    void RunningChanged();
    /// <summary>A conversation of its own with Claude, apart from the owner's.</summary>
    ISkillTalk BeginClaude(bool longReply);
    /// <summary>A question in the owner's conversation with Claude, which answers out loud.</summary>
    Task AskClaudeAsync(string question, string said);
    /// <summary>A question, for whichever model it's meant for.</summary>
    /// <param name="said">The whole phrase.</param>
    void Ask(string question, string said);
    /// <summary>The same, for a new answer whatever was answered before.</summary>
    /// <param name="askClaude">What happens without the local model. Left out, Claude gets the question as it is.</param>
    Task AskAgainAsync(string question, bool forClaude, Func<Task<string>>? askClaude = null);
    /// <summary>Nothing goes by that name. A model may know what was meant.</summary>
    /// <param name="said">The whole phrase.</param>
    void Unknown(string name, string said);
    /// <summary>Ends VoiceDash, so that another version can take its place.</summary>
    void Quit();
}
