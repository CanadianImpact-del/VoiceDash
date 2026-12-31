using VoiceDash.Core;

namespace VoiceDash.App.Tests;

public class ClickPageAppTests
{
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
