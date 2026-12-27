using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

/// <summary>Asking whether VoiceDash can do something, having Claude Code build it, and driving that window by voice.</summary>
public class FeatureRequestTests
{
    private static readonly CommandParser Parser = new("dwayne");
    private static VoiceCommand One(string text) => Assert.Single(Parser.ParseAll(text));

    [Theory]
    [InlineData("Dwayne, do you support setting timers?", "setting timers")]
    [InlineData("is there a feature to rename a file", "rename a file")]
    [InlineData("are you able to change the volume", "change the volume")]
    [InlineData("can you set reminders yet", "set reminders")]
    [InlineData("do you know how to take a screenshot", "take a screenshot")]
    [InlineData("is dark mode implemented", "dark mode")]
    [InlineData("do you have a feature for reading my email", "reading my email")]
    public void Questions_about_a_feature(string text, string feature) =>
        Assert.Equal(new VoiceCommand(CommandKind.FeatureCheck, feature), One(text));

    [Theory]
    [InlineData("do you support opening notepad", "opening notepad", "open notepad")]
    [InlineData("are you able to open notepad", "open notepad", "open notepad")]
    [InlineData("is there a way to scroll down", "scroll down", "scroll down")]
    [InlineData("do you support closing tabs", "closing tabs", "close tabs")]
    public void Features_it_already_has(string text, string feature, string howToSay) =>
        Assert.Equal(new VoiceCommand(CommandKind.FeatureCheck, feature, Text: howToSay), One(text));

    [Theory]
    [InlineData("can you open notepad", CommandKind.Launch)]   // still just does it
    [InlineData("can you tell me a joke", CommandKind.AskClaude)]
    public void Can_you_still_does_things(string text, CommandKind kind) => Assert.Equal(kind, One(text).Kind);

    [Theory]
    [InlineData("add a feature to set timers", "set timers")]
    [InlineData("Dwayne, build a new command that reads my calendar", "reads my calendar")]
    [InlineData("I want you to be able to change the volume", "change the volume")]
    [InlineData("make it so you can lock my computer", "lock my computer")]
    [InlineData("send this to claude code to build: a pomodoro timer", "a pomodoro timer")]
    public void Asking_for_a_feature(string text, string feature) =>
        Assert.Equal(new VoiceCommand(CommandKind.FeatureRequest, feature), One(text));

    [Theory]
    [InlineData("approve", "approve", null)]
    [InlineData("approve the plan", "approve", null)]
    [InlineData("the plan looks good", "approve", null)]
    [InlineData("reject it", "reject", null)]
    [InlineData("show me the changes", "changes", null)]
    [InlineData("what did you change", "changes", null)]
    [InlineData("choose option 2", "option", "2")]
    [InlineData("pick number three", "option", "3")]
    [InlineData("Dwayne, tell Claude Code to use a blue button instead.", "tell", "use a blue button instead")]
    public void The_claude_code_window(string text, string what, string? extra) =>
        Assert.Equal(new VoiceCommand(CommandKind.CodeWindow, what, Text: extra), One(text));

    [Theory]
    [InlineData("update yourself")]
    [InlineData("Dwayne, install the new feature.")]
    [InlineData("restart voicedash")]
    public void Updating(string text) => Assert.Equal(CommandKind.UpdateSelf, One(text).Kind);
}
