using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using Microsoft.Win32;
using VoiceDash.App.Services;
using VoiceDash.Core;
using VoiceDash.Core.Tests;
using Windows.Media.Control;

namespace VoiceDash.App.Tests;

/// <summary>
/// The doors are the functions through which VoiceDash changes something outside itself: other windows, programs, the sound. Nothing gets out
/// except through them, and each opens only with a permit for exactly that. What does what is read from the compiled program, so that nothing
/// new can be forgotten here.
/// </summary>
public class DoorTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    /// <summary>The functions of Windows that VoiceDash calls by their name and that only look at something. Any other needs a permit.</summary>
    private static readonly string[] OnlyLook =
    [
        "CloseHandle", "DwmGetWindowAttribute", "EnumWindows", "GetClassName", "GetCursorPos", "GetForegroundWindow", "GetMonitorInfo", "GetSystemPowerStatus", "GetSystemTimes",
        "GetTokenInformation", "GetWindowLong", "GetWindowRect", "GetWindowText", "GetWindowTextLength", "GetWindowThreadProcessId", "GlobalMemoryStatusEx", "IsIconic",
        "IsWindowVisible", "IsZoomed", "MonitorFromWindow", "NtQueryWnfStateData", "OpenProcess", "OpenProcessToken", "SHGetKnownFolderPath", "SHQueryUserNotificationState",
        "WTSFreeMemory", "WTSQuerySessionInformation", "waveInMessage", "waveOutGetNumDevs",
    ];

    /// <summary>What does without a permit, and why that's fine.</summary>
    private static readonly string[] WithoutPermit =
    [
        // VoiceDash's own helpers, which it starts for itself and ends again.
        "JobObject..ctor", "JobObject.Add", "LocalModelServer.Start", "LocalModelServer.StopProcess", "LocalSpeechEngine.Read", "LocalSpeechEngine.Start", "LocalSpeechEngine.StopProcess",
        "PiperVoice.FindPython", "PiperVoice.Restart", "PiperVoice.RunAsync", "PiperVoice.StopProcess", "WikipediaServer.Start", "WikipediaServer.StopProcess",
        "Conversation..ctor", // Claude Code, for a question. The rules are asked about that before it gets here
        "CommandRunner.RunAsync", // git and gh, which only look something up
        "HotkeyManager..ctor", "HotkeyManager.Dispose", // its own shortcut
        "Processes..cctor", // what Processes.Start uses, with a permit
        "RegistryRunKey.DeleteValue", "RegistryRunKey.SetValue", // whether it starts with Windows, a switch in the settings
        "WindowsControls.Brightness", "WindowsControls.OpenScreen", // only ask the screen
    ];

    private static (Type Port, object Real, object StandIn)[] Ports =>
    [
        (typeof(IDesktop), new RealDesktop(), new FakeDesktop()), (typeof(IKeyboardTarget), new DesktopKeyboard(), new FakeDesktop()), (typeof(IPageTarget), new BrowserPage(), new FakeDesktop()),
        (typeof(IPrograms), new RealPrograms(), new FakePrograms()), (typeof(IFeatures), new RealFeatures(), new FakeFeatures()),
        (typeof(IWindowsControls), new WindowsControls(), new FakeWindows()), (typeof(IUpdates), new PublishedReleases(), new FakeUpdates()),
    ];

    private static bool TakesPermit(MethodBase method) => method.GetParameters().Any(p => p.ParameterType == typeof(Permit));

    private static bool Touches(MemberInfo member) => member is MethodInfo { DeclaringType: { } type, Name: var name } method && (
        method.Attributes.HasFlag(MethodAttributes.PinvokeImpl) ? !OnlyLook.Contains(name)
        : type == typeof(Process) ? name is "Start" or "Kill" or "CloseMainWindow"
        : type == typeof(Processes) ? name == "get_Starter"
        : type == typeof(RegistryKey) ? Regex.IsMatch(name, "^(Set|Delete|Create)")
        : type == typeof(GlobalSystemMediaTransportControlsSession) ? Regex.IsMatch(name, "^Try(?!Get)")
        : type.IsImport ? name.StartsWith("Set", StringComparison.Ordinal) // a part of Windows, such as the volume
        : typeof(BasePattern).IsAssignableFrom(type) && method is { IsSpecialName: false, IsStatic: false }); // presses something in another program

    [Fact]
    public void Nothing_gets_out_without_a_permit() => StructureTests.Only(WithoutPermit, "This changes something outside VoiceDash, so it has to take a permit",
        from own in TypeUse.Own
        from type in own
        from method in TypeUse.Methods(type)
        from use in TypeUse.Members(method)
        where Touches(use.Member)
        let written = WrittenAs(type, method)
        where !written.In.GetMembers(All).OfType<MethodBase>().Where(m => m.Name == written.Name).All(TakesPermit)
        select $"{written.In.Name}.{written.Name}");

    /// <summary>The compiler puts a part of a method that waits, or that's handed on, in a method of its own.</summary>
    private static (Type In, string Name) WrittenAs(Type type, MethodBase method)
    {
        var name = Regex.Match($"{type.Name} {method.Name}", @"<(\w+)>") is { Success: true } inside ? inside.Groups[1].Value : method.Name;
        while (type.Name.StartsWith('<')) type = type.DeclaringType!;
        return (type, name);
    }

    [Fact]
    public void Each_door_opens_only_with_its_own_permit_and_so_does_what_stands_in_for_it()
    {
        Policies.Refresh(new AppSettings());
        // This tries the real doors, and only Stop keeps them shut. So that has to work, or the PC would really be locked.
        foreach (var action in Enum.GetValues<PolicyAction>())
            Assert.Contains("you pressed Stop", Assert.Throws<InputRefusedException>(() => Policies.Check(Asking.Stopped(action), action)).Message);
        Assert.Equal(Ports.Select(p => p.Port.Name).Order(), TypeUse.Own.Select(o => o.Key).Where(t => t.IsInterface && t.GetMethods().Any(TakesPermit)).Select(t => t.Name).Order());
        foreach (var (port, real, standIn) in Ports)
            foreach (var door in port.GetMethods().Where(TakesPermit))
            {
                var name = $"{real.GetType().Name}.{door.Name}";
                // For the same reason:
                Assert.True(ChecksFirst(real.GetType().GetMethod(door.Name, door.GetParameters().Select(p => p.ParameterType).ToArray())!), $"{name} has to call Policies.Check before it does anything.");
                var opens = OpensWith(door, real);
                Assert.True(opens.Count > 0, $"{name} opens with no permit at all.");
                Assert.Equal((name, string.Join(", ", opens)), (name, string.Join(", ", OpensWith(door, standIn))));
            }
    }

    /// <summary>Does it look at the permit before it does anything, or hand it to something that does?</summary>
    private static bool ChecksFirst(MethodInfo door)
    {
        var body = door.GetCustomAttribute<AsyncStateMachineAttribute>() is { StateMachineType: var machine } ? machine.GetMethod("MoveNext", All)! : door;
        foreach (var (_, member) in TypeUse.Members(body))
        {
            if (member is MethodInfo called && TakesPermit(called)) return called.DeclaringType == typeof(Policies) || ChecksFirst(called);
            if (Touches(member)) return false;
        }
        return false;
    }

    /// <summary>Which permits it would take. The owner has pressed Stop since they were given, so nothing is done with any of them.</summary>
    private static List<PolicyAction> OpensWith(MethodInfo door, object on) => Enum.GetValues<PolicyAction>().Where(action =>
    {
        var given = door.GetParameters().Select(p => p.ParameterType == typeof(Permit) ? Asking.Stopped(action) : Some(p.ParameterType)).ToArray();
        try { (door.Invoke(on, BindingFlags.DoNotWrapExceptions, null, given, null) as Task)?.GetAwaiter().GetResult(); }
        catch (InputRefusedException refused) { return refused.Message.Contains("you pressed Stop"); }
        Assert.Fail($"{on.GetType().Name}.{door.Name} did it with a permit for {action}, after Stop.");
        return false;
    }).ToList();

    private static object? Some(Type type) =>
        type == typeof(string) ? "x"
        : type == typeof(Uri) ? new Uri("https://a.test/")
        : type == typeof(AppEntry) ? new AppEntry("X", "x.exe")
        : type == typeof(Desktop.AppWindow) ? new Desktop.AppWindow(0, "x", "x", "")
        : type == typeof(WindowInfo) ? Asking.Notepad
        : type == typeof(PageItem) ? new PageItem("x", PageItemKind.Link)
        : type == typeof(PageView) ? new PageView(Asking.Notepad, "Edge", null, [])
        : type == typeof(PublishedVersion) ? new PublishedVersion("1.0.0")
        : type.IsValueType ? Activator.CreateInstance(type) : null;

    [Fact]
    public void Only_the_rules_make_a_permit() => Assert.Equal([nameof(Permit), nameof(Ruling)], MakersOf(typeof(Permit)));

    [Fact]
    public void Only_a_yes_from_the_owner_makes_an_approval() => Assert.Equal([nameof(ConfirmationGate), nameof(InputGate)], MakersOf(typeof(Approval)));

    private static IEnumerable<string> MakersOf(Type made) => (
        from own in TypeUse.Own
        from type in own
        from method in TypeUse.Methods(type)
        from use in TypeUse.Members(method)
        where use.Does == OpCodes.Newobj && use.Member.DeclaringType == made
        select own.Key.Name).Distinct().Order();

    /// <summary>A permit is for what's being done now. What was allowed once isn't kept for later.</summary>
    [Fact]
    public void Nobody_keeps_a_permit() => Assert.Equal(["ApprovalTicket", "ApprovedStep", "GateResult", "Ruling"], (
        from own in TypeUse.Own
        from type in own
        where !type.Name.StartsWith('<')
        from field in type.GetFields(All)
        where field.FieldType == typeof(Permit) || field.FieldType == typeof(Approval)
        select type.Name).Distinct().Order());
}
