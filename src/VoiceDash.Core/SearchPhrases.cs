using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>Searching the web: "search for X", "look X up", "search this", "show me pictures of X".</summary>
public static partial class SearchPhrases
{
    /// <summary>For <see cref="CommandKind.Search"/>: pictures are wanted, not pages.</summary>
    public const string Pictures = "pictures";
    /// <summary>For the same: in the browser, because a search engine or a new tab was named.</summary>
    public const string InBrowser = "browser";

    // The one that says more comes first. Whoever names the engine wants to go there.
    private static readonly (string Words, bool Named)[] Prefixes =
    [
        ("search the web for ", false), ("search online for ", false), ("search the internet for ", false), ("search google for ", true), ("search duckduckgo for ", true),
        ("search google images for ", true), ("search for ", false), ("look up ", false), ("google ", true), ("search ", false),
    ];
    private static readonly (string Words, bool Named)[] Suffixes =
        [(" online", false), (" on the web", false), (" on the internet", false), (" on duckduckgo", true), (" on google", true)];

    private const string Pics = @"(?:pictures?|pics?|photos?|photographs?|images?)";

    [GeneratedRegex(@"^look (.+) up$", RegexOptions.CultureInvariant)] private static partial Regex LookUp();

    // "My" are the owner's own, which aren't on the web.
    [GeneratedRegex(@"^(?:(?:search|look|find|show|get|bring|pull|give|see|display|open)(?:\s+(?:up|for|me|us))*\s+)?(?:(?:some|a|an|the|few|more|any|nice|good|cool)\s+)*" + Pics +
        @"\s+(?:of|showing)\s+(?!(?:my|our|me|us|myself)\b)(?:(?:a|an|the|some)\s+)?(?<q>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex PicturesOf();
    [GeneratedRegex(@"^(?:(?:some|a|more)\s+)*(?!(?:my|our|the|these|those)\s+" + Pics + @"$)(?<q>.+?)\s+" + Pics + "$", RegexOptions.CultureInvariant)] private static partial Regex PicturesAfter();
    [GeneratedRegex(@"^(?:pictures|photos|images)\s+for\s+(?<q>.+)$", RegexOptions.CultureInvariant)] private static partial Regex PicturesFor();
    [GeneratedRegex(@"^(?:show\s+me|find(?:\s+me)?|get\s+me|give\s+me)\s+(?<rest>.+)$", RegexOptions.CultureInvariant)] private static partial Regex ShowMe();

    /// <summary>"Show me pictures of cars", "find me some car pictures". Null when it's something else, such as a search for pages.</summary>
    /// <param name="text">Normalized, without the wake word.</param>
    public static VoiceCommand? ForPictures(string text)
    {
        if (PicturesOf().Match(text) is { Success: true } of) return new(CommandKind.Search, of.Groups["q"].Value, Text: Pictures);
        return ShowMe().Match(text) is { Success: true } show && PicturesAfter().Match(show.Groups["rest"].Value) is { Success: true } after
            ? new(CommandKind.Search, after.Groups["q"].Value, Text: Pictures) : null;
    }

    /// <summary>Any search. Without words it's for what was copied: "search this".</summary>
    public static VoiceCommand? Parse(string text)
    {
        if (text is "search" or "look it up" or "look this up" or "look that up" or "search it" or "search this" or "search that") return new(CommandKind.Search);

        string? rest = null;
        bool named = false;
        if (LookUp().Match(text) is { Success: true } up) rest = up.Groups[1].Value;
        else
            foreach (var prefix in Prefixes)
                if (text.StartsWith(prefix.Words, StringComparison.Ordinal)) { (rest, named) = (text[prefix.Words.Length..], prefix.Named); break; }
        if (rest is null) return null;

        bool images = text.StartsWith("search google images ", StringComparison.Ordinal), trimmed;
        do
        {
            trimmed = false;
            foreach (var suffix in Suffixes)
                if (rest.EndsWith(suffix.Words, StringComparison.Ordinal) && rest.Length > suffix.Words.Length)
                    (rest, named, trimmed) = (rest[..^suffix.Words.Length], named || suffix.Named, true);
        } while (trimmed);
        rest = rest.Trim();

        var found = new VoiceCommand(CommandKind.Search, rest.Length == 0 || rest is "this" or "that" or "it" or "these" or "those" ? null : rest);
        foreach (var of in new[] { PicturesOf().Match(rest), PicturesFor().Match(rest), PicturesAfter().Match(rest) })
            if (of.Success && !images) (found, images) = (found with { Target = of.Groups["q"].Value }, true);
        return found with { Text = images ? Pictures : null, Detail = named ? InBrowser : null };
    }
}
