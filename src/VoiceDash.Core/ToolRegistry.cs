using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VoiceDash.Core;

/// <summary>What a tool can do to the PC. Destructive ones always wait for the user's yes.</summary>
public enum ToolRisk
{
    /// <summary>Only changes what's on view: scrolling, switching tabs.</summary>
    Read,
    /// <summary>Opens or moves something, and is easy to undo.</summary>
    Act,
    /// <summary>Could lose work. Goes through <see cref="ConfirmationGate"/>.</summary>
    Destructive,
}

/// <summary>The words a tool works on.</summary>
/// <param name="Hint">Stands in for the value in the tag examples: [[open: app name]].</param>
/// <param name="Description">What the value means, for a model that gets a schema.</param>
/// <param name="Allowed">The only values accepted, or null for any words.</param>
public sealed record ToolTarget(string Hint, string Description, bool Required = true, IReadOnlyList<string>? Allowed = null, int Longest = ToolRegistry.MaxTargetLength)
{
    /// <summary>Puts a value in the form the app expects: "back" becomes "previous". Null when it can't be used.</summary>
    public Func<string, string?> Tidy { get; init; } = value => value;
}

/// <summary>
/// One thing a model can ask VoiceDash to do, with all that's to know about it: what it's called, what the rules think of it, and what it sends out.
/// Only how it's done is elsewhere, in the features of the app.
/// </summary>
/// <param name="Tag">How it's written as a tag: "switch tab" for [[switch tab: next]].</param>
/// <param name="Rule">What it counts as for <see cref="ActionPolicy"/>.</param>
/// <param name="Target">What it works on, or null when it takes nothing.</param>
public sealed record ToolDefinition(string Name, string Tag, PolicyAction Rule, ToolRisk Risk, string Description, ToolTarget? Target = null)
{
    /// <summary>The spoken command that does the same and counts as the same. None when there isn't one.</summary>
    public CommandKind Spoken { get; init; } = CommandKind.None;

    /// <summary>Other spellings accepted in a tag.</summary>
    public IReadOnlyList<string> TagAliases { get; init; } = [];

    /// <summary>Can be aimed at a particular browser.</summary>
    public bool TakesBrowser { get; init; }

    /// <summary>It types its target, so the rules look at the words too.</summary>
    public bool Types { get; init; }

    /// <summary>The targets that are fine right after an answer, without the wake word, although they change something.</summary>
    public IReadOnlyList<string> Harmless { get; init; } = [];

    /// <summary>What it sends out by itself, in words for the owner. Null when that's nothing.</summary>
    public string? Sends { get; init; }

    /// <summary>It shows a card and waits for the click itself, so nobody else asks for one.</summary>
    public bool AsksFirst { get; init; }

    public bool NeedsTarget => Target is { Required: true };
}

/// <summary>A checked request, or why it was refused.</summary>
public sealed record ToolCheck(ToolDefinition? Tool, ActionTag? Action, string? Error)
{
    public bool Ok => Error is null;
    internal static ToolCheck Refused(string why) => new(null, null, why);
}

/// <summary>
/// Everything a model can ask VoiceDash to do, in one place. The tag instructions for Claude Code, the tool list for
/// the Claude API and the choices of the local model all come from here, so they offer the same abilities.
/// </summary>
public static class ToolRegistry
{
    public const int MaxTargetLength = 120;
    /// <summary>For the two that describe something to build.</summary>
    public const int MaxDescriptionLength = 1500;
    /// <summary>A longer one is cut, up to here: shown as text, it would be an offer that nobody can accept.</summary>
    public const int MaxTagLength = 6000;

    public const string ToWeather = "your city, to the weather service", ToGitHub = "your projects' names, to GitHub", ToCalendar = "your calendar link, to its own server";
    private const string ToBrowser = "what you asked for, to a website in your browser";

