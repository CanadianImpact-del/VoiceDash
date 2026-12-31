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
    private sealed class Rest(CommandCenter center) : IFeature
    {
        public IReadOnlyList<Ability> Abilities =>
        [
            new(CommandKind.None, (_, _, _) => { }),
            new(CommandKind.ShowDashboard, (_, _, _) => { center.ShowRequested?.Invoke(); center.Reply("Here's your dashboard."); }),
            new(CommandKind.HideDashboard, (_, _, _) => { center.HideRequested?.Invoke(); center.Reply("Hiding the dashboard. I'm still listening."); }),
            new(CommandKind.NewConversation, (_, _, _) => center.StartOver()),
            new(CommandKind.Confirm, (_, phrase, _) => center.Yes(phrase.Text)),
            new(CommandKind.Deny, (_, _, _) => center.Reply(NothingAsked)),
            new(CommandKind.AskClaude, (c, phrase, _) => center.Ask(c.Text ?? phrase.Text, phrase.Text)),
            new(CommandKind.AskPage, (c, phrase, _) => center._stop.Unwaited(center.AskAboutPageAsync(c.Text ?? phrase.Text, c.Browser))),
            new(CommandKind.Skill, (c, phrase, _) => center.SkillCommandAsync(c, phrase.Source)),
            new(CommandKind.Brief, (c, phrase, _) => center.BriefCommandAsync(c, phrase.Text)),
        ];
    }

    private const string NothingAsked = "There's nothing waiting for a yes or no.";

    private void StartOver()
    {
        _thinking.Cancel();
        _claude.Reset();
        _claudeCode.Reset();
        Kept.NewConversation();
        _unheard.Forget();
        _unheard.Reused = null;
        _claudeAsked = null;
        Reply("Started a new conversation.");
    }

    /// <summary>"Would you like me to suggest wording?" - "Yes please."</summary>
    private void Yes(string text)
    {
        if (_claudeAsked is { } at && Now - at < TimeSpan.FromMinutes(2)) _stop.Unwaited(AskClaudeAsync(Parser.WithoutWakeWord(text)));
        else Reply(NothingAsked);
    }
}
