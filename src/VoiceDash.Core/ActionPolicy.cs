using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>What has to happen before an action may run, from least to most strict.</summary>
public enum PolicyDecision
{
    Allow,
    /// <summary>A spoken or clicked yes.</summary>
    AskByVoice,
    /// <summary>A click on a card in VoiceDash. Nothing said out loud counts.</summary>
    AskPhysically,
    Block,
}

/// <summary>Where a request came from. Typed means the owner's own keyboard or mouse in VoiceDash.</summary>
public enum CommandSource { Voice, Typed, Claude, LocalModel, Skill }

public enum PolicyProfile { Developer, Restricted }

public enum PolicyAction
{
    /// <summary>Only says or shows something: the time, the dashboard, a list of tabs.</summary>
    Inform,
    AskClaude,
    /// <summary>Sends the text of the page in the browser to Claude.</summary>
    ReadPage,
    Launch,
    CloseApp,
    OpenWebsite,
    /// <summary>Tabs, scrolling and the find bar, in a browser window.</summary>
    BrowserControl,
    /// <summary>Clicking a link or button on a web page. Text is its name.</summary>
    ClickPage,
    WindowControl,
    OpenFolder,
    Media,
    TypeText,
    PressKey,
    PressEnter,
    /// <summary>Approve, pick an option or send a message in the Claude Code window VoiceDash opened.</summary>
    CodeApprove,
    /// <summary>Reject, or ask to see the changes, in that window.</summary>
    CodeReview,
    StartFeatureBuild,
    UpdateSelf,
    /// <summary>Setting and cancelling timers and reminders.</summary>
    Timers,
    /// <summary>Screen brightness, and locking the PC.</summary>
    System,
    /// <summary>Starting a skill. What it then does is asked for one by one.</summary>
    RunSkill,
    /// <summary>Saving a new skill.</summary>
    MakeSkill,
    /// <summary>Looking in the project folders the owner chose.</summary>
    ReadGit,
    ReadGitHub,
    ReadCalendar,
    ReadWeather,
    /// <summary>CBC's headlines, for the brief.</summary>
    ReadNews,
    /// <summary>Counts of what VoiceDash did.</summary>
    ReadHistory,
    ReadMemory,
    /// <summary>Saving, forgetting or tidying what's remembered.</summary>
    ChangeMemory,
    /// <summary>Saving a new website that Claude wrote, and opening it.</summary>
    MakeWebsite,
    /// <summary>Making a project folder for a website and starting Claude Code there.</summary>
    PlanWebsite,
    /// <summary>Copying a file the owner named into a new folder and starting Claude Code there.</summary>
    StartWork,
}

/// <summary>What's known about a skill that is to run.</summary>
/// <param name="Approved">The owner approved exactly this file.</param>
public sealed record SkillTrust(bool BuiltIn, string Hash, bool Approved);

/// <summary>A window as Windows describes it.</summary>
/// <param name="Elevated">Runs as administrator; null when that couldn't be found out.</param>
/// <param name="IsOwn">One of VoiceDash's own windows.</param>
public sealed record WindowInfo(long Handle, string Process, string ClassName, string Title, bool? Elevated = false, bool IsOwn = false)
{
    /// <summary>A name to show the user, without a browser's or editor's whole title.</summary>
    public string DisplayName => Title.Length is > 0 and <= 60 ? Title : Title.Length > 60 ? Title[..57] + "…" : Process;
}

public enum FieldKind
{
    /// <summary>A box that takes text.</summary>
    Text,
    /// <summary>The control with the keyboard isn't a text box, or Windows couldn't say what it is.</summary>
    Unreadable,
    Password,
}

/// <summary>The control that has the keyboard.</summary>
/// <param name="Label">Its name, id and help text, for spotting boxes for passwords and codes.</param>
/// <param name="Value">What's in it already, where that can be read. Never logged or repeated.</param>
public sealed record FieldInfo(FieldKind Kind, string Label = "", string Value = "");

