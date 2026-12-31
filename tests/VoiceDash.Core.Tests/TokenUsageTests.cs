using System.Text.Json;
using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class TokenUsageTests
{
    private static readonly CommandParser Parser = new("dwayne");

    [Fact]
    public void Asking_about_tokens() => Each(["Dwayne, how many tokens have I used?", "how many clogged tokens"], text =>
        Assert.Equal(CommandKind.TokenUsage, Parser.Parse(text).Kind));

    [Fact]
    public void Not_about_token_counts() => Each(
    [
        ("how many tabs are open", CommandKind.ListTabs), ("what is a token in AI", CommandKind.AskClaude)
    ], (text, kind) => Assert.Equal(kind, Parser.Parse(text).Kind));

    [Fact]
    public void Usage_adds_input_output_and_cache()
    {
        var usage = JsonDocument.Parse("""
            {"input_tokens":2,"output_tokens":82,"cache_creation_input_tokens":12938,"cache_read_input_tokens":24697,"server_tool_use":{"web_search_requests":0}}
            """).RootElement;
        Assert.Equal(2 + 82 + 12938 + 24697, TokenUsage.FromUsageJson(usage));
    }

    private static string Reply(string id, string time, int input, int output) =>
        $$$$$"""{"type":"assistant","timestamp":"{{{{{time}}}}}","message":{"id":"{{{{{id}}}}}","role":"assistant","usage":{"input_tokens":{{{{{input}}}}},"output_tokens":{{{{{output}}}}}}}}""";

    [Fact]
    public void A_reply_line_is_read()
    {
        var u = TokenUsage.ParseTranscriptLine(Reply("msg_1", "2026-12-26T15:00:00.000Z", 100, 20));
        Assert.NotNull(u);
        Assert.Equal("msg_1", u!.MessageId);
        Assert.Equal(120, u.Tokens);
        Assert.Equal(new DateTimeOffset(2026, 12, 26, 15, 0, 0, TimeSpan.Zero), u.Time);
    }

    [Fact]
    public void Other_lines_are_skipped() => Each(
    [
        """{"type":"user","message":{"role":"user","content":"hi","usage":{"input_tokens":5}}}""",
        """{"type":"assistant","message":{"id":"msg_1","usage":{"input_tokens":5"""
    ], line => Assert.Null(TokenUsage.ParseTranscriptLine(line)));

    [Fact]
    public void Each_reply_counts_once_and_today_is_the_local_day()
    {
        var now = new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Local);
        var todayUtc = new DateTimeOffset(now).ToUniversalTime().ToString("o");
        var lastWeek = new DateTimeOffset(now.AddDays(-7)).ToUniversalTime().ToString("o");
        var lines = new[]
        {
            Reply("msg_a", todayUtc, 100, 0),
            Reply("msg_a", todayUtc, 100, 0), // the same reply, written again
            Reply("msg_b", todayUtc, 50, 10),
            Reply("msg_c", lastWeek, 1000, 0),
            "not json",
        };
        Assert.Equal(new TokenTotals(160, 1160), TokenUsage.Sum(lines, now));
    }

    [Fact]
    public void Counts_are_written_short_and_spoken() => Each<long, string, string>(
    [
        (0, "0", "no"), (12_400, "12.4K", "12 thousand"), (4_100_000, "4.1M", "4.1 million")
    ], (n, shortText, spoken) =>
    {
        Assert.Equal(shortText, TokenText.Short(n));
        Assert.Equal(spoken, TokenText.Spoken(n));
    });
}
