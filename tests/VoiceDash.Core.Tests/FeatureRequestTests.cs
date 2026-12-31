using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

/// <summary>Asking whether VoiceDash can do something, having Claude Code build it, and driving that window by voice.</summary>
public class FeatureRequestTests
{
    private static readonly CommandParser Parser = new("dwayne");
    private static VoiceCommand One(string text) => Assert.Single(Parser.ParseAll(text));

    [Fact]
    public void Questions_about_a_feature() => Each(
    [
        ("Dwayne, do you support setting timers?", "setting timers"), ("do you know how to take a screenshot", "take a screenshot"),
        ("do you have a feature for reading my email", "reading my email")
    ], (text, feature) => Assert.Equal(new VoiceCommand(CommandKind.FeatureCheck, feature), One(text)));

    [Fact]
    public void Features_it_already_has() => Each(
    [
        ("do you support opening notepad", "opening notepad", "open notepad"),
        ("is there a way to scroll down", "scroll down", "scroll down")
    ], (text, feature, howToSay) => Assert.Equal(new VoiceCommand(CommandKind.FeatureCheck, feature, Text: howToSay), One(text)));

    [Fact]
    public void Can_you_still_does_things() => Each(
    [
        ("can you open notepad", CommandKind.Launch), // still just does it
        ("can you tell me a joke", CommandKind.AskClaude)
    ], (text, kind) => Assert.Equal(kind, One(text).Kind));

    [Fact]
    public void Asking_for_a_feature() => Each(
    [
        ("add a feature to set timers", "set timers"), ("make it so you can lock my computer", "lock my computer"),
        ("send this to claude code to build: a pomodoro timer", "a pomodoro timer")
    ], (text, feature) => Assert.Equal(new VoiceCommand(CommandKind.FeatureRequest, feature), One(text)));

    [Fact]
    public void The_claude_code_window() => Each<string, string, string?>(
    [
        ("the plan looks good", "approve", null), ("reject it", "reject", null), ("show me the changes", "changes", null),
        ("pick number three", "option", "3"),
        ("Dwayne, tell Claude Code to use a blue button instead.", "tell", "use a blue button instead")
    ], (text, what, extra) => Assert.Equal(new VoiceCommand(CommandKind.CodeWindow, what, Text: extra), One(text)));

    [Fact]
    public void Updating() => Each<string>(["update yourself", "Dwayne, install the new feature.", "restart voicedash"], text =>
        Assert.Equal(CommandKind.UpdateSelf, One(text).Kind));
}