/// <summary>Who asks, and in what situation. Nothing here has a default, so nobody can forget a fact and get the milder answer.</summary>
/// <param name="Rules">The user's choices and the organization's policy.</param>
/// <param name="FollowUp">Said, or asked for by a model, right after an answer, without the wake word.</param>
/// <param name="Unattended">A skill running by itself, with nobody watching.</param>
/// <param name="Untrusted">Asked for by a skill that has read words written by others, which could have led it there.</param>
/// <param name="Stop">Cancelled when the owner presses Emergency stop. From then on nothing is allowed any more that was asked for before.</param>
public sealed record Asker(CommandSource Source, PolicyRules Rules, bool FollowUp, bool Unattended, bool Untrusted, CancellationToken Stop);

/// <summary>What is to be done. A fact about it that's missing counts like one that can't be found out, never as harmless.</summary>
/// <param name="Text">What's typed, or the name of the button. Empty for a headline, whose words don't say what a click does.</param>
/// <param name="App">For opening or closing an app: its <see cref="PolicyRules.AppKey"/>. As long as it isn't known, only the kind of command is decided on.</param>
/// <param name="Site">For opening a page: its address. As long as it isn't known, the same.</param>
/// <param name="Skill">For running a skill: which.</param>
/// <param name="Harmless">For a follow-up: one of the few things that are fine then although they change something.</param>
public sealed record PolicyRequest(
    PolicyAction Action,
    Asker By,
    WindowInfo? Window = null,
    FieldInfo? Field = null,
    string? Text = null,
    string? Key = null,
    string? App = null,
    Uri? Site = null,
    SkillTrust? Skill = null,
    bool Harmless = false);

/// <param name="Reason">Why it was blocked or needs a click, in words for the user. Never contains the text to be typed.</param>
/// <param name="Secret">The words were meant for a password or code box, so they must not be shown or kept.</param>
public sealed record PolicyResult(PolicyDecision Decision, string Reason = "", bool Secret = false)
{
    public static readonly PolicyResult Allowed = new(PolicyDecision.Allow);
}

/// <summary>
/// Decides whether an action may run. Every route asks here: the parser, Claude, the local model and typed commands.
/// Anything near the microphone can say a command, so what could run a program or approve code needs a click,
/// and some windows are never typed into at all.
/// </summary>
public static partial class ActionPolicy
{
    /// <summary>The Claude Code window VoiceDash opens for a feature, the only terminal it may type into.</summary>
    public const string BuildWindowTitle = "VoiceDash build";

    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
        { "chrome", "msedge", "firefox", "brave", "opera", "vivaldi" };

