namespace VoiceDash.Core.Tests;

/// <summary>There's a permit exactly when the rules allow something. It's good once, and worth nothing for anything else, later, or after Stop.</summary>
public class PermitTests
{
    private static readonly PolicyRules OnlySome = PolicyRules.From(new UserChoices { Profile = PolicyProfile.Restricted, ApprovedApps = [@"C:\paint.exe"], ApprovedSites = ["ok.test"] });
    private static readonly WindowInfo Terminal = new(3, "cmd", "ConsoleWindowClass", "Command Prompt"), Chrome = new(4, "chrome", "Chrome_WidgetWin_1", "Shop - Google Chrome");

    private static Permit Given(PolicyAction action, Asker? by = null) => Ruling.On(Asking.For(action, by ?? Asking.By(CommandSource.Voice))).Permit;

    private static string Refused(Action act) => Assert.Throws<InputRefusedException>(act).Message;

    /// <summary>Everybody who can ask, in every situation, for every kind of action.</summary>
    [Fact]
    public void There_is_a_permit_exactly_when_the_rules_allow_it()
    {
        var seen = new HashSet<PolicyDecision>();
        foreach (var request in from action in Enum.GetValues<PolicyAction>()
                                from source in Enum.GetValues<CommandSource>()
                                from rules in new[] { Asking.Developer, Asking.Restricted }
                                from situation in Enumerable.Range(0, 8)
                                select Asking.For(action, Asking.By(source, rules, followUp: (situation & 1) != 0, unattended: (situation & 2) != 0, untrusted: (situation & 4) != 0)))
        {
            var decision = ActionPolicy.Decide(request).Decision;
            seen.Add(decision);
            void Expect(PolicyDecision most, Approval? yes) => Assert.True(decision <= most == Ruling.On(request, yes).Given is not null, $"{decision}, with {(yes is null ? "no yes" : $"a yes for up to {most}")}: {request}");
            Expect(PolicyDecision.Allow, null);
            Expect(PolicyDecision.AskPhysically, Asking.Clicked(request.Action));
            Expect(request.Action == PolicyAction.CloseApp ? PolicyDecision.AskByVoice : PolicyDecision.Allow, Asking.SaidYes()); // words are only good for closing an app
        }
        Assert.Equal(Enum.GetValues<PolicyDecision>(), seen.Order());
    }

    [Fact]
    public void A_yes_is_good_once_and_only_for_what_was_asked()
    {
        var yes = Asking.Clicked(PolicyAction.StartWork);
        Assert.Null(Ruling.On(Asking.For(PolicyAction.UpdateSelf, Asking.By(CommandSource.Voice)), yes).Given);
        var work = Asking.For(PolicyAction.StartWork, Asking.By(CommandSource.Voice));
        Assert.NotNull(Ruling.On(work, yes).Given);
        Assert.Null(Ruling.On(work, yes).Given);
    }

    [Fact]
    public void Without_a_permit_the_reason_is_said()
    {
        var wantsAClick = Ruling.On(Asking.For(PolicyAction.StartWork, Asking.By(CommandSource.Voice)));
        Assert.False(wantsAClick.Refused);
        Assert.Contains("starts Claude Code", Refused(() => _ = wantsAClick.Permit));
        wantsAClick.With(Asking.Clicked(PolicyAction.StartWork)).Check(PolicyAction.StartWork, Asking.Developer);

        var blocked = Ruling.On(Asking.For(PolicyAction.StartWork, Asking.By(CommandSource.Voice, Asking.Restricted)));
        Assert.True(blocked.Refused);
        Assert.Contains("isn't approved on this PC", Refused(() => blocked.With(Asking.Clicked(PolicyAction.StartWork))));
    }

    [Fact]
    public void It_is_no_good_for_anything_else()
    {
        foreach (var other in Enum.GetValues<PolicyAction>().Except([PolicyAction.Media]))
            Assert.Contains("something else", Refused(() => Given(PolicyAction.Media).Check(other, Asking.Developer)));
        Assert.Equal([PolicyAction.TypeText, PolicyAction.CodeApprove, PolicyAction.CodeReview], Enum.GetValues<PolicyAction>()
            .Where(a => Ruling.On(Asking.For(a, Asking.By(CommandSource.Voice)), Asking.Clicked(a)).Given?.ForWords == true));
    }

