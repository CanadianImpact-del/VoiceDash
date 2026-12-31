using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>Maps a recognized phrase to a command. Anything it doesn't know goes to Claude.</summary>
public sealed class CommandParser
{
    private static readonly string[] LaunchVerbs = ["open", "launch", "start", "run", "fire up", "load"];
    private static readonly string[] CloseVerbs = ["close", "quit", "exit", "kill", "stop", "shut down"];
    // "Stop repeating yourself" is a complaint, not an app to close.
    private static readonly Regex StopDoing = new(@"^(?:please )?(?:stop|quit) (?:repeating|saying|telling|giving|asking|doing|being|answering|calling)\b", RegexOptions.Compiled);
    private static readonly string[] LeadingFillers =
        ["please", "can you", "could you", "would you", "will you", "go ahead and", "i want to", "i'd like to"];
    private static readonly string[] TrailingFillers = ["please", "for me", "now"];
    private static readonly string[] TargetPrefixes = ["the ", "my "];
    private static readonly string[] TargetSuffixes = [" app", " application", " program"];

    private static readonly HashSet<string> Yes =
        ["yes",
            "yeah",
            "yep",
            "yup",
            "sure",
            "do it",
            "confirm",
            "ok",
            "okay",
            "yes please",
            "go ahead",
            "yes do it",
            "yes go ahead",
            "yes close it",
            "yeah do it",
            "yeah sure",
            "yes sure",
            "yes confirm"];
    private static readonly HashSet<string> No =
        ["no",
            "nope",
            "cancel",
            "don't",
            "dont",
            "stop",
            "never mind",
            "nevermind",
            "no thanks",
            "no thank you",
            "no cancel",
            "nope cancel",
            "no don't",
            "no dont",
            "no stop",
            "no never mind",
            "cancel that"];
    private static readonly HashSet<string> Show =
        ["show dashboard", "show the dashboard", "open dashboard", "open the dashboard", "show voicedash", "open voicedash"];
    private static readonly HashSet<string> Hide =
        ["hide", "hide dashboard", "hide the dashboard", "minimize", "go away"];
    private static readonly HashSet<string> Reset =
        ["new conversation", "start over", "reset conversation", "clear conversation"];
    private static readonly HashSet<string> Time =
        ["time",
            "the time",
            "what time is it",
            "what's the time",
            "whats the time",
            "what is the time",
            "tell me the time",
            "current time",
            "what time is it now",
            "what's the time now"];
    private static readonly HashSet<string> Date =
        ["date",
            "the date",
            "what's the date",
            "whats the date",
            "what is the date",
            "tell me the date",
            "today's date",
            "what's today's date",
            "what is today's date",
            "what day is it",
            "what day is today",
            "what's today",
            "what is today",
            "what's the date today",
            "what is the date today",
            "tell me today's date"];
    private static readonly HashSet<string> Here =
        ["here", "outside", "today", "now", "right now", "tomorrow", "this week", "my area", "my location", "where i am", "me"];
    private static readonly HashSet<string> Deictic = ["this", "that", "it", "these", "those"];
    private static readonly string[] SearchPrefixes =
        ["search the web for ",
            "search online for ",
            "search duckduckgo for ",
            "search google for ",
            "search the internet for ",
            "search for ",
            "look up ",
            "google ",
            "search "];
    private static readonly string[] SearchSuffixes =
        [" online", " on the web", " on the internet", " on duckduckgo", " on google"];
    private static readonly Regex WeatherWords = new(
        @"\b(weather|temperature|forecast)\b" +
        @"|\b(?:will|is|does|gonna)\s+it\s+(?:be\s+going\s+to\s+|going\s+to\s+|gonna\s+)?(?:rain|snow|be\s+(?:cold|warm|hot|sunny|windy|nice))\b" +
        @"|\bhow\s+(?:cold|warm|hot)\s+(?:is\s+it|will\s+it\s+be|is\s+it\s+going\s+to\s+be)\b", RegexOptions.CultureInvariant);
    // Greedy start, so the last "in/for/at" wins: "weather for tomorrow in toronto" -> "toronto".
    private static readonly Regex WeatherPlace = new(@"^.*\b(?:in|for|at|near)\s+(.+)$", RegexOptions.CultureInvariant);
    private static readonly Regex LookUp = new(@"^look (.+) up$", RegexOptions.CultureInvariant);
    private static readonly Regex NewTab = new(
        @"^(?:(?:open|start|make|create|give me)\s+)?(?:a\s+|another\s+)?new\s+(?:(?<b>\w+)\s+)?tab(?:\s+(?:in|on)\s+(?<b2>.+))?$", RegexOptions.CultureInvariant);
    private static readonly Regex CloseTab = new(@"^(?:close|shut)\s+(?:this|the|that|current|my)?\s*(?:current\s+)?tab$", RegexOptions.CultureInvariant);
    private static readonly Regex GoTo = new(@"^(?:go\s+to|visit|navigate\s+to|take\s+me\s+to|browse\s+to|pull\s+up)\s+(.+)$", RegexOptions.CultureInvariant);
    private static readonly Regex InNewTab = new(@"^(?:open|launch|load|show|start)\s+(.+?)\s+in\s+(?:a\s+)?new\s+tab$", RegexOptions.CultureInvariant);
    private static readonly Regex OpenDomain = new(
        @"^(?:open|launch|load)\s+(.+\s(?:dot\s+)?(?:com|org|net|ca|io|tv|gov|edu|ai|dev|co\s+uk))$", RegexOptions.CultureInvariant);

