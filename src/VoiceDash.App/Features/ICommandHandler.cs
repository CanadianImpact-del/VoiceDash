using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>One feature: the commands it carries out. The policy has already allowed the command when it gets here.</summary>
internal interface ICommandHandler
{
    IReadOnlyList<CommandKind> Kinds { get; }

    /// <param name="text">The words that were said or typed.</param>
    /// <returns>False when it wasn't done, so the steps after it must not run.</returns>
    Task<bool> RunAsync(VoiceCommand command, CommandSource source, string text);
}

/// <summary>All that a feature may ask of the rest of VoiceDash. A feature gets this, never the CommandCenter itself.</summary>
internal interface IFeatureHost
{
    DateTimeOffset Now { get; }
    /// <summary>Claude is allowed and set up, in whichever way.</summary>
    bool ClaudeReady { get; }
    /// <summary>Claude Code itself may be used, and not only an API key.</summary>
    bool ClaudeCodeAllowed { get; }

    /// <summary>Who asks, for the policy.</summary>
    Asker By(CommandSource source);
    /// <summary>Cancelled when the owner presses Emergency stop. Ask for it before waiting for anything: afterwards it's the one for the next phrase.</summary>
    CancellationToken Stop { get; }
    void Reply(string text);
    /// <summary>A card that says what will happen. True only after a click on Approve.</summary>
    Task<bool> ApproveAsync(PolicyAction action, string what);
    /// <summary>For the line that says what handled the last request, and what left the PC.</summary>
    void Handled(string by, params IEnumerable<string> sent);
    /// <summary>What's running has changed.</summary>
    void RunningChanged();
    /// <summary>A conversation of its own with Claude, apart from the owner's.</summary>
    ISkillTalk BeginClaude(bool longReply);
    /// <summary>A question in the owner's conversation with Claude, which answers out loud.</summary>
    Task AskClaudeAsync(string question, string said);
    /// <summary>Counts of what was done.</summary>
    History History { get; }
    /// <summary>Ends VoiceDash, so that another version can take its place.</summary>
    void Quit();
}
