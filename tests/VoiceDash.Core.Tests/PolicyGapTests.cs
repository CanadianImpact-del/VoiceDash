using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

/// <summary>
/// What mutation testing (Stryker.NET) found on 27 December 2026: these parts of the rules could be broken without a test
/// failing. The lists are written out again on purpose, so that nothing can drop out of the real ones unnoticed.
/// </summary>
public class PolicyGapTests
{
    private static WindowInfo Window(string process, string className = "Some", string title = "Title", bool? elevated = false, bool own = false) => new(1, process, className, title, elevated, own);
    private static PolicyResult Type(WindowInfo window, string text = "hello", FieldInfo? field = null) =>
        ActionPolicy.Decide(new PolicyRequest(PolicyAction.TypeText, Asking.By(CommandSource.Voice), window, field ?? new FieldInfo(FieldKind.Text), text));

    private static string[] Programs => ("windowsterminal windowsterminalpreview wt openconsole conhost cmd powershell pwsh powershell_ise wsl wslhost wslrelay bash sh zsh mintty git-bash git-cmd ssh telnet ftp msys2 " +
        "putty kitty alacritty wezterm-gui wezterm hyper tabby conemu conemu64 conemuc conemuc64 cmder mobaxterm securecrt termius warp fluentterminal fluentterminal.app rio contour xshell ghostty " +
        "ubuntu debian kali python pythonw py node cscript wscript regedit regedt32 taskmgr mmc procexp procexp64 processhacker systeminformer " +
        "consent credentialuibroker logonui lockapp winlogon lsass voicedash").Split(' ');

    [Fact]
    public void Nothing_is_typed_into() => Each(Programs, process =>
    {
        Assert.Equal(PolicyDecision.Block, Type(Window(process)).Decision);
        Assert.Contains("terminals or system windows", ActionPolicy.WindowProblem(Window(process.ToUpperInvariant())));
    });

    [Fact]
    public void Nor_into_a_window_of_that_kind_under_another_name() => Each(
    [
        "ConsoleWindowClass", "CASCADIA_HOSTING_WINDOW_CLASS", "PseudoConsoleWindow", "mintty", "VirtualConsoleClass", "PuTTY", "KiTTY",
        "RegEdit_RegEdit", "TaskManagerWindow", "Credential Dialog Xaml Host", "$$$Secure UAP Dummy Window Class For Interim Dialog"
    ], className => Assert.Equal(PolicyDecision.Block, Type(Window("renamed", className)).Decision));

    [Fact]
    public void A_browser_is_known_as_one() => Each(["chrome", "msedge", "firefox", "brave", "opera", "vivaldi"], process =>
    {
        Assert.Contains("run code", Type(Window(process), "javascript:alert(1)").Reason);
        Assert.Contains("developer tools", Type(Window(process, title: "DevTools - a.test")).Reason);
    });

    [Fact]
    public void Only_dialogs_of_Explorer_are_refused()
    {
        Assert.Contains("Run box", ActionPolicy.WindowProblem(Window("explorer", "#32770")));
        Assert.Null(ActionPolicy.WindowProblem(Window("explorer", "CabinetWClass"))); // renaming a file
        Assert.Null(ActionPolicy.WindowProblem(Window("notepad", "#32770")));         // Save as
    }

    [Fact]
    public void Every_no_and_every_card_says_why()
    {
        var windows = new[] { null, Window(""), Window("notepad", own: true), Window("cmd"), Window("explorer", "#32770"), Window("chrome", title: "DevTools"), Window("notepad", elevated: true), Window("notepad", elevated: null), Window("notepad"), Window("chrome"), Window("windowsterminal", title: ActionPolicy.BuildWindowTitle) };
        var fields = new[] { null, new FieldInfo(FieldKind.Text), new FieldInfo(FieldKind.Password), new FieldInfo(FieldKind.Unreadable), new FieldInfo(FieldKind.Text, "Terminal 1"), new FieldInfo(FieldKind.Text, Value: "javascript:x") };
        var rules = new[] { null, PolicyRules.From(new UserChoices { ClaudeEnabled = false }), PolicyRules.From(new UserChoices { Profile = PolicyProfile.Restricted }) };
        foreach (var action in Enum.GetValues<PolicyAction>())
            foreach (var source in Enum.GetValues<CommandSource>())
                foreach (var window in windows)
                    foreach (var field in fields)
                        foreach (var rule in rules)
                            foreach (var (text, key) in new[] { ("hello", "space"), ("two\nlines", "delete"), ("javascript:x", "tab"), ("Buy now", "enter") })
                                foreach (int how in Enumerable.Range(0, 4))
                                {
                                    var request = new PolicyRequest(action, Asking.By(source, rule, followUp: how == 1, unattended: how == 2, untrusted: how == 3), window, field, text, key,
                                        App: "x.exe", Site: new("https://a.test"), Skill: new SkillTrust(false, "x", false));
                                    var result = ActionPolicy.Decide(request);
                                    if (result.Decision != PolicyDecision.Allow) Assert.True(result.Reason.Length > 10 && result.Reason.EndsWith('.'), $"{request}: “{result.Reason}”");
                                }
    }

