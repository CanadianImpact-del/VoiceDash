using VoiceDash.App.Features;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>The features that live in classes of their own, and what they can ask for besides the parts they get.</summary>
public sealed partial class CommandCenter
{
    private readonly Websites _websites;
    private readonly Jobs _jobs;
    private readonly Builds _builds;
    private readonly Dictionary<CommandKind, ICommandHandler> _handlers;

    private static Dictionary<CommandKind, ICommandHandler> ByKind(params IEnumerable<ICommandHandler> handlers) =>
        handlers.SelectMany(h => h.Kinds.Select(k => (k, h))).ToDictionary(x => x.k, x => x.h); // two features for one command is a mistake: this throws

    private sealed class FeatureHost(CommandCenter center) : IFeatureHost
    {
        public DateTimeOffset Now => center.Now;
        public bool ClaudeReady => Rules.Claude && center.ClaudeConfigured;
        public bool ClaudeCodeAllowed => Rules.Claude && center.ViaClaudeCode;
        public Asker By(CommandSource source) => CommandCenter.By(source);
        public CancellationToken Stop => center._stop.Token;
        public void Handled(string by, params IEnumerable<string> sent) => center.Handled(by, sent);
        public void RunningChanged() => center.Raise(nameof(RunningNow));
        public ISkillTalk BeginClaude(bool longReply) => center.BeginClaude(longReply);
        public Task AskClaudeAsync(string question, string said) => center.AskClaudeAsync(question, said: said);
        public void Quit() => center.ExitRequested?.Invoke();
    }
}
