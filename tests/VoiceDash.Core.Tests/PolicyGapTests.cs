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

    public static TheoryData<string> Programs => [.. ("windowsterminal windowsterminalpreview wt openconsole conhost cmd powershell pwsh powershell_ise wsl wslhost wslrelay bash sh zsh mintty git-bash git-cmd ssh telnet ftp msys2 " +
        "putty kitty alacritty wezterm-gui wezterm hyper tabby conemu conemu64 conemuc conemuc64 cmder mobaxterm securecrt termius warp fluentterminal fluentterminal.app rio contour xshell ghostty " +
        "ubuntu debian kali python pythonw py node cscript wscript regedit regedt32 taskmgr mmc procexp procexp64 processhacker systeminformer " +
        "consent credentialuibroker logonui lockapp winlogon lsass voicedash").Split(' ')];

    [Theory]
    [MemberData(nameof(Programs))]
    public void Nothing_is_typed_into(string process)
    {
        Assert.Equal(PolicyDecision.Block, Type(Window(process)).Decision);
        Assert.Contains("terminals or system windows", ActionPolicy.WindowProblem(Window(process.ToUpperInvariant())));
    }

    [Theory]
    [InlineData("ConsoleWindowClass")]
    [InlineData("CASCADIA_HOSTING_WINDOW_CLASS")]
    [InlineData("PseudoConsoleWindow")]
    [InlineData("mintty")]
    [InlineData("VirtualConsoleClass")]
    [InlineData("PuTTY")]
    [InlineData("KiTTY")]
    [InlineData("RegEdit_RegEdit")]
    [InlineData("TaskManagerWindow")]
    [InlineData("Credential Dialog Xaml Host")]
    [InlineData("$$$Secure UAP Dummy Window Class For Interim Dialog")]
    public void Nor_into_a_window_of_that_kind_under_another_name(string className) =>
        Assert.Equal(PolicyDecision.Block, Type(Window("renamed", className)).Decision);

    [Theory]
    [InlineData("chrome")]
    [InlineData("msedge")]
    [InlineData("firefox")]
    [InlineData("brave")]
    [InlineData("opera")]
    [InlineData("vivaldi")]
    public void A_browser_is_known_as_one(string process)
    {
        Assert.Contains("run code", Type(Window(process), "javascript:alert(1)").Reason);
        Assert.Contains("developer tools", Type(Window(process, title: "DevTools - a.test")).Reason);
    }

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

    [Theory]
    [InlineData("space", "Space could press")]
    [InlineData("delete", "Delete could press")]
    public void A_key_that_could_press_a_button_asks(string key, string why)
    {
        PolicyResult Press(FieldKind kind) => ActionPolicy.Decide(new PolicyRequest(PolicyAction.PressKey, Asking.By(CommandSource.Voice), Window("notepad"), new FieldInfo(kind), Key: key));
        Assert.Equal(PolicyDecision.AskPhysically, Press(FieldKind.Unreadable).Decision);
        Assert.StartsWith(why, Press(FieldKind.Unreadable).Reason);
        Assert.Equal(PolicyDecision.Allow, Press(FieldKind.Text).Decision);
    }

    [Theory]
    [InlineData(PolicyAction.CodeApprove)]
    [InlineData(PolicyAction.CodeReview)]
    [InlineData(PolicyAction.StartFeatureBuild)]
    public void Restricted_builds_nothing_whatever_the_window(PolicyAction action)
    {
        var window = Window("WindowsTerminal", title: ActionPolicy.BuildWindowTitle);
        Assert.NotEqual(PolicyDecision.Block, ActionPolicy.Decide(new PolicyRequest(action, Asking.By(CommandSource.Voice), window)).Decision);
        Assert.Contains("Building features", ActionPolicy.Decide(new PolicyRequest(action, Asking.By(CommandSource.Voice, Asking.Restricted), window)).Reason);
    }

    [Fact]
    public void Who_turned_Claude_off_is_said()
    {
        string Why(PolicyProfile profile) => ActionPolicy.Decide(new PolicyRequest(PolicyAction.AskClaude, Asking.By(CommandSource.Voice, PolicyRules.From(new UserChoices { ClaudeEnabled = false, Profile = profile })))).Reason;
        Assert.EndsWith("in Settings.", Why(PolicyProfile.Developer));
        Assert.EndsWith("on this PC.", Why(PolicyProfile.Restricted));
    }

    [Theory]
    [InlineData(CommandKind.PressKey, "enter", PolicyAction.PressEnter)]
    [InlineData(CommandKind.PressKey, "tab", PolicyAction.PressKey)]
    [InlineData(CommandKind.Volume, "level", PolicyAction.Inform)]
    [InlineData(CommandKind.Volume, "up", PolicyAction.Media)]
    [InlineData(CommandKind.Timer, "left", PolicyAction.Inform)]
    [InlineData(CommandKind.Timer, "cancel", PolicyAction.Timers)]
    [InlineData(CommandKind.Reminder, "list", PolicyAction.Inform)]
    [InlineData(CommandKind.Reminder, "cancel", PolicyAction.Timers)]
    [InlineData(CommandKind.CodeWindow, "approve", PolicyAction.CodeApprove)]
    [InlineData(CommandKind.CodeWindow, "reject", PolicyAction.CodeReview)]
    [InlineData(CommandKind.CodeWindow, "changes", PolicyAction.CodeReview)]
    [InlineData(CommandKind.Brief, "on", PolicyAction.Timers)]
    [InlineData(CommandKind.Brief, "off", PolicyAction.Timers)]
    [InlineData(CommandKind.Brief, "read", PolicyAction.Inform)]
    [InlineData(CommandKind.Earlier, "again", PolicyAction.AskClaude)]
    [InlineData(CommandKind.Earlier, "asked", PolicyAction.Inform)]
    [InlineData(CommandKind.Earlier, "said", PolicyAction.Inform)]
    [InlineData(CommandKind.Earlier, "pause", PolicyAction.Inform)]
    [InlineData(CommandKind.Earlier, "clear", PolicyAction.Timers)]
    [InlineData(CommandKind.Memory, "recall", PolicyAction.ReadMemory)]
    [InlineData(CommandKind.Memory, "search", PolicyAction.ReadMemory)]
    [InlineData(CommandKind.Memory, "remember", PolicyAction.ChangeMemory)]
    [InlineData(CommandKind.Memory, "forget", PolicyAction.ChangeMemory)]
    [InlineData(CommandKind.Skill, "list", PolicyAction.Inform)]
    [InlineData(CommandKind.Skill, "make", PolicyAction.MakeSkill)]
    [InlineData(CommandKind.Skill, "on", PolicyAction.Timers)]
    [InlineData(CommandKind.Skill, "off", PolicyAction.Timers)]
    [InlineData(CommandKind.Skill, "run", PolicyAction.RunSkill)]
    public void What_a_command_counts_as_depends_on_what_it_does(CommandKind kind, string target, PolicyAction expected) =>
        Assert.Equal(expected, ActionPolicy.Of(new VoiceCommand(kind, target)));

    [Theory]
    [InlineData(CommandKind.NewConversation)]
    [InlineData(CommandKind.ShowDashboard)]
    [InlineData(CommandKind.HideDashboard)]
    [InlineData(CommandKind.FeatureCheck)]
    public void These_need_the_name_although_they_do_no_harm(CommandKind kind) => Assert.False(ActionPolicy.FineWithoutName(new VoiceCommand(kind)));

    [Theory]
    [InlineData(CommandKind.Spotify, "pause", true)]
    [InlineData(CommandKind.Media, "pause", true)]
    [InlineData(CommandKind.Volume, "down", true)]
    [InlineData(CommandKind.Volume, "mute", true)]
    [InlineData(CommandKind.Volume, "level", true)]
    [InlineData(CommandKind.AskClaude, null, true)]
    [InlineData(CommandKind.Time, null, true)]
    [InlineData(CommandKind.Spotify, "next", false)]
    [InlineData(CommandKind.Media, "next", false)]
    [InlineData(CommandKind.Volume, "up", false)]
    [InlineData(CommandKind.Volume, "pause", false)]
    [InlineData(CommandKind.Launch, "notepad", false)]
    public void What_may_be_said_after_an_answer(CommandKind kind, string? target, bool fine) => Assert.Equal(fine, ActionPolicy.FineWithoutName(new VoiceCommand(kind, target)));

    [Theory]
    [InlineData(CommandSource.Voice, PolicyDecision.Allow)]
    [InlineData(CommandSource.Typed, PolicyDecision.Allow)]
    [InlineData(CommandSource.Skill, PolicyDecision.AskPhysically)]
    [InlineData(CommandSource.Claude, PolicyDecision.Block)]
    [InlineData(CommandSource.LocalModel, PolicyDecision.Block)]
    public void Only_the_owner_changes_the_memory(CommandSource source, PolicyDecision expected) =>
        Assert.Equal(expected, ActionPolicy.Decide(new PolicyRequest(PolicyAction.ChangeMemory, Asking.By(source))).Decision);

    [Theory]
    [InlineData("spotify", "pause", true)]
    [InlineData("media", "pause", true)]
    [InlineData("volume", "down", true)]
    [InlineData("volume", "mute", true)]
    [InlineData("spotify", "play", false)]
    [InlineData("media", "next", false)]
    [InlineData("volume", "up", false)]
    [InlineData("volume", "pause", false)]
    [InlineData("lock_pc", "mute", false)]
    public void What_a_model_may_change_after_an_answer(string tool, string target, bool fine) => Assert.Equal(fine, ActionPolicy.HarmlessChange(new ActionTag(tool, target)));

    [Theory]
    [InlineData(0, "notepad")]
    [InlineData(1, "x")]
    [InlineData(60, null)]
    [InlineData(61, "…")]
    public void A_long_title_is_cut(int length, string? expected)
    {
        var name = Window("notepad", title: new string('x', length)).DisplayName;
        Assert.Equal(expected switch { null => new string('x', 60), "…" => new string('x', 57) + "…", _ => expected }, name);
    }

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
            PolicyAction.ReadWeather, PolicyAction.ReadNews, PolicyAction.ReadHistory, PolicyAction.ReadMemory, PolicyAction.ChangeMemory, PolicyAction.MakeWebsite,
        ];
        var results = Enum.GetValues<PolicyAction>().ToDictionary(a => a, a => ActionPolicy.Decide(new PolicyRequest(a, Asking.By(CommandSource.Voice))));
        Assert.Equal(free, results.Where(r => r.Value.Decision == PolicyDecision.Allow).Select(r => r.Key));
        Assert.DoesNotContain(results.Values, r => r.Reason.Contains("no rule")); // every action there is has one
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

    [Theory]
    [InlineData("notepad", "Search", "tomatoes", null)]
    [InlineData("chrome", "Address and search bar", "https://a.test/", null)]
    [InlineData("chrome", "Address and search bar", "javascript:alert(1)", "run code")]
    [InlineData("chrome", "Password", "tomatoes", "password or a code")]
    [InlineData("cmd", "Search", "tomatoes", "terminals or system windows")]
    public void What_a_web_command_types_is_checked_too(string process, string label, string text, string? problem)
    {
        var searching = Ruling.On(new(PolicyAction.BrowserControl, Asking.By(CommandSource.Voice))).Permit;
        void Type(FieldKind box) => searching.Also(PolicyAction.TypeText, Window(process), new FieldInfo(box, label), text);
        if (problem is null) Type(FieldKind.Text);
        else Assert.Contains(problem, Assert.Throws<InputRefusedException>(() => Type(FieldKind.Text)).Message);
        Assert.Throws<InputRefusedException>(() => Type(FieldKind.Unreadable)); // whoever says the words themselves needs a click there too
    }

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