    public static IReadOnlyList<ToolDefinition> All { get; } =
    [
        new("launch_app", "open", PolicyAction.Launch, ToolRisk.Act, "Opens any app installed on the PC: the dashboard apps or anything in the Start menu, by its usual name.",
            new("app name", "The app's name, as on the dashboard or in the Start menu.")) { Spoken = CommandKind.Launch, TagAliases = ["launch"] },
        new("close_app", "close", PolicyAction.CloseApp, ToolRisk.Destructive, "Closes a dashboard app. VoiceDash asks the user to confirm out loud, so don't ask yourself.",
            new("app name", "The app's name, as on the dashboard.")) { Spoken = CommandKind.Close },
        new("search", "search", PolicyAction.OpenWebsite, ToolRisk.Act, "Searches the web in a new tab.",
            new("words", "The words to search for.")) { Spoken = CommandKind.Search, TakesBrowser = true, Sends = ToBrowser },
        new("open_website", "website", PolicyAction.OpenWebsite, ToolRisk.Act, "Opens a website in a new tab.",
            new("site name or address", "The site's name or address, like youtube or bbc.co.uk.")) { Spoken = CommandKind.OpenWebsite, TakesBrowser = true, TagAliases = ["go to"], Sends = ToBrowser },
        new("navigate_tab", "here", PolicyAction.OpenWebsite, ToolRisk.Act, "Loads a website in the current tab instead of a new one.",
            new("site", "The site's name or address.")) { Spoken = CommandKind.NavigateTab, TakesBrowser = true, Sends = ToBrowser },
        new("new_tab", "new tab", PolicyAction.BrowserControl, ToolRisk.Act, "Opens an empty browser tab.") { Spoken = CommandKind.NewTab, TakesBrowser = true },
        new("close_tab", "close tab", PolicyAction.BrowserControl, ToolRisk.Act, "Closes the current browser tab.") { Spoken = CommandKind.CloseTab, TakesBrowser = true },
        new("switch_tab", "switch tab", PolicyAction.BrowserControl, ToolRisk.Read, "Switches to another open browser tab.",
            new("next", "next, previous, last, a tab number like 3, or words from the tab's title.") { Tidy = t => t.ToLowerInvariant() switch { "back" => "previous", "first" => "1", var s => s } }) { Spoken = CommandKind.SwitchTab, TakesBrowser = true },
        new("scroll", "scroll", PolicyAction.BrowserControl, ToolRisk.Read, "Scrolls the page.",
            new("down", "down, up, top or bottom.", Allowed: ["down", "up", "top", "bottom"]) { Tidy = t => t.ToLowerInvariant() switch { "end" => "bottom", var s => s } }) { Spoken = CommandKind.Scroll, TakesBrowser = true },
        new("find_in_page", "find", PolicyAction.BrowserControl, ToolRisk.Read, "Finds words on the page in the browser.",
            new("words", "The words to find.")) { Spoken = CommandKind.FindInPage, TakesBrowser = true, Types = true },
        new("site_search", "site search", PolicyAction.OpenWebsite, ToolRisk.Act, "Uses the search box of the website in the current tab (Wikipedia, YouTube, a shop...).",
            new("words", "The words to search that site for.")) { Spoken = CommandKind.SiteSearch, TakesBrowser = true, Sends = ToBrowser },
        new("focus_app", "front", PolicyAction.WindowControl, ToolRisk.Read, "Brings an open app's window to the front.",
            new("app name", "The name of an app that's already open.")) { Spoken = CommandKind.FocusApp },
        new("fullscreen", "fullscreen", PolicyAction.WindowControl, ToolRisk.Act, "Makes a window full screen.", Window) { Spoken = CommandKind.WindowSize, TagAliases = ["full screen"] },
        new("exit_fullscreen", "exit fullscreen", PolicyAction.WindowControl, ToolRisk.Act, "Takes a window out of full screen.", Window) { Spoken = CommandKind.WindowSize, TagAliases = ["exit full screen"] },
        new("maximize", "maximize", PolicyAction.WindowControl, ToolRisk.Act, "Maximizes a window.", Window) { Spoken = CommandKind.WindowSize, TagAliases = ["maximise"] },
        new("minimize", "minimize", PolicyAction.WindowControl, ToolRisk.Act, "Minimizes a window.", Window) { Spoken = CommandKind.WindowSize, TagAliases = ["minimise"] },
        new("open_folder", "folder", PolicyAction.OpenFolder, ToolRisk.Act, "Opens one of the user's folders.",
            new("downloads", "downloads, documents, desktop, pictures, music or videos.")) { Spoken = CommandKind.OpenFolder },
        new("store_search", "store", PolicyAction.Launch, ToolRisk.Act, "Searches the Microsoft Store.",
            new("words", "The words to search for.")) { Spoken = CommandKind.StoreSearch, Sends = ToBrowser },
        new("spotify", "spotify", PolicyAction.Media, ToolRisk.Act, "Controls the Spotify app. It can't find songs or artists by name.",
            new("play", "play, pause, next, previous, latest playlist, or the name of a playlist in the user's library.")) { Spoken = CommandKind.Spotify, Harmless = ["pause"] },
        new("media", "media", PolicyAction.Media, ToolRisk.Act, "Controls whatever is playing in any app or browser, such as a video or podcast.",
            new("pause", "play, pause, next or previous.", Allowed: ["play", "pause", "next", "previous"])) { Spoken = CommandKind.Media, Harmless = ["pause"] },
        new("volume", "volume", PolicyAction.Media, ToolRisk.Act, "Changes the PC's volume.",
            new("down", "up, down, mute, unmute, or a number from 0 to 100.") { Tidy = LevelOr("up", "down", "mute", "unmute") }) { Spoken = CommandKind.Volume, Harmless = ["down", "mute"] },
        new("brightness", "brightness", PolicyAction.System, ToolRisk.Act, "Changes the screen's brightness.",
            new("down", "up, down, or a number from 0 to 100.") { Tidy = LevelOr("up", "down") }) { Spoken = CommandKind.Brightness },
        new("battery", "battery", PolicyAction.Inform, ToolRisk.Read, "Says how full the battery is.") { Spoken = CommandKind.Battery },
        new("lock_pc", "lock", PolicyAction.System, ToolRisk.Act, "Locks the PC.") { Spoken = CommandKind.LockPc },
        new("timer", "timer", PolicyAction.Timers, ToolRisk.Act, "Starts a timer.",
            new("10 minutes", "10 minutes, or with a name: 10 minutes for the pasta.")) { Spoken = CommandKind.Timer },
        new("reminder", "reminder", PolicyAction.Timers, ToolRisk.Act, "Sets a reminder. VoiceDash repeats the time back.",
            new("tomorrow at 4 pm to call Sam", "tomorrow at 4 pm to call Sam: the time first, then what it's about.")) { Spoken = CommandKind.Reminder },
        new("offer_feature", "feature", PolicyAction.StartFeatureBuild, ToolRisk.Act, "Offers to have a missing feature built, for something on the PC that VoiceDash can't do yet (sending email, renaming files...).",
            new("a short description of the feature", "A short description of the feature.", Longest: MaxDescriptionLength) { Tidy = Cut }) { Spoken = CommandKind.FeatureRequest, AsksFirst = true },
        new("offer_website", "make website", PolicyAction.MakeWebsite, ToolRisk.Act, "Offers to make a one-page website, or a sample of one, and open it in the browser. The user sees your description and clicks to start it.",
            new("what the page is about and what goes on it, in one line of at most 100 words", "Everything known so far, in one line of at most 100 words: what it's about, the sections, wording that was agreed, and the style.", Longest: MaxDescriptionLength) { Tidy = Cut }) { Spoken = CommandKind.MakeWebsite, AsksFirst = true },
        new("offer_work", "work on", PolicyAction.StartWork, ToolRisk.Act, "Offers to have a bigger job done by Claude Code, on a copy of the user's file: analyzing a spreadsheet, pivot tables, graphs, or an engineering or research report in depth. The user clicks to start it.",
            new("the whole job, with the file's name if there is one, in one line of at most 100 words", "The whole job in one line of at most 100 words: what to do, the words of the file's name if there is a file, and what was agreed.", Longest: MaxDescriptionLength) { Tidy = Cut }) { Spoken = CommandKind.StartWork, AsksFirst = true },
    ];