    // Programs where typed words are commands, or that guard passwords and the system.
    private static readonly HashSet<string> BlockedProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "windowsterminal", "windowsterminalpreview", "wt", "openconsole", "conhost", "cmd", "powershell", "pwsh", "powershell_ise",
        "wsl", "wslhost", "wslrelay", "bash", "sh", "zsh", "mintty", "git-bash", "git-cmd", "ssh", "telnet", "ftp", "msys2",
        "putty", "kitty", "alacritty", "wezterm-gui", "wezterm", "hyper", "tabby", "conemu", "conemu64", "conemuc", "conemuc64", "cmder",
        "mobaxterm", "securecrt", "termius", "warp", "fluentterminal", "fluentterminal.app", "rio", "contour", "xshell", "ghostty",
        "ubuntu", "debian", "kali", "python", "pythonw", "py", "node", "cscript", "wscript",
        "regedit", "regedt32", "taskmgr", "mmc", "procexp", "procexp64", "processhacker", "systeminformer",
        "consent", "credentialuibroker", "logonui", "lockapp", "winlogon", "lsass", "voicedash",
    };

    private static readonly HashSet<string> BlockedClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "ConsoleWindowClass", "CASCADIA_HOSTING_WINDOW_CLASS", "PseudoConsoleWindow", "mintty", "VirtualConsoleClass", "PuTTY", "KiTTY",
        "RegEdit_RegEdit", "TaskManagerWindow", "Credential Dialog Xaml Host", "$$$Secure UAP Dummy Window Class For Interim Dialog",
    };

    [GeneratedRegex(@"\b(?:pass\s*(?:word|code|phrase|key)s?|passwd|pwd|pin|pin\s*(?:code|number)|one[\s-]*time\s*(?:code|pass\w*|pin)|otp|2fa|mfa|totp" +
        @"|(?:verification|security|authentication|auth|authenticator|access|recovery|backup|sms|login|sign[\s-]*in|confirmation|(?:six|6)[\s-]*digit)\s*(?:code|pin|key|number)" +
        @"|cvv2?|cvc2?|csc|(?:credit|debit|bank)?\s*card\s*(?:number|no|num)|cc\s*(?:number|num|csc|cvc|cvv)|api\s*key|secret(?:\s*key)?|private\s*key)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretLabel();

    // "cardNumber", "user_pin": ids run their words together.
    [GeneratedRegex(@"(?<=[a-z0-9])(?=[A-Z])|[_\-./:]+", RegexOptions.CultureInvariant)]
    private static partial Regex IdBreaks();

    // VS Code and others name the box of their built-in terminal like this; browsers do for their console.
    [GeneratedRegex(@"^\s*terminal\b|\bterminal\s+(?:input|\d+)\b|\bconsole\s+prompt\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TerminalLabel();

    // Buttons that spend money, send something, delete something or give something away.
    [GeneratedRegex(@"\b(?:buy|purchase|pay|check\s*out|orders?|donate|bid|book|reserve|transfer|withdraw|send|reply|post|tweet|publish|submit|confirm|merge|deploy" +
        @"|delete|remove|erase|discard|deactivate|reset|unlink|disconnect|cancel\s+\w+|close\s+(?:my\s+)?account|install|download|allow|authori[sz]e|grant|approve|agree|accept(?!\s+(?:all|cookies|all\s+cookies)$))\b",
        RegexOptions.CultureInvariant)]
    private static partial Regex RiskyButton();

    [GeneratedRegex(@"^(?:javascript|data|file|vbscript):", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ScriptAddress();

    public static bool IsBrowser(WindowInfo window) => Browsers.Contains(window.Process);

    /// <summary>Is this box for a password, PIN, one-time code or card number, going by what it's called?</summary>
    public static bool IsSecretLabel(string label) => SecretLabel().IsMatch(label) || SecretLabel().IsMatch(IdBreaks().Replace(label, " "));

    /// <summary>Does a button with this name do more than open or show something?</summary>
    public static bool IsRiskyButton(string name) => RiskyButton().IsMatch(TextNormalizer.Normalize(IdBreaks().Replace(name, " ")));

    /// <summary>Would a browser's address bar run this instead of searching for it? Spaces and case don't matter.</summary>
    public static bool IsScriptAddress(string text) =>
        ScriptAddress().IsMatch(new string(text.Where(c => !char.IsWhiteSpace(c) && !char.IsControl(c) && c is not ('\u200B' or '\u200C' or '\u200D' or '\uFEFF')).ToArray()));

    public static PolicyResult Decide(PolicyRequest r)
    {
        if (Forbidden(r) is { } no) return no;
        var result = r.By.Rules.Profile == PolicyProfile.Restricted && Restricted(r) is { } stricter ? stricter : DecideDeveloper(r);
        // A skill that read other people's words may have been talked into this. The owner sees exactly what it is and decides.
        if (r.By.Untrusted && result.Decision is PolicyDecision.Allow or PolicyDecision.AskByVoice && !OnlyInforms(r.Action))
            result = Click("The skill read text that others wrote before it asked for this.");
        // Typing a skill's name doesn't show what's in it.
        if (r.Action is PolicyAction.RunSkill or PolicyAction.MakeSkill) return result;
        // Typing into VoiceDash is a physical act already, so it doesn't take a click as well. The blocks stay.
        return result.Decision == PolicyDecision.AskPhysically && r.By.Source == CommandSource.Typed ? PolicyResult.Allowed : result;
    }

    /// <summary>What the settings or the organization turned off, in either profile.</summary>
    private static PolicyResult? Forbidden(PolicyRequest r) => r switch
    {
        // Without the wake word nobody can tell who was meant, so nothing that acts.
        { By.FollowUp: true, Harmless: false, Action: not (PolicyAction.Inform or PolicyAction.AskClaude) } => Block("Say my name first for that."),
        { By.Unattended: true } when !OnlyInforms(r.Action) => Block("A skill that runs by itself may only look things up."),
        { By.Rules.Claude: false, Action: PolicyAction.AskClaude or PolicyAction.ReadPage } =>
            Block(r.By.Rules.Managed(PolicyRules.AllowClaude) || r.By.Rules.Profile == PolicyProfile.Restricted ? "Asking Claude is turned off on this PC." : "Asking Claude is turned off in Settings."),
        { By.Rules.Pages: false, Action: PolicyAction.ReadPage } => Block("Your organization's list of blocked sites can't be read, so I don't read pages."),
        _ => null,
    };

    /// <summary>Finds something out, and changes nothing.</summary>
    public static bool OnlyInforms(PolicyAction action) => action is PolicyAction.Inform || PolicyRules.Sources.Contains(action);

    private static PolicyResult DecideDeveloper(PolicyRequest r) => r.Action switch
    {
        PolicyAction.CloseApp => new(PolicyDecision.AskByVoice, "Closing an app could lose work."),
        PolicyAction.StartFeatureBuild => Click("This starts Claude Code on VoiceDash's own source."),
        PolicyAction.RunSkill when r.Skill is not ({ BuiltIn: true } or { Approved: true }) => Click("This skill is new, or its file has changed."),
        PolicyAction.MakeSkill => Click("This saves a new skill."),
        // Only the owner's own words start this. A skill may offer to keep what the owner told it.
        PolicyAction.ChangeMemory when r.By.Source == CommandSource.Skill => Click("This saves something to your memory."),
        PolicyAction.ChangeMemory when !ByOwner(r) => Block("Only you can change what I remember."),
        PolicyAction.PlanWebsite => ByOwner(r) ? Click("This starts Claude Code in a new folder.") : Block("Only you can start a website."),
        PolicyAction.StartWork => Click("This starts Claude Code in a new folder, and can give it a copy of a file."),
        PolicyAction.MakeWebsite when !ByOwner(r) => Click("This has Claude write a website and opens it."),
        // A page or a skill could talk a model into it.
        PolicyAction.ClickPage when !ByOwner(r) => Block("Only you can have me click on a page."),
        PolicyAction.ClickPage when r.Text is not { } button || IsRiskyButton(button) => Click("That could buy, send, change or delete something."),
        PolicyAction.UpdateSelf => Click("This rebuilds and restarts VoiceDash."),
        PolicyAction.CodeApprove => BuildWindow(r.Window) ?? Click("This lets Claude Code go ahead."),
        PolicyAction.CodeReview => BuildWindow(r.Window) ?? PolicyResult.Allowed,
        PolicyAction.TypeText or PolicyAction.PressKey or PolicyAction.PressEnter => Keyboard(r.Action, r.Window, r.Field, r.Text, r.Key),
        PolicyAction.Inform or PolicyAction.AskClaude or PolicyAction.ReadPage or PolicyAction.Launch or PolicyAction.OpenWebsite or PolicyAction.BrowserControl
            or PolicyAction.ClickPage or PolicyAction.WindowControl or PolicyAction.OpenFolder or PolicyAction.Media or PolicyAction.Timers or PolicyAction.System
            or PolicyAction.RunSkill or PolicyAction.ReadGit or PolicyAction.ReadGitHub or PolicyAction.ReadCalendar or PolicyAction.ReadWeather or PolicyAction.ReadNews
            or PolicyAction.ReadHistory or PolicyAction.ReadMemory or PolicyAction.ChangeMemory or PolicyAction.MakeWebsite => PolicyResult.Allowed,
        _ => Block("I have no rule for that, so I won't do it."),
    };

    private static bool ByOwner(PolicyRequest r) => r.By.Source is CommandSource.Voice or CommandSource.Typed;

    private static PolicyResult? Restricted(PolicyRequest r) => r.Action switch
    {
        PolicyAction.TypeText or PolicyAction.PressKey or PolicyAction.PressEnter => Block("Typing and key presses are turned off on this PC."),
        PolicyAction.CodeApprove or PolicyAction.CodeReview or PolicyAction.StartFeatureBuild => Block("Building features is turned off on this PC."),
        PolicyAction.UpdateSelf => Block("Updating VoiceDash by command is turned off on this PC."),
        PolicyAction.ReadPage => Block("Reading web pages is turned off on this PC."),
        PolicyAction.BrowserControl when r.Text is not null => Block("Typing is turned off on this PC, also in the find bar."),
        PolicyAction.Inform => null,
        _ when !r.By.Rules.Commands.Contains(r.Action) => Block("That kind of command isn't approved on this PC."),
        PolicyAction.RunSkill when r.Skill is { BuiltIn: false } skill =>
            r.By.Rules.IsApprovedSkill(skill.Hash) ? PolicyResult.Allowed : Block("Only built-in skills and ones your organization approved run on this PC."),
        _ when r.App is { } app && !r.By.Rules.IsApprovedApp(app) => Block("That app isn't on this PC's list of approved apps."),
        _ when r.Site is { } site && !r.By.Rules.IsApprovedSite(site) => Block("That site isn't on this PC's list of approved sites."),
        _ => null,
    };

    private static PolicyResult Click(string why) => new(PolicyDecision.AskPhysically, why);
    private static PolicyResult Block(string why, bool secret = false) => new(PolicyDecision.Block, why, secret);

    private static PolicyResult? BuildWindow(WindowInfo? w) =>
        w is { IsOwn: false, Elevated: false } && w.Title.Trim().Equals(BuildWindowTitle, StringComparison.OrdinalIgnoreCase)
            && w.Process.StartsWith("windowsterminal", StringComparison.OrdinalIgnoreCase)
            ? null
            : Block("That isn't the Claude Code window I opened.");

    /// <summary>Why nothing may be typed into this window, whatever it is; null when the window is fine.</summary>
    public static string? WindowProblem(WindowInfo? w)
    {
        if (w is null || w.Process.Length == 0) return "I can't tell which window that is, so I won't type there.";
        if (w.IsOwn) return "I don't type into my own window.";
        if (BlockedProcesses.Contains(w.Process) || BlockedClasses.Contains(w.ClassName))
            return "I don't type into terminals or system windows, because words there can run as commands.";
        // Explorer's dialogs include the Run box. Its title is translated, so go by the kind of window.
        if (w.ClassName == "#32770" && w.Process.Equals("explorer", StringComparison.OrdinalIgnoreCase))
            return "I don't type into the Run box or other Windows dialogs.";
        // A browser's developer tools in a window of their own.
        if (IsBrowser(w) && w.Title.StartsWith("DevTools", StringComparison.OrdinalIgnoreCase)) return "I don't type into developer tools.";
        return w.Elevated switch
        {
            true => "That window runs as administrator, so I won't type there.",
            null => "I can't tell whether that window runs as administrator, so I won't type there.",
            false => null,
        };
    }

    private static PolicyResult Keyboard(PolicyAction action, WindowInfo? window, FieldInfo? field, string? text, string? key)
    {
        if (WindowProblem(window) is { } problem) return Block(problem);
        field ??= new FieldInfo(FieldKind.Unreadable); // not looked at yet: only the window is being checked, before switching to it
        if (field.Kind != FieldKind.Password && TerminalLabel().IsMatch(field.Label))
            return Block("I don't type into terminals, because words there can run as commands.");
        bool browser = IsBrowser(window!), secret = field.Kind == FieldKind.Password || IsSecretLabel(field.Label);

        switch (action)
        {
            case PolicyAction.TypeText:
                if (secret) return Block("That looks like a box for a password or a code, so please type it yourself.", secret: true);
                if (text is null || text.Any(char.IsControl)) return Block("I only type plain words on one line."); // a line break would act as Enter
                // Also when only the two parts together make one. (An open file's address is replaced, not added to.)
                if (browser && (IsScriptAddress(text) || !IsScriptAddress(field.Value) && IsScriptAddress(field.Value + text)))
                    return Block("I don't type addresses that run code in the browser.");
                return field.Kind == FieldKind.Unreadable ? Click("I can't tell what kind of box has the keyboard.") : PolicyResult.Allowed;

            case PolicyAction.PressEnter:
                if (browser && IsScriptAddress(field.Value)) return Block("I don't open addresses that run code in the browser.");
                return browser ? PolicyResult.Allowed : Click("Enter can run or send things in this app.");

            default:
                // Outside a text box, Space presses the highlighted button and Delete removes the selected file.
                if (key is null) return Click("I can't tell which key that is.");
                if (key is "space" or "delete" && (field.Kind != FieldKind.Text || secret))
                    return Click($"{char.ToUpperInvariant(key[0])}{key[1..]} could press a button or delete something here.");
                return PolicyResult.Allowed;
        }
    }

    // ---------- what each command and tool counts as ----------

    /// <summary>A command, with all that the rules want to know about it.</summary>
    public static PolicyRequest RequestFor(VoiceCommand c, Asker by) => new(Of(c), by, Text: c.Kind == CommandKind.FindInPage ? c.Target : null, Harmless: HarmlessChange(c));

    /// <summary>The same for something a model asks for. Null for a tool without a rule, which must not run.</summary>
    public static PolicyRequest? RequestFor(ActionTag tool, Asker by) =>
        Of(tool) is { } action ? new(action, by, Text: tool.Action == "find_in_page" ? tool.Target : null, Harmless: HarmlessChange(tool)) : null;

    public static PolicyAction Of(VoiceCommand c) => c.Kind switch
    {
        CommandKind.Launch => PolicyAction.Launch,
        CommandKind.Close => PolicyAction.CloseApp,
        CommandKind.AskClaude => PolicyAction.AskClaude,
        CommandKind.AskPage => PolicyAction.ReadPage,
        CommandKind.Search or CommandKind.OpenWebsite or CommandKind.NavigateTab or CommandKind.SiteSearch => PolicyAction.OpenWebsite,
        CommandKind.NewTab or CommandKind.CloseTab or CommandKind.SwitchTab or CommandKind.ListTabs or CommandKind.Scroll or CommandKind.FindInPage
            => PolicyAction.BrowserControl,
        CommandKind.ClickPage => PolicyAction.ClickPage,
        CommandKind.FocusApp or CommandKind.WindowSize => PolicyAction.WindowControl,
        CommandKind.OpenFolder => PolicyAction.OpenFolder,
        CommandKind.StoreSearch => PolicyAction.Launch,
        CommandKind.Volume when c.Target == "level" => PolicyAction.Inform,
        CommandKind.Spotify or CommandKind.Media or CommandKind.Volume => PolicyAction.Media,
        CommandKind.Timer when c.Target == "left" => PolicyAction.Inform,
        CommandKind.Reminder when c.Target == "list" => PolicyAction.Inform,
        CommandKind.Timer or CommandKind.Reminder => PolicyAction.Timers,
        CommandKind.Brightness or CommandKind.LockPc => PolicyAction.System,
        CommandKind.TypeText => PolicyAction.TypeText,
        CommandKind.PressKey => c.Target == "enter" ? PolicyAction.PressEnter : PolicyAction.PressKey,
        CommandKind.CodeWindow => c.Target is "reject" or "changes" ? PolicyAction.CodeReview : PolicyAction.CodeApprove,
        CommandKind.FeatureRequest => PolicyAction.StartFeatureBuild,
        CommandKind.UpdateSelf => PolicyAction.UpdateSelf,
        CommandKind.MakeWebsite => PolicyAction.MakeWebsite,
        CommandKind.PlanWebsite => PolicyAction.PlanWebsite,
        CommandKind.StartWork => PolicyAction.StartWork,
        CommandKind.None or CommandKind.ShowDashboard or CommandKind.HideDashboard or CommandKind.NewConversation or CommandKind.Confirm
            or CommandKind.Deny or CommandKind.Time or CommandKind.Date or CommandKind.Weather or CommandKind.RecentDownloads
            or CommandKind.FeatureCheck or CommandKind.TokenUsage or CommandKind.Battery => PolicyAction.Inform,
        CommandKind.Brief => c.Target is "on" or "off" ? PolicyAction.Timers : PolicyAction.Inform,
        CommandKind.Earlier => c.Target switch { "again" => PolicyAction.AskClaude, "asked" or "said" or "pause" => PolicyAction.Inform, _ => PolicyAction.Timers },
        CommandKind.Memory => c.Target is "recall" or "search" ? PolicyAction.ReadMemory : PolicyAction.ChangeMemory,
        CommandKind.Skill => c.Target switch
        {
            "list" => PolicyAction.Inform,
            "make" => PolicyAction.MakeSkill,
            "on" or "off" => PolicyAction.Timers, // what may run by itself
            _ => PolicyAction.RunSkill,
        },
        _ => throw new ArgumentOutOfRangeException(nameof(c), c.Kind, "No policy for this command."),
    };

    /// <summary>
    /// May this be said right after an answer, without the wake word? Questions and what only says something, and pausing,
    /// turning the volume down and muting.
    /// </summary>
    public static bool FineWithoutName(VoiceCommand c) => HarmlessChange(c) || Of(c) == PolicyAction.AskClaude
        || Of(c) == PolicyAction.Inform && c.Kind is not (CommandKind.NewConversation or CommandKind.ShowDashboard or CommandKind.HideDashboard or CommandKind.FeatureCheck);

    public static bool HarmlessChange(VoiceCommand c) => c is { Kind: CommandKind.Spotify or CommandKind.Media, Target: "pause" } or { Kind: CommandKind.Volume, Target: "down" or "mute" };

    public static bool HarmlessChange(ActionTag tag) => (tag.Action, tag.Target) is ("spotify" or "media", "pause") or ("volume", "down" or "mute");

    public static PolicyAction? Of(ActionTag tool) => tool.Action switch
    {
        "launch_app" or "store_search" => PolicyAction.Launch,
        "close_app" => PolicyAction.CloseApp,
        "search" or "open_website" or "navigate_tab" or "site_search" => PolicyAction.OpenWebsite,
        "new_tab" or "close_tab" or "switch_tab" or "scroll" or "find_in_page" => PolicyAction.BrowserControl,
        "focus_app" or "fullscreen" or "exit_fullscreen" or "maximize" or "minimize" => PolicyAction.WindowControl,
        "open_folder" => PolicyAction.OpenFolder,
        "spotify" or "media" or "volume" => PolicyAction.Media,
        "timer" or "reminder" => PolicyAction.Timers,
        "brightness" or "lock_pc" => PolicyAction.System,
        "battery" or "ask_owner" => PolicyAction.Inform,
        "git_activity" => PolicyAction.ReadGit,
        "github_status" => PolicyAction.ReadGitHub,
        "calendar_today" => PolicyAction.ReadCalendar,
        "weather_today" => PolicyAction.ReadWeather,
        "history_summary" => PolicyAction.ReadHistory,
        "memory_search" => PolicyAction.ReadMemory,
        "offer_note" => PolicyAction.ChangeMemory,
        "offer_skill" => PolicyAction.MakeSkill,
        "offer_feature" => PolicyAction.StartFeatureBuild,
        "offer_website" => PolicyAction.MakeWebsite,
        "offer_work" => PolicyAction.StartWork,
        _ => null,
    };
}
