using VoiceDash.Core;

namespace VoiceDash.App.Tests;

public class ClickPageAppTests
{
    [Fact]
    public void Clicks_what_was_asked_for() => Rig.Run(async rig =>
    {
        rig.Desktop.Items.Add(new PageItem("Sign in", PageItemKind.Link, "https://shop.test/in"));
        await rig.Say("Dwayne, click sign in");
        await rig.Until(() => rig.Actions.Any(), "the click");
        Assert.Equal(["click Sign in"], rig.Actions);
        Assert.Contains("Clicked “Sign in”", rig.Last);
        await rig.Later(TimeSpan.FromSeconds(3)); // the page that the click may have opened is there by now
        await rig.Say("Dwayne, click goodbye");
        Assert.Contains("don't see “goodbye”", rig.Last);
        Assert.Single(rig.Actions);
    });

    [Fact]
    public void A_risky_button_waits_for_the_card() => Rig.Run(async rig =>
    {
        rig.Desktop.Items.Add(new PageItem("Buy now", PageItemKind.Button));
        await rig.Say("Dwayne, click buy now");
        await rig.Until(() => rig.Card is not null, "the card");
        Assert.Contains("“Buy now” on shop.test", rig.Card!.Text);
        await rig.Say("Dwayne, yes");
        Assert.Empty(rig.Actions);
        await rig.Click(approve: true);
        await rig.Until(() => rig.Actions.Any(), "the click");
        Assert.Equal(["click Buy now"], rig.Actions);
    });
}
