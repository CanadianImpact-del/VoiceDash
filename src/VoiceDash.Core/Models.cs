namespace VoiceDash.Core;

/// <summary>An app or shortcut on the dashboard.</summary>
public sealed record AppEntry(
    string Name,
    string Path,
    IReadOnlyList<string>? Aliases = null,
    string? Arguments = null)
{
    /// <summary>The name plus every alias, the phrases a user can say.</summary>
    public IEnumerable<string> SpokenNames()
    {
        yield return Name;
        if (Aliases is null) yield break;
        foreach (var alias in Aliases)
        {
            if (!string.IsNullOrWhiteSpace(alias)) yield return alias;
        }
    }
}

public enum CommandKind
{
    None,
    /// <summary>Have Claude write a one-page website. Text: the wish as said, or null when it doesn't say about what.</summary>
    MakeWebsite,
    /// <summary>Plan a whole website with Claude Code. Text: the wish as said, or null. Target: about what, or null.</summary>
    PlanWebsite,
    /// <summary>A bigger job for Claude Code, on a copy of a file or in depth. Text: the wish as said.</summary>
    StartWork,
    /// <summary>The morning brief and what runs by itself. Target: more, on, off or list. Text: about what, or the time.</summary>
    Brief,
    /// <summary>Earlier questions. Target: again, asked, said, forget, clear, pause or resume. Text: the question, or about what.</summary>
    Earlier,
    /// <summary>Target: save, page, recall, search, forget, tidy or undo. Text: about what.</summary>
    Memory,
    Launch,
    Close,
    ShowDashboard,
    HideDashboard,
    NewConversation,
    Confirm,
    Deny,
    AskClaude,
    Time,
    Date,
    /// <summary>Target is the place, or null for the user's home city.</summary>
    Weather,
    /// <summary>
    /// Target is the search words, or null for "search this" (use the clipboard). Text is "pictures" when those are wanted. Detail is "browser"
    /// when it's for the browser although none was named, as with "google cats"; everything else is shown on the dashboard.
    /// </summary>
    Search,
    /// <summary>Target is what it should be about, or null for the headlines.</summary>
    News,
    /// <summary>
    /// The cards on the dashboard. Target is "open" (Detail is the number, or "last"), "next", "previous", "all", "close", "close one",
    /// or "browser" (Detail is the number, or null for the one that's open).
    /// </summary>
    Card,
    /// <summary>Target is the browser asked for, or null for the default browser.</summary>
    NewTab,
    /// <summary>Close the current tab of the browser the user was last in.</summary>
    CloseTab,
    /// <summary>Target is the website as spoken ("youtube", "reddit dot com").</summary>
    OpenWebsite,
    /// <summary>Target is "next", "previous", "last", a tab number ("3"), or words from the tab's title.</summary>
    SwitchTab,
    /// <summary>Say which tabs are open.</summary>
    ListTabs,
    /// <summary>A question about the page in the browser. Text is the question as asked.</summary>
    AskPage,
    /// <summary>Target is "down", "up", "top" or "bottom".</summary>
    Scroll,
    /// <summary>Load a website in the current tab instead of a new one. Target is the website as spoken.</summary>
    NavigateTab,
    /// <summary>Find words on the page (Ctrl+F). Target is the words.</summary>
    FindInPage,
    /// <summary>
    /// Click something on the page. Target is its name, Text is "link", "button" or "video", Detail is its position ("1" to "8" or "last").
    /// Each may be null; all three are when it wasn't said what to click.
    /// </summary>
    ClickPage,
    /// <summary>Bring an app's window to the front. Target is the app, or null for "it" (the app opened last).</summary>
    FocusApp,
    /// <summary>Target is "fullscreen", "exit fullscreen", "maximize", "minimize" or "restore"; Text is the app, or null for the window in front.</summary>
    WindowSize,
    /// <summary>Target is "downloads", "documents", "desktop", "pictures", "music" or "videos".</summary>
    OpenFolder,
    /// <summary>Say the newest files in Downloads.</summary>
    RecentDownloads,
    /// <summary>Search the Microsoft Store. Target is the words.</summary>
    StoreSearch,
    /// <summary>Use a website's own search. Target is the words; Text is the site ("youtube"), or null for the page you're on.</summary>
    SiteSearch,
    /// <summary>Type words where the cursor is. Target is the words as said; Text is "enter" to press Enter after.</summary>
    TypeText,
    /// <summary>"Can you X?" as a question about VoiceDash. Target is X; Text is how to say it when VoiceDash already can.</summary>
    FeatureCheck,
    /// <summary>"Add a feature to X": offers to have Claude Code build it. Target is the feature.</summary>
    FeatureRequest,
    /// <summary>The Claude Code window building a feature: Target is "approve", "reject", "changes", "option" (Text is the number) or "tell" (Text is the message).</summary>
    CodeWindow,
    /// <summary>Rebuild VoiceDash from its source and restart it.</summary>
    UpdateSelf,
    /// <summary>Press a key: Target is "enter", "tab", "escape", "backspace", "space", "delete", "up", "down", "left" or "right".</summary>
    PressKey,
    /// <summary>Say how many Claude tokens VoiceDash, and all Claude Code sessions, have used today and in all.</summary>
    TokenUsage,
    /// <summary>Control Spotify: Target is "play", "pause", "next", "previous" or "playlist" (Text is its name, or null for the last one played).</summary>
    Spotify,
    /// <summary>Target is "up", "down", "mute", "unmute", "level" (say it) or "set" (Text is the percentage).</summary>
    Volume,
    /// <summary>Whatever is playing, in any app. Target is "play", "pause", "next" or "previous".</summary>
    Media,
    /// <summary>Target is "up", "down" or "set" (Text is the percentage).</summary>
    Brightness,
    /// <summary>Say how full the battery is.</summary>
    Battery,
    LockPc,
    /// <summary>Target is "start" (Text is the seconds, or null when none were said; Detail is the name), "left", "cancel" (Text is the name) or "cancel all".</summary>
    Timer,
    /// <summary>Target is "add" (Text is what about, Detail is the time as said; either can be missing), "list", "cancel" (Text is what about) or "cancel all".</summary>
    Reminder,
    /// <summary>Target is "list", "run", "on" or "off" (Text is the skill's name), "make" (Text is what it should do), or "trigger" (Text is what was said).</summary>
    Skill,
}

/// <summary>What a spoken phrase asks for. Target is the app name, place or search words; Text is the question for Claude.</summary>
/// <param name="Browser">For web commands: the browser named ("search for X in Chrome"), or null for the one in use.</param>
/// <param name="Detail">A second value, for the few commands that take one.</param>
public sealed record VoiceCommand(CommandKind Kind, string? Target = null, string? Text = null, string? Browser = null, string? Detail = null)
{
    public static readonly VoiceCommand Nothing = new(CommandKind.None);
}
