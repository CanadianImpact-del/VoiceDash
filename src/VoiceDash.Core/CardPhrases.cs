using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>
/// What's said about the cards on the dashboard: "show the second one", "next picture", "close the results". Only asked as long as there are some.
/// Without cards the same words mean what they always did.
/// </summary>
public static partial class CardPhrases
{
    private const string Thing = "(?:one|cards?|pictures?|photos?|images?|pics?|results?|pages?|articles?|story|stories|headlines?|websites?|sites?)";
    private const string Ordinal = "(?<n>first|second|third|fourth|fifth|sixth|last)";
    private const string Number = "(?<n>one|two|three|four|five|six|[1-9])";
    private const string Verb = @"(?:open|show(?:\s+me)?|read(?:\s+me)?|see|view|pick|choose|select|enlarge|pull\s+up|bring\s+up|go\s+to|let\s+me\s+see|i\s+want\s+to\s+see)";

    [GeneratedRegex("^(?:" + Verb + @"\s+)?(?:the\s+)?(?:" + Ordinal + @"(?:\s+" + Thing + @")?|(?:number|" + Thing + @"(?:\s+number)?)\s+" + Number + ")$", RegexOptions.CultureInvariant)]
    private static partial Regex Open();
    [GeneratedRegex("^(?:" + Verb + @"\s+)?(?:the\s+)?(?:(?<next>next)|previous)\s+" + Thing + "$", RegexOptions.CultureInvariant)]
    private static partial Regex Step();
    [GeneratedRegex(@"^(?:(?:show|see)(?:\s+me)?\s+(?:all(?:\s+of)?(?:\s+(?:the|them|these))?(?:\s+" + Thing + @")?|them\s+all)|(?:go\s+)?back\s+to\s+(?:all\s+)?(?:of\s+)?(?:the\s+)?(?:" + Thing + "|them|list|others))$", RegexOptions.CultureInvariant)]
    private static partial Regex All();
    [GeneratedRegex(@"^(?:close|hide|clear|dismiss|remove|get\s+rid\s+of)\s+(?:all\s+)?(?:(?:the|these|those|this|that)\s+)?(?:search\s+)?(?:(?<one>card|picture|photo|image|pic|article|story)|cards|pictures|photos|images|pics|results|articles|stories|headlines|news)$", RegexOptions.CultureInvariant)]
    private static partial Regex Close();
    [GeneratedRegex(@"^(?<what>.+?)\s+in\s+(?:the|my|a)\s+(?:web\s+)?browser$", RegexOptions.CultureInvariant)]
    private static partial Regex InBrowser();
    [GeneratedRegex(@"^(?:open|show(?:\s+me)?)\s+(?:it|this|that|(?:the|this|that)\s+" + Thing + ")$", RegexOptions.CultureInvariant)]
    private static partial Regex This();

    /// <param name="text">Without the wake word.</param>
    /// <returns>A <see cref="CommandKind.Card"/>, or null when it's about something else.</returns>
    public static VoiceCommand? Parse(string text)
    {
        text = TextNormalizer.Normalize(text);
        var (there, named) = Browsers.SplitTrailing(text);
        if (InBrowser().Match(text) is { Success: true } any) (there, named) = (any.Groups["what"].Value, "");
        if (named is not null)
            return Open().Match(there) is { Success: true } one ? new(CommandKind.Card, "browser", Detail: Count(one)) : This().IsMatch(there) ? new(CommandKind.Card, "browser") : null;

        if (Open().Match(text) is { Success: true } open) return new(CommandKind.Card, "open", Detail: Count(open));
        if (Step().Match(text) is { Success: true } step) return new(CommandKind.Card, step.Groups["next"].Success ? "next" : "previous");
        if (All().IsMatch(text)) return new(CommandKind.Card, "all");
        return Close().Match(text) is { Success: true } close ? new(CommandKind.Card, close.Groups["one"].Success ? "close one" : "close") : null;
    }

    private static string Count(Match said) => said.Groups["n"].Value switch
    {
        "first" or "one" => "1",
        "second" or "two" => "2",
        "third" or "three" => "3",
        "fourth" or "four" => "4",
        "fifth" or "five" => "5",
        "sixth" or "six" => "6",
        var other => other,
    };
}
