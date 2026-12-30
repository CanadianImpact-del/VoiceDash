using System.Reflection;
using System.Reflection.Emit;
using System.Windows;
using VoiceDash.App.Features;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Tests;

/// <summary>
/// How VoiceDash is built: small types with one job, that get what they need handed to them, and don't need each other in a circle.
/// What doesn't keep to that yet is listed here by name. Those lists may only get shorter: something new on one fails, and
/// so does something that's solved and still on it.
/// </summary>
public class StructureTests
{
    private const int MostLines = 500, MostMembers = 10;

    private static readonly Dictionary<string, int> LongTypes = new() { [nameof(CommandCenter)] = 3700, [nameof(CommandParser)] = 900 };
    private static readonly Dictionary<string, int> LargeInterfaces = new() { [nameof(IDesktop)] = 23, [nameof(ISpeaker)] = 16, [nameof(IWindowsControls)] = 14, [nameof(IFeatureHost)] = 13 };

    private static readonly string[] KnownCircles =
    [
        "Alarms, Conversations, Database, History, Memory, Reuse, Schedules", // the database makes the tables of all who use it
        "AppPaths, Privacy, VoiceLog",
        "Desktop, DesktopKeyboard",
        "LocalRouter, LookUp",
        "MemoryFolder, WikiTidy",
        "ToolCheck, ToolDefinition, ToolRegistry, ToolTarget",
    ];

    private static readonly string[] KnownStatics =
    [
        "Desktop.Gate", "InstalledApps._apps", "InstalledApps._loaded", "InstalledApps._matcher", "KeyStore.Calendar", "KeyStore.Claude",
        "LocalFiles.Checked", "LocalFiles.Downloader", "LocalFiles.Notice", "OwnersFolders.Websites", "OwnersFolders.Work", "Policies.Source",
        "Policies._current", "Privacy.Filter", "Processes.Start", "SkillRunner.Failed", "SpeechWorker._stop",
    ];

    // AppServices makes the parts and the main class the features. The others make something small of their own.
    private static readonly string[] KnownMakers =
    [
        "App makes RegistryRunKey", "ClaudeAssistant makes ClaudeSkillTalk", "ClaudeCodeAssistant makes ClaudeSkillTalk",
        "CommandCenter makes Builds", "CommandCenter makes DatabaseKey", "CommandCenter makes FeatureHost", "CommandCenter makes Jobs",
        "CommandCenter makes LocalSkillTalk", "CommandCenter makes Websites", "Policies makes RegistryPolicy", "Program makes RegistryRunKey",
        "RealDesktop makes BrowserPage", "RealDesktop makes DesktopKeyboard", "Speaker makes LocalSpeechEngine", "Speaker makes PiperVoice",
        "Speaker makes SpeechOutput", "Speaker makes WindowsVoices",
    ];

    private static readonly string[] KnownDirectUse =
    [
        "CompareVoicesWindow uses LocalSpeechEngine", "CompareVoicesWindow uses PiperVoice", "Desktop uses DesktopKeyboard",
        "FeatureBuilder uses ClaudeCodeAssistant", "MicInput uses WindowsControls", "SettingsWindow uses ClaudeCodeAssistant",
        "SettingsWindow uses LocalModelServer", "SettingsWindow uses LocalSpeechEngine", "SettingsWindow uses WikipediaServer",
        "WebsitePlanner uses ClaudeCodeAssistant", "WikipediaServer uses LocalModelServer", "WorkStarter uses ClaudeCodeAssistant",
    ];

    [Fact]
    public void Every_type_was_looked_at() => Assert.Equal([], TypeUse.Own.Select(o => o.Key.Name.Split('`')[0]).Except(TypeUse.Source.Select(s => s.Key)));

    [Fact]
    public void No_type_is_too_long() => Limit(LongTypes, MostLines, 100, "lines", TypeUse.Source.Select(s => (s.Key, s.Sum(text => text.Split('\n').Length))));

    [Fact]
    public void No_interface_asks_for_too_much() => Limit(LargeInterfaces, MostMembers, 1, "members", TypeUse.Own.Select(o => o.Key).Where(t => t.IsInterface)
        .Select(i => (i.Name, i.GetMethods().Count(m => !m.IsSpecialName) + i.GetProperties().Length + i.GetEvents().Length)));

    [Fact]
    public void Nothing_goes_round_in_circles() => Only(KnownCircles, "These types need each other, so none of them can change or be tested alone",
        TypeUse.Circles().Select(c => string.Join(", ", c.Select(t => t.Name).Order(StringComparer.Ordinal))));

