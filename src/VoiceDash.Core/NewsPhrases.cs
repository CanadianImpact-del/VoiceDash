using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <summary>Asking for the news: "what's in the news", "read me the headlines", "any news about the ferry".</summary>
public static partial class NewsPhrases
{
    private const string Ask = @"^(?:(?:what'?s|what\s+is|what\s+are|show(?:\s+me)?|read(?:\s+me)?|give\s+me|tell\s+me|get(?:\s+me)?|find(?:\s+me)?|search\s+for|check|(?:is|are)\s+there|do\s+you\s+have|have\s+you\s+got)\s+)?" +
        @"(?:(?:the|some|any|all|today'?s|this\s+morning'?s|tonight'?s|latest|top|recent|breaking|current|new|morning|evening|cbc)\s+)*";
    private const string News = @"(?:news(?:\s+(?:headlines|stories|articles))?|headlines|top\s+stories)";
    private const string Now = @"(?:\s+(?:today|now|right\s+now|this\s+morning|this\s+evening|tonight|for\s+today|(?:from|on|at)\s+(?:the\s+)?cbc))*";

    [GeneratedRegex(Ask + News + Now + "$", RegexOptions.CultureInvariant)] private static partial Regex Headlines();
    [GeneratedRegex(@"^what(?:'?s|\s+is)\s+(?:(?:in|on)\s+the\s+news|(?:happening|going\s+on)\s+in\s+(?:the\s+news|the\s+world))" + Now + "$", RegexOptions.CultureInvariant)] private static partial Regex Happening();
    // "My build" and "that" aren't in the news.
    [GeneratedRegex(Ask + "(?:" + News + @"\s+(?:about|on|regarding|concerning|from|in)|(?<=\blatest\s)(?:on|about|with))\s+(?!(?:my|our|your|you|me|us|it|that|this|these|those|him|her|them)\b)(?<q>.+?)" + Now + "$",
        RegexOptions.CultureInvariant)]
    private static partial Regex About();

    /// <param name="text">Normalized, without the wake word.</param>
    /// <returns>A <see cref="CommandKind.News"/>, or null when it's something else.</returns>
    public static VoiceCommand? Parse(string text) =>
        Headlines().IsMatch(text) || Happening().IsMatch(text) ? new(CommandKind.News)
        : About().Match(text) is { Success: true } about ? new(CommandKind.News, about.Groups["q"].Value) : null;
}
