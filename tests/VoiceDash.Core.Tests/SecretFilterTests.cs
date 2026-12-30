using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

/// <summary>Every "secret" here is made up. They're put together from pieces, so secret scanners don't take them for real ones.</summary>
public class SecretFilterTests
{
    private static readonly SecretFilter Filter = new();
    private const string A40 = "aB3dE5fG7hJ9kL1mN3pQ5rS7tU9vW1xY3zA5bC7d";

    public static TheoryData<string, string> Secrets => new()
    {
        { "my key is " + "sk-" + "ant-api03-" + A40, A40 },
        { "sk-" + "proj-" + A40, A40 },
        { "sk_" + "live_" + "4eC39HqLyjWDarjtT1zdp7dc", "4eC39" },
        { "gh" + "p_" + A40[..36], A40[..36] },
        { "github" + "_pat_" + A40, A40 },
        { "gl" + "pat-" + A40[..20], A40[..20] },
        { "AKIA" + "IOSFODNN7EXAMPLE", "IOSFODNN" },
        { "AIza" + A40[..35], A40[..35] },
        { "xox" + "b-123456789012-" + A40[..24], A40[..24] },
        { "npm" + "_" + A40[..36], A40[..36] },
        { "hf" + "_" + A40[..34], A40[..34] },
        { "SG." + A40[..22] + "." + A40, A40[..22] },
        { "eyJ" + "hbGciOiJIUzI1NiJ9.eyJ" + "zdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N", "dozjg" },
        { "Authorization: Bearer " + A40, A40 },
        { "https://user:" + "hunter22@example.com/x", "hunter22" },
        { "-----BEGIN RSA " + "PRIVATE KEY-----\nMIIEow\nabc/def+\n-----END RSA PRIVATE KEY-----", "MIIEow" },
        { "-----BEGIN OPENSSH " + "PRIVATE KEY-----\nb3BlbnNzaC1rZXk cut off", "b3Blbn" },
        { "Password: Tr0ub4dor&3", "Tr0ub" },
        { "password=\"two words\"", "two words" },
        { "DB_PASSWORD=s3cr3tvalue", "s3cr3t" },
        { "api_key: 9f8e7d6c5b4a", "9f8e7" },
        { "client secret = abc-def-ghi", "abc-def" },
        { "my password is blue horse battery", "blue horse" },
        { "the password for my email is Swordfish, what do you think", "Swordfish" },
        { "my pin is 4821", "4821" },
        { "PIN: 4 8 2 1", "4 8 2 1" },
        { "my bank pin is four eight two one", "four eight" },
        { "the pin for the garage is 90210", "90210" },
        { "Your verification code is 482 913", "482 913" },
        { "482913 is your Google verification code", "482913" },
        { "G-482913 is your Google verification code", "482913" },
        { "one-time passcode: 771204", "771204" },
        { "OTP 771204", "771204" },
        { "the security code is 123", "123" },
        { "card 4111 1111 1111 1111 please", "4111" },
        { "5555-5555-5555-4444", "5555" },
        { "378282246310005", "378282" },
    };

    [Theory, MemberData(nameof(Secrets))]
    public void Secrets_are_taken_out(string text, string secret)
    {
        var result = Filter.Clean("Before. " + text);
        Assert.True(result.Found, text);
        Assert.DoesNotContain(secret, result.Text);
        Assert.StartsWith("Before. ", result.Text);
        Assert.NotEmpty(result.Kinds);
        Assert.All(result.Kinds, k => Assert.DoesNotContain(secret, k));
        var again = Filter.Clean(result.Text); // what's left isn't taken for another one
        Assert.Equal(result.Text, again.Text);
    }

    [Theory]
    [InlineData("The meeting is on 2026-12-27 at 14:30, or 12/27/2026.")]
    [InlineData("Order number 1234567890123456 has shipped.")] // no card starts with a 1
    [InlineData("Order number 4111 1111 1111 1112 has shipped.")] // one could start like this, but its checksum is wrong
    [InlineData("Order 5555-5555-5555-4445")]
    [InlineData("Order 112-4839201-5538291")]
    [InlineData("commit 43be2966478567951ae5c9979ad7b234185b5515")]
    [InlineData("Call 416-555-0199 or +1 (416) 555-0199.")]
    [InlineData("What's a good password manager?")]
    [InlineData("How do I change my password?")]
    [InlineData("My password is not working.")]
    [InlineData("The password is required to continue")]
    [InlineData("pin the window to the left")]
    [InlineData("Pinterest has 4500 boards")]
    [InlineData("What's the area code for Toronto? It is 416.")]
    [InlineData("The zip code is 90210")]
    [InlineData("What's the secret to good bread?")]
    [InlineData("sk-8 skateboards and ghp tools")]
    [InlineData("Open https://example.com/a@b and mail me at someone@example.com")]
    [InlineData("IMDb gives it 8.7, with 2,345,678 votes")]
    [InlineData("ISBN 978-3-16-148410-0")]
    [InlineData("0000 0000 0000 0000")]
    [InlineData("The game code is written in C#")]
    [InlineData("")]
    public void Harmless_text_is_left_alone(string text)
    {
        var result = Filter.Clean(text);
        Assert.Equal(text, result.Text);
        Assert.False(result.Found);
    }

