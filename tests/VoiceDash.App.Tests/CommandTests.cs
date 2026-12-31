using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Tests;

public class CommandTests
{
    public static TheoryData<string, string> Commands => new()
    {
        { "open notepad", "launch Notepad" },
        { "open my downloads", "folder downloads" },
        { "search for cats", "open https://duckduckgo.com/?q=cats" },
        { "go to wikipedia.org", "https://wikipedia.org/" },
        { "new tab", "new tab" },
        { "close tab", "close tab" },
        { "next tab", "tab next" },
        { "scroll down", "scroll down" },
        { "pause spotify", "spotify pause" },
        { "search youtube for cats", "youtube.com/results?search_query=cats" },
        { "maximize", "size maximize" },
        { "type hello there", "type hello there" },
        { "press tab", "press tab" },
    };

    [Fact]
    public void Enter_outside_a_browser_needs_a_click() => Rig.Run(async rig =>
    {
        await rig.Say("Dwayne, press enter");
        Assert.NotNull(rig.Card);
        await rig.Say("Dwayne, yes"); // nothing said can approve it
        await rig.Say("yes");
        Assert.Empty(rig.Actions);
        await rig.Click(approve: true);
        Assert.Equal(["press enter"], rig.Actions);

        await rig.Say("Dwayne, press enter");
        await rig.Say("Dwayne, no");
        Assert.Null(rig.Card);
        await rig.Say("Dwayne, press enter");
        await rig.Click(approve: false);
        Assert.Single(rig.Actions);
    });

    [Fact]
    public void Windows_Hello_has_to_agree_when_its_on() => Rig.Run(async rig =>
    {
        rig.HelloProblem = "It wasn't you.";
        await rig.Say("Dwayne, press enter");
        await rig.Click(approve: true);
        Assert.Equal((1, "It wasn't you."), (rig.HelloAsked, rig.Last));
        Assert.Empty(rig.Actions);
        rig.HelloProblem = null;
        await rig.Say("Dwayne, press enter");
        await rig.Click(approve: true);
        Assert.Single(rig.Actions);
    }, rig => rig.Settings.ApproveWithHello = true);

    [Fact]
    public void Words_for_a_password_box_arent_typed_or_kept_on_screen() => Rig.Run(async rig =>
    {
        rig.Desktop.Box = new FieldInfo(FieldKind.Password);
        await rig.Say("Dwayne, type correct horse battery");
        Assert.Empty(rig.Actions);
        Assert.DoesNotContain(rig.Texts, t => t.Contains("horse"));
        Assert.DoesNotContain("horse", rig.Center.Dashboard.StatusText);
        Assert.Contains(rig.Texts, t => t == "(hidden)");
    });

    /// <summary>Two at once would get in each other's way: each needs the keyboard, or its window in front.</summary>
    [Fact]
    public void One_thing_at_a_time_in_the_windows() => Rig.Run(async rig =>
    {
        using ManualResetEventSlim scrolling = new(), go = new();
        rig.Desktop.Doing = what => { if (what == "scroll down") { scrolling.Set(); go.Wait(TimeSpan.FromSeconds(30)); } };
        rig.Center.HandleTyped("scroll down");
        await rig.Until(() => scrolling.IsSet, "scrolling");
        rig.Center.HandleTyped("next tab");
        await rig.Idle();
        Assert.Empty(rig.Actions);
        go.Set();
        await rig.Until(() => rig.Actions.Count() == 2, "both");
        Assert.Equal(["scroll down", "tab next"], rig.Actions);
    });

    [Fact]
    public void Building_and_updating_need_a_click() => Rig.Run(async rig =>
    {
        await rig.Say("Dwayne, update yourself");
        Assert.NotNull(rig.Card);
        Assert.Empty(rig.Features.Did);
        await rig.Click(approve: true);
        Assert.Equal(["update"], rig.Features.Did);
        Assert.Contains("didn't build", rig.Last); // it goes on running

        rig.Code.Actions.Add(new ActionTag("offer_feature", "read my email"));
        await rig.Type("hey claude read my email");
        await rig.Until(() => rig.Card is not null, "the card");
        await rig.Click(approve: true);
        Assert.Equal(["update", "build read my email"], rig.Features.Did);
    });

    [Fact]
    public void An_installed_copy_changes_version_only_after_a_click() => Rig.Run(async rig =>
    {
        int exits = 0;
        rig.Center.ExitRequested += () => exits++;
        await rig.Say("Dwayne, update yourself");
        Assert.Contains("newest version", rig.Last);

        rig.Updates.Newer = "9.1.0";
        await rig.Say("Dwayne, update yourself");
        Assert.Contains("9.1.0", rig.Card!.Text);
        await rig.Say("Dwayne, yes");
        await rig.Click(approve: false);
        Assert.Empty(rig.Updates.Did);

        rig.Updates.Fault = new InvalidDataException("wrong hash");
        await rig.Say("Dwayne, update yourself");
        await rig.Click(approve: true);
        Assert.Contains("staying on this version", rig.Last);
        Assert.Equal(0, exits);
        rig.Updates.Fault = null;
        await rig.Say("Dwayne, update yourself");
        await rig.Click(approve: true);
        await rig.Until(() => exits == 1, "quitting"); // after the history is written
        Assert.Equal(["download 9.1.0", "install 9.1.0"], rig.Updates.Did);
        Assert.Empty(rig.Features.Did); // nothing built from source

        await rig.Say("Dwayne, go back to the previous version");
        Assert.Contains("no earlier version", rig.Last);
        rig.Updates.Older = "0.9.0";
        await rig.Say("Dwayne, undo the update");
        Assert.Contains("0.9.0", rig.Card!.Text);
        await rig.Click(approve: true);
        Assert.Contains("install 0.9.0", rig.Updates.Did);

        rig.Policy.Values["Profile"] = "Restricted";
        rig.Center.ApplySettings();
        Assert.False(await rig.Center.InstallPublishedAsync(previous: false));
        Assert.Null(rig.Card);
    }, rig => rig.Updates.IsInstalled = true);

    [Fact]
    public void Approving_code_needs_a_click_and_the_right_window() => Rig.Run(async rig =>
    {
        await rig.Say("Dwayne, approve");
        Assert.Null(rig.Card); // no window of ours
        rig.Features.BuildWindow = new Desktop.AppWindow(1, ActionPolicy.BuildWindowTitle, "WindowsTerminal", "");
        await rig.Say("Dwayne, approve");
        Assert.Null(rig.Card); // what Windows says about it doesn't fit
        rig.Desktop.Front = new WindowInfo(1, "WindowsTerminal", "CASCADIA_HOSTING_WINDOW_CLASS", ActionPolicy.BuildWindowTitle);
        await rig.Say("Dwayne, approve");
        Assert.Empty(rig.Features.Did);
        await rig.Click(approve: true);
        Assert.Equal(["drive approve"], rig.Features.Did);
    });
}