    private static bool IsWindow(Type type) => typeof(FrameworkElement).IsAssignableFrom(type) || typeof(Application).IsAssignableFrom(type);

    [Fact]
    public void Only_windows_use_the_main_class_and_the_windows() => Only(["Program uses App"], "The windows use the rest, and not the other way round",
        from user in TypeUse.Uses
        where !IsWindow(user.Key)
        from used in user.Value
        where used == typeof(CommandCenter) || IsWindow(used)
        select $"{user.Key.Name} uses {used.Name}");

    [Fact]
    public void Nothing_is_there_for_everybody_to_reach() => Only(KnownStatics, "This is shared by everything, so nobody sees who uses it and a test can't replace it for one of them; hand it to those who need it",
        from own in TypeUse.Own
        from type in own
        where !type.Name.StartsWith('<')
        from field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
        where !field.IsLiteral && !field.Name.StartsWith("<>") && (!field.IsInitOnly || IsPart(field.FieldType))
        select $"{own.Key.Name}.{field.Name.Split('<', '>') switch { [_, var property, ..] => property, _ => field.Name }}");

    /// <summary>Something that does things, and not only a value: a function, or a class of our own that's no record.</summary>
    private static bool IsPart(Type type) => typeof(Delegate).IsAssignableFrom(type) || TypeUse.IsOwn(type) && type is { IsArray: false, IsValueType: false } && type.GetMethod("<Clone>$") is null;

    private static IEnumerable<Type> Ports(Type type) => type.GetInterfaces().Where(TypeUse.IsOwn);

    private static IEnumerable<(string Maker, Type Made)> Made() =>
        (from own in TypeUse.Own
         from type in own
         from method in TypeUse.Methods(type)
         from use in TypeUse.Members(method)
         where use.Does == OpCodes.Newobj && Ports(use.Member.DeclaringType!).Any() && TypeUse.IsOwn(use.Member.DeclaringType!)
         select (own.Key.Name, use.Member.DeclaringType!)).Distinct();

    [Fact]
    public void Parts_are_put_together_in_few_places() => Only(KnownMakers, $"This makes a part itself; {nameof(AppServices)} does that, and hands it over",
        Made().Where(m => m.Maker != nameof(AppServices)).Select(m => $"{m.Maker} makes {m.Made.Name}"));

    [Fact]
    public void Parts_are_used_through_their_interface() => Only(KnownDirectUse, "This needs one particular part, though that has an interface",
        from part in TypeUse.Own.Select(o => o.Key)
        where part.IsClass && Ports(part).Any()
        from user in TypeUse.Uses
        where user.Value.Contains(part) && !Made().Contains((user.Key.Name, part))
        select $"{user.Key.Name} uses {part.Name}");

    private static void Only(IEnumerable<string> known, string rule, IEnumerable<string> found)
    {
        var now = found.Distinct().Order(StringComparer.Ordinal).ToList();
        Assert.True(now.Except(known).Count() == 0, $"{rule}:\n{string.Join('\n', now.Except(known))}");
        Assert.True(known.Except(now).Count() == 0, $"Solved, so take it off the list in {nameof(StructureTests)}:\n{string.Join('\n', known.Except(now))}");
    }

    /// <param name="step">When something listed is smaller than its limit by this much, the limit has to follow.</param>
    private static void Limit(Dictionary<string, int> listed, int most, int step, string of, IEnumerable<(string Name, int Size)> all)
    {
        var sizes = all.ToDictionary(t => t.Name, t => t.Size);
        var larger = sizes.Where(t => t.Value > listed.GetValueOrDefault(t.Key, most)).ToList();
        Assert.True(larger.Count == 0, $"More {of} than allowed. Give part of the work to a type of its own:\n{string.Join('\n', larger.Select(t => $"{t.Key}: {t.Value}, and {listed.GetValueOrDefault(t.Key, most)} is the most"))}");
        var smaller = listed.Where(l => sizes.GetValueOrDefault(l.Key) is var size && (size <= most || size <= l.Value - step)).ToList();
        Assert.True(smaller.Count == 0, $"It has fewer {of} now, so lower its limit in {nameof(StructureTests)}, or take it off the list from {most} down:\n{string.Join('\n', smaller.Select(l => $"{l.Key}: {sizes.GetValueOrDefault(l.Key)} instead of {l.Value}"))}");
    }
}
