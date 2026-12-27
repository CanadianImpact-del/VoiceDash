namespace VoiceDash.Core.Tests;

public class WebsiteTests
{
    private static readonly CommandParser Parser = new();
    private const string Page = "<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<title>Rosa &amp; Co</title>\n</head>\n<body>Hi</body>\n</html>";

    [Theory]
    [InlineData("Create a website about my bakery.", "Create a website about my bakery")]
    [InlineData("make me a website for a dog walker called Paws and Co", "make me a website for a dog walker called Paws and Co")]
    [InlineData("Can you build me a website for my photography business?", null)]
    [InlineData("design a landing page for a coffee shop", null)]
    [InlineData("make a portfolio website", null)]
    [InlineData("I want you to create a web page that counts down to New Year", null)]
    [InlineData("build a simple one page website with a red theme and then a contact section", null)]
    public void A_website_is_asked_for(string said, string? wish)
    {
        var command = Assert.Single(Parser.ParseAll(said));
        Assert.Equal(CommandKind.MakeWebsite, command.Kind);
        Assert.NotNull(command.Text);
        if (wish is not null) Assert.Equal(wish, command.Text);
    }

    [Theory]
    [InlineData("create a website")]
    [InlineData("can you make me a website")]
    [InlineData("Could you build a new website for me?")]
    public void It_asks_what_about(string said) => Assert.Equal(new VoiceCommand(CommandKind.MakeWebsite), Parser.Parse(said));

    [Theory]
    [InlineData("make a summary of this website")]
    [InlineData("make this website bigger")]
    [InlineData("write a review for the site")]
    [InlineData("open the website")]
    [InlineData("how do I make a website")]
    [InlineData("make a website skill")]
    [InlineData("make a skill for checking my website")]
    [InlineData("create a shortcut to this website")]
    [InlineData("make a note of this website")]
    [InlineData("summarize this web page")]
    public void Other_things_with_websites_stay_what_they_were(string said) => Assert.DoesNotContain(Parser.ParseAll(said), c => c.Kind == CommandKind.MakeWebsite);

    [Fact]
    public void A_page_gets_rules_before_anything_else_in_it()
    {
        var site = Website.Read("Here you go:\n```html\n" + Page + "\n```\nEnjoy!");
        Assert.Equal("Rosa & Co", site.Title);
        Assert.StartsWith("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none';", site.Html);
        Assert.EndsWith("</html>\n", site.Html);
        Assert.DoesNotContain("Enjoy", site.Html);
    }

    [Theory]
    [InlineData("I can't do that.")]
    [InlineData("<!DOCTYPE html><html><head><title>Cut off</title>")]
    [InlineData("<html><head></head></html>")]
    [InlineData("<!DOCTYPE html><html><script>fetch('https://evil.test')</script><head></head></html>")]
    [InlineData("<!DOCTYPE html><html><body>no head</body></html>")]
    public void Half_a_page_or_one_that_dodges_the_rules_is_refused(string reply) => Assert.Throws<FormatException>(() => Website.Read(reply));

    [Theory]
    [InlineData("Rosa's Bakery!", "rosa-s-bakery")]
    [InlineData(@"..\..\Startup", "startup")]
    [InlineData("CON", "website-con")]
    [InlineData("?!", "website")]
    [InlineData("Café Zoë", "café-zoë")]
    public void The_folder_name_is_safe(string title, string folder) => Assert.Equal(folder, new Website(title, "").FolderName);

    [Fact]
    public void An_earlier_website_is_never_replaced()
    {
        var root = Directory.CreateTempSubdirectory("voicedash-tests").FullName;
        try
        {
            Assert.Equal(Path.Combine(root, "tea", "index.html"), new Website("Tea", "one").Save(root));
            Assert.Equal(Path.Combine(root, "tea-2", "index.html"), new Website("Tea", "two").Save(root));
            Assert.Equal("one", File.ReadAllText(Path.Combine(root, "tea", "index.html")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Only_the_owner_can_ask_for_one()
    {
        foreach (var source in Enum.GetValues<CommandSource>())
            Assert.Equal(source is CommandSource.Voice or CommandSource.Typed ? PolicyDecision.Allow : PolicyDecision.Block,
                ActionPolicy.Decide(new PolicyRequest(PolicyAction.MakeWebsite, source)).Decision);
        Assert.Equal(PolicyDecision.Block, ActionPolicy.Decide(new PolicyRequest(PolicyAction.MakeWebsite, CommandSource.Voice, FollowUp: true)).Decision);
        Assert.Equal(PolicyDecision.Block, ActionPolicy.Decide(new PolicyRequest(PolicyAction.MakeWebsite, CommandSource.Voice, Profile: PolicyProfile.Restricted,
            Rules: PolicyRules.From(new UserChoices { Profile = PolicyProfile.Restricted }))).Decision);
    }
}
