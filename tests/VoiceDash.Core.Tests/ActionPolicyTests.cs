using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class ActionPolicyTests
{
    internal static readonly WindowInfo Notepad = new(1, "Notepad", "Notepad", "Untitled - Notepad");
    internal static readonly WindowInfo Chrome = new(2, "chrome", "Chrome_WidgetWin_1", "Wikipedia - Google Chrome");
    internal static readonly WindowInfo PowerShell = new(3, "powershell", "ConsoleWindowClass", "Windows PowerShell");
    internal static readonly WindowInfo Build = new(4, "WindowsTerminal", "CASCADIA_HOSTING_WINDOW_CLASS", "VoiceDash build");
    private static readonly FieldInfo Box = new(FieldKind.Text);

    private static PolicyDecision Decide(PolicyAction action, WindowInfo? w = null, FieldInfo? field = null, string? text = null, string? key = null,
        CommandSource source = CommandSource.Voice) =>
        ActionPolicy.Decide(new PolicyRequest(action, Asking.By(source), w, field, text, key)).Decision;

    [Fact]
    public void Every_command_and_tool_has_a_rule()
    {
        foreach (var kind in Enum.GetValues<CommandKind>()) ActionPolicy.Of(new VoiceCommand(kind, "x")); // throws without one
        foreach (var tool in ToolRegistry.All) Assert.NotNull(ActionPolicy.Of(new ActionTag(tool.Name, "x")));
        Assert.Null(ActionPolicy.Of(new ActionTag("format_disk", "c")));
    }

    [Fact]
    public void Spoken_commands() => Each(
    [
        ("Dwayne, approve", PolicyDecision.AskPhysically), ("Dwayne, choose option 2", PolicyDecision.AskPhysically),
        ("Dwayne, tell Claude Code to delete the tests", PolicyDecision.AskPhysically),
        ("Dwayne, update yourself", PolicyDecision.AskPhysically), ("Dwayne, add a feature to set timers", PolicyDecision.AskPhysically),
        ("Dwayne, reject", PolicyDecision.Allow), ("Dwayne, show me the changes", PolicyDecision.Allow),
        ("Dwayne, close Notepad", PolicyDecision.AskByVoice), ("Dwayne, open Spotify", PolicyDecision.Allow)
    ], (phrase, expected) => Assert.Equal(expected, Decide(ActionPolicy.Of(new CommandParser("dwayne").Parse(phrase)), Build)));

    [Fact]
    public void Never_typed_into() => Each(
    [
        ("windowsterminal", "x"), ("WindowsTerminal", "CASCADIA_HOSTING_WINDOW_CLASS"), ("powershell", "ConsoleWindowClass"),
        ("pwsh", "x"), ("powershell_ise", "x"), ("cmd", "ConsoleWindowClass"), ("conhost", "x"), ("OpenConsole", "x"), ("wsl", "x"),
        ("ubuntu", "x"), ("mintty", "mintty"), ("git-bash", "x"), ("bash", "x"), ("putty", "PuTTY"),
        ("renamed-tool", "ConsoleWindowClass"), // a console program of any name
        ("explorer", "#32770"), // the Run box
        ("regedit", "RegEdit_RegEdit"), ("Taskmgr", "TaskManagerWindow"), ("CredentialUIBroker", "Credential Dialog Xaml Host"),
        ("consent", "x"), ("LogonUI", "x"), ("VoiceDash", "x"),
        ("", "x") // no name: not identified
    ], (process, windowClass) =>
    {
        var w = new WindowInfo(9, process, windowClass, "Some title");
        foreach (var source in Enum.GetValues<CommandSource>())
        {
            Assert.Equal(PolicyDecision.Block, Decide(PolicyAction.TypeText, w, Box, "whoami", source: source));
            Assert.Equal(PolicyDecision.Block, Decide(PolicyAction.PressEnter, w, Box, source: source));
            Assert.Equal(PolicyDecision.Block, Decide(PolicyAction.PressKey, w, Box, key: "tab", source: source));
        }
    });

    [Fact]
    public void Unknown_elevated_and_own_windows_are_blocked()
    {
        Assert.Equal(PolicyDecision.Block, Decide(PolicyAction.TypeText, null, Box, "hello"));
        Assert.Equal(PolicyDecision.Block, Decide(PolicyAction.TypeText, Notepad with { Elevated = true }, Box, "hello"));
        Assert.Equal(PolicyDecision.Block, Decide(PolicyAction.TypeText, Notepad with { Elevated = null }, Box, "hello"));
        Assert.Equal(PolicyDecision.Block, Decide(PolicyAction.TypeText, Notepad with { IsOwn = true }, Box, "hello"));
        Assert.Equal(PolicyDecision.Block, Decide(PolicyAction.PressEnter, Chrome with { Title = "DevTools - example.com" }, Box));
    }

    [Fact]
    public void A_terminal_inside_another_app_is_blocked() => Each(["Terminal 1, powershell", "Terminal input", "Console prompt"], label =>
        Assert.Equal(PolicyDecision.Block, Decide(PolicyAction.TypeText, new WindowInfo(5, "Code", "Chrome_WidgetWin_1", "x.cs - Visual Studio Code"), new(FieldKind.Text, label), "whoami")));

    [Fact]
    public void Enter_needs_a_click_except_in_a_browser()
    {
        Assert.Equal(PolicyDecision.Allow, Decide(PolicyAction.TypeText, Notepad, Box, "hello"));
        Assert.Equal(PolicyDecision.AskPhysically, Decide(PolicyAction.PressEnter, Notepad, Box));
        Assert.Equal(PolicyDecision.AskPhysically, Decide(PolicyAction.PressEnter, new WindowInfo(6, "SearchHost", "Windows.UI.Core.CoreWindow", "Search"), Box));
        Assert.Equal(PolicyDecision.Allow, Decide(PolicyAction.PressEnter, Chrome, Box));
        Assert.Equal(PolicyDecision.Allow, Decide(PolicyAction.PressEnter, Notepad, Box, source: CommandSource.Typed)); // typing is a physical act
    }

    [Fact]
    public void Addresses_that_run_code_are_blocked_in_browsers() => Each(
    [
        "javascript:alert(1)", "  JavaScript : alert(1)", "java script:alert(1)", "data:text/html,x", "file:///c:/x", "VBScript:x",
        "java\u200Bscript:x"
    ], text =>
    {
        Assert.Equal(PolicyDecision.Block, Decide(PolicyAction.TypeText, Chrome, Box, text));
        Assert.Equal(PolicyDecision.Block, Decide(PolicyAction.TypeText, Chrome, Box, text, source: CommandSource.Typed));
        Assert.Equal(PolicyDecision.Block, Decide(PolicyAction.PressEnter, Chrome, new(FieldKind.Text, "Address and search bar", text)));
    });

    [Fact]
    public void An_address_that_runs_code_cannot_be_typed_in_two_parts()
    {
        Assert.Equal(PolicyDecision.Block, Decide(PolicyAction.TypeText, Chrome, new(FieldKind.Text, "", "java"), "script:alert(1)"));
        Assert.Equal(PolicyDecision.Allow, Decide(PolicyAction.TypeText, Chrome, new(FieldKind.Text, "", "file:///c:/x.pdf"), "wikipedia"));
        Assert.Equal(PolicyDecision.Allow, Decide(PolicyAction.TypeText, Chrome, Box, "what is javascript"));
    }

    [Fact]
    public void Secret_boxes_are_refused_by_label() => Each(
    [
        "Password", "Enter your passcode", "PIN", "One-time code", "Verification code", "CVV", "Card number", "cardNumber", "user_pin",
        "cc-csc"
    ], label =>
    {
        var result = ActionPolicy.Decide(new PolicyRequest(PolicyAction.TypeText, Asking.By(CommandSource.Typed), Chrome, new(FieldKind.Text, label), "hunter2"));
        Assert.Equal(PolicyDecision.Block, result.Decision);
        Assert.True(result.Secret);
        Assert.DoesNotContain("hunter2", result.Reason);
    });

    [Fact]
    public void Ordinary_boxes_are_not_taken_for_secret_ones() => Each(
    [
        "Search Pinterest", "Shipping address", "Address and search bar", "Discard changes note", "Message", "Postal code"
    ], label => Assert.False(ActionPolicy.IsSecretLabel(label)));

    [Fact]
    public void Password_boxes_are_refused_and_unreadable_ones_need_a_click()
    {
        Assert.Equal(PolicyDecision.Block, Decide(PolicyAction.TypeText, Chrome, new(FieldKind.Password), "x"));
        Assert.Equal(PolicyDecision.AskPhysically, Decide(PolicyAction.TypeText, Notepad, new(FieldKind.Unreadable), "x"));
        Assert.Equal(PolicyDecision.Block, Decide(PolicyAction.TypeText, Notepad, Box, "whoami\n")); // a line break is an Enter
        Assert.Equal(PolicyDecision.AskPhysically, Decide(PolicyAction.PressKey, Notepad, new(FieldKind.Unreadable), key: "space")); // presses a button
        Assert.Equal(PolicyDecision.Allow, Decide(PolicyAction.PressKey, Notepad, Box, key: "space"));
        Assert.Equal(PolicyDecision.Allow, Decide(PolicyAction.PressKey, Notepad, new(FieldKind.Unreadable), key: "tab"));
    }

    [Fact]
    public void Only_the_window_VoiceDash_opened_takes_code_commands()
    {
        Assert.Equal(PolicyDecision.AskPhysically, Decide(PolicyAction.CodeApprove, Build));
        Assert.Equal(PolicyDecision.Allow, Decide(PolicyAction.CodeApprove, Build, source: CommandSource.Typed));
        foreach (var w in new[] { null, PowerShell, Build with { Title = "VoiceDash build 2" }, Build with { Elevated = true }, Chrome with { Title = "VoiceDash build" } })
            foreach (var action in new[] { PolicyAction.CodeApprove, PolicyAction.CodeReview })
                Assert.Equal(PolicyDecision.Block, Decide(action, w, source: CommandSource.Typed));
        Assert.Equal(PolicyDecision.Block, Decide(PolicyAction.TypeText, Build, Box, "hello")); // ordinary typing isn't the exception
    }
}