    /// <summary>
    /// Only for skills, which get the result back: facts to work with, and talking to the owner. A model in a conversation
    /// isn't offered these.
    /// </summary>
    public static IReadOnlyList<ToolDefinition> Facts { get; } =
    [
        new("ask_owner", "ask owner", PolicyAction.Inform, ToolRisk.Read, "Asks the owner one short question out loud and gives you the answer.",
            new("question", "One short question.")),
        new("offer_skill", "offer skill", PolicyAction.MakeSkill, ToolRisk.Act, "Drafts a new skill and shows it to the owner, who decides whether to keep it.",
            new("what it should do", "What the skill should do, in one sentence.")) { AsksFirst = true },
        new("git_activity", "git activity", PolicyAction.ReadGit, ToolRisk.Read, "The owner's own commits, the branch and uncommitted files in their projects.",
            new("last working day", "since when (today, yesterday, last working day, this week, the last 14 days), a project's name, or both: voicedash this week. Without a time it's the last working day.", Required: false)),
        new("github_status", "github status", PolicyAction.ReadGitHub, ToolRisk.Read, "Failed workflow runs, open pull requests, and reviews waiting for the owner on GitHub.",
            new("project", "a project's name, to get only that one and its last runs.", Required: false)) { Sends = ToGitHub },
        new("calendar_today", "calendar today", PolicyAction.ReadCalendar, ToolRisk.Read, "What's in the owner's calendar.",
            new("today", "today or tomorrow.", Required: false, Allowed: ["today", "tomorrow"])) { Sends = ToCalendar },
        new("weather_today", "weather today", PolicyAction.ReadWeather, ToolRisk.Read, "The weather where the owner lives.",
            new("today", "today, tomorrow, week, weekend or a day's name.", Required: false)) { Sends = ToWeather },
        new("memory_search", "memory search", PolicyAction.ReadMemory, ToolRisk.Read, "What the owner asked VoiceDash to remember about something.",
            new("the project's next step", "a few words about what to look for.")),
        new("offer_note", "offer note", PolicyAction.ChangeMemory, ToolRisk.Act, "Offers to remember what the owner answered in this run, word for word.",
            new("My priority for tomorrow", "what the answer is about, in a few words. The answer itself is added. Or the word everything, for all answers in this run.")) { AsksFirst = true },
        new("history_summary", "history summary", PolicyAction.ReadHistory, ToolRisk.Read, "Counts of what VoiceDash did: how many requests, which tools, and what failed. No words.",
            new("today", "today, yesterday, this week or the last 30 days.", Required: false)),
    ];

