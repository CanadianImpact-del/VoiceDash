using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

/// <summary>Clicking links, buttons and videos on web pages.</summary>
public class ClickPageTests
{
    private static readonly CommandParser Parser = new("dwayne");
    private static VoiceCommand One(string text) => Assert.Single(Parser.ParseAll(text));

    [Theory]
    [InlineData("Dwayne, click Sign in.", "sign in", null, null)]
    [InlineData("click on Read more", "read more", null, null)]
    [InlineData("can you click on the contact us link for me", "contact us", "link", null)]
    [InlineData("press the Subscribe button", "subscribe", "button", null)]
    [InlineData("click the link that says Contact us", "contact us", "link", null)]
    [InlineData("press the button called Next", "next", "button", null)]
    [InlineData("click the first video", null, "video", "1")]
    [InlineData("play the second video", null, "video", "2")]
    [InlineData("open the third link", null, "link", "3")]
    [InlineData("open the first result", null, "link", "1")]
    [InlineData("click the last one", null, null, "last")]
    [InlineData("click the second read more", "read more", null, "2")]
    [InlineData("click the video about black holes", "black holes", "video", null)]
    [InlineData("click sign in on this page", "sign in", null, null)]
    [InlineData("click sign in with Google", "sign in with google", null, null)]
    [InlineData("click video settings", "video settings", null, null)]
    [InlineData("click stuff on screen", null, null, null)]
    [InlineData("click", null, null, null)]
    [InlineData("click shop now", "shop now", null, null)]
    [InlineData("click the sign in button now", "sign in", "button", null)]
    public void Phrases(string text, string? name, string? kind, string? position) =>
        Assert.Equal(new VoiceCommand(CommandKind.ClickPage, name, Text: kind, Detail: position), One(text));

    [Fact]
    public void In_a_browser() => Assert.Equal(new VoiceCommand(CommandKind.ClickPage, "sign in", Browser: "Edge"), One("click sign in in Edge"));

    [Fact]
    public void After_opening_a_page() =>
        Assert.Equal([new(CommandKind.OpenWebsite, "youtube"), new(CommandKind.ClickPage, Text: "video", Detail: "1")], Parser.ParseAll("Dwayne, go to YouTube and click the first video"));

    [Theory]
    [InlineData("Dwayne, is there a way for you to click stuff on screen for me on webpages?", "click the first link")]
    [InlineData("do you support clicking links", "click the first link")]
    [InlineData("are you able to click sign in", "click sign in")]
    public void Asking_whether_it_can(string text, string howToSay)
    {
        var c = One(text);
        Assert.Equal((CommandKind.FeatureCheck, howToSay), (c.Kind, c.Text));
    }

    [Theory]
    [InlineData("press enter", CommandKind.PressKey)]
    [InlineData("press the enter button", CommandKind.PressKey)]
    [InlineData("tap escape", CommandKind.PressKey)]
    [InlineData("choose option 2", CommandKind.CodeWindow)]
    [InlineData("open notepad", CommandKind.Launch)]
    [InlineData("play the next video", CommandKind.Media)]
    [InlineData("play the last video", CommandKind.Media)]
    [InlineData("pause the video", CommandKind.Media)]
    [InlineData("go to the second tab", CommandKind.SwitchTab)]
    [InlineData("open my videos", CommandKind.OpenFolder)]
    [InlineData("type click here", CommandKind.TypeText)]
    public void Other_commands_stay_the_same(string text, CommandKind kind) => Assert.Equal(kind, One(text).Kind);

    // ---------- finding it ----------

    private static PageItem Link(string name, string address = "", bool onScreen = true) => new(name, PageItemKind.Link, address, onScreen);
    private static PageItem Button(string name, bool onScreen = true) => new(name, PageItemKind.Button, OnScreen: onScreen);
    private static string? Find(string said, params PageItem[] items) => PageClicker.Find(items, One(said)).Item?.Name;
    private static string Problem(string said, params PageItem[] items)
    {
        var (item, problem) = PageClicker.Find(items, One(said));
        Assert.Null(item);
        return problem;
    }

