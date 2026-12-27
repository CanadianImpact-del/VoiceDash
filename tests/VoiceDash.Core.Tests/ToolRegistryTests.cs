using System.Text.Json;
using System.Text.RegularExpressions;
using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class ToolRegistryTests
{
    private static ToolCheck Check(string name, string json) =>
        ToolRegistry.Check(name, JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!);

    public static IEnumerable<object[]> Names => ToolRegistry.All.Select(t => new object[] { t.Name });

    [Fact]
    public void Names_and_tags_are_unique()
    {
        var names = ToolRegistry.All.Select(t => t.Name).ToList();
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        // Spaces in a tag don't count, so "full screen" and "fullscreen" may both be one tool's, but never two tools'.
        var tags = ToolRegistry.All.SelectMany(t => new[] { t.Tag }.Concat(t.TagAliases ?? []).Select(s => s.Replace(" ", "")).Distinct()).ToList();
        Assert.Equal(tags.Count, tags.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Theory]
    [InlineData("format_disk")]
    [InlineData("")]
    [InlineData("LAUNCH_APP")]
    [InlineData("web_search")] // the old API name
    public void Unknown_tools_are_rejected(string name)
    {
        Assert.False(Check(name, """{"target":"x"}""").Ok);
        Assert.False(ToolRegistry.Check(new ActionTag(name, "x")).Ok);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"target":null}""")]
    [InlineData("""{"target":""}""")]
    [InlineData("""{"target":"   "}""")]
    [InlineData("""{"target":5}""")]
    [InlineData("""{"target":["Paint"]}""")]
    [InlineData("""{"name":"Paint"}""")]
    [InlineData("""{"target":"Paint","force":"yes"}""")]
    [InlineData("""{"target":"Paint","browser":"Edge"}""")] // doesn't take one
    [InlineData("""{"target":"Paint\nNotepad"}""")]
    public void Bad_arguments_are_rejected(string json) => Assert.False(Check("launch_app", json).Ok);

    [Fact]
    public void Overlong_arguments_are_rejected()
    {
        Assert.True(Check("search", JsonSerializer.Serialize(new { target = new string('a', ToolRegistry.MaxTargetLength) })).Ok);
        Assert.False(Check("search", JsonSerializer.Serialize(new { target = new string('a', ToolRegistry.MaxTargetLength + 1) })).Ok);
        Assert.False(Check("new_tab", JsonSerializer.Serialize(new { browser = new string('a', ToolRegistry.MaxTargetLength + 1) })).Ok);
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void Every_tool_that_needs_a_target_insists_on_it(string name)
    {
        var tool = ToolRegistry.Find(name)!;
        Assert.Equal(!tool.NeedsTarget, Check(name, "{}").Ok);
        Assert.Equal(!tool.NeedsTarget, ToolRegistry.Check(new ActionTag(name, " ")).Ok);
    }

    [Theory]
    [InlineData("scroll", """{"target":"End"}""", "bottom", null)]
    [InlineData("switch_tab", """{"target":"back"}""", "previous", null)]
    [InlineData("search", """{"target":" google earth ","browser":"google chrome"}""", "google earth", "Chrome")]
    [InlineData("new_tab", """{"browser":"Firefox"}""", "", "Firefox")]
    [InlineData("maximize", """{"target":""}""", "", null)]
    public void Good_arguments_are_tidied(string name, string json, string target, string? browser) =>
        Assert.Equal(new ActionTag(name, target, browser), Check(name, json).Action);

    [Fact]
    public void Scrolling_sideways_is_rejected() => Assert.False(Check("scroll", """{"target":"sideways"}""").Ok);

    [Fact]
    public void Tags_and_api_tools_offer_the_same_set()
    {
        // Read the tags back out of the instructions Claude Code gets, one per line, through the real tag reader.
        var fromTags = ToolRegistry.TagInstructions.Split('\n').Where(l => l.StartsWith("[["))
            .Select(l => Assert.Single(ActionTags.Extract(Regex.Match(l, @"^\[\[.*?\]\]").Value).Actions).Action);
        Assert.Equal(ToolRegistry.All.Select(t => t.Name), fromTags);
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void The_schema_matches_the_checks(string name)
    {
        var tool = ToolRegistry.Find(name)!;
        var schema = ToolRegistry.ArgumentSchema(tool);
        var properties = schema["properties"]!.AsObject().Select(p => p.Key).ToList();
        Assert.Equal(tool.Target is not null, properties.Contains("target"));
        Assert.Equal(tool.TakesBrowser, properties.Contains("browser"));
        Assert.Equal(tool.NeedsTarget, schema["required"]!.AsArray().Count == 1);
    }

    [Fact]
    public void Closing_an_app_still_needs_confirmation_and_nothing_else_does()
    {
        Assert.Equal(["close_app"], ToolRegistry.All.Where(ConfirmationGate.RequiresConfirmation).Select(t => t.Name));
        Assert.True(ConfirmationGate.RequiresConfirmation(new VoiceCommand(CommandKind.Close, "Paint")));
    }
}