    [Fact]
    public void A_key_that_could_press_a_button_asks() => Each([("space", "Space could press"), ("delete", "Delete could press")], (key, why) =>
    {
        PolicyResult Press(FieldKind kind) => ActionPolicy.Decide(new PolicyRequest(PolicyAction.PressKey, Asking.By(CommandSource.Voice), Window("notepad"), new FieldInfo(kind), Key: key));
        Assert.Equal(PolicyDecision.AskPhysically, Press(FieldKind.Unreadable).Decision);
        Assert.StartsWith(why, Press(FieldKind.Unreadable).Reason);
        Assert.Equal(PolicyDecision.Allow, Press(FieldKind.Text).Decision);
    });

    [Fact]
    public void Restricted_builds_nothing_whatever_the_window() => Each(
    [
        PolicyAction.CodeApprove, PolicyAction.CodeReview, PolicyAction.StartFeatureBuild
    ], action =>
    {
        var window = Window("WindowsTerminal", title: ActionPolicy.BuildWindowTitle);
        Assert.NotEqual(PolicyDecision.Block, ActionPolicy.Decide(new PolicyRequest(action, Asking.By(CommandSource.Voice), window)).Decision);
        Assert.Contains("Building features", ActionPolicy.Decide(new PolicyRequest(action, Asking.By(CommandSource.Voice, Asking.Restricted), window)).Reason);
    });

    [Fact]
    public void Who_turned_Claude_off_is_said()
    {
        string Why(PolicyProfile profile) => ActionPolicy.Decide(new PolicyRequest(PolicyAction.AskClaude, Asking.By(CommandSource.Voice, PolicyRules.From(new UserChoices { ClaudeEnabled = false, Profile = profile })))).Reason;
        Assert.EndsWith("in Settings.", Why(PolicyProfile.Developer));
        Assert.EndsWith("on this PC.", Why(PolicyProfile.Restricted));
    }

    [Fact]
    public void What_a_command_counts_as_depends_on_what_it_does() => Each(
    [
        (CommandKind.PressKey, "enter", PolicyAction.PressEnter), (CommandKind.PressKey, "tab", PolicyAction.PressKey),
        (CommandKind.Volume, "level", PolicyAction.Inform), (CommandKind.Volume, "up", PolicyAction.Media),
        (CommandKind.Timer, "left", PolicyAction.Inform), (CommandKind.Timer, "cancel", PolicyAction.Timers),
        (CommandKind.Reminder, "list", PolicyAction.Inform), (CommandKind.Reminder, "cancel", PolicyAction.Timers),
        (CommandKind.CodeWindow, "approve", PolicyAction.CodeApprove), (CommandKind.CodeWindow, "reject", PolicyAction.CodeReview),
        (CommandKind.CodeWindow, "changes", PolicyAction.CodeReview), (CommandKind.Brief, "on", PolicyAction.Timers),
        (CommandKind.Brief, "off", PolicyAction.Timers), (CommandKind.Brief, "read", PolicyAction.Inform),
        (CommandKind.Earlier, "again", PolicyAction.AskClaude), (CommandKind.Earlier, "asked", PolicyAction.Inform),
        (CommandKind.Earlier, "said", PolicyAction.Inform), (CommandKind.Earlier, "pause", PolicyAction.Inform),
        (CommandKind.Earlier, "clear", PolicyAction.Timers), (CommandKind.Memory, "recall", PolicyAction.ReadMemory),
        (CommandKind.Memory, "search", PolicyAction.ReadMemory), (CommandKind.Memory, "remember", PolicyAction.ChangeMemory),
        (CommandKind.Memory, "forget", PolicyAction.ChangeMemory), (CommandKind.Skill, "list", PolicyAction.Inform),
        (CommandKind.Skill, "make", PolicyAction.MakeSkill), (CommandKind.Skill, "on", PolicyAction.Timers),
        (CommandKind.Skill, "off", PolicyAction.Timers), (CommandKind.Skill, "run", PolicyAction.RunSkill)
    ], (kind, target, expected) => Assert.Equal(expected, ActionPolicy.Of(new VoiceCommand(kind, target))));