    private static ToolTarget Window => new("app name", "The app whose window to change. Leave it out for the window in front.", Required: false);

    private static readonly Dictionary<string, ToolDefinition> ByName = All.Concat(Facts).ToDictionary(t => t.Name, StringComparer.Ordinal);

    // Four of them change a window's size. The rules think the same of all four.
    private static readonly Dictionary<CommandKind, ToolDefinition> BySpoken = All.Where(t => t.Spoken != CommandKind.None).DistinctBy(t => t.Spoken).ToDictionary(t => t.Spoken);

    public static ToolDefinition? Find(string? name) => name is not null && ByName.TryGetValue(name, out var tool) ? tool : null;

    /// <summary>The tool that does the same as a spoken command. Null when a model can't ask for that.</summary>
    public static ToolDefinition? Find(CommandKind spoken) => BySpoken.GetValueOrDefault(spoken);

    /// <summary>The rules that go with the tools, whichever way a model calls them.</summary>
    public const string Guidance =
        "If the user asks VoiceDash to do something on the PC that neither these actions nor its own commands can do, " +
        "say in one short sentence that it can't do that yet and use the feature tag (or the offer_feature tool); VoiceDash then offers to have it built. " +
        "Don't use it for questions you can answer yourself. " +
        "When the user asks about the page they're on, VoiceDash gives you its text with the question. " +
        "You can't click links or buttons, type into other forms, or open, read or change files yourself; if asked, say so briefly. " +
        "But when the user wants work done on a spreadsheet, document or other file, pivot tables or graphs, or an engineering, technical or research question worked out in depth, " +
        "use the work on tag (or the offer_work tool) and never say that you can't. Answer ordinary questions yourself. " +
        "When the user wants a website or web page made, or a sample of one you talked about, use the make website tag (or the offer_website tool), with everything from the conversation in it; " +
        "never say that you can't build it. For a bigger website with several pages, sign-in or payments they can also say \"plan a website for\" and the subject. " +
        "The user can click in a box and say \"type ...\" to fill it in themselves.";

    /// <summary>For Claude Code, which has no tools here: how to act by writing tags.</summary>
    public static string TagInstructions { get; } = BuildTagInstructions();

