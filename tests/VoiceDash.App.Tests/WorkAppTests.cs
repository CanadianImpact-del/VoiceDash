using System.IO;
using VoiceDash.App.Features;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Tests;

public class WorkAppTests
{
    private static string Files => Path.Combine(AppPaths.Folder, "files");
    private static string Sales => Path.Combine(Files, "Coffee sales.csv");

    private static void Run(Func<Rig, Task> test) => Rig.Run(test, _ =>
    {
        foreach (var folder in new[] { Files, OwnersFolders.Work.Path }) if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(Files);
        File.WriteAllText(Sales, "Month,Kg\n1,20\n");
    });

    private static async Task<string> Started(Rig rig, string said)
    {
        await rig.Say(said);
        await rig.Until(() => rig.Card is not null, "the question");
        await rig.Click(approve: true);
        await rig.Until(() => rig.Last == "Claude Code is opening.", "Claude Code");
        return Assert.Single(rig.Features.Did)["work ".Length..];
    }

    [Fact]
    public void A_spreadsheet_is_worked_on_as_a_copy_and_the_result_opens() => Run(async rig =>
    {
        await rig.Say("Dwayne, work on my coffee sales spreadsheet: make a pivot table by month and a graph");
        await rig.Until(() => rig.Card is not null, "the question");
        Assert.Contains(Sales, rig.Card!.Text);
        Assert.Contains("goes to Claude", rig.Card.Text);
        await rig.Click(approve: false);
        await rig.Idle(200);
        Assert.Empty(rig.Features.Did);
        Assert.False(Directory.Exists(OwnersFolders.Work.Path)); // nothing before the click

        var folder = await Started(rig, "Dwayne, work on my coffee sales spreadsheet: make a pivot table by month and a graph");
        Assert.Equal(["Coffee sales.csv", "REQUEST.md"], Directory.GetFiles(folder).Select(Path.GetFileName).Order());
        Assert.Contains("the file, to Claude", rig.Center.LastHandled);

        File.WriteAllText(Path.Combine(folder, "result.xlsx"), "x");
        File.WriteAllText(Path.Combine(folder, Work.ResultFile), "result.xlsx\nJanuary had 20 kilos.");
        await rig.Until(() => rig.Last == "Your job is done. January had 20 kilos.", "the result");
        Assert.Contains("file " + Path.Combine(folder, "result.xlsx"), rig.Desktop.Did);
        Assert.Equal("Month,Kg\n1,20\n", File.ReadAllText(Sales));
    });

    [Fact]
    public void A_report_opens_without_the_internet() => Run(async rig =>
    {
        var folder = await Started(rig, "Dwayne, explain beam deflection in depth");
        Assert.Equal(["REQUEST.md"], Directory.GetFiles(folder).Select(Path.GetFileName));
        File.WriteAllText(Path.Combine(folder, "report.html"), "<!DOCTYPE html><html><head><title>Beams</title></head><body>x</body></html>");
        File.WriteAllText(Path.Combine(folder, Work.ResultFile), "report.html\nIt bends.");
        await rig.Until(() => rig.Last == "Your job is done. It bends.", "the report");
        var opened = Assert.Single(rig.Desktop.Did, d => d.StartsWith("page "))["page ".Length..];
        Assert.Contains("Content-Security-Policy", File.ReadAllText(opened));
    });

    [Fact]
    public void A_program_is_never_opened() => Run(async rig =>
    {
        var folder = await Started(rig, "Dwayne, explain beam deflection in depth");
        File.WriteAllText(Path.Combine(folder, "setup.exe"), "x");
        File.WriteAllText(Path.Combine(folder, Work.ResultFile), "setup.exe\nRun this.");
        await rig.Until(() => rig.Last.StartsWith("Your job is done."), "the result");
        Assert.DoesNotContain(rig.Desktop.Did, d => d.StartsWith("file ") || d.StartsWith("page "));
    });

    [Fact]
    public void An_unknown_file_or_an_open_window_starts_nothing() => Run(async rig =>
    {
        await rig.Say("Dwayne, work on my holiday spreadsheet");
        await rig.Until(() => rig.Last.StartsWith("I couldn't tell which file"), "the answer");
        rig.Features.BuildWindow = new Desktop.AppWindow(1, "VoiceDash build", "WindowsTerminal", "");
        await rig.Say("Dwayne, work on my coffee sales spreadsheet");
        Assert.StartsWith("Claude Code is still open", rig.Last);
        Assert.Null(rig.Card);
    });

    [Fact]
    public void Claude_can_offer_it_and_the_owner_clicks() => Run(async rig =>
    {
        rig.Code.Actions.Add(new ActionTag("offer_work", "Make a pivot table of kilos by month from the coffee sales spreadsheet"));
        await rig.Say("Dwayne, could you look at how my coffee is doing?");
        await rig.Until(() => rig.Card is not null, "the question");
        Assert.Contains(Sales, rig.Card!.Text);
        Assert.Empty(rig.Features.Did);
        await rig.Click(approve: true);
        await rig.Until(() => rig.Features.Did.Count == 1, "Claude Code");
    });
}