    /// <summary>When something is asked for, it often isn't known yet which page, app or window it will be. And the rules may change meanwhile.</summary>
    [Fact]
    public void The_rules_are_asked_again_with_what_is_known_by_then()
    {
        var page = Given(PolicyAction.OpenWebsite);
        page.Again().Check(PolicyAction.OpenWebsite, Asking.Developer, site: new("https://evil.test/"));
        page.Again().Check(PolicyAction.OpenWebsite, OnlySome, site: new("https://ok.test/"));
        Assert.Contains("approved sites", Refused(() => page.Check(PolicyAction.OpenWebsite, OnlySome, site: new("https://evil.test/"))));

        var app = Given(PolicyAction.Launch);
        app.Again().Check(PolicyAction.Launch, OnlySome, app: @"C:\paint.exe");
        Assert.Contains("approved apps", Refused(() => app.Check(PolicyAction.Launch, OnlySome, app: @"C:\evil.exe")));

        var typing = Given(PolicyAction.TypeText);
        typing.Again().Check(PolicyAction.TypeText, Asking.Developer, Chrome, "tomatoes");
        Assert.Contains("terminals", Refused(() => typing.Check(PolicyAction.TypeText, Asking.Developer, Terminal, "tomatoes")));
        Assert.Contains("run code", Refused(() => typing.Check(PolicyAction.TypeText, Asking.Developer, Chrome, "javascript:alert(1)")));
        Assert.Contains("turned off", Refused(() => typing.Check(PolicyAction.TypeText, Asking.Restricted)));

        var tab = Ruling.On(new(PolicyAction.PressKey, Asking.By(CommandSource.Voice), Chrome, new FieldInfo(FieldKind.Unreadable), Key: "tab")).Permit;
        tab.Again().Check(PolicyAction.PressKey, Asking.Developer);
        Assert.Contains("delete something", Refused(() => tab.Check(PolicyAction.PressKey, Asking.Developer, key: "delete"))); // that would have needed a click
    }

    [Fact]
    public void What_comes_with_it_is_asked_about_too()
    {
        var page = Given(PolicyAction.Launch).Also(PolicyAction.OpenWebsite); // "open YouTube"
        page.Check(PolicyAction.OpenWebsite, Asking.Developer);
        Assert.Contains("something else", Refused(() => page.Check(PolicyAction.Launch, Asking.Developer)));

        var pause = Ruling.On(new(PolicyAction.Media, Asking.By(CommandSource.Voice, followUp: true), Harmless: true)).Permit;
        Assert.Contains("Say my name first", Refused(() => pause.Also(PolicyAction.Launch)));

        var find = Given(PolicyAction.BrowserControl, Asking.By(CommandSource.Claude));
        find.Also(PolicyAction.TypeText, Chrome, new FieldInfo(FieldKind.Text), "tomatoes");
        Assert.Contains("what kind of box", Refused(() => find.Also(PolicyAction.TypeText, Chrome, new FieldInfo(FieldKind.Unreadable), "tomatoes"))); // nobody clicked for that

        var job = Ruling.On(new(PolicyAction.StartWork, Asking.By(CommandSource.Claude)), Asking.Clicked(PolicyAction.StartWork)).Permit;
        job.Also(PolicyAction.MakeWebsite).Check(PolicyAction.MakeWebsite, Asking.Developer); // the click was for all of it
    }

    /// <summary>However it got there a second time: a retry, or a click that came twice.</summary>
    [Fact]
    public void It_is_good_once()
    {
        var permit = Given(PolicyAction.OpenWebsite);
        Assert.Contains("approved sites", Refused(() => permit.Check(PolicyAction.OpenWebsite, OnlySome, site: new("https://evil.test/")))); // nothing was done, so it still is
        int done = 0;
        Parallel.For(0, 50, _ =>
        {
            try { permit.Check(PolicyAction.OpenWebsite, Asking.Developer); Interlocked.Increment(ref done); }
            catch (InputRefusedException refused) { Assert.Contains("once", refused.Message); }
        });
        Assert.Equal(1, done);
        permit.Again().Check(PolicyAction.OpenWebsite, Asking.Developer);
    }

    [Fact]
    public void It_is_no_good_any_more_when_it_took_too_long()
    {
        var late = new Permit(Asking.For(PolicyAction.OpenWebsite, Asking.By(CommandSource.Voice)), PolicyDecision.Allow, until: DateTime.UtcNow.AddSeconds(-1));
        foreach (Action use in new Action[] { late.StillWanted, () => late.Check(PolicyAction.OpenWebsite, Asking.Developer), () => late.Also(PolicyAction.Launch), () => late.Again(), () => new InputGate().Send(late, () => { }) })
            Assert.Contains("took too long", Refused(use));

        // A part of something never lasts longer than the whole.
        var soon = new Permit(Asking.For(PolicyAction.Launch, Asking.By(CommandSource.Voice)), PolicyDecision.Allow, until: DateTime.UtcNow.AddMilliseconds(200));
        var (part, more) = (soon.Also(PolicyAction.AskClaude), soon.Again());
        Thread.Sleep(300);
        Assert.Contains("took too long", Refused(part.StillWanted));
        Assert.Contains("took too long", Refused(more.StillWanted));
        Assert.All(Enum.GetValues<PolicyAction>(), a => Assert.InRange(ActionPolicy.LastsFor(a), TimeSpan.FromMinutes(1), TimeSpan.FromHours(10)));
    }

    [Fact]
    public void Stop_ends_it()
    {
        using var stop = new CancellationTokenSource();
        var permit = Given(PolicyAction.Media, Asking.By(CommandSource.Voice, stop: stop.Token));
        int sent = 0;
        Action[] uses = [permit.StillWanted, () => permit.Check(PolicyAction.Media, Asking.Developer), () => permit.Also(PolicyAction.Launch), () => new InputGate().Send(permit, () => sent++)];
        foreach (var use in uses) use();
        stop.Cancel();
        foreach (var use in uses) Assert.Contains("you pressed Stop", Refused(use));
        Assert.Equal(1, sent);
    }
}