    [Fact]
    public void The_closest_name_wins()
    {
        Assert.Equal("Search", Find("click search", Button("Search with your voice"), Button("Search")));
        Assert.Equal("Login", Find("click log in", Link("Login help", "https://a.test/h"), Link("Login", "https://a.test/l")));
        Assert.Equal("Play (k)", Find("click play", Link("Watch us play", "https://a.test/p"), Button("Play (k)")));
        Assert.Equal("Contact our team", Find("click the contact team link", Link("Contact our team"), Button("Team")));
        Assert.Equal("Subscribe", Find("press the subscribe button", Link("Subscribe"))); // a link that looks like a button
        Assert.Equal("Last week", Find("click last week", Button("Week"), Button("Last week")));
        Assert.Equal("Shop now", Find("click shop now", Link("Shop"), Link("Shop now")));
        Assert.Equal("Sign in", Find("click sign in now", Button("Sign in")));
        Assert.Contains("don't see “pay”", Problem("click pay", Button("Payments"))); // whole words only
    }

    [Fact]
    public void Doesnt_guess_between_several()
    {
        PageItem[] page = [Link("Read more", "https://a.test/1"), Link("Read more", "https://a.test/2"), Link("Read more", "https://a.test/2")];
        Assert.Contains("I see 2 of those", Problem("click read more", page));
        Assert.Equal("https://a.test/2", PageClicker.Find(page, One("click the second read more")).Item!.Address);
        Assert.Contains("only see 2", Problem("click the third read more", page));
        Assert.Contains("“Blue shirt”, “Blue shoes”", Problem("click blue", Link("Blue shirt", "https://a.test/1"), Link("Blue shoes", "https://a.test/2")));
    }

    [Fact]
    public void What_is_on_screen_comes_first()
    {
        PageItem[] page = [Link("Top", "https://a.test/0", onScreen: false), Link("Here", "https://a.test/1"), Link("There", "https://a.test/2"), Link("Bottom", "https://a.test/3", onScreen: false)];
        Assert.Equal("Here", Find("click the first link", page));
        Assert.Equal("There", Find("click the last link", page));
        Assert.Equal("Bottom", Find("click bottom", page)); // further down works too
    }

    [Fact]
    public void Videos_go_by_their_address()
    {
        PageItem[] page = [Link("YouTube Home", "https://www.youtube.com/"), Link("12 minutes, 5 seconds", "https://www.youtube.com/watch?v=a"), Link("Cats", "https://www.youtube.com/watch?v=a"),
            Link("Black holes explained", "https://www.youtube.com/watch?v=b"), Link("Black holes", "https://a.test/article")];
        Assert.Equal("Cats", Find("click the first video", page));
        Assert.Equal("Black holes explained", Find("play the second video", page));
        Assert.Equal("Black holes explained", Find("click the video about black holes", page));
        Assert.Equal("Storm", Find("click the first video", Link("News", "https://www.bbc.co.uk/news"), Link("Storm", "https://www.bbc.co.uk/news/videos/c1")));
        Assert.Equal("Play", Find("click the video", Button("Mute"), Button("Play")));
        Assert.Contains("don't see a video", Problem("click the first video", Link("News", "https://a.test/news")));
    }

    // ---------- doing it ----------

    private sealed class Page : IPageTarget
    {
        public WindowInfo Window = new(5, "msedge", "Chrome_WidgetWin_1", "Shop");
        public Uri? Address = new("https://shop.test/cart");
        public List<PageItem> Items = [Button("Buy now"), Link("Help", "https://shop.test/help")];
        public List<string> Clicked = [];
        public Action? Reading;
        public PageView? Read(string? browser) { Reading?.Invoke(); return browser == "Firefox" ? null : new(Window, "Edge", Address, [.. Items]); }
        public bool Click(Permit permit, PageView page, PageItem item)
        {
            permit.Check(PolicyAction.ClickPage, permit.By.Rules, page.Window, item.IsTitle ? "" : item.Name);
            Clicked.Add(item.Name);
            return true;
        }
    }

    private static Func<ApprovedStep?, StepResult> Prepare(Page page, string said, CommandSource source = CommandSource.Voice, PolicyRules? rules = null, CancellationToken stop = default) =>
        new PageClicker(page).Prepare(One(said), Asking.By(source, rules, stop: stop));

    [Fact]
    public void Stop_counts_until_the_click()
    {
        using var stop = new CancellationTokenSource();
        var page = new Page { Reading = stop.Cancel };
        var click = Prepare(page, "click help", stop: stop.Token);
        Assert.Contains("you pressed Stop", Assert.Throws<InputRefusedException>(() => click(null)).Message);
        Assert.Empty(page.Clicked);
    }

