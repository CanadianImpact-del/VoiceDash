using VoiceDash.Core;

namespace VoiceDash.App.Tests;

/// <summary>The apps that the owner puts on the dashboard.</summary>
public class AppListTests
{
    private static readonly AppEntry Garden = new("Garden planner", @"C:\Garden\planner.exe");

    private static string[] Shown(Rig rig) => [.. rig.Center.Apps.Tiles.Select(t => t.Name)];

    [Fact]
    public void An_app_stays_from_when_its_added_until_its_removed()
    {
        string[] others = [];
        Rig.Run(async rig =>
        {
            others = Shown(rig);
            rig.Center.Apps.Add(Garden);
            Assert.Equal([.. others, Garden.Name], Shown(rig));
            Assert.True(rig.Center.Apps.Tiles[^1].IsRunning);
            await rig.Type("open garden planner");
            Assert.Equal(["launch Garden planner"], rig.Actions);
        }, rig => rig.Programs.Running.Add(Garden.Name));

        AfterARestart(rig =>
        {
            Assert.Equal([.. others, Garden.Name], Shown(rig));
            rig.Center.Apps.Remove(rig.Center.Apps.Tiles[^1].Entry);
            Assert.Equal(others, Shown(rig));
        });
        AfterARestart(rig => Assert.Equal(others, Shown(rig)));
    }

    private static void AfterARestart(Action<Rig> test) => Rig.Run(rig => { test(rig); return Task.CompletedTask; }, keepFiles: true);
}
