using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>One feature: the commands it carries out. The policy has already allowed the command when it gets here.</summary>
internal interface ICommandHandler
{
    IReadOnlyList<CommandKind> Kinds { get; }

    /// <returns>False when it wasn't done, so the steps after it must not run.</returns>
    Task<bool> RunAsync(VoiceCommand command);
}

/// <summary>All that a feature may ask of the rest of VoiceDash. A feature gets this, never the CommandCenter itself.</summary>
internal interface IFeatureHost
{
    DateTimeOffset Now { get; }
    /// <summary>Claude is allowed and set up, in whichever way.</summary>
    bool ClaudeReady { get; }
    /// <summary>Claude Code itself may be used, and not only an API key.</summary>
    bool ClaudeCodeAllowed { get; }

    void Reply(string text);
    /// <summary>A card that says what will happen. True only after a click on Approve.</summary>
    Task<bool> ApproveAsync(PolicyAction action, string what);
    /// <summary>For the line that says what handled the last request, and what left the PC.</summary>
    void Handled(string by, params IEnumerable<string> sent);
    /// <summary>What's running has changed.</summary>
    void RunningChanged();
    /// <summary>A conversation of its own with Claude, apart from the owner's.</summary>
    ISkillTalk BeginClaude(bool longReply);
}