    private const string TabVerb = @"(?:go\s+to|switch\s+to|change\s+to|move\s+to|jump\s+to|show\s+me|open|take\s+me\s+to|go\s+back\s+to|bring\s+up)";
    private static readonly Regex NextTab = new(@"^(?:" + TabVerb + @"\s+)?(?:the\s+)?next\s+tab$|^(?:switch|change)\s+tabs?$|^tab\s+forward$", RegexOptions.CultureInvariant);
    private static readonly Regex PreviousTab = new(@"^(?:" + TabVerb + @"\s+)?(?:the\s+)?previous\s+tab$|^(?:go\s+)?back\s+(?:a|one)\s+tab$|^tab\s+back$", RegexOptions.CultureInvariant);
    private static readonly Regex NumberedTab = new(@"^(?:" + TabVerb + @"\s+)?(?:the\s+)?(?:tab\s+(?:number\s+)?(?<n>\w+)|(?<n>\w+)\s+tab)$", RegexOptions.CultureInvariant);
    private static readonly Regex NamedTab = new(@"^" + TabVerb + @"\s+(?:the\s+|my\s+)?(?<name>.+?)\s+tab$|^switch\s+to\s+(?:the\s+|my\s+)?(?<name>.+)$", RegexOptions.CultureInvariant);
    private static readonly Regex ListTabsPhrase = new(
        @"^(?:what|which)\s+tabs\s+(?:are|do\s+i\s+have)\s+open(?:\s+right\s+now)?$|^(?:list|read|name|tell\s+me)\s+(?:all\s+)?(?:my|the|open)\s+tabs$|^(?:what\s+are\s+)?my\s+(?:open\s+)?tabs$", RegexOptions.CultureInvariant);
    private static readonly Regex CountTabsPhrase = new(
        @"^how\s+many\s+tabs(?:\s+(?:are|do\s+i\s+have|have\s+i\s+got|i\s+have))?(?:\s+(?:open|opened|up))?(?:\s+right\s+now)?$|^count\s+(?:all\s+)?(?:my|the|open)\s+tabs$", RegexOptions.CultureInvariant);
    // "Claude" is often heard as "clogged", "clawed" or "cloud".
    private const string ClaudeWord = @"(?:claude|clawed|cloud|clogged|claud)";
    private static readonly Regex TokenUsagePhrase = new(
        @"^how\s+(?:many|much)\s+(?:" + ClaudeWord + @"\s+)?tokens?(?:\s+(?:have|did|has|do)\s+(?:i|we|you|voicedash)\s+(?:used|use|spent|spend|burned|gone\s+through))?(?:\s+(?:so\s+far|today|in\s+total|altogether|all\s+together))?$" +
        @"|^(?:(?:what's|what\s+is|whats|show\s+me|tell\s+me|give\s+me|read)\s+)?(?:my\s+|the\s+)?(?:" + ClaudeWord + @"\s+)?token\s+(?:count|counter|usage|total|totals)(?:\s+(?:so\s+far|today))?$" +
        @"|^count\s+(?:my\s+|the\s+)?(?:" + ClaudeWord + @"\s+)?tokens$", RegexOptions.CultureInvariant);
    private const string OnSpotify = @"(?:\s+(?:on|in|from)\s+(?:my\s+)?spotify)?$";
    private const string Song = @"(?:song|track)";
    private const string Music = @"(?:(?:the|my|some|this)\s+)?(?:music|song|track|spotify|playback|playlist)";
    private static readonly Regex SpotifyControl = new(
        @"^(?:(?<pause>pause(?:\s+" + Music + @")?|stop\s+(?:playing(?:\s+" + Music + @")?|(?:(?:the|my|this)\s+)?(?:music|song|track|playback)))" +
        @"|(?<play>play|resume|unpause|(?:play|resume|unpause|continue)\s+(?:(?:the|my|some)\s+)?(?:music|song|spotify|playback)|(?:keep|continue|resume)\s+playing)" +
        @"|(?<next>skip|(?:(?:play|go\s+to|skip\s+to)\s+)?(?:the\s+)?next\s+" + Song + @"|skip\s+(?:(?:this|the|that)\s+)?" + Song + ")" +
        @"|(?<previous>(?:(?:play|go\s+(?:back\s+)?to|skip\s+to)\s+)?(?:the\s+)?(?:previous|last)\s+" + Song + @"|(?:go\s+)?back\s+(?:a|one)\s+" + Song + "))" + OnSpotify, RegexOptions.CultureInvariant);
    private const string PlayVerb = @"^(?:play|start|put\s+on|listen\s+to)\s+";
    private static readonly Regex LatestPlaylist = new(
        PlayVerb + @"(?:(?:my|the)\s+)?(?:(?:latest|last|newest|recent|most\s+recent|(?:last|recently|most\s+recently)\s+played)\s+)?(?:spotify\s+)?playlist" +
        @"(?:\s+(?:that\s+)?i\s+(?:last\s+)?(?:played|listened\s+to|was\s+(?:playing|listening\s+to))(?:\s+last)?)?" + OnSpotify, RegexOptions.CultureInvariant);
    // The word "playlist" is needed: "play cats on youtube" isn't for Spotify.
    private static readonly Regex NamedPlaylist = new(
        PlayVerb + @"(?:(?:my|the)\s+)?(?:spotify\s+)?(?:playlist\s+(?:called\s+|named\s+)(?<name>.+?)|(?<name>.+?)\s+playlist)" + OnSpotify, RegexOptions.CultureInvariant);
    private static readonly Regex SecondCommand = new(@"\b(?:and|then)\s+(?:play|start|put\s+on|listen\s+to|open)\b", RegexOptions.CultureInvariant);
    private static readonly Regex AboutPage = new(
        @"\b(?:this|the|current|that|my)\s+(?:web\s*page|page|website|site|article|tab|story|post|recipe|video\s+page)\b", RegexOptions.CultureInvariant);
    private static readonly Regex ScrollMove = new(
        @"^(?:scroll|page|go|move|keep\s+scrolling)\s+(?<d>down|up)(?:\s+(?:(?<small>a\s+(?:little\s+)?bit|a\s+little|slightly|a\s+touch)|(?<large>a\s+lot|lots|way\s+more|much\s+more|far|a\s+bunch)|some|more|a\s+page|the\s+page))?$" +
        @"|^(?:scroll|page)\s+(?:(?<small>a\s+(?:little\s+)?bit|a\s+little|slightly)|(?<large>a\s+lot|way|far))\s+(?<d>down|up)$", RegexOptions.CultureInvariant);
    // "on this tab, scroll down": where it happens, before the command itself.
    private static readonly Regex LeadingPlace = new(@"^(?:on|in)\s+(?:this|the\s+current|the|current|my|that)\s+(?:tab|page|window|website|site)\s+", RegexOptions.CultureInvariant);
    private static readonly Regex ScrollEnd = new(
        @"^(?:scroll|go|jump|take\s+me|go\s+back|back)\s+(?:up\s+|down\s+)?to\s+the\s+(?<d>top|bottom|end|start)(?:\s+of\s+(?:the|this)\s+page)?$|^back\s+to\s+(?<d>top)$", RegexOptions.CultureInvariant);
    private const string ThisTab = @"(?:this|the\s+current|the\s+same|my\s+current|current|the)\s+(?:tab|page|window)";
    private static readonly Regex NavigateHere = new(
        @"^(?:on|in)\s+" + ThisTab + @"\s+(?:go\s+to|open|load|visit|navigate\s+to|pull\s+up)\s+(?<site>.+)$" +
        @"|^(?:go\s+to|open|load|visit|navigate\s+to|pull\s+up)\s+(?<site>.+?)\s+(?:on|in)\s+" + ThisTab + "$" +
        @"|^(?:change|switch|turn)\s+(?:this|the\s+current)\s+(?:tab|page)\s+(?:to|into)\s+(?<site>.+)$", RegexOptions.CultureInvariant);
    private const string OnPage = @"(?:on|in)\s+(?:this|the|current)\s+(?:\w+\s+)?(?:page|tab|article)";
    private const string SearchBox = @"(?:the|this)\s+(?:search\s*(?:bar|box|field)|website|site)";
    private static readonly Regex SearchHere = new(
        @"^(?:in|on|into|use)\s+" + SearchBox + @"\s+(?:type|search\s+for|search|enter|put|write|look\s+up|look\s+for)\s+(?<q>.+)$" +
        @"|^(?:type|search\s+for|search|enter|put|write|look\s+up|look\s+for)\s+(?<q>.+?)\s+(?:in|into|on)\s+" + SearchBox + "$" +
        @"|^search\s+(?:this|the)\s+(?:website|site)\s+for\s+(?<q>.+)$" +
        @"|^use\s+the\s+search\s*(?:bar|box)\s+(?:to\s+)?(?:find|look\s+for|search\s+for)\s+(?<q>.+)$", RegexOptions.CultureInvariant);
    private static readonly Regex SearchNamedSite = new(
        @"^(?:search\s+for|look\s+up|look\s+for|search|find)\s+(?<q>.+?)\s+on\s+(?<site>[\w ]+)$" +
        @"|^(?:search|look\s+up\s+on)\s+(?<site>[\w ]+?)\s+for\s+(?<q>.+)$" +
        @"|^(?:go\s+to|open)\s+(?<site>[\w ]+?)\s+and\s+search\s+(?:for\s+)?(?<q>.+)$", RegexOptions.CultureInvariant);
    // "Do you support X?" asks whether VoiceDash can, rather than asking it to.
    private static readonly Regex FeatureQuestion = new(
        @"^(?:do\s+you\s+(?:support|have\s+(?:a\s+|the\s+)?(?:feature|way|option|command)\s+(?:to|for|that)|know\s+how\s+to)" +
        @"|are\s+you\s+able\s+to|is\s+(?:there|it\s+possible)\s+(?:a\s+(?:feature|way|command|option)\s+)?(?:to|for|that)|have\s+you\s+got\s+a\s+(?:feature|way)\s+(?:to|for)" +
        @"|is\s+there\s+a\s+(?:feature|way|command|option)|can\s+you\s+(?:do\s+)?(?<x>.+?)\s+yet|(?:is|has)\s+(?<x>.+?)\s+(?:been\s+)?(?:implemented|added|built|supported|a\s+feature))\s*(?<x>.*)$",
        RegexOptions.CultureInvariant);
    private static readonly Regex FeatureAsk = new(
        @"^(?:(?:please\s+)?(?:add|build|make|create|implement|code|write)\s+(?:a\s+|the\s+|me\s+a\s+)?(?:new\s+)?(?:feature|command|skill|ability)\s+(?:to|for|that|so|where|which|so\s+that)?\s*" +
        @"|i\s+(?:want|need|would\s+like)\s+you\s+to\s+be\s+able\s+to\s+|teach\s+yourself\s+(?:to|how\s+to)\s+|learn\s+(?:to|how\s+to)\s+" +
        @"|make\s+it\s+so\s+(?:you|that\s+you)\s+can\s+|send\s+(?:this|that|it)?\s*to\s+claude\s+code(?:\s+to\s+build)?\s*:?\s*)(?<x>.+)$", RegexOptions.CultureInvariant);
    private static readonly Regex CodeWindowPhrase = new(
        @"^(?<approve>approve(?:\s+(?:it|that|this|the\s+plan|the\s+change|the\s+changes))?|accept(?:\s+(?:it|that|the\s+plan|the\s+changes))?|(?:the\s+)?plan\s+looks\s+good|go\s+ahead\s+(?:and\s+)?(?:build|implement|code)\s+it)$" +
        @"|^(?<reject>reject(?:\s+(?:it|that|this|the\s+plan|the\s+change|the\s+changes))?|decline(?:\s+(?:it|that|the\s+plan))?|don'?t\s+approve(?:\s+(?:it|that))?)$" +
        @"|^(?<changes>show\s+(?:me\s+)?(?:the|all\s+the|what)\s+(?:changes|code|diff|changed|you\s+changed)(?:\s+(?:so\s+far|you\s+made))?|what\s+did\s+you\s+change)$" +
        @"|^(?:choose|pick|select)\s+(?:option\s+|number\s+)?(?<option>[1-9]|one|two|three|four|five)$|^option\s+(?<option>[1-9]|one|two|three|four|five)$" +
        @"|^tell\s+claude\s+code\s+(?:to\s+)?(?<tell>.+)$", RegexOptions.CultureInvariant);
    private static readonly Regex CanYouYet = new(@"^\W*(?:can|could)\s+you\s+(?:do\s+)?(.+?)\s+yet\W*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// The way to say it, when VoiceDash already has a command for this; otherwise null.
    /// "opening notepad" is tried as "open notepad" too.
    /// </summary>
    private string? Understands(string feature)
    {
        static bool Real(VoiceCommand c) => c.Kind is not (CommandKind.None or CommandKind.AskClaude or CommandKind.FeatureCheck or CommandKind.FeatureRequest);
        string? Say(string way) => Parse(way) is var c && !Real(c) ? null
            : c is { Kind: CommandKind.ClickPage, Target: null, Text: null, Detail: null } ? "click the first link" : way; // "click stuff on webpages"
        if (Say(feature) is { } asIs) return asIs;
        var space = feature.IndexOf(' ');
        var first = space < 0 ? feature : feature[..space];
        var rest = space < 0 ? "" : feature[space..];
        if (!first.EndsWith("ing", StringComparison.Ordinal) || first.Length < 5) return null;
        var stem = first[..^3];
        var tries = new List<string> { stem, stem + "e" };
        if (stem.Length > 2 && stem[^1] == stem[^2]) tries.Add(stem[..^1]); // setting -> set
        return tries.Select(v => Say(v + rest)).FirstOrDefault(v => v is not null);
    }

    private static readonly HashSet<string> RollBackPhrases =
        ["go back to the previous version", "go back to the last version", "go back to the old version", "undo the update", "undo the last update"];

    private static readonly HashSet<string> UpdatePhrases =
        ["update yourself",
            "rebuild yourself",
            "restart yourself",
            "install the update",
            "install the new feature",
            "install the new features",
            "update voicedash",
            "restart voicedash",
            "rebuild voicedash",
            "apply the update",
            "load the new feature",
            "load the new features"];

    // On the words as said (not lower-cased), so capitals and punctuation are typed as spoken.
    private static readonly Regex TypePhrase = new(
        @"^\s*(?:please\s+)?(?:type\s+out|type|write\s+out)\s*[:,]?\s+(?<t>.+?)(?<enter>[\s,]+(?:and\s+)?(?:then\s+)?(?:press|hit)\s+enter|[\s,]+and\s+(?:search|submit|send|go))?[\s.!]*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
    private static readonly Regex KeyPhrase = new(
        @"^(?:press|hit|push|tap)\s+(?:the\s+)?(?<k>enter|return|tab|escape|esc|backspace|space|spacebar|delete|up|down|left|right)(?:\s+(?:key|button|arrow))?$", RegexOptions.CultureInvariant);
    private const string Ordinal = @"(?<o>first|second|third|fourth|fifth|sixth|seventh|eighth|last)";
    private const string Says = @"(?:(?:that|which)\s+(?:says|is\s+called)|that's\s+called|saying|called|named|label+ed|titled|about|for|to|with)";
    // "press" and "hit" need the word button or link, because of keys. "Play the last video" is for the media player.
    private static readonly Regex ClickPhrase = new(
        @"^(?:click|tap)(?:\s+on)?(?:\s+(?<what>.+))?$|^(?:press|hit|push|select|choose)\s+(?:on\s+)?(?<what>.+\s(?:button|link)|(?:the\s+)?(?:button|link)\s+" + Says + @"\s+.+)$" +
        @"|^(?:open|watch)\s+(?<what>(?:the\s+)?" + Ordinal + @"\s+(?:link|video|result))$|^(?:play|start)\s+(?<what>(?:the\s+)?(?!last)" + Ordinal + @"\s+video)$" +
        @"|^(?:open|watch|play)\s+(?<what>the\s+(?:link|video)\s+" + Says + @"\s+.+)$", RegexOptions.CultureInvariant);
    private static readonly Regex ClickPlace = new(
        @"(?:\s+for\s+me|(?:^|\s+)(?:on|in)\s+(?:(?:the|this|my|that|a)\s+)?(?:current\s+)?(?:screen|web\s*pages?|pages?|websites?|site|tab))$", RegexOptions.CultureInvariant);
    private static readonly Regex ClickWhat = new(
        @"^(?:" + Ordinal + @"\s+)?(?:(?<k>link|button|video|result|one)(?:\s+" + Says + @"\s+(?<n>.+))?|(?<n>.+?)(?:\s+(?<k>link|button|video))?)$", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> Anything =
        ["stuff", "things", "something", "anything", "it", "this", "that", "links", "buttons", "videos", "button", "link", "there", "here"];
    private static readonly Regex FindOnPage = new(
        @"^" + OnPage + @"\s+(?:search|look|find|check)\s+(?:for\s+)?(?:the\s+word\s+)?(?<q>.+)$" +
        @"|^(?:search|look|find|check)\s+(?:for\s+)?(?:the\s+word\s+)?(?<q>.+?)\s+" + OnPage + "$" +
        @"|^(?:search|find\s+in)\s+(?:this|the)\s+(?:page|tab|website|site|article)\s+for\s+(?<q>.+)$", RegexOptions.CultureInvariant);
    private static readonly Regex BringToFront = new(
        @"^(?:bring|put|move|set|get)\s+(?:up\s+)?(?:the\s+|a\s+|my\s+)?(?<app>.+?)\s+(?:to|in)\s+(?:the\s+)?(?:front|foreground|top)$" +
        @"|^(?:focus\s+on|focus|bring\s+up|switch\s+over\s+to)\s+(?:the\s+|my\s+)?(?<app>.+)$", RegexOptions.CultureInvariant);
    private static readonly Regex FullScreen = new(@"\bfull\s*screen\b", RegexOptions.CultureInvariant);
    private static readonly Regex SizeVerb = new(@"^(?<v>maximi[sz]e|minimi[sz]e|restore|unmaximi[sz]e)\s*(?:the\s+|my\s+|this\s+)?(?<app>.*?)(?:\s+window)?$", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> WindowWords =
        ["make",
            "go",
            "put",
            "set",
            "turn",
            "enter",
            "exit",
            "leave",
            "get",
            "out",
            "of",
            "into",
            "to",
            "in",
            "the",
            "this",
            "my",
            "a",
            "tab",
            "window",
            "full",
            "screen",
            "fullscreen",
            "mode",
            "on",
            "off",
            "it",
            "that",
            "please"];
    private static readonly Dictionary<string, string> Folders = new()
    {
        ["downloads"] = "downloads",
        ["download"] = "downloads",
        ["documents"] = "documents",
        ["docs"] = "documents",
        ["desktop"] = "desktop",
        ["pictures"] = "pictures",
        ["photos"] = "pictures",
        ["music"] = "music",
        ["videos"] = "videos",
    };
    private static readonly Regex FolderPhrase = new(
        @"^(?:open|show|show\s+me|go\s+to|take\s+me\s+to|pull\s+up)\s+(?:up\s+)?(?:my\s+|the\s+)?(?<f>downloads?|documents|docs|desktop|pictures|photos|music|videos)(?:\s+folder)?$", RegexOptions.CultureInvariant);
    private static readonly Regex RecentDownloadsPhrase = new(
        @"^what\s+(?:did|have)\s+i\s+(?:just\s+)?download(?:ed)?(?:\s+(?:recently|lately|last|today))?$" +
        @"|^(?:show|tell|read|list)\s+(?:me\s+)?(?:my\s+)?(?:recent|latest|last|new)\s+downloads$" +
        @"|^what(?:'?s|\s+is)\s+(?:new\s+)?in\s+my\s+downloads(?:\s+folder)?$|^(?:my\s+)?recent\s+downloads$", RegexOptions.CultureInvariant);
    private static readonly Regex StorePhrase = new(
        @"^(?:search|look)\s+(?:in\s+|on\s+)?(?:the\s+)?(?:microsoft\s+|windows\s+)?store\s+for\s+(?<q>.+)$" +
        @"|^(?:search|look)\s+(?:for\s+)?(?<q>.+?)\s+(?:on|in)\s+(?:the\s+)?(?:microsoft|windows)\s+store$" +
        @"|^(?:find|get)\s+(?<q>.+?)\s+(?:on|in|from)\s+(?:the\s+)?(?:microsoft\s+|windows\s+)?store$", RegexOptions.CultureInvariant);
    private static readonly Regex SeveralTabs = new(
        @"^(?:open|make|create|give\s+me)\s+(?<n>two|three|four|five|2|3|4|5)\s+(?:new\s+|more\s+)?tabs(?:\s+(?:in|on)\s+(?<b>.+))?$" +
        @"|^(?:open|start|launch)\s+(?<b>.+?)\s+with\s+(?<n>two|three|four|five|2|3|4|5)\s+(?:new\s+)?tabs$", RegexOptions.CultureInvariant);

    private static readonly Dictionary<string, string> TabNumbers = new()
    {
        ["1"] = "1",
        ["one"] = "1",
        ["first"] = "1",
        ["2"] = "2",
        ["two"] = "2",
        ["second"] = "2",
        ["3"] = "3",
        ["three"] = "3",
        ["third"] = "3",
        ["4"] = "4",
        ["four"] = "4",
        ["fourth"] = "4",
        ["5"] = "5",
        ["five"] = "5",
        ["fifth"] = "5",
        ["6"] = "6",
        ["six"] = "6",
        ["sixth"] = "6",
        ["7"] = "7",
        ["seven"] = "7",
        ["seventh"] = "7",
        ["8"] = "8",
        ["eight"] = "8",
        ["eighth"] = "8",
        ["last"] = "last",
    };

    private static readonly Regex ClaudePrefix =
        new(@"^\s*(?:(?:hey|hi|ok|okay)[\s,]+)?claude\b[\s,.:!?]*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly string _wakeWord;
    private readonly Regex _wakePrefix;

    public CommandParser(string wakeWord = "computer")
    {
        _wakeWord = TextNormalizer.Normalize(wakeWord);
        if (_wakeWord.Length == 0) throw new ArgumentException("Wake word can't be empty.", nameof(wakeWord));
        if (_wakeWord == "claude") throw new ArgumentException("\"Claude\" is reserved for questions to Claude.", nameof(wakeWord));

        var words = _wakeWord.Split(' ').Select(Regex.Escape);
        _wakePrefix = new Regex(@"^\s*(?:hey[\s,]+)?" + string.Join(@"[\s,]+", words) + @"\b[\s,.:!?]*",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>Did the user ask for Claude by name ("hey Claude, ...")?</summary>
    public bool IsForClaude(string? transcript) => ClaudePrefix.IsMatch(WithoutWakeWord(transcript));

    /// <summary>The words as said, minus the wake word at the start.</summary>
    public string WithoutWakeWord(string? transcript) => _wakePrefix.Replace(transcript ?? "", "", 1).Trim();

    /// <summary>The phrase as it may be written to a log: words to be typed somewhere are left out, because they may be a password.</summary>
    public string ForLog(string transcript) =>
        ParseAll(transcript).Any(c => c.Kind == CommandKind.TypeText) || TypePhrase.IsMatch(WithoutWakeWord(transcript)) ? "(typing)" : transcript;

    public VoiceCommand Parse(string? transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript)) return VoiceCommand.Nothing;

        var original = transcript;
        var wake = _wakePrefix.Match(original);
        if (wake.Success) original = original[wake.Length..];

        // "Hey Claude, ..." always goes to Claude, with the user's own wording kept.
        var claude = ClaudePrefix.Match(original);
        if (claude.Success)
        {
            var question = original[claude.Length..].Trim();
            return TextNormalizer.Normalize(question).Length == 0
                ? VoiceCommand.Nothing
                : new VoiceCommand(CommandKind.AskClaude, Text: question);
        }

        var text = TextNormalizer.Normalize(original);
        if (text.Length == 0) return VoiceCommand.Nothing;

        text = StripFillers(text);
        if (text.Length == 0) return VoiceCommand.Nothing;

        if (Yes.Contains(text)) return new VoiceCommand(CommandKind.Confirm);
        if (No.Contains(text)) return new VoiceCommand(CommandKind.Deny);
        if (Show.Contains(text)) return new VoiceCommand(CommandKind.ShowDashboard);
        if (Hide.Contains(text)) return new VoiceCommand(CommandKind.HideDashboard);
        if (Reset.Contains(text)) return new VoiceCommand(CommandKind.NewConversation);
        if (Time.Contains(text)) return new VoiceCommand(CommandKind.Time);
        if (Date.Contains(text)) return new VoiceCommand(CommandKind.Date);
        if (TokenUsagePhrase.IsMatch(text)) return new VoiceCommand(CommandKind.TokenUsage);
        // "... in Chrome": the same web commands, in that browser.
        var (core, inBrowser) = Browsers.SplitTrailing(text);
        // "on the current tab" alone says where, not what: nothing by itself ("on the current tab, scroll down").
        if (LeadingPlace.IsMatch(text + " ") && LeadingPlace.Match(text + " ").Length >= text.Length) return VoiceCommand.Nothing;
        if (KeyPhrase.Match(text) is { Success: true } key)
            return new VoiceCommand(CommandKind.PressKey, key.Groups["k"].Value switch { "return" => "enter", "esc" => "escape", "spacebar" => "space", var k => k });
        if (BriefPhrase.Match(text) is { Success: true } brief)
            foreach (var does in new[] { "more", "on", "off", "list" })
                if (brief.Groups[does].Success)
                    return new VoiceCommand(CommandKind.Brief, does, Text: brief.Groups["x"] is { Success: true, Length: > 0 } about ? about.Value : null);
        if (EarlierPhrase.Match(text) is { Success: true } earlier)
            foreach (var does in new[] { "again", "asked", "said", "forget", "clear", "pause", "resume" })
                if (earlier.Groups[does].Success)
                    return new VoiceCommand(CommandKind.Earlier, does, Text: earlier.Groups["x"] is { Success: true, Length: > 0 } about ? AsSaid(original, about.Value) : null);
        if (MemoryPhrase.Match(text) is { Success: true } memory)
            foreach (var does in new[] { "page", "save", "recall", "search", "forget", "tidy", "undo" })
                if (memory.Groups[does].Success)
                    return new VoiceCommand(CommandKind.Memory, does, Text: does is "page" or "tidy" or "undo" ? null : AsSaid(original, memory.Groups[does].Value));
        if (SkillPhrase.Match(text) is { Success: true } skill)
        {
            foreach (var does in new[] { "list", "run", "on", "off", "make" })
                if (skill.Groups[does].Success)
                    return new VoiceCommand(CommandKind.Skill, does, Text: does == "list" ? null : does == "make" ? AsSaid(original, skill.Groups[does].Value) : skill.Groups[does].Value);
        }
        if (PlanWebsitePhrase.Match(text) is { Success: true } plan)
            return new VoiceCommand(CommandKind.PlanWebsite, plan.Groups["x"] is { Success: true } about ? about.Value : null, Text: AsSaid(original, text));
        if (WebsitePhrase.Match(text) is { Success: true } website)
            return new VoiceCommand(CommandKind.MakeWebsite, Text: website.Groups["what"].Success || website.Groups["kind"].Success ? AsSaid(original, text) : null);
        if (WorkPhrase.IsMatch(text)) return new VoiceCommand(CommandKind.StartWork, Text: AsSaid(original, text));
        if (UpdatePhrases.Contains(text)) return new VoiceCommand(CommandKind.UpdateSelf);
        if (RollBackPhrases.Contains(text)) return new VoiceCommand(CommandKind.UpdateSelf, "previous");
        if (CodeWindowPhrase.Match(text) is { Success: true } code)
        {
            if (code.Groups["approve"].Success) return new VoiceCommand(CommandKind.CodeWindow, "approve");
            if (code.Groups["reject"].Success) return new VoiceCommand(CommandKind.CodeWindow, "reject");
            if (code.Groups["changes"].Success) return new VoiceCommand(CommandKind.CodeWindow, "changes");
            if (code.Groups["option"].Success)
                return new VoiceCommand(CommandKind.CodeWindow, "option", Text: code.Groups["option"].Value switch
                { "one" => "1", "two" => "2", "three" => "3", "four" => "4", "five" => "5", var n => n });
            var said = Regex.Match(original, @"claude\s+code\s+(?:to\s+)?(.+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            return new VoiceCommand(CommandKind.CodeWindow, "tell", Text: (said.Success ? said.Groups[1].Value : code.Groups["tell"].Value).Trim().TrimEnd('.'));
        }
        if (TryClick(text, original) is { } click) return click;
        if (FeatureQuestion.Match(text) is { Success: true } fq
            && fq.Groups["x"].Captures.Select(c => c.Value.Trim()).FirstOrDefault(v => v.Length > 0) is { } wanted)
        {
            var feature = wanted.TrimEnd('?', ' ');
            if (feature.StartsWith("you to ", StringComparison.Ordinal)) feature = feature["you to ".Length..]; // "is there a way for you to ..."
            return new VoiceCommand(CommandKind.FeatureCheck, feature, Text: Understands(feature));
        }
        if (CanYouYet.Match(original) is { Success: true } yet)
        {
            var feature = TextNormalizer.Normalize(yet.Groups[1].Value);
            return new VoiceCommand(CommandKind.FeatureCheck, feature, Text: Understands(feature));
        }
        if (FeatureAsk.Match(text) is { Success: true } ask)
            return new VoiceCommand(CommandKind.FeatureRequest, ask.Groups["x"].Value.Trim());
        if (TrySpotify(text) is { } music) return music;
        if (EverydayCommands.Parse(text, original) is { } everyday) return everyday;
        if (TryEverydayExtras(text) is { } extra) return extra;
        if (TypePhrase.Match(original) is { Success: true } typed)
        {
            var words = typed.Groups["t"].Value.Trim().Trim('"', '“', '”', '\'').TrimEnd('.', '!');
            if (words.Length > 0) return new VoiceCommand(CommandKind.TypeText, words, Text: typed.Groups["enter"].Success ? "enter" : null);
        }
        if (TryTab(core) is { } tabCommand) return tabCommand with { Browser = inBrowser };
        if (ScrollMove.Match(core) is { Success: true } move)
            return new VoiceCommand(CommandKind.Scroll, move.Groups["d"].Value,
                Text: move.Groups["small"].Success ? "small" : move.Groups["large"].Success ? "large" : null, Browser: inBrowser);
        if (LeadingPlace.Match(text) is { Success: true } where && text.Length > where.Length)
        {
            var inner = Parse(text[where.Length..]);
            if (inner.Kind is not (CommandKind.None or CommandKind.AskClaude)) return inner;
        }
        if (ScrollEnd.Match(core) is { Success: true } end)
            return new VoiceCommand(CommandKind.Scroll, end.Groups["d"].Value is "top" or "start" ? "top" : "bottom", Browser: inBrowser);
        if (CloseTab.IsMatch(core)) return new VoiceCommand(CommandKind.CloseTab, Browser: inBrowser);
        // Questions about the page on screen: "summarize this page", "what's the price on this website?"
        if (AboutPage.IsMatch(text) && !NewTab.IsMatch(text))
            return new VoiceCommand(CommandKind.AskPage, Text: original.Trim().TrimEnd('.'));
        if (inBrowser is not null)
        {
            foreach (var site in new[] { InNewTab.Match(core), GoTo.Match(core), OpenDomain.Match(core) })
                if (site.Success) return new VoiceCommand(CommandKind.OpenWebsite, site.Groups[1].Value, Browser: inBrowser);
            if (TrySearch(core, out var q)) return new VoiceCommand(CommandKind.Search, q, Browser: inBrowser);
            // "open youtube in edge": an app doesn't open inside a browser, so it's a website.
            if (!NewTab.IsMatch(core) && TryVerb(core, LaunchVerbs, out var site2) && site2 is not null && Browsers.Find(site2) is null)
                return new VoiceCommand(CommandKind.OpenWebsite, site2, Browser: inBrowser);
        }
        // Websites before search and weather: "take me to the weather network" is a site.
        foreach (var site in new[] { InNewTab.Match(text), GoTo.Match(text), OpenDomain.Match(text) })
            if (site.Success) return new VoiceCommand(CommandKind.OpenWebsite, site.Groups[1].Value);
        if (TrySearch(text, out var query)) return new VoiceCommand(CommandKind.Search, query);
        if (TryWeather(text, out var place)) return new VoiceCommand(CommandKind.Weather, place, Text: WeatherText.When(text));

        var tab = NewTab.Match(text);
        if (tab.Success)
        {
            var browser = tab.Groups["b2"].Success ? tab.Groups["b2"].Value : tab.Groups["b"].Success ? tab.Groups["b"].Value : null;
            return new VoiceCommand(CommandKind.NewTab, browser);
        }

        if (TryVerb(text, LaunchVerbs, out var launchTarget))
            return launchTarget is null ? VoiceCommand.Nothing : new VoiceCommand(CommandKind.Launch, launchTarget);
        if (!StopDoing.IsMatch(text) && TryVerb(text, CloseVerbs, out var closeTarget))
            return closeTarget is null ? VoiceCommand.Nothing : new VoiceCommand(CommandKind.Close, closeTarget);

        return new VoiceCommand(CommandKind.AskClaude, Text: original.Trim());
    }

    /// <summary>"click Sign in", "press the Subscribe button", "play the second video", "click the link that says Contact us".</summary>
    private static VoiceCommand? TryClick(string text, string original)
    {
        // Only "in Chrome": "sign in with Google" and "search on Google" are names of buttons.
        var (core, browser) = Browsers.SplitTrailing(text);
        if (browser is not null && (!text[core.Length..].StartsWith(" in ", StringComparison.Ordinal) || text.EndsWith(" google", StringComparison.Ordinal))) (core, browser) = (text, null);
        if (ClickPhrase.Match(core) is not { Success: true } click) return null;

        var what = click.Groups["what"].Value;
        while (ClickPlace.Match(what) is { Success: true } place) what = what[..place.Index];
        foreach (var small in new[] { "the ", "a ", "an " })
            if (what.StartsWith(small, StringComparison.Ordinal)) { what = what[small.Length..]; break; }
        if (what.Length == 0 || Anything.Contains(what)) return new VoiceCommand(CommandKind.ClickPage, Browser: browser);

        var m = ClickWhat.Match(what);
        var kind = m.Groups["k"].Value switch { "link" or "result" => "link", "" or "one" => null, var k => k };
        var name = m.Groups["n"] is { Success: true } n ? n.Value : null;
        // "now" was taken off as a word that means nothing, but "Shop now" is a name. PageClicker tries it both ways.
        if (name is not null && browser is null && core.EndsWith(name, StringComparison.Ordinal) && TextNormalizer.Normalize(original).EndsWith(name + " now", StringComparison.Ordinal)) name += " now";
        return new VoiceCommand(CommandKind.ClickPage, name, Text: kind, Browser: browser,
            Detail: m.Groups["o"] is { Success: true } o ? TabNumbers[o.Value] : null);
    }

    /// <summary>"pause", "next song", "play my latest playlist", "play my workout playlist".</summary>
    private static VoiceCommand? TrySpotify(string text)
    {
        if (SpotifyControl.Match(text) is { Success: true } control)
            return new VoiceCommand(CommandKind.Spotify, new[] { "play", "pause", "next", "previous" }.First(a => control.Groups[a].Success));
        if (LatestPlaylist.IsMatch(text)) return new VoiceCommand(CommandKind.Spotify, "playlist");
        if (NamedPlaylist.Match(text) is { Success: true } named && !SecondCommand.IsMatch(named.Groups["name"].Value))
            return new VoiceCommand(CommandKind.Spotify, "playlist", Text: named.Groups["name"].Value.Trim());
        return null;
    }

    /// <summary>Changing the tab you're on, finding on a page, windows, folders and the Store.</summary>
    private static VoiceCommand? TryEverydayExtras(string text)
    {
        var (core, browser) = Browsers.SplitTrailing(text);
        if (NavigateHere.Match(core) is { Success: true } here)
            return new VoiceCommand(CommandKind.NavigateTab, here.Groups["site"].Value.Trim(), Browser: browser);
        if (SearchHere.Match(core) is { Success: true } here2)
            return new VoiceCommand(CommandKind.SiteSearch, here2.Groups["q"].Value.Trim(), Browser: browser);
        if (SearchNamedSite.Match(core) is { Success: true } named && SiteSearch.IsSearchable(named.Groups["site"].Value))
            return new VoiceCommand(CommandKind.SiteSearch, named.Groups["q"].Value.Trim(), Text: named.Groups["site"].Value.Trim(), Browser: browser);
        if (FindOnPage.Match(core) is { Success: true } find)
            return new VoiceCommand(CommandKind.FindInPage, find.Groups["q"].Value.Trim(), Browser: browser);
        if (StorePhrase.Match(text) is { Success: true } store)
            return new VoiceCommand(CommandKind.StoreSearch, store.Groups["q"].Value.Trim());
        if (FolderPhrase.Match(text) is { Success: true } folder)
            return new VoiceCommand(CommandKind.OpenFolder, Folders[folder.Groups["f"].Value]);
        if (RecentDownloadsPhrase.IsMatch(text)) return new VoiceCommand(CommandKind.RecentDownloads);
        if (SeveralTabs.Match(text) is { Success: true } tabs)
        {
            var n = tabs.Groups["n"].Value switch { "two" or "2" => "2", "three" or "3" => "3", "four" or "4" => "4", _ => "5" };
            var b = tabs.Groups["b"].Success ? Browsers.Find(tabs.Groups["b"].Value) : null;
            if (!tabs.Groups["b"].Success || b is not null) return new VoiceCommand(CommandKind.NewTab, b, Text: n);
        }

        // Only as an instruction: "search for full screen games" stays a search.
        if (FullScreen.IsMatch(text) && Regex.IsMatch(text, @"^(?:make|go|put|set|turn|enter|exit|leave|get|full|fullscreen|switch|can\s+you\s+make)\b"))
        {
            bool exit = Regex.IsMatch(text, @"\b(exit|leave|out\s+of|off|close|stop|undo|no\s+more)\b");
            var app = string.Join(' ', FullScreen.Replace(text, " ").Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(w => !WindowWords.Contains(w) && w is not ("exit" or "leave" or "close" or "stop" or "undo" or "no" or "more")));
            return new VoiceCommand(CommandKind.WindowSize, exit ? "exit fullscreen" : "fullscreen", Text: app.Length == 0 ? null : app);
        }
        if (SizeVerb.Match(text) is { Success: true } size)
        {
            var verb = size.Groups["v"].Value;
            var action = verb.StartsWith("maxim") ? "maximize" : verb.StartsWith("minim") ? "minimize" : "restore";
            var app = size.Groups["app"].Value.Trim();
            return new VoiceCommand(CommandKind.WindowSize, action, Text: app is "" or "it" or "this" or "that" or "window" ? null : app);
        }
        if (BringToFront.Match(text) is { Success: true } front)
        {
            var app = front.Groups["app"].Value.Trim();
            if (app.EndsWith(" tab", StringComparison.Ordinal)) return null; // "bring up the YouTube tab"
            return new VoiceCommand(CommandKind.FocusApp, app is "it" or "that" or "this" or "this window" or "that window" ? null : app);
        }
        return null;
    }

    /// <summary>Is a question about the page on screen ("what does this page say")? Used for questions to Claude too.</summary>
    public static bool IsAboutPage(string? text)
    {
        var t = TextNormalizer.Normalize(text);
        return AboutPage.IsMatch(t) && !CloseTab.IsMatch(Browsers.SplitTrailing(t).Text) && !NewTab.IsMatch(t);
    }

    private static VoiceCommand? TryTab(string text)
    {
        if (NextTab.IsMatch(text)) return new VoiceCommand(CommandKind.SwitchTab, "next");
        if (PreviousTab.IsMatch(text)) return new VoiceCommand(CommandKind.SwitchTab, "previous");
        if (ListTabsPhrase.IsMatch(text)) return new VoiceCommand(CommandKind.ListTabs);
        if (CountTabsPhrase.IsMatch(text)) return new VoiceCommand(CommandKind.ListTabs, Text: "count");
        if (NewTab.IsMatch(text) || CloseTab.IsMatch(text) || InNewTab.IsMatch(text)) return null;
        if (NumberedTab.Match(text) is { Success: true } n && TabNumbers.TryGetValue(n.Groups["n"].Value, out var number))
            return new VoiceCommand(CommandKind.SwitchTab, number);
        if (NamedTab.Match(text) is { Success: true } named && !BringToFront.IsMatch(text))
        {
            var name = named.Groups["name"].Value.Trim();
            if (name is "this" or "that" or "it" or "new" or "a new") return null;
            if (Browsers.Find(name) is not null) return new VoiceCommand(CommandKind.Launch, name); // "switch to chrome"
            return new VoiceCommand(CommandKind.SwitchTab, name);
        }
        return null;
    }

    private static readonly Regex Joiner = new(@"\s*(?:[,;]|\band then\b|\band after that\b|\bthen\b|\band\b|\balso\b)\s*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Several commands in one breath: "open Edge, make a new tab and search for Google Earth". Split only when
    /// every part is a command VoiceDash knows; "search for salt and pepper" stays one search. Parts that add up
    /// to one action are merged: a browser opened, or a new tab, just to search there becomes the search itself.
    /// </summary>
    public IReadOnlyList<VoiceCommand> ParseAll(string? transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript)) return [VoiceCommand.Nothing];
        var text = transcript;
        var wake = _wakePrefix.Match(text);
        if (wake.Success) text = text[wake.Length..];
        if (ClaudePrefix.IsMatch(text)) return [Parse(transcript)];
        // Whole-sentence commands with commas in them: "on this tab, go to Wikipedia".
        var whole = Parse(transcript);
        if (whole.Kind is CommandKind.NavigateTab or CommandKind.FindInPage or CommandKind.SiteSearch or CommandKind.TypeText
            or CommandKind.FeatureCheck or CommandKind.FeatureRequest or CommandKind.CodeWindow or CommandKind.StoreSearch or CommandKind.WindowSize
            or CommandKind.FocusApp or CommandKind.OpenFolder or CommandKind.RecentDownloads or CommandKind.Spotify
            or CommandKind.Volume or CommandKind.Timer or CommandKind.Reminder or CommandKind.Skill or CommandKind.Memory or CommandKind.Earlier or CommandKind.Brief
            or CommandKind.MakeWebsite or CommandKind.PlanWebsite or CommandKind.StartWork) return [whole];

        var clauses = new List<string>();
        string lead = "", gap = ""; // gap: the joining words before the current piece, kept in case it's merged back
        int start = 0;
        foreach (Match? m in Joiner.Matches(text).Cast<Match?>().Append(null))
        {
            int end = m?.Index ?? text.Length;
            var piece = text[start..end];
            var joined = m?.Value ?? "";
            start = m is null ? text.Length : m.Index + m.Length;
            if (TextNormalizer.Normalize(piece).Length == 0) { gap += joined; continue; }

            var parsed = Parse(lead + piece);
            // "search for plug and play" is one search; the last word isn't a command to Spotify.
            bool searchWord = parsed.Kind == CommandKind.Spotify && clauses.Count > 0
                && !TextNormalizer.Normalize(piece).Contains(' ') && Parse(clauses[^1]).Kind == CommandKind.Search;
            if (IsLocal(parsed) && !searchWord) { clauses.Add(lead + piece); lead = ""; }
            else if (clauses.Count > 0) clauses[^1] += gap + piece;   // part of the previous command
            else lead += piece + joined;                               // "can you, open Edge"
            gap = joined;
        }
        if (clauses.Count < 2 || lead.Length > 0) return [Parse(transcript)];

        var commands = clauses.Select(c => Parse(c)).ToList();
        if (!commands.All(IsLocal)) return [Parse(transcript)];
        return Merge(commands);
    }

    private static bool IsLocal(VoiceCommand c) =>
        c.Kind is not (CommandKind.None or CommandKind.AskClaude or CommandKind.Confirm or CommandKind.Deny);

    private static bool IsWeb(VoiceCommand c) => c.Kind is CommandKind.Search or CommandKind.OpenWebsite or CommandKind.NewTab or CommandKind.NavigateTab;

    private static List<VoiceCommand> Merge(List<VoiceCommand> commands)
    {
        var result = new List<VoiceCommand>();
        string? browser = null; // the browser this sentence is about
        for (int i = 0; i < commands.Count; i++)
        {
            var c = commands[i];
            var next = i + 1 < commands.Count ? commands[i + 1] : null;
            if (c.Kind == CommandKind.Launch && Browsers.Find(c.Target) is { } opened && next is not null && IsWeb(next))
            {
                browser = opened; // "open Edge, (and) search...": the search opens Edge
                continue;
            }
            if (c is { Kind: CommandKind.Launch, Target: "spotify" } && next is { Kind: CommandKind.Spotify, Target: "play" or "playlist" })
                continue; // playing opens Spotify anyway
            if (c.Kind == CommandKind.NewTab && next is { Kind: CommandKind.Search or CommandKind.OpenWebsite })
            {
                browser = Browsers.Find(c.Target) ?? browser; // searches and websites get a new tab anyway
                continue;
            }
            if (IsWeb(c) && c.Browser is null && browser is not null)
                c = c.Kind == CommandKind.NewTab ? c with { Target = c.Target ?? browser } : c with { Browser = browser };
            result.Add(c);
        }
        return result;
    }

    // Also "add": it isn't a feature request, which would change VoiceDash itself.
    // "Tell me more about..." falls back to an ordinary question when it isn't in today's brief.
    private static readonly Regex BriefPhrase = new(
        @"^(?:(?<more>tell me more about (?:the |my )?(?<x>.+))" +
        @"|(?<off>(?:turn|switch) off (?:the |my )?(?:morning |daily )?brief|(?:turn|switch) (?:the |my )?(?:morning |daily )?brief off|stop (?:the |my )(?:morning |daily )?brief)" +
        @"|(?<on>(?:(?:turn|switch) on (?:the |my )?(?:morning |daily )?brief|(?:turn|switch) (?:the |my )?(?:morning |daily )?brief on)(?: (?:at|for) (?<x>.+))?)" +
        @"|(?<list>(?:what's|what is|whats) scheduled|(?:what|which) (?:skills )?(?:do you |will you )?(?:have scheduled|run by (?:itself|themselves|yourself))|(?:list|show)(?: me)? (?:my |the |your )?schedules?))$",
        RegexOptions.CultureInvariant);

    private static readonly Regex EarlierPhrase = new(
        @"^(?:(?<again>(?:ask|check)(?: that| it| this| claude)? again)(?:,? (?<x>.+))?" +
        @"|(?<asked>have i (?:ever |already )?asked (?:you )?(?:(?:this|that|it)(?: question)?|about (?<x>.+?)|(?<x>.+?))(?: before| already)?)" +
        @"|(?<said>what did you (?:say|tell me|answer)(?: about| on)? (?<x>.+))" +
        @"|(?<forget>(?:forget|delete) (?:that|your last|the last|this) answer)" +
        @"|(?<clear>(?:clear|delete|erase|wipe) (?:all )?(?:of )?(?:my |the |our )?(?:conversation |question |voicedash )?history)" +
        @"|(?<pause>(?:don't|do not|stop) (?:save|saving|keep|keeping) this(?: conversation)?)" +
        @"|(?<resume>(?:save|keep) this conversation(?: again)?|start saving (?:conversations )?again))$",
        RegexOptions.CultureInvariant);

    // "Remember when..." is a question, and "remember me to her" isn't for us.
    private static readonly Regex MemoryPhrase = new(
        @"^(?:(?:remember|save|make a note of) (?<page>this (?:web ?)?(?:page|site|website))" +
        @"|(?:(?:please )?(?:remember|don't forget|do not forget|make a note|take a note|write down) that|(?:make|take) a note:?|note that) (?<save>.+)" +
        @"|remember (?<save>(?:my|our|the|i|i'm|i've|we|we're|to) .+)" +
        @"|what do you (?:know|remember) about (?<recall>.+)" +
        @"|(?:what did i (?:tell|say to) you about|what have i told you about|(?:search|look in|check|look through) (?:my |the )?(?:notes|memory) (?:for|about)|(?:find|show me|read me) (?:my |the )?notes? (?:about|on)) (?<search>.+)" +
        @"|(?:forget|delete|remove) (?:what i (?:said|told you) about|(?:my |the )?(?:notes?|memory) (?:about|on)|about|that) (?!answer\b)(?<forget>.+)" +
        @"|(?<tidy>(?:tidy|clean|sort|organi[sz]e)(?: up)? (?:my |the |your )?(?:notes|memory))" +
        @"|(?<undo>undo that|undo it|undo|undo the (?:last )?note|don't remember that|do not remember that))$",
        RegexOptions.CultureInvariant);

    private static readonly Regex SkillPhrase = new(
        @"^(?:(?<list>(?:what|which) skills (?:do you have|are there|do you know|can you run)|(?:list|show me|show|read) (?:me )?(?:my |your |the |all )*skills)" +
        @"|(?:run|start|use|do) (?:the |my )?(?<run>.+?) skill" +
        @"|(?:turn|switch) on (?:the |my )?(?<on>.+?) skill|(?:turn|switch) (?:the |my )?(?<on>.+?) skill on|enable (?:the |my )?(?<on>.+?) skill" +
        @"|(?:turn|switch) off (?:the |my )?(?<off>.+?) skill|(?:turn|switch) (?:the |my )?(?<off>.+?) skill off|disable (?:the |my )?(?<off>.+?) skill" +
        @"|(?:make|create|build|write|add)(?: me)? (?:a |another )?(?:new )?skill (?:for |to |that |which )?(?<make>.+))$",
        RegexOptions.CultureInvariant);

    private static readonly Regex PlanWebsitePhrase = new(
        @"^(?:(?:i (?:want|need|would like) (?:you )?to|help me(?: to)?|let's) )?(?:(?:plan|start planning) (?:out )?(?:an? |another |my |our |the )?|start (?:an? |another ))(?:new |full |whole |real )*(?:web ?site|web ?page)(?: project)?" +
        @"(?: with me)?(?: (?:for|about|called|named) (?<x>.+)| (?:that|which|where|with) .+)?$", RegexOptions.CultureInvariant);

    // Not "make a summary of this website" or "make this website bigger": those are about a page that's there.
    private static readonly Regex WebsitePhrase = new(
        @"^(?:(?:i (?:want|need|would like) you to|help me(?: to)?) )?(?:make|create|build|design|write|code|generate|develop)(?: me| us)? (?:an? |another |some )?(?:new )?" +
        @"(?<kind>(?:(?!(?:to|for|from|of|on|in|at|about|with|this|that|the|my|your|and|skill|feature|command)\b)\S+ ){1,4}?)?(?:web ?sites?|web ?pages?|home ?page|landing page|site)" +
        @"(?<what> (?:for|about|that|which|where|with|to|on|in|of|called|named|showing|selling|like|and) .+)?$", RegexOptions.CultureInvariant);

    // A question about spreadsheets ("what's a pivot table") stays a question, and so does a plain "explain gravity".
    private static readonly Regex WorkPhrase = new(
        @"^(?:(?:i (?:want|need|would like) you to|help me(?: to)?|let's|start) )?(?!.*\b(?:features?|skills?|commands?|web ?sites?|web ?pages?|this page|notes?|reminders?)\b)(?:work(?:ing)? on (?!(?:that|this|it)$).+" +
        @"|(?:analy[sz]e|make|create|build|draw|add|put|do|give me|turn|clean up|sort out|summari[sz]e|compare|fix|update|fill in|calculate) (?=.*\b(?:(?:spread|work) ?sheets?|excel (?:sheets?|files?|workbooks?|tables?)|(?:in|with|for|from|into) (?:my )?excel|workbooks?|csv|pivot ?tables?)\b).+" +
        @"|(?:analy[sz]e|explain|research|study|investigate|calculate|work out|compare|design|look into|teach me|do|give me|write)(?: me)? (?=.*\b(?:in (?:more )?depth|deep dive|engineering (?:analysis|report)|full report)\b).+)$",
        RegexOptions.CultureInvariant);

    /// <summary>The last part of the sentence as it was said, with its capitals and marks.</summary>
    private static string AsSaid(string original, string normalized)
    {
        for (int i = 0; i < original.Length; i++)
            if ((i == 0 || !char.IsLetterOrDigit(original[i - 1])) && TextNormalizer.Normalize(original[i..]) == normalized) return original[i..].Trim().TrimEnd('.', '!');
        return normalized;
    }

    private static string StripFillers(string text)
    {
        bool changed;
        do
        {
            changed = false;
            foreach (var f in LeadingFillers)
            {
                if (text == f) return string.Empty;
                if (text.StartsWith(f + " ", StringComparison.Ordinal)) { text = text[(f.Length + 1)..]; changed = true; }
            }
            foreach (var f in TrailingFillers)
            {
                if (text.EndsWith(" " + f, StringComparison.Ordinal)) { text = text[..^(f.Length + 1)]; changed = true; }
            }
        } while (changed);
        return text;
    }

    /// <summary>"search for X", "look X up", "google X"... query is null for "search this" (use the clipboard).</summary>
    private static bool TrySearch(string text, out string? query)
    {
        query = null;
        if (text is "search" or "look it up" or "look this up" or "look that up" or "search it" or "search this" or "search that")
            return true;

        string? rest = null;
        var lookUp = LookUp.Match(text);
        if (lookUp.Success) rest = lookUp.Groups[1].Value;
        else
        {
            foreach (var prefix in SearchPrefixes)
            {
                if (text.StartsWith(prefix, StringComparison.Ordinal)) { rest = text[prefix.Length..]; break; }
            }
        }
        if (rest is null) return false;

        bool trimmed;
        do
        {
            trimmed = false;
            foreach (var suffix in SearchSuffixes)
            {
                if (rest.EndsWith(suffix, StringComparison.Ordinal) && rest.Length > suffix.Length)
                {
                    rest = rest[..^suffix.Length];
                    trimmed = true;
                }
            }
        } while (trimmed);

        rest = rest.Trim();
        query = rest.Length == 0 || Deictic.Contains(rest) ? null : rest;
        return true;
    }

    /// <summary>Anything about the weather. place is null for "here" (the user's home city).</summary>
    private static bool TryWeather(string text, out string? place)
    {
        place = null;
        if (!WeatherWords.IsMatch(text)) return false;

        // "for tomorrow", "this week", "on Saturday" say when, not where.
        var m = WeatherPlace.Match(WeatherText.WithoutWhen(text));
        if (!m.Success) return true;

        var p = m.Groups[1].Value.Trim();
        foreach (var tail in new[] { " outside", " like" })
            if (p.EndsWith(tail, StringComparison.Ordinal) && p.Length > tail.Length) p = p[..^tail.Length];
        place = p.Length == 0 || Here.Contains(p) || WeatherWords.IsMatch(p) ? null : p;
        return true;
    }

    /// <summary>True when text starts with a verb. target is null when nothing follows the verb.</summary>
    private static bool TryVerb(string text, string[] verbs, out string? target)
    {
        foreach (var verb in verbs)
        {
            if (text == verb) { target = null; return true; }
            if (!text.StartsWith(verb + " ", StringComparison.Ordinal)) continue;

            var rest = text[(verb.Length + 1)..];
            foreach (var p in TargetPrefixes)
                if (rest.StartsWith(p, StringComparison.Ordinal) && rest.Length > p.Length) rest = rest[p.Length..];
            foreach (var s in TargetSuffixes)
                if (rest.EndsWith(s, StringComparison.Ordinal) && rest.Length > s.Length) rest = rest[..^s.Length];

            rest = rest.Trim();
            target = rest.Length == 0 ? null : rest;
            return true;
        }
        target = null;
        return false;
    }
}