    [Fact]
    public void Its_own_key_is_found_whatever_it_looks_like()
    {
        var filter = new SecretFilter(["  odd key format 1!  ", null, "short"]);
        Assert.Equal("a [key removed] b short", filter.Clean("a odd key format 1! b short").Text);
    }

    [Fact]
    public void A_secret_is_found_once_its_pieces_are_together()
    {
        // Streams are cleaned after they're put together, never piece by piece: a piece on its own looks harmless.
        var secret = "gh" + "p_" + A40[..36];
        var whole = string.Concat(("The token is " + secret).Chunk(7).Select(c => new string(c)));
        Assert.DoesNotContain(A40[..36], Filter.Clean(whole).Text);
    }

    [Fact]
    public void A_long_text_is_quick()
    {
        var text = string.Concat(Enumerable.Repeat("password for the thing 12 34 my pin and code eyJ sk- ", 4000));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Filter.Clean(text);
        Assert.True(clock.ElapsedMilliseconds < 5000, $"{clock.ElapsedMilliseconds} ms");
    }

    // Each of these took ever longer with more spaces: minutes, for a page that's nothing else.
    [Theory]
    [InlineData("password")]
    [InlineData("password for")]
    [InlineData("password for the garage is")]
    [InlineData("pin")]
    [InlineData("pin code for")]
    [InlineData("login")]
    [InlineData("login code from")]
    [InlineData("one time")]
    [InlineData("card security")]
    public void Many_spaces_are_quick(string words)
    {
        foreach (var gap in new[] { " ", "\n", "\r\n", "\u00a0" })
        {
            var text = words + string.Concat(Enumerable.Repeat(gap, 60_000)) + "x";
            // On a busy PC a test may get no turn for a second, which is the limit. Not three times in a row.
            Assert.Contains(Enumerable.Range(0, 3), _ => !Filter.Clean(text).Kinds.Contains(SecretFilter.Unchecked));
        }
    }

    [Theory]
    [InlineData("my password_is_hunter22", "hunter22")]
    [InlineData("the password_for_the garage_will_be_hunter22", "hunter22")]
    [InlineData("my password_for__is_now_hunter22", "hunter22")]
    [InlineData("my pin code_for_the bank_is_now_4821", "4821")]
    [InlineData("my pin_for__is_4821", "4821")]
    [InlineData("the one time_code_from_Google_is_482913", "482913")]
    [InlineData("login_code_for__:_482913", "482913")]
    [InlineData("the card_security_code_is_123", "123")]
    public void More_spaces_hide_nothing(string text, string secret)
    {
        foreach (var gap in new[] { " ", "  ", " \t ", "\u00a0" }) Assert.DoesNotContain(secret, Filter.Clean(text.Replace("_", gap)).Text);
    }

    [Fact]
    public void What_cant_be_checked_in_time_is_removed_whole()
    {
        var slow = "my text " + string.Concat(Enumerable.Repeat("a.", 1_000_000));
        var result = Filter.Clean(slow);
        Assert.True(result.Found);
        Assert.Equal([SecretFilter.Unchecked], result.Kinds);
        Assert.Equal($"[{SecretFilter.Unchecked} removed]", result.Text);
        var prompt = PagePrompt.Build("what is it", "Chrome", "", new FetchedPage(new Uri("https://a.test/"), "T", slow), Filter, out var removed);
        Assert.Equal([SecretFilter.Unchecked], removed); // so VoiceDash can say why it doesn't send it
        Assert.DoesNotContain("my text", prompt);
        Assert.Equal($"[{SecretFilter.Unchecked} removed]", LogCleaner.ForErrorLog(new string('“', 1_000_000), Filter));
    }

    [Fact]
    public void Logs_lose_words_and_addresses()
    {
        Assert.Equal("01:36:32.415 heard  399 ms  (words removed)", LogCleaner.WithoutWords("01:36:32.415 heard  399 ms  \"Dwayne, open \"Notepad\"\""));
        Assert.Equal("01:36 ignored 341 ms  not addressed to me", LogCleaner.WithoutWords("01:36 ignored 341 ms  not addressed to me"));
        Assert.Equal("Opening https://example.com/ failed for (words removed)",
            LogCleaner.ForErrorLog("Opening https://example.com/private?token=abc failed for “my words”", Filter));
        Assert.Equal("[x] Claude Code: exit 1: (output removed)\n   at A.B()\n[y] next",
            LogCleaner.ForErrorLog("[x] Claude Code: exit 1: what the user said\nand more\n   at A.B()\n[y] next", Filter));
        Assert.DoesNotContain(A40, LogCleaner.ForErrorLog("bad key sk-" + "ant-" + A40, Filter));
    }
}
