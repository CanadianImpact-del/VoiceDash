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
    private readonly Websites _websites;
    private readonly Jobs _jobs;
    private readonly Builds _builds;
    private readonly NotesForModels _notesForModels;
    private readonly EarlierAnswers _earlier;
    private readonly ClaudeTalk _claude;
    private readonly PageQuestions _pageQuestions;
    private readonly SkillRuns _skillRuns;
    private readonly SkillStarter _skillStarter;
    private readonly BriefReader _briefReader;
    internal readonly Planner _planner; // the tests wait until it's ready

    // For the pages, which show what's in them.
    public Opener Opener { get; }
    public Timers Timers { get; }
    public Notebook Notebook { get; }
    public TidyNotes Tidy { get; }
    public KeptAnswers Kept { get; }
    public SkillList Skills { get; }
    public MorningBrief Brief { get; }

    private sealed class FeatureHost(CommandCenter center) : IFeatureHost
    {
        public DateTimeOffset Now => center.Now;
        public void Ask(string said) => center.Ask(center.Parser.WithoutWakeWord(said), said);
        public Task AskAgainAsync(string question, bool forClaude, Func<Task<string>>? askClaude) => center.RouteAsync(question, forClaude, askClaude ?? (() => center._claude.AskAsync(question)), again: true);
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
            new(CommandKind.NewConversation, (_, _, _) => center._claude.StartOver()),
            new(CommandKind.Confirm, (_, phrase, _) => center.Yes(phrase.Text)),
            new(CommandKind.Deny, (_, _, _) => center.Reply(NothingAsked)),
            new(CommandKind.AskClaude, (c, phrase, _) => center.Ask(c.Text ?? phrase.Text, phrase.Text)),
        ];
    }

    private const string NothingAsked = "There's nothing waiting for a yes or no.";

    /// <summary>"Would you like me to suggest wording?" - "Yes please."</summary>
    private void Yes(string text)
    {
        if (_claude.AskedBack) _stop.Unwaited(_claude.AskAsync(Parser.WithoutWakeWord(text)));
        else Reply(NothingAsked);
    }
}