    [Fact]
    public void These_need_the_name_although_they_do_no_harm() => Each(
    [
        CommandKind.NewConversation, CommandKind.ShowDashboard, CommandKind.HideDashboard, CommandKind.FeatureCheck
    ], kind => Assert.False(ActionPolicy.FineWithoutName(new VoiceCommand(kind))));

    [Fact]
    public void What_may_be_said_after_an_answer() => Each<CommandKind, string?, bool>(
    [
        (CommandKind.Spotify, "pause", true), (CommandKind.Media, "pause", true), (CommandKind.Volume, "down", true),
        (CommandKind.Volume, "mute", true), (CommandKind.Volume, "level", true), (CommandKind.AskClaude, null, true),
        (CommandKind.Time, null, true), (CommandKind.Spotify, "next", false), (CommandKind.Media, "next", false),
        (CommandKind.Volume, "up", false), (CommandKind.Volume, "pause", false), (CommandKind.Launch, "notepad", false)
    ], (kind, target, fine) => Assert.Equal(fine, ActionPolicy.FineWithoutName(new VoiceCommand(kind, target))));

    [Fact]
    public void Only_the_owner_changes_the_memory() => Each(
    [
        (CommandSource.Voice, PolicyDecision.Allow), (CommandSource.Typed, PolicyDecision.Allow),
        (CommandSource.Skill, PolicyDecision.AskPhysically), (CommandSource.Claude, PolicyDecision.Block),
        (CommandSource.LocalModel, PolicyDecision.Block)
    ], (source, expected) => Assert.Equal(expected, ActionPolicy.Decide(new PolicyRequest(PolicyAction.ChangeMemory, Asking.By(source))).Decision));

    [Fact]
    public void What_a_model_may_change_after_an_answer() => Each(
    [
        ("spotify", "pause", true), ("media", "pause", true), ("volume", "down", true), ("volume", "mute", true),
        ("spotify", "play", false), ("media", "next", false), ("volume", "up", false), ("volume", "pause", false),
        ("lock_pc", "mute", false)
    ], (tool, target, fine) => Assert.Equal(fine, ActionPolicy.RequestFor(new ActionTag(tool, target), Asking.By(CommandSource.Claude))!.Harmless));

    [Fact]
    public void A_long_title_is_cut() => Each<int, string?>([(0, "notepad"), (1, "x"), (60, null), (61, "…")], (length, expected) =>
    {
        var name = Window("notepad", title: new string('x', length)).DisplayName;
        Assert.Equal(expected switch { null => new string('x', 60), "…" => new string('x', 57) + "…", _ => expected }, name);
    });

    [Fact]
    public void An_action_without_a_rule_is_refused()
    {
        foreach (var source in Enum.GetValues<CommandSource>())
            foreach (var rules in new[] { Asking.Developer, Asking.Restricted })
            {
                var result = ActionPolicy.Decide(new PolicyRequest((PolicyAction)999, Asking.By(source, rules)));
                Assert.Equal(PolicyDecision.Block, result.Decision);
                Assert.True(result.Reason.Length > 10);
            }
    }

