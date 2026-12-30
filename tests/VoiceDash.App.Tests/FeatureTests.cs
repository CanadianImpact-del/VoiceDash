using System.Reflection;
using VoiceDash.App.Features;
using VoiceDash.App.Services;
using VoiceDash.Core;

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

    private sealed record Pretend(IReadOnlyList<CommandKind> Kinds, IReadOnlyList<string> Tools) : ICommandHandler, IToolHandler
    {
        public Task<bool> RunAsync(VoiceCommand command, Phrase phrase) => throw new NotSupportedException();
        public Task<ToolOutcome> RunAsync(ToolRequest request) => throw new NotSupportedException();
    }
}
