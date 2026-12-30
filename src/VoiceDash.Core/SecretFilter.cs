using System.Text.RegularExpressions;

namespace VoiceDash.Core;

/// <param name="Found">Something that looks like a secret was in it.</param>
/// <param name="Kinds">What kind of secrets, for telling the user why. Never the secrets themselves.</param>
public sealed record FilterResult(string Text, bool Found, IReadOnlyList<string> Kinds);

/// <summary>
/// Finds things that look like secrets and replaces them. It goes by known formats and labels, so an unusual secret
/// without a label can still get through: it lowers the risk, it isn't a guarantee.
/// </summary>
public sealed partial class SecretFilter
{
    private const RegexOptions Options = RegexOptions.CultureInvariant;
    private readonly string[] _known;

    /// <param name="known">Exact values that must never get out, such as VoiceDash's own stored key.</param>
    public SecretFilter(IEnumerable<string?>? known = null) =>
        _known = (known ?? []).OfType<string>().Select(k => k.Trim()).Where(k => k.Length >= 8).Distinct().OrderByDescending(k => k.Length).ToArray();

    // Up to its end line, or to the end of the text when that's missing.
    [GeneratedRegex(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY(?: BLOCK)?-----.*?(?:-----END [A-Z0-9 ]*PRIVATE KEY(?: BLOCK)?-----|\z)", Options | RegexOptions.Singleline)]
    private static partial Regex PrivateKey();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]*", Options)]
    private static partial Regex Jwt();

    [GeneratedRegex(@"\b(?:sk-[A-Za-z0-9_-]{16,}|(?:sk|rk|pk)_(?:live|test)_[A-Za-z0-9]{10,}|whsec_[A-Za-z0-9+/=]{16,}|gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{30,}" +
        @"|glpat-[A-Za-z0-9_-]{18,}|(?:AKIA|ASIA|ABIA|ACCA)[A-Z0-9]{16}|AIza[A-Za-z0-9_-]{30,}|ya29\.[A-Za-z0-9_-]{20,}|GOCSPX-[A-Za-z0-9_-]{20,}|xox[abeoprs]-[A-Za-z0-9-]{10,}|xapp-[A-Za-z0-9-]{10,}" +
        @"|npm_[A-Za-z0-9]{30,}|pypi-[A-Za-z0-9_-]{30,}|hf_[A-Za-z0-9]{30,}|SG\.[A-Za-z0-9_-]{16,}\.[A-Za-z0-9_-]{16,}|dop_v1_[a-f0-9]{40,}|shp(?:at|ca|pa|ss)_[a-fA-F0-9]{30,}" +
        @"|[0-9]{8,10}:AA[A-Za-z0-9_-]{30,}|[MNO][A-Za-z0-9_-]{22,27}\.[A-Za-z0-9_-]{6}\.[A-Za-z0-9_-]{27,})", Options)]
    private static partial Regex Token();

    [GeneratedRegex(@"(?<keep>\b(?:Bearer|Basic|Authorization:\s*\w+)\s+)[A-Za-z0-9._~+/-]{16,}=*", Options | RegexOptions.IgnoreCase)]
    private static partial Regex Header();

    [GeneratedRegex(@"(?<keep>\b[a-z][a-z0-9+.-]*://)[^\s/@:]*:[^\s/@]+(?=@)", Options | RegexOptions.IgnoreCase)]
    private static partial Regex AddressLogin();

    private const string PasswordWord = @"(?:pass\s?(?:word|code|phrase|key)|passwd|pwd|pw|api[\s_-]?key|(?:access|auth|refresh|bearer|session|api)[\s_-]?token|(?:client|app|shared)[\s_-]?secret" +
        @"|secret(?:[\s_-]?(?:access[\s_-]?)?key)?|private[\s_-]?key|account[\s_-]?key|(?:recovery|backup)[\s_-]?(?:key|phrase|code)s?|seed[\s_-]?phrase)";

    // "Password: x", "pwd=x", "API_KEY=x": one run of characters.
    [GeneratedRegex(@"(?<keep>(?<![A-Za-z])" + PasswordWord + @"[""']?\s*(?::|=|=>)\s*)(?!\[[A-Za-z ]+ removed\])(?:""[^""\r\n]{1,200}""|'[^'\r\n]{1,200}'|[^\s,;""'<>&]{3,200})", Options | RegexOptions.IgnoreCase)]
    private static partial Regex Labelled();

    // In the next three, (?>\s*) takes all the spaces there are and never gives some back. Where two of these are neighbours, plain ones
    // would try every way to divide the spaces between them, which takes minutes for a page with thousands. After "for" there are a few
    // words, or none and two spaces: that's what's left of "code for {name}" without a name.

    // "my password is blue horse 42": said out loud, up to the end of the clause.
    [GeneratedRegex(@"(?<keep>\b" + PasswordWord + @"(?>\s+)(?:(?:for|to|on|of)(?>\s+)(?:(?<=\s\s)|[^.,;:\r\n]{1,40}?(?>\s+)))?(?:is|was|equals|will(?>\s+)be)(?>\s+)(?:(?:now|just|still)(?>\s+))?)" +
        @"(?!(?:not|no|too|very|so|required|needed|necessary|wrong|incorrect|invalid|correct|right|used|stored|saved|sent|weak|strong|expired|missing|empty|optional|case|a|an|the|what|how|why|where|being|always|never|also|only|important|safe|secure|hidden|protected|encrypted|changed|reset|shorter|longer|at|in|on|to|for|that|this|it)\b)[^.,;!?\r\n]{2,80}",
        Options | RegexOptions.IgnoreCase)]
    private static partial Regex SpokenPassword();

    private const string DigitWord = @"(?:zero|oh|one|two|three|four|five|six|seven|eight|nine)";

    [GeneratedRegex(@"(?<keep>(?<![A-Za-z])pin(?:[\s_-]?(?:code|number|no))?(?:(?>\s+)(?:for|to|on|of)(?>\s+)(?:(?<=\s\s)|[^.,;:\d\r\n]{1,40}?))?(?>\s*)(?:(?:is|was|:|=)(?>\s*))?(?:now(?>\s+))?)(?:\d(?:[\s-]?\d){2,11}(?!\d)|" +
        DigitWord + @"(?:[\s,-]+" + DigitWord + @"){2,11}\b)", Options | RegexOptions.IgnoreCase)]
    private static partial Regex Pin();

    private const string CodeName = @"(?:one[\s-]?time(?>\s+)(?:pass)?(?:code|password|pin)|otp|(?:verification|security|authentication|authenticator|auth|login|log[\s-]?in|sign[\s-]?in|confirmation|access|2fa|mfa|two[\s-]factor|sms|activation|passcode)(?:(?>\s*)(?:code|pin|number))?|cvv2?|cvc2?|card(?>\s+)security(?>\s+)code)";

    [GeneratedRegex(@"(?<keep>(?<![A-Za-z])" + CodeName + @"(?:(?>\s+)(?:for|to|from)(?>\s+)(?:(?<=\s\s)|[^.,;:\d\r\n]{1,40}?))?(?>\s*)(?:(?:is|was|:|=|-)(?>\s*))?(?:G-)?)(?:\d{3,4}[\s-]\d{3,4}|\d{3,10}|" +
        DigitWord + @"(?:[\s,-]+" + DigitWord + @"){2,9})\b", Options | RegexOptions.IgnoreCase)]
    private static partial Regex OneTimeCode();

    [GeneratedRegex(@"\b(?:G-)?(?:\d{4,8}|\d{3}[\s-]\d{3})(?=\s+is\s+(?:your|the|my)\s+(?:[A-Za-z]+\s+){0,3}(?:code|pin|otp|password|passcode)\b)", Options | RegexOptions.IgnoreCase)]
    private static partial Regex CodeFirst();

    [GeneratedRegex(@"(?<![\w.])(?<![\d][ -])\d(?:[ -]?\d){12,18}(?![ -]?\d|\w)", Options)]
    private static partial Regex CardDigits();

    /// <summary>The kind of a text that took too long to check.</summary>
    public const string Unchecked = "text I couldn't check";

    public FilterResult Clean(string? text)
    {
        if (string.IsNullOrEmpty(text)) return new FilterResult(text ?? "", false, []);
        try { return Remove(text); }
        catch (RegexMatchTimeoutException) { return new FilterResult($"[{Unchecked} removed]", true, [Unchecked]); } // so none of it gets out
    }

    private FilterResult Remove(string text)
    {
        var kinds = new List<string>();
        string Mark(string kind, Match? m = null)
        {
            if (!kinds.Contains(kind)) kinds.Add(kind);
            return $"{m?.Groups["keep"].Value}[{kind} removed]";
        }

        foreach (var known in _known)
            if (text.Contains(known, StringComparison.Ordinal)) text = text.Replace(known, Mark("key"), StringComparison.Ordinal);
        text = PrivateKey().Replace(text, m => Mark("private key", m));
        text = Jwt().Replace(text, m => Mark("token", m));
        text = Token().Replace(text, m => Mark("key", m));
        text = Header().Replace(text, m => Mark("token", m));
        text = AddressLogin().Replace(text, m => Mark("password", m));
        text = CardDigits().Replace(text, m => IsCard(m.Value) ? Mark("card number", m) : m.Value);
        text = Labelled().Replace(text, m => Mark("password", m));
        text = Pin().Replace(text, m => Mark("PIN", m));
        text = OneTimeCode().Replace(text, m => Mark("code", m));
        text = CodeFirst().Replace(text, m => Mark("code", m));
        text = SpokenPassword().Replace(text, m => m.Value.Contains(" removed]", StringComparison.Ordinal) ? m.Value : Mark("password", m));
        return new FilterResult(text, kinds.Count > 0, kinds);
    }

    /// <summary>The checksum card numbers have, and a first digit that cards use: a long order number rarely has both.</summary>
    private static bool IsCard(string text)
    {
        var digits = text.Where(char.IsAsciiDigit).Select(c => c - '0').ToArray();
        if (digits.Length is < 13 or > 19 || digits[0] is < 2 or > 6 || digits.Distinct().Count() == 1) return false;
        int sum = 0;
        for (int i = 0; i < digits.Length; i++)
        {
            int d = digits[^(i + 1)];
            if (i % 2 == 1 && (d *= 2) > 9) d -= 9;
            sum += d;
        }
        return sum % 10 == 0;
    }
}
