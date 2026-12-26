using System.Globalization;
using System.Text.Json;

namespace VoiceDash.Core;

/// <summary>Tokens used today and in all.</summary>
public sealed record TokenTotals(long Today, long AllTime)
{
    public static readonly TokenTotals Zero = new(0, 0);
}

/// <summary>One reply from Claude in a Claude Code history file.</summary>
public sealed record TranscriptUsage(string MessageId, DateTimeOffset? Time, long Tokens);

/// <summary>Reads token counts from Claude's replies: the API's, Claude Code's JSON output, and Claude Code's history files.</summary>
public static class TokenUsage
{
    private static readonly string[] Fields =
        ["input_tokens", "output_tokens", "cache_creation_input_tokens", "cache_read_input_tokens"];

    /// <summary>All the tokens in a "usage" object: input, output and cache. Missing fields count as 0.</summary>
    public static long FromUsageJson(JsonElement usage)
    {
        if (usage.ValueKind != JsonValueKind.Object) return 0;
        long total = 0;
        foreach (var field in Fields)
            if (usage.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) && n > 0)
                total += n;
        return total;
    }

    /// <summary>A line of a Claude Code .jsonl history file, if it is one of Claude's replies with a token count.</summary>
    public static TranscriptUsage? ParseTranscriptLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line) || !line.Contains("\"usage\"", StringComparison.Ordinal)) return null;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("type", out var type) || type.GetString() != "assistant") return null;
            if (!root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object) return null;
            if (!message.TryGetProperty("usage", out var usage)) return null;
            var id = message.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString() : null;
            if (string.IsNullOrEmpty(id))
                id = root.TryGetProperty("uuid", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
            if (string.IsNullOrEmpty(id)) return null;
            DateTimeOffset? time = root.TryGetProperty("timestamp", out var t) && t.ValueKind == JsonValueKind.String &&
                                   DateTimeOffset.TryParse(t.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when)
                ? when : null;
            return new TranscriptUsage(id, time, FromUsageJson(usage));
        }
        catch (JsonException)
        {
            return null; // a line still being written, or not JSON
        }
    }

    /// <summary>
    /// Adds up history-file lines, counting each reply once (Claude Code writes one reply on several lines).
    /// "Today" is the local day of <paramref name="now"/>.
    /// </summary>
    public static TokenTotals Sum(IEnumerable<string> lines, DateTime now, ISet<string>? seen = null)
    {
        seen ??= new HashSet<string>(StringComparer.Ordinal);
        long today = 0, all = 0;
        foreach (var line in lines)
        {
            if (ParseTranscriptLine(line) is not { } u || !seen.Add(u.MessageId)) continue;
            all += u.Tokens;
            if (u.Time is { } t && t.ToLocalTime().Date == now.Date) today += u.Tokens;
        }
        return new TokenTotals(today, all);
    }
}

/// <summary>Token counts for the dashboard ("12.4K") and for speech ("12 thousand").</summary>
public static class TokenText
{
    public static string Short(long n) => n switch
    {
        < 1_000 => n.ToString(CultureInfo.InvariantCulture),
        < 1_000_000 => Scaled(n / 1_000d) + "K",
        < 1_000_000_000 => Scaled(n / 1_000_000d) + "M",
        _ => Scaled(n / 1_000_000_000d) + "B",
    };

    public static string Spoken(long n) => n switch
    {
        0 => "no",
        < 1_000 => n.ToString(CultureInfo.InvariantCulture),
        < 1_000_000 => Rounded(n / 1_000d) + " thousand",
        < 1_000_000_000 => Rounded(n / 1_000_000d) + " million",
        _ => Rounded(n / 1_000_000_000d) + " billion",
    };

    // 12.4, but 124 rather than 124.3: three figures at most.
    private static string Scaled(double v) =>
        (v < 100 ? Math.Floor(v * 10) / 10 : Math.Floor(v)).ToString("0.#", CultureInfo.InvariantCulture);

    // Speech: whole numbers, except one decimal under 10 ("4.1 million", "12 thousand").
    private static string Rounded(double v) =>
        (v < 10 ? Math.Floor(v * 10) / 10 : Math.Floor(v)).ToString("0.#", CultureInfo.InvariantCulture);
}