    private static string BuildTagInstructions()
    {
        var sb = new StringBuilder("You can act on the user's computer by writing tags on their own lines; VoiceDash carries them out in order.\n");
        foreach (var tool in All)
        {
            sb.Append(tool.NeedsTarget ? $"[[{tool.Tag}: {tool.Target!.Hint}]] " : $"[[{tool.Tag}]] ").Append(tool.Description);
            // Only when there's more to say than the hint does.
            if (tool.Target is { Required: false }) sb.Append($" Acts on the window in front, or on a named one: [[{tool.Tag}: {tool.Target.Hint}]].");
            else if (tool.Target is { } target && target.Description.StartsWith(target.Hint, StringComparison.Ordinal)) sb.Append(" Takes ").Append(target.Description);
            sb.Append('\n');
        }
        return sb.Append("To use a particular browser, add it after a bar, like [[search: google earth | Edge]]. ").Append(Guidance).ToString();
    }

    /// <summary>The JSON schema of a tool's arguments: "target" and "browser", where it takes them.</summary>
    public static JsonObject ArgumentSchema(ToolDefinition tool)
    {
        var properties = new JsonObject();
        if (tool.Target is { } target)
        {
            var schema = new JsonObject { ["type"] = "string", ["description"] = target.Description };
            if (target.Allowed is { } allowed) schema["enum"] = new JsonArray([.. allowed.Select(a => JsonValue.Create(a))]);
            properties["target"] = schema;
        }
        if (tool.TakesBrowser)
            properties["browser"] = new JsonObject { ["type"] = "string", ["description"] = "The browser to use, only if the user named one." };
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = tool.NeedsTarget ? new JsonArray("target") : new JsonArray(),
            ["additionalProperties"] = false,
        };
    }

    /// <summary>Checks a call that arrived as JSON. Nothing may run unless this says it's fine.</summary>
    public static ToolCheck Check(string? name, IEnumerable<KeyValuePair<string, JsonElement>> arguments)
    {
        if (Find(name) is not { } tool) return ToolCheck.Refused($"There is no tool called {name}.");
        string target = "", browser = "";
        foreach (var (key, value) in arguments)
        {
            bool known = key == "target" ? tool.Target is not null : key == "browser" && tool.TakesBrowser;
            if (!known) return ToolCheck.Refused($"{tool.Name} takes no argument called {key}.");
            // Some models send null for an argument they leave out.
            if (value.ValueKind == JsonValueKind.Null) continue;
            if (value.ValueKind != JsonValueKind.String) return ToolCheck.Refused($"{key} must be text.");
            if (key == "target") target = value.GetString()!; else browser = value.GetString()!;
        }
        if (browser.Length > MaxTargetLength) return ToolCheck.Refused("browser is too long.");
        return Check(new ActionTag(tool.Name, target, Browsers.Find(browser)));
    }

    /// <summary>Checks a call, and puts its target in the form the app expects ("back" becomes "previous").</summary>
    public static ToolCheck Check(ActionTag action)
    {
        if (Find(action.Action) is not { } tool) return ToolCheck.Refused($"There is no tool called {action.Action}.");
        var asked = tool.Target is null ? "" : action.Target.Trim();
        var tidy = tool.Target is null ? "" : tool.Target.Tidy(asked);
        var target = tidy ?? asked;
        if (tool.NeedsTarget && target.Length == 0) return ToolCheck.Refused($"{tool.Name} needs a target: {tool.Target!.Description}");
        if (target.Length > (tool.Target?.Longest ?? MaxTargetLength)) return ToolCheck.Refused($"The target is too long: at most {tool.Target!.Longest} characters.");
        if (target.Any(char.IsControl)) return ToolCheck.Refused("The target must be a single line of text.");
        if (target.Length > 0 && tool.Target!.Allowed is { } allowed && !allowed.Contains(target))
            return ToolCheck.Refused($"The target must be one of: {string.Join(", ", allowed)}.");
        if (tidy is null) return ToolCheck.Refused($"The target must be {tool.Target!.Description}");
        return new ToolCheck(tool, new ActionTag(tool.Name, target, tool.TakesBrowser ? action.Browser : null), null);
    }

    private static Func<string, string?> LevelOr(params string[] words) => said => words.Contains(said.ToLowerInvariant()) ? said.ToLowerInvariant() : EverydayCommands.Percent(said);

    /// <summary>After the last whole word that fits.</summary>
    private static string Cut(string words) => words.Length is > MaxDescriptionLength and <= MaxTagLength
        ? words[..(words.LastIndexOf(' ', MaxDescriptionLength - 1) is > 0 and var word ? word : MaxDescriptionLength - 1)] + "…" : words;
}
