using System.Reflection;
using VoiceDash.App.Features;
using VoiceDash.App.Services;
using VoiceDash.Core;
using VoiceDash.Core.Tests;

namespace VoiceDash.App.Tests;

/// <summary>Keeps features apart from the CommandCenter, so that it doesn't grow back.</summary>
public class FeatureTests
{
    [Fact]
    public void A_feature_never_holds_the_CommandCenter()
    {
        var features = typeof(ICommandHandler).Assembly.GetTypes().Where(t => t.Namespace == typeof(ICommandHandler).Namespace).ToList();
        Assert.Contains(typeof(Websites), features);
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var type in features)
        {
            var uses = type.GetFields(all).Select(f => f.FieldType)
                .Concat(type.GetConstructors(all).SelectMany(c => c.GetParameters()).Select(p => p.ParameterType))
                .Concat(type.GetMethods(all).SelectMany(m => m.GetParameters().Select(p => p.ParameterType).Append(m.ReturnType)));
            Assert.DoesNotContain(typeof(CommandCenter), uses);
        }
    }

    [Fact]
    public void Every_command_and_every_tool_has_a_feature_that_does_it() => Rig.Run(rig =>
    {
        Assert.Equal(Enum.GetValues<CommandKind>(), rig.Center._abilities.Kinds.Order());
        Assert.Equal(ToolRegistry.All.Select(t => t.Name).Order(), rig.Center._abilities.Tools.Order());
        return Task.CompletedTask;
    });

    /// <summary>Which of them would do it?</summary>
    [Fact]
    public void Two_features_cant_do_the_same()
    {
        static Abilities With(IFeature other) => new(null!, null!, null!, [new Pretend([CommandKind.Search], ["search"]), other]);
        Assert.Equal([CommandKind.Time, CommandKind.Search], With(new Pretend([CommandKind.Time], ["scroll"])).Kinds.Order());
        Assert.Throws<ArgumentException>(() => With(new Pretend([CommandKind.Time, CommandKind.Search], [])));
        Assert.Throws<ArgumentException>(() => With(new Pretend([], ["search"])));
    }

    /// <summary>What listens for a follow-up leaves the rest out already. This is for one that gets here all the same.</summary>
    [Fact]
    public async Task A_follow_up_gets_only_what_needs_no_wake_word()
    {
        var (lines, all) = (new LogLines(), new Pretend(Enum.GetValues<CommandKind>(), []));
        var abilities = new Abilities((source, stop) => Asking.By(source, followUp: true, stop: stop), null!, new Speaking(lines, new FakeSpeaker(), new AppSettings()), [all]);
        var phrase = new Phrase("", CommandSource.Voice, new LogEntry(Who.You, "", spoken: true), CancellationToken.None);
        var refused = new List<CommandKind>();
        foreach (var kind in all.Kinds)
            if (!await abilities.RunAsync(new VoiceCommand(kind), phrase)) refused.Add(kind);
        Assert.Equal([CommandKind.None, CommandKind.Brief, CommandKind.Confirm, CommandKind.Deny, CommandKind.AskClaude, CommandKind.Time, CommandKind.Date, CommandKind.Weather,
            CommandKind.RecentDownloads, CommandKind.TokenUsage, CommandKind.Battery], all.Done);
        Assert.Equal(all.Kinds.Except(all.Done), refused);
        Assert.Equal(refused.Select(_ => "Say my name first for that."), lines.Select(line => line.Text));
    }

    private sealed record Pretend(IReadOnlyList<CommandKind> Kinds, IReadOnlyList<string> Tools) : ICommandHandler, IToolHandler
    {
        public List<CommandKind> Done { get; } = [];

        public Task<bool> RunAsync(VoiceCommand command, Phrase phrase, Ruling ruling) { Done.Add(command.Kind); return Task.FromResult(true); }
        public Task<ToolOutcome> RunAsync(ToolRequest request, Ruling ruling) => throw new NotSupportedException();
    }
}
