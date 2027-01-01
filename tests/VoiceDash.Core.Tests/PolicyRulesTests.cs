using System.Xml.Linq;
using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class PolicyRulesTests
{
    private sealed class Fake : Dictionary<string, object?>, IPolicySource
    {
        public object? Value(string name) => TryGetValue(name, out var v) ? v is Exception ex ? throw ex : v : null;
        public IReadOnlyList<object?>? List(string name) => TryGetValue(name, out var v) ? v is Exception ex ? throw ex : ((object?[])v!).ToList() : null;
    }

    private static readonly UserChoices Everything = new()
    {
        ClaudeEnabled = true,
        WakeWord = true,
        LocalModel = true,
        PrivatePages = true,
        LogHeardWords = true,
        HistoryDays = 365,
        ApprovedApps = [@"C:\mine.exe"],
        ApprovedSites = ["mine.test"],
        BlockedSites = ["user-blocked.test"],
    };

    private static PolicyDecision Decide(PolicyRules rules, PolicyAction action, CommandSource source = CommandSource.Voice, string? app = null, string? site = null, string? text = null) =>
        ActionPolicy.Decide(new PolicyRequest(action, Asking.By(source, rules), new WindowInfo(1, "notepad", "Notepad", "x"), new FieldInfo(FieldKind.Text), text, "tab",
            App: app, Site: site is null ? null : new Uri(site))).Decision;

    [Fact]
    public void Without_a_policy_the_user_decides()
    {
        var rules = PolicyRules.From(Everything, new Fake());
        Assert.Equal(PolicyProfile.Developer, rules.Profile);
        Assert.True(rules.Claude && rules.WakeWord && rules.LocalModel && rules.PrivatePages && rules.LogHeardWords && rules.PythonVoice && rules.Pages);
        Assert.False(rules.AnyManaged || rules.ApproveWithHello || rules.ClaudeOnlyByApiKey);
        Assert.Equal(365, rules.HistoryDays);
        Assert.Equal(PolicyDecision.Allow, Decide(rules, PolicyAction.Launch, app: "anything.exe"));
        Assert.Equal(PolicyDecision.Allow, Decide(rules, PolicyAction.OpenWebsite, site: "https://any.test"));
    }

    [Fact]
    public void Policy_beats_the_user()
    {
        var rules = PolicyRules.From(Everything, new Fake
        {
            ["Profile"] = "Restricted",
            ["AllowClaude"] = 0,
            ["AllowWakeWord"] = 0,
            ["AllowLocalModel"] = 0,
            ["AllowPrivatePages"] = 0,
            ["AllowLogHeardWords"] = 0,
            ["RequireWindowsHello"] = 1,
            ["HistoryDays"] = 7,
            ["ApprovedApps"] = new object[] { @"C:\theirs.exe" },
            ["ApprovedSites"] = new object[] { "theirs.test" },
            ["BlockedSites"] = new object[] { "org-blocked.test" },
        });
        Assert.Equal(PolicyProfile.Restricted, rules.Profile);
        Assert.False(rules.Claude || rules.WakeWord || rules.LocalModel || rules.PrivatePages || rules.LogHeardWords || rules.PythonVoice);
        Assert.True(rules.ApproveWithHello && rules.HelloRequired);
        Assert.Equal(7, rules.HistoryDays);
        Assert.Equal([@"C:\theirs.exe"], rules.ApprovedApps);
        Assert.Equal(["theirs.test"], rules.ApprovedSites);
        Assert.Equal(["user-blocked.test", "org-blocked.test"], rules.BlockedSites); // blocks add up
        Assert.True(rules.Managed("Profile") && rules.Managed("ApprovedApps") && !rules.Managed("ApprovedCommands"));
    }

    [Fact]
    public void Allowing_doesnt_turn_it_on()
    {
        var off = new UserChoices { ClaudeEnabled = false, WakeWord = false };
        var rules = PolicyRules.From(off, new Fake { ["AllowClaude"] = 1, ["AllowWakeWord"] = 1, ["AllowLocalModel"] = 1, ["AllowPrivatePages"] = 1, ["AllowLogHeardWords"] = 1, ["RequireWindowsHello"] = 0 });
        Assert.False(rules.Claude || rules.WakeWord || rules.LocalModel || rules.PrivatePages || rules.LogHeardWords || rules.ApproveWithHello);
        Assert.True(rules.MayClaude && rules.MayWakeWord);
    }

    [Fact]
    public void Nonsense_counts_as_the_stricter_choice() => Each<object?>(["yes", 2, -1, "", 1L, new byte[] { 1 }, new UnauthorizedAccessException()], value =>
    {
        var fake = new Fake();
        foreach (var name in PolicyRules.Values) fake[name] = value;
        var rules = PolicyRules.From(Everything, fake);
        Assert.Equal(PolicyProfile.Restricted, rules.Profile);
        Assert.False(rules.Claude || rules.WakeWord || rules.LocalModel || rules.PrivatePages || rules.LogHeardWords);
        Assert.True(rules.ApproveWithHello);
        Assert.InRange(rules.HistoryDays, 1, 90);
        Assert.All(PolicyRules.Values, n => Assert.True(rules.Managed(n)));
    });

    [Fact]
    public void Lists_that_cant_be_read_allow_nothing()
    {
        var fake = new Fake { ["Profile"] = "restricted" };
        foreach (var name in PolicyRules.Lists) fake[name] = new System.Security.SecurityException();
        var rules = PolicyRules.From(Everything, fake);
        Assert.Empty(rules.ApprovedApps);
        Assert.Empty(rules.ApprovedSites);
        Assert.Empty(rules.Commands);
        Assert.False(rules.Pages);
        Assert.Equal(PolicyDecision.Block, Decide(rules, PolicyAction.Launch, app: @"C:\mine.exe"));

        var odd = PolicyRules.From(Everything, new Fake
        {
            ["Profile"] = "Restricted",
            ["ApprovedApps"] = new object?[] { 5, " ", @"""C:\ok.exe""" },
            ["ApprovedSites"] = new object?[] { "not a site", "ok.test" },
            ["ApprovedCommands"] = new object?[] { "launch", "TypeText", "UpdateSelf", "3", "Nonsense", null },
            ["BlockedSites"] = new object?[] { "fine.test", "not a site" },
        });
        Assert.Equal([@"C:\ok.exe"], odd.ApprovedApps);
        Assert.Equal(["ok.test"], odd.ApprovedSites);
        Assert.Equal([PolicyAction.Launch], odd.Commands);
        Assert.False(odd.Pages);
        // An unreadable block list stops page reading in the Developer profile too.
        var developer = PolicyRules.From(Everything, new Fake { ["BlockedSites"] = new object?[] { "not a site" } });
        Assert.Equal(PolicyDecision.Block, Decide(developer, PolicyAction.ReadPage));
    }

    [Fact]
    public void Restricted_blocks_through_the_action_policy() => Each(
    [
        CommandSource.Voice, CommandSource.Typed, CommandSource.Claude, CommandSource.LocalModel
    ], source =>
    {
        var rules = PolicyRules.From(Everything with { Profile = PolicyProfile.Restricted });
        foreach (var action in Enum.GetValues<PolicyAction>())
        {
            bool allowed = action == PolicyAction.Inform || (PolicyRules.RestrictedCommands.Contains(action) && action != PolicyAction.AskClaude);
            Assert.Equal(allowed, Decide(rules, action, source) != PolicyDecision.Block);
        }
        Assert.Equal(PolicyDecision.Allow, Decide(rules, PolicyAction.Launch, source, app: @"c:\MINE.exe"));
        Assert.Equal(PolicyDecision.Block, Decide(rules, PolicyAction.Launch, source, app: @"C:\mine.exe --run evil"));
        Assert.Equal(PolicyDecision.Block, Decide(rules, PolicyAction.Launch, source, app: @"D:\mine.exe"));
        Assert.Equal(PolicyDecision.AskByVoice, Decide(rules, PolicyAction.CloseApp, source, app: @"C:\mine.exe"));
        Assert.Equal(PolicyDecision.Block, Decide(rules, PolicyAction.CloseApp, source, app: @"C:\other.exe"));
        Assert.Equal(PolicyDecision.Allow, Decide(rules, PolicyAction.OpenWebsite, source, site: "https://www.mine.test/a?b"));
        Assert.Equal(PolicyDecision.Block, Decide(rules, PolicyAction.OpenWebsite, source, site: "https://mine.test.evil.test/"));
        Assert.Equal(PolicyDecision.Block, Decide(rules, PolicyAction.BrowserControl, source, text: "find this"));
        Assert.Equal(PolicyDecision.Allow, Decide(rules, PolicyAction.BrowserControl, source));
    });

    [Fact]
    public void A_search_that_jumps_to_an_unknown_site_isnt_approved()
    {
        var rules = PolicyRules.From(new UserChoices { Profile = PolicyProfile.Restricted, ApprovedSites = ["duckduckgo.com"] });
        Assert.Equal(PolicyDecision.Allow, Decide(rules, PolicyAction.OpenWebsite, site: "https://duckduckgo.com/?q=cats"));
        Assert.Equal(PolicyDecision.Block, Decide(rules, PolicyAction.OpenWebsite, site: "https://duckduckgo.com/?q=" + Uri.EscapeDataString("\\my bank")));
        Assert.Equal(PolicyDecision.Block, Decide(rules, PolicyAction.OpenWebsite, site: "https://duckduckgo.com/?q=\\my%20bank"));
    }

    [Fact]
    public void Claude_in_the_restricted_profile_needs_the_policy_and_an_api_key()
    {
        var user = Everything with { Profile = PolicyProfile.Restricted };
        Assert.Equal(PolicyDecision.Block, Decide(PolicyRules.From(user), PolicyAction.AskClaude));
        var rules = PolicyRules.From(user, new Fake { ["AllowClaude"] = 1 });
        Assert.Equal(PolicyDecision.Allow, Decide(rules, PolicyAction.AskClaude));
        Assert.True(rules.ClaudeOnlyByApiKey);
        Assert.Equal(PolicyDecision.Block, Decide(rules, PolicyAction.ReadPage)); // never page contents
        // Only the approved commands, also for what's left.
        var few = PolicyRules.From(user, new Fake { ["ApprovedCommands"] = new object[] { "Media" }, ["AllowClaude"] = 1 });
        Assert.Equal(PolicyDecision.Block, Decide(few, PolicyAction.AskClaude));
        Assert.Equal(PolicyDecision.Allow, Decide(few, PolicyAction.Media));
        Assert.Equal(PolicyDecision.Allow, Decide(few, PolicyAction.Inform));
    }

    /// <summary>It sends the name of a city. A private owner has no list to put it on, an organization does.</summary>
    [Fact]
    public void In_the_restricted_profile_the_organization_decides_about_the_owners_question_for_the_weather()
    {
        var user = Everything with { Profile = PolicyProfile.Restricted };
        PolicyRules Listed(string command) => PolicyRules.From(user, new Fake { ["ApprovedCommands"] = new object[] { command } });
        PolicyDecision Ask(PolicyRules rules) => ActionPolicy.Decide(ActionPolicy.RequestFor(new VoiceCommand(CommandKind.Weather, "Ottawa"), Asking.By(CommandSource.Voice, rules))).Decision;
        Assert.Equal([PolicyDecision.Allow, PolicyDecision.Allow, PolicyDecision.Block], [Ask(PolicyRules.From(user)), Ask(Listed("ReadWeather")), Ask(Listed("Media"))]);
    }

    [Fact]
    public void The_template_files_match_the_code()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "VoiceDash.sln"))) dir = dir.Parent;
        var admx = XDocument.Load(Path.Combine(dir.FullName, "policy", "VoiceDash.admx"));
        var adml = XDocument.Load(Path.Combine(dir.FullName, "policy", "en-US", "VoiceDash.adml"));
        const string key = @"Software\Policies\VoiceDash";

        Assert.All(admx.Descendants().Where(e => e.Name.LocalName == "policy"), p => Assert.Equal((key, "Machine"), (p.Attribute("key")!.Value, p.Attribute("class")!.Value)));
        Assert.Equal(PolicyRules.Values.Order(), admx.Descendants().Attributes("valueName").Select(a => a.Value).Order());
        Assert.Equal(PolicyRules.Lists.Select(l => key + "\\" + l).Order(), admx.Descendants().Where(e => e.Name.LocalName == "list").Select(e => e.Attribute("key")!.Value).Order());

        // Every text the template refers to is there, and nothing else.
        var used = System.Text.RegularExpressions.Regex.Matches(admx.ToString(), @"\$\((string|presentation)\.(\w+)\)").Select(m => m.Groups[1].Value + "." + m.Groups[2].Value).Distinct().Order();
        var there = adml.Descendants().Where(e => e.Name.LocalName is "string" or "presentation").Select(e => e.Name.LocalName + "." + e.Attribute("id")!.Value).Order();
        Assert.Equal(there, used);
    }
}