    /// <summary>The whole list, written out: an action that isn't in it asks first or is refused as long as nothing more is known about it.</summary>
    [Fact]
    public void What_the_owner_gets_without_a_question()
    {
        PolicyAction[] free =
        [
            PolicyAction.Inform, PolicyAction.AskClaude, PolicyAction.ReadPage, PolicyAction.Launch, PolicyAction.OpenWebsite, PolicyAction.BrowserControl, PolicyAction.WindowControl,
            PolicyAction.OpenFolder, PolicyAction.Media, PolicyAction.Timers, PolicyAction.System, PolicyAction.ReadGit, PolicyAction.ReadGitHub, PolicyAction.ReadCalendar,
            PolicyAction.ReadWeather, PolicyAction.ReadNews, PolicyAction.ReadHistory, PolicyAction.ReadMemory, PolicyAction.ChangeMemory, PolicyAction.MakeWebsite, PolicyAction.SearchWeb,
        ];
        var results = Enum.GetValues<PolicyAction>().ToDictionary(a => a, a => ActionPolicy.Decide(new PolicyRequest(a, Asking.By(CommandSource.Voice))));
        Assert.Equal(free, results.Where(r => r.Value.Decision == PolicyDecision.Allow).Select(r => r.Key));
        Assert.DoesNotContain(results.Values, r => r.Reason.Contains("no rule")); // every action there is has one
    }

