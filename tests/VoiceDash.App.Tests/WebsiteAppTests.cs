using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Tests;

public class WebsiteAppTests
{
    private const string Page = "<!DOCTYPE html><html><head><title>Rosa's Bakery</title></head><body>[your phone number]</body></html>";
    private static string File => Path.Combine(CommandCenter.WebsitesFolder, "rosa-s-bakery", "index.html");

    private static void Run(Func<Rig, Task> test) => Rig.Run(test, _ => { if (Directory.Exists(CommandCenter.WebsitesFolder)) Directory.Delete(CommandCenter.WebsitesFolder, true); });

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
        Assert.False(Directory.Exists(CommandCenter.WebsitesFolder));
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
        Assert.False(Directory.Exists(CommandCenter.WebsitesFolder));
    });

    [Fact]
    public void A_secret_isnt_sent() => Run(async rig =>
    {
        await rig.Say("Dwayne, make a website about my key sk-ant-" + "api03-abcdefghijklmnopqrstuvwxyz0123456789");
        Assert.Empty(rig.Code.SkillHeard);
        Assert.False(Directory.Exists(CommandCenter.WebsitesFolder));
    });
}
