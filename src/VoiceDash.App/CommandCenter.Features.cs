using VoiceDash.App.Features;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>The features that live in classes of their own, what they can ask for besides the parts they get, and what's still done here.</summary>
public sealed partial class CommandCenter
{
    private readonly WindowWork _windows;
    internal readonly Abilities _abilities; // the tests look at what there is
    private readonly Apps _apps;
    private readonly PcControls _pc;
    private readonly Websites _websites;
    private readonly Jobs _jobs;
    private readonly Builds _builds;

    private (Abilities, Apps, PcControls, Websites, Jobs, Builds) MakeFeatures()
    {
        var host = new FeatureHost(this);
        var web = new Web(_desktop, _pages, _services.Copied, _windows, _speaking);
        var apps = new Apps(host, _appList, _programs, _desktop, (permit, site) => web.Open(permit, site, null), _windows, _questions, _speaking);
        var pc = new PcControls(_services.Windows, _desktop, _windows, _stop, _speaking);
        var typing = new Typing(_desktop, _windows, _questions, _speaking);
        typing.SecretFound += () => { _heardText = ""; Raise(nameof(StatusText)); };
        var websites = new Websites(host, _stop, _speaking, _questions, _features, _desktop);
        var jobs = new Jobs(host, _stop, _speaking, _questions, _features, _desktop);
        var builds = new Builds(host, _stop, _speaking, _questions, _history, _features, _services.Updates);
        Task SearchAsync(Asker by, string words) => _windows.RunAsync(() => web.Search(Ruling.On(new(PolicyAction.OpenWebsite, by)).Permit, words));
        var abilities = new Abilities(By, _history, _speaking,
        [
            web, apps, pc, typing, websites, jobs, builds, new Folders(_desktop, _speaking), new CodeWindow(_features, _desktop, _windows, _questions, _speaking),
            new QuickAnswers(host, _settings, _services.Weather, SearchAsync, _tokens, _stop, _speaking), new Rest(this),
        ]);
        return (abilities, apps, pc, websites, jobs, builds);
    }

    private sealed class FeatureHost(CommandCenter center) : IFeatureHost
    {
        public DateTimeOffset Now => center.Now;
        public bool ClaudeReady => Rules.Claude && center.ClaudeConfigured;
        public bool ClaudeCodeAllowed => Rules.Claude && center.ViaClaudeCode;
        public void Handled(string by, params IEnumerable<string> sent) => center.Handled(by, sent);
        public void RunningChanged() => center.Raise(nameof(RunningNow));
        public ISkillTalk BeginClaude(bool longReply) => center.BeginClaude(longReply);
        public Task AskClaudeAsync(string question, string said) => center.AskClaudeAsync(question, said: said);
        public void Unknown(string name, string said) => center.Unknown(name, said);
        public void Quit() => center.ExitRequested?.Invoke();
    }

    /// <summary>What has no class of its own yet.</summary>
    private sealed class Rest(CommandCenter center) : ICommandHandler, IToolHandler
    {
        public IReadOnlyList<CommandKind> Kinds { get; } =
        [
            CommandKind.None, CommandKind.ShowDashboard, CommandKind.HideDashboard, CommandKind.NewConversation, CommandKind.Confirm, CommandKind.Deny,
            CommandKind.AskClaude, CommandKind.AskPage, CommandKind.Skill, CommandKind.Brief, CommandKind.Earlier, CommandKind.Memory, CommandKind.Timer, CommandKind.Reminder,
        ];

        public IReadOnlyList<string> Tools { get; } = ["timer", "reminder"];

        public Task<ToolOutcome> RunAsync(ToolRequest request, Ruling ruling) => Task.FromResult(center.SetAlarm(request.Action));

        public Task<bool> RunAsync(VoiceCommand command, Phrase phrase, Ruling ruling) => center.RunAsync(command, phrase);
    }

    private async Task<bool> RunAsync(VoiceCommand command, Phrase phrase)
    {
        var text = phrase.Text;
        switch (command.Kind)
        {
            case CommandKind.Skill: return await SkillCommandAsync(command, phrase.Source);
            case CommandKind.Brief: return await BriefCommandAsync(command, text);
            case CommandKind.Earlier: return await EarlierAsync(command);
            case CommandKind.Memory: return await MemoryCommandAsync(command, text);
            case CommandKind.Timer: TimerCommand(command); break;
            case CommandKind.Reminder: ReminderCommand(command); break;
            case CommandKind.ShowDashboard: ShowRequested?.Invoke(); Reply("Here's your dashboard."); break;
            case CommandKind.HideDashboard: HideRequested?.Invoke(); Reply("Hiding the dashboard. I'm still listening."); break;
            case CommandKind.NewConversation:
                _claudeCts?.Cancel();
                _claude.Reset();
                _claudeCode.Reset();
                NewConversation();
                _claudeAsked = null;
                Reply("Started a new conversation.");
                break;
            // "Would you like me to suggest wording?" - "Yes please."
            case CommandKind.Confirm when _claudeAsked is { } at && Now - at < TimeSpan.FromMinutes(2): _stop.Unwaited(AskClaudeAsync(_parser.WithoutWakeWord(text))); break;
            case CommandKind.Confirm or CommandKind.Deny: Reply("There's nothing waiting for a yes or no."); break;
            case CommandKind.AskClaude: Ask(command.Text ?? text, text); break;
            case CommandKind.AskPage: _stop.Unwaited(AskAboutPageAsync(command.Text ?? text, command.Browser)); break;
        }
        return true;
    }
}
