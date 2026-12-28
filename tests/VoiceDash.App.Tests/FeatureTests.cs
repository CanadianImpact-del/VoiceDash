using System.Reflection;
using VoiceDash.App.Features;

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
}
