using VoiceDash.App.Features;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>The features that live in classes of their own, what they can ask for besides the parts they get, and what's still done here.</summary>
internal sealed partial class CommandCenter
{
    private readonly WindowWork _windows;
    internal readonly Abilities _abilities; // the tests look at what there is
    private readonly Apps _apps;
    private readonly PcControls _pc;
    private readonly Websites _websites;
    private readonly Jobs _jobs;
    private readonly Builds _builds;
    private readonly Facts _facts;
    private readonly NotesForModels _notesForModels;
    private readonly EarlierAnswers _earlier;

    // For the pages, which show what's in them.
    public Opener Opener { get; }
    public Timers Timers { get; }
    public Notebook Notebook { get; }
    public TidyNotes Tidy { get; }
    public KeptAnswers Kept { get; }

    private sealed class FeatureHost(CommandCenter center) : IFeatureHost
    {
        public DateTimeOffset Now => center.Now;
        public bool ClaudeReady => center.ClaudeReady;
        public bool ClaudeCodeAllowed => Rules.Claude && center.ViaClaudeCode;
        public void RunningChanged() => center.Raise(nameof(RunningNow));
        public ISkillTalk BeginClaude(bool longReply) => center.BeginClaude(longReply);
        public Task AskClaudeAsync(string question, string said) => center.AskClaudeAsync(question, said: said);
        public void Ask(string question, string said) => center.Ask(question, said);
        public Task AskAgainAsync(string question, bool forClaude, Func<Task<string>>? askClaude) => center.RouteAsync(question, forClaude, askClaude ?? (() => center.AskClaudeAsync(question)), again: true);
        public void Unknown(string name, string said) => center.Unknown(name, said);
        public void Quit() => center.ExitRequested?.Invoke();
    }

    /// <summary>What has no class of its own yet.</summary>
    private sealed class Rest(CommandCenter center) : ICommandHandler
    {
        public IReadOnlyList<CommandKind> Kinds { get; } =
        [
            CommandKind.None, CommandKind.ShowDashboard, CommandKind.HideDashboard, CommandKind.NewConversation, CommandKind.Confirm, CommandKind.Deny,
            CommandKind.AskClaude, CommandKind.AskPage, CommandKind.Skill, CommandKind.Brief,
        ];

        public Task<bool> RunAsync(VoiceCommand command, Phrase phrase, Ruling ruling) => center.RunAsync(command, phrase);
    }

    private async Task<bool> RunAsync(VoiceCommand command, Phrase phrase)
    {
        var text = phrase.Text;
        switch (command.Kind)
        {
            case CommandKind.Skill: return await SkillCommandAsync(command, phrase.Source);
            case CommandKind.Brief: return await BriefCommandAsync(command, text);
            case CommandKind.ShowDashboard: ShowRequested?.Invoke(); Reply("Here's your dashboard."); break;
            case CommandKind.HideDashboard: HideRequested?.Invoke(); Reply("Hiding the dashboard. I'm still listening."); break;
            case CommandKind.NewConversation:
                _thinking.Cancel();
                _claude.Reset();
                _claudeCode.Reset();
                Kept.NewConversation();
                _unheard.Forget();
                _unheard.Reused = null;
                _claudeAsked = null;
                Reply("Started a new conversation.");
                break;
            // "Would you like me to suggest wording?" - "Yes please."
            case CommandKind.Confirm when _claudeAsked is { } at && Now - at < TimeSpan.FromMinutes(2): _stop.Unwaited(AskClaudeAsync(Parser.WithoutWakeWord(text))); break;
            case CommandKind.Confirm or CommandKind.Deny: Reply("There's nothing waiting for a yes or no."); break;
            case CommandKind.AskClaude: Ask(command.Text ?? text, text); break;
            case CommandKind.AskPage: _stop.Unwaited(AskAboutPageAsync(command.Text ?? text, command.Browser)); break;
        }
        return true;
    }
}