    [Fact]
    public void An_ordinary_link_is_clicked_right_away()
    {
        var page = new Page();
        Assert.Equal((StepStatus.Done, "Clicked “Help”."), Prepare(page, "click help")(null) is var r ? (r.Status, r.Message) : default);
        Assert.Equal(["Help"], page.Clicked);
    }

    [Fact]
    public void A_risky_button_needs_a_click_whatever_was_said()
    {
        var page = new Page();
        var step = Prepare(page, "click the first button"); // the words don't say what it is
        var ask = step(null);
        Assert.Equal((StepStatus.NeedsClick, PolicyAction.ClickPage), (ask.Status, ask.Action));
        Assert.Contains("“Buy now” on shop.test", ask.Message);
        Assert.Empty(page.Clicked);
        Assert.Equal(StepStatus.Done, step(Asking.Clicked(ask)).Status);
        Assert.Equal(["Buy now"], page.Clicked);

        Assert.Equal(StepStatus.Done, Prepare(page, "click buy now", CommandSource.Typed)(null).Status); // typing is a physical act already
    }

    [Fact]
    public void An_approval_is_only_for_what_was_asked()
    {
        foreach (var change in new Action<Page>[] { p => p.Items[0] = Button("Delete everything"), p => p.Address = new("https://other.test/"), p => p.Items.Clear(), p => p.Window = p.Window with { Handle = 6 } })
        {
            var page = new Page();
            var step = Prepare(page, "click the first button");
            var ask = step(null);
            change(page);
            Assert.Equal(StepStatus.Refused, step(Asking.Clicked(ask)).Status);
            Assert.Empty(page.Clicked);
        }
        var fresh = new Page();
        Assert.Equal(StepStatus.Refused, Prepare(fresh, "click buy now")(new(fresh.Window, Asking.Clicked(PolicyAction.ClickPage))).Status); // approved without having been asked
    }

    [Theory]
    [InlineData(CommandSource.Claude)]
    [InlineData(CommandSource.LocalModel)]
    [InlineData(CommandSource.Skill)]
    public void Models_and_skills_cant_click(CommandSource source)
    {
        var page = new Page();
        Assert.Equal(StepStatus.Refused, Prepare(page, "click help", source)(null).Status);
        Assert.Empty(page.Clicked);
        Assert.DoesNotContain(ToolRegistry.All, t => t.Name.Contains("click"));
    }

    [Fact]
    public void Off_in_the_restricted_profile()
    {
        var page = new Page();
        var rules = PolicyRules.From(new UserChoices { Profile = PolicyProfile.Restricted });
        Assert.Equal(StepStatus.Refused, Prepare(page, "click help", rules: rules)(null).Status);
        Assert.Equal(StepStatus.Refused, Prepare(page, "click help", CommandSource.Typed, rules)(null).Status);
        Assert.Empty(page.Clicked);
    }

    [Fact]
    public void Says_why_it_cant()
    {
        Assert.Contains("What should I click", Prepare(new Page(), "click stuff")(null).Message);
        Assert.Contains("don't see Firefox", Prepare(new Page(), "click help in Firefox")(null).Message);
        Assert.Contains("only click on websites", Prepare(new Page { Address = null }, "click help")(null).Message);
    }

    [Theory]
    [InlineData("Place your order", true)]
    [InlineData("Checkout", true)]
    [InlineData("Send", true)]
    [InlineData("POST", true)]
    [InlineData("Submit", true)]
    [InlineData("deleteAccount", true)]
    [InlineData("Cancel subscription", true)]
    [InlineData("Download for Windows", true)]
    [InlineData("Allow", true)]
    [InlineData("Accept invitation", true)]
    [InlineData("Accept all cookies", false)]
    [InlineData("Cancel", false)]
    [InlineData("Sign in", false)]
    [InlineData("Subscribe", false)]
    [InlineData("Next", false)]
    [InlineData("Postcards", false)]
    public void Risky_names(string name, bool risky) => Assert.Equal(risky, ActionPolicy.IsRiskyButton(name));

    [Fact]
    public void Titles_arent_buttons()
    {
        var page = new Page { Items = [Link("How to delete a file", "https://www.youtube.com/watch?v=a"), Link("Why people buy more houses in the spring", "https://news.test/1"), Link("Delete", "https://news.test/2")] };
        Assert.Equal(StepStatus.Done, Prepare(page, "click the first video")(null).Status);
        Assert.Equal(StepStatus.Done, Prepare(page, "click why people buy")(null).Status);
        Assert.Equal(StepStatus.NeedsClick, Prepare(page, "click the last link")(null).Status);
    }
}