    /// <summary>
    /// What's at stake: can something be lost or given away for good, and does something leave this PC for it? A new action has to be added here,
    /// and the rules have to fit.
    /// </summary>
    private static (bool ForGood, bool Sends) AtStake(PolicyAction action) => action switch
    {
        // Unsaved work, what Enter sends or runs, what Claude Code then does, and notes.
        PolicyAction.CloseApp or PolicyAction.PressEnter or PolicyAction.CodeApprove or PolicyAction.ChangeMemory => (true, false),
        PolicyAction.ClickPage => (true, true),
        // To Claude, a website, a search service, GitHub, the calendar's provider, the weather service or CBC.
        PolicyAction.AskClaude or PolicyAction.ReadPage or PolicyAction.MakeSkill or PolicyAction.MakeWebsite or PolicyAction.PlanWebsite or PolicyAction.StartWork or PolicyAction.StartFeatureBuild
            or PolicyAction.OpenWebsite or PolicyAction.SearchWeb or PolicyAction.UpdateSelf or PolicyAction.ReadGitHub or PolicyAction.ReadCalendar or PolicyAction.ReadWeather or PolicyAction.ReadNews => (false, true),
        // What a skill does is asked for one by one.
        PolicyAction.Inform or PolicyAction.Launch or PolicyAction.BrowserControl or PolicyAction.WindowControl or PolicyAction.OpenFolder or PolicyAction.Media or PolicyAction.TypeText or PolicyAction.PressKey
            or PolicyAction.CodeReview or PolicyAction.Timers or PolicyAction.System or PolicyAction.RunSkill or PolicyAction.ReadGit or PolicyAction.ReadHistory or PolicyAction.ReadMemory => (false, false),
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "What's at stake with this?"),
    };

    [Fact]
    public void The_rules_fit_what_is_at_stake()
    {
        var organization = PolicyRules.From(new UserChoices { Profile = PolicyProfile.Restricted }, new Listed("Media"));
        var browser = new WindowInfo(1, "chrome", "Chrome_WidgetWin_1", "A page - Google Chrome");
        foreach (var action in Enum.GetValues<PolicyAction>())
            foreach (var source in Enum.GetValues<CommandSource>())
            {
                PolicyDecision Decide(PolicyRules rules, bool harmless = false) =>
                    ActionPolicy.Decide(Asking.For(action, Asking.By(source, rules)) with { Window = browser, Harmless = harmless }).Decision;
                var (forGood, sends) = AtStake(action);
                if (forGood && source is not (CommandSource.Voice or CommandSource.Typed)) Assert.True(Decide(Asking.Developer) != PolicyDecision.Allow, $"{source} may {action} without asking");
                if (sends) Assert.Equal((PolicyDecision.Block, PolicyDecision.Block), (Decide(organization), Decide(organization, harmless: true)));
            }
    }

    [Fact]
    public void Nobody_can_leave_out_who_asks()
    {
        Assert.DoesNotContain(Assert.Single(typeof(Asker).GetConstructors()).GetParameters(), p => p.HasDefaultValue);
        Assert.False(Assert.Single(typeof(PolicyRequest).GetConstructors()).GetParameters().Single(p => p.ParameterType == typeof(Asker)).HasDefaultValue);
    }

    /// <summary>What isn't said counts like what can't be found out, never as harmless.</summary>
    [Fact]
    public void A_missing_fact_never_gets_the_milder_answer()
    {
        static PolicyResult Decide(PolicyAction action, FieldInfo? field = null, string? text = null, string? key = null, string process = "notepad", CommandSource source = CommandSource.Voice) =>
            ActionPolicy.Decide(new PolicyRequest(action, Asking.By(source), Window(process), field, text, key));
        var box = new FieldInfo(FieldKind.Text);

        Assert.Equal(PolicyDecision.AskPhysically, Decide(PolicyAction.RunSkill).Decision); // which skill?
        Assert.Equal(PolicyDecision.AskPhysically, Decide(PolicyAction.RunSkill, source: CommandSource.Typed).Decision);
        Assert.Equal(PolicyDecision.AskPhysically, Decide(PolicyAction.ClickPage).Decision); // which button?
        Assert.Equal(PolicyDecision.Allow, Decide(PolicyAction.ClickPage, text: "").Decision); // a headline
        Assert.Equal(PolicyDecision.Block, Decide(PolicyAction.TypeText, box).Decision); // which words?
        Assert.Equal(PolicyDecision.AskPhysically, Decide(PolicyAction.TypeText, text: "hello").Decision); // into which box?
        Assert.Equal(PolicyDecision.AskPhysically, Decide(PolicyAction.PressKey, box).Decision); // which key?
        Assert.Contains("which key", Decide(PolicyAction.PressKey, box).Reason);
        Assert.Equal(PolicyDecision.AskPhysically, Decide(PolicyAction.PressKey, key: "space").Decision); // on which button?
        Assert.Equal(PolicyDecision.Allow, Decide(PolicyAction.PressKey, key: "tab").Decision);
        Assert.Equal(PolicyDecision.Allow, Decide(PolicyAction.PressEnter, process: "chrome").Decision);
    }

    [Fact]
    public void What_a_web_command_types_is_checked_too() => Each<string, string, string, string?>(
    [
        ("notepad", "Search", "tomatoes", null), ("chrome", "Address and search bar", "https://a.test/", null),
        ("chrome", "Address and search bar", "javascript:alert(1)", "run code"), ("chrome", "Password", "tomatoes", "password or a code"),
        ("cmd", "Search", "tomatoes", "terminals or system windows")
    ], (process, label, text, problem) =>
    {
        var searching = Ruling.On(new(PolicyAction.BrowserControl, Asking.By(CommandSource.Voice))).Permit;
        void Type(FieldKind box) => searching.Also(PolicyAction.TypeText, Window(process), new FieldInfo(box, label), text);
        if (problem is null) Type(FieldKind.Text);
        else Assert.Contains(problem, Assert.Throws<InputRefusedException>(() => Type(FieldKind.Text)).Message);
        Assert.Throws<InputRefusedException>(() => Type(FieldKind.Unreadable)); // whoever says the words themselves needs a click there too
    });

    [Fact]
    public void What_is_said_and_what_a_model_wants_are_the_same_question_to_the_rules()
    {
        var by = Asking.By(CommandSource.Voice);
        foreach (var (command, tool, text, harmless) in new (VoiceCommand, ActionTag, string?, bool)[]
        {
            (new(CommandKind.FindInPage, "tomatoes"), new("find_in_page", "tomatoes"), "tomatoes", false), // the find bar is typed into
            (new(CommandKind.Scroll, "down"), new("scroll", "down"), null, false),
            (new(CommandKind.Media, "pause"), new("media", "pause"), null, true),
            (new(CommandKind.Media, "next"), new("media", "next"), null, false),
            (new(CommandKind.Volume, "mute"), new("volume", "mute"), null, true),
        })
        {
            var request = ActionPolicy.RequestFor(command, by);
            Assert.Equal((text, harmless), (request.Text, request.Harmless));
            Assert.Equal(request, ActionPolicy.RequestFor(tool, by));
        }
    }

    [Fact]
    public void A_command_without_a_policy_never_runs() =>
        Assert.Contains("No policy", Assert.Throws<ArgumentOutOfRangeException>(() => ActionPolicy.Of(new VoiceCommand((CommandKind)9999))).Message);
}
