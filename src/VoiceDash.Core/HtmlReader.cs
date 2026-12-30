using System.Buffers;
using System.Net;

namespace VoiceDash.Core;

/// <summary>
/// Goes through a web page tag by tag, the way browsers do: once, or twice when something is to be left out. So the time it takes only
/// depends on how long the page is. A search pattern goes through the rest of the page once more for every tag that's never closed, and a
/// page made for that kept VoiceDash busy for minutes.
/// </summary>
internal sealed class HtmlReader
{
    private const string Blank = " \t\r\n\f";
    private static readonly SearchValues<char> NameEnds = SearchValues.Create(Blank + "/>"), AttributeEnds = SearchValues.Create(Blank + "/>="), ValueEnds = SearchValues.Create(Blank + ">");
    private readonly string _html;
    private readonly Dictionary<string, int> _lastEnds = []; // of the elements to leave out
    private Range _text, _name;
    private int _at;

    /// <param name="without">Elements to leave out with everything in them, unless they're never closed: that would leave out the rest of the page.</param>
    public HtmlReader(string html, params string[] without)
    {
        _html = html;
        foreach (var name in without) _lastEnds["/" + name] = 0;
        if (without.Length > 0) while (Step()) if (_lastEnds.ContainsKey(Tag)) _lastEnds[Tag] = _at;
        _at = 0;
    }

    /// <summary>The name of the tag in lower case, with a "/" in front when it closes something. Empty for a comment, and after the last tag.</summary>
    public string Tag { get; private set; } = "";

    /// <summary>What's between the previous tag and this one, as it's written in the page. Never a script or a style sheet.</summary>
    public ReadOnlySpan<char> Text => _html.AsSpan(_text);

    /// <summary>The tag's attributes, decoded. The first of two with the same name counts.</summary>
    public Dictionary<string, string> Attributes()
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        EndOfTag(_name.End.Value, found);
        return found;
    }

    /// <summary>The words of a piece of a page, decoded, with one space between them.</summary>
    public static string Words(string written) => string.Join(' ', WebUtility.HtmlDecode(written).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Goes to the next tag. False when the page is over.</summary>
    public bool Next()
    {
        if (!Step()) return false;
        var (end, text) = ("/" + Tag, _text);
        if (_lastEnds.GetValueOrDefault(end) <= _at) return true;
        while (Tag != end && Step()) { }
        _text = text;
        return true;
    }

    private bool Step()
    {
        if (_at >= _html.Length) return false;
        int open = _at;
        while ((open = _html.IndexOf('<', open)) >= 0 && !IsTag(open)) open++; // "5 < 6"
        _text = _at..(open < 0 ? _html.Length : open);
        Tag = "";
        _at = _html.Length; // what never ends takes the rest of the page with it, also in a browser
        if (open < 0) return true;

        if (_html.AsSpan(open).StartsWith("<!--"))
        {
            if (_html.IndexOf("-->", open + 2, StringComparison.Ordinal) is >= 0 and var over) _at = over + 3;
            return true;
        }
        _name = (open + 1)..Find(NameEnds, open + 2);
        int end = EndOfTag(_name.End.Value);
        if (end == _html.Length) return true;
        _at = end + 1;
        Tag = _html[_name].ToLowerInvariant();
        // What's in these isn't text, and a "<" in it doesn't start a tag.
        if (Tag is "script" or "style") _at = _html.IndexOf("</" + Tag, _at, StringComparison.OrdinalIgnoreCase) is >= 0 and var closed ? closed : _html.Length;
        return true;
    }

    private bool IsTag(int open) => open + 1 < _html.Length && (char.IsAsciiLetter(_html[open + 1]) || _html[open + 1] is '/' or '!' or '?');

    /// <summary>Goes past the attributes to the tag's ">", or to the end of the page when there is none. One between quotes doesn't count.</summary>
    private int EndOfTag(int at, Dictionary<string, string>? found = null)
    {
        while (true)
        {
            while (at < _html.Length && (Blank.Contains(_html[at]) || _html[at] == '/')) at++;
            if (at == _html.Length || _html[at] == '>') return at;
            var name = at..Find(AttributeEnds, at + 1);
            var value = 0..0;
            at = Past(name.End.Value);
            if (at < _html.Length && _html[at] == '=')
            {
                int from = Past(at + 1);
                char? quote = from < _html.Length && _html[from] is '"' or '\'' ? _html[from++] : null;
                at = quote is { } q ? _html.IndexOf(q, from) : Find(ValueEnds, from);
                if (at < 0) return _html.Length;
                value = from..at;
                if (quote is not null) at++;
            }
            found?.TryAdd(_html[name], WebUtility.HtmlDecode(_html[value]));
        }
    }

    private int Find(SearchValues<char> any, int from) => _html.AsSpan(from).IndexOfAny(any) is >= 0 and var i ? from + i : _html.Length;

    private int Past(int at)
    {
        while (at < _html.Length && Blank.Contains(_html[at])) at++;
        return at;
    }
}
