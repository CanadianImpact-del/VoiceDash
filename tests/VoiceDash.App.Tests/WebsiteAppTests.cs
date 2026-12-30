using VoiceDash.App.Features;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Tests;

public class WebsiteAppTests
{
    private const string Page = "<!DOCTYPE html><html><head><title>Rosa's Bakery</title></head><body>[your phone number]</body></html>";
    private static string File => Path.Combine(OwnersFolders.Websites.Path, "rosa-s-bakery", "index.html");

    private static void Run(Func<Rig, Task> test) => Rig.Run(test, _ => { if (Directory.Exists(OwnersFolders.Websites.Path)) Directory.Delete(OwnersFolders.Websites.Path, true); });

    [Fact]
    public void A_website_is_made_saved_and_opened() => Run(async rig =>
    {
        rig.Code.SkillReplies.Enqueue("Sure!"); // not a page: it's asked once more
        rig.Code.SkillReplies.Enqueue(Page);
        await rig.Say("Dwayne, create a website for Rosa's bakery");
        await rig.Until(() => rig.Last.StartsWith("Your website “Rosa's Bakery” is ready."), "the website");
        Assert.Contains("Content-Security-Policy", System.IO.File.ReadAllText(File));
        Assert.Contains("page " + File, rig.Desktop.Did);
        Assert.Contains(rig.Code.SkillHeard, t => t.Contains("create a website for Rosa"));
        Assert.Contains("a website, with Claude", rig.Center.LastHandled);
        Assert.Equal("Nothing is running", rig.Center.RunningNow);
    });

    [Fact]
    public void Without_a_subject_it_asks_and_makes_nothing() => Run(async rig =>
    {
        await rig.Say("Dwayne, create a website");
        Assert.StartsWith("What should it be about?", rig.Last);
        Assert.Empty(rig.Code.SkillHeard);
    });

    [Fact]
    public void Two_wrong_replies_save_nothing() => Run(async rig =>
    {
        rig.Code.SkillReplies.Enqueue("No.");
        rig.Code.SkillReplies.Enqueue("<!DOCTYPE html><html><head>");
        await rig.Say("Dwayne, make a website about tea");
        await rig.Until(() => rig.Last.Contains("didn't come out right"), "the problem");
        Assert.False(Directory.Exists(OwnersFolders.Websites.Path));
        Assert.Empty(rig.Desktop.Did);
    });

    [Fact]
    public void Stop_ends_it_and_questions_work_meanwhile() => Run(async rig =>
    {
        await rig.Say("Dwayne, make a website about tea"); // no reply comes
        Assert.Equal("Making a website, with Claude", rig.Center.RunningNow);
        await rig.Say("Dwayne, why is the sky blue?");
        await rig.Until(() => rig.Last == "Sure.", "the answer");
        await rig.Say("Dwayne, make a website about coffee");
        Assert.StartsWith("I'm still making the last website.", rig.Last);
        await rig.Say("Dwayne, stop");
        Assert.Equal("Okay, I stopped making the website.", rig.Last);
        await rig.Until(() => rig.Center.RunningNow == "Nothing is running", "the end");
        Assert.False(Directory.Exists(OwnersFolders.Websites.Path));
    });

    [Fact]
    public void What_was_talked_about_is_made_after_a_click() => Run(async rig =>
    {
        rig.Code.Actions.Add(new ActionTag("offer_website", "A coffee importer that roasts here. " + new string('x', 300)));
        await rig.Say("Dwayne, now make me a sample, build me a sample");
        await rig.Until(() => rig.Card is not null, "the question");
        Assert.Contains("A coffee importer that roasts here.", rig.Card!.Text);
        Assert.Empty(rig.Code.SkillHeard); // nothing before the click
        rig.Code.SkillReplies.Enqueue(Page);
        await rig.Click(approve: true);
        await rig.Until(() => rig.Last.StartsWith("Your website"), "the website");
        Assert.Contains(rig.Code.SkillHeard, t => t.Contains("A coffee importer"));
    });

    [Fact]
    public void Yes_answers_Claudes_question_once() => Run(async rig =>
    {
        rig.Code.Reply = "Would you like me to suggest wording?";
        await rig.Say("Dwayne, why do people like coffee?");
        await rig.Until(() => rig.Last.EndsWith("wording?"), "the question");
        rig.Code.Reply = "Fresh coffee, roasted here.";
        await rig.Say("Dwayne, yes please.");
        await rig.Until(() => rig.Last == "Fresh coffee, roasted here.", "the wording");
        Assert.StartsWith("yes please", rig.Code.Asked[^1].Question, StringComparison.OrdinalIgnoreCase);
        await rig.Say("Dwayne, yes please.");
        Assert.Equal("There's nothing waiting for a yes or no.", rig.Last);
    });

    [Fact]
    public void Planning_starts_only_after_a_click() => Run(async rig =>
    {
        await rig.Say("Dwayne, plan a website for my bakery");
        await rig.Until(() => rig.Card is not null, "the question");
        Assert.Contains("“plan a website for my bakery”", rig.Card!.Text, StringComparison.OrdinalIgnoreCase);
        await rig.Click(approve: false);
        await rig.Idle(200);
        Assert.Empty(rig.Features.Did);
        await rig.Say("Dwayne, plan a website for my bakery");
        await rig.Until(() => rig.Card is not null, "the question again");
        await rig.Click(approve: true);
        await rig.Until(() => rig.Last == "Claude Code is opening.", "Claude Code");
        Assert.StartsWith("plan my bakery: ", Assert.Single(rig.Features.Did));
        Assert.Contains("with Claude Code", rig.Center.LastHandled);
    });

    [Fact]
    public void Planning_waits_for_an_earlier_window() => Run(async rig =>
    {
        rig.Features.BuildWindow = new Desktop.AppWindow(1, "VoiceDash build", "WindowsTerminal", "");
        await rig.Say("Dwayne, plan a website for my bakery");
        Assert.StartsWith("Claude Code is still open", rig.Last);
        Assert.Null(rig.Card);
    });

    [Fact]
    public async Task The_folder_gets_the_template_and_goes_on_without_the_helper()
    {
        var root = Directory.CreateTempSubdirectory("voicedash-tests").FullName;
        try
        {
            Assert.False(await WebsitePlanner.GetHelperAsync((_, _, _, _) => throw new System.Net.Http.HttpRequestException("offline"), CancellationToken.None));
            var folder = WebsitePlanner.Fill("plan a website for my bakery", "my bakery", root, helper: false);
            Assert.Equal(Path.Combine(root, "my-bakery"), folder);
            Assert.Equal(["DESIGN.md", "REQUEST.md"], Directory.GetFiles(folder).Select(Path.GetFileName).Order());
            Assert.Equal(Path.Combine(root, "my-bakery-2"), WebsitePlanner.Fill("again", "my bakery", root, helper: false));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void A_secret_isnt_sent() => Run(async rig =>
    {
        await rig.Say("Dwayne, make a website about my key sk-ant-" + "api03-abcdefghijklmnopqrstuvwxyz0123456789");
        Assert.Empty(rig.Code.SkillHeard);
        Assert.False(Directory.Exists(OwnersFolders.Websites.Path));
    });
}
