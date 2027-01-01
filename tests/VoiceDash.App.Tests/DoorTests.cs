using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using Microsoft.Win32;
using Velopack;
using VoiceDash.App.Services;
using VoiceDash.Core;
using VoiceDash.Core.Tests;
using Windows.Media.Control;

namespace VoiceDash.App.Tests;

/// <summary>
/// The doors are the functions through which VoiceDash changes something outside itself, or sends something off this PC: other windows, programs,
/// the sound, the owner's files, Claude, the weather. Nothing gets out except through them, and each opens only with a permit for exactly that.
/// What does what is read from the compiled program, so that nothing new can be forgotten here.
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
        // VoiceDash's own helpers on this PC, which it starts for itself, asks something and ends again.
        "JobObject..ctor", "JobObject.Add", "LocalModelServer.PostAsync", "LocalModelServer.Start", "LocalModelServer.StopProcess", "LocalModelServer.WaitUntilReadyAsync",
        "LocalSpeechEngine.Read", "LocalSpeechEngine.Speak", "LocalSpeechEngine.Start", "LocalSpeechEngine.StopProcess",
        "PiperVoice.FindPython", "PiperVoice.Restart", "PiperVoice.RunAsync", "PiperVoice.StopProcess", "PiperVoice.Synthesize",
        "WikipediaServer.GetAsync", "WikipediaServer.ReadAsync", "WikipediaServer.Start", "WikipediaServer.StopProcess",
        // What those need, from fixed addresses, and only with the right hash.
        "LocalSpeechEngine.GetRuntimeAsync", "PiperVoice.InstallPiperAsync", "PiperVoice.InstallPiperTtsAsync", "SafeZip.Extract", "VerifiedDownloader.DownloadAsync", "VerifiedDownloader.GetAsync",
        // Its own settings, keys, history and logs.
        "AppConfigStore.Load", "AppConfigStore.Save", "AppPaths.LogError", "AppSettings.BackUp", "AppSettings.Load", "AppSettings.Write", "Database.MoveAcross", "Database.Open", "Database.StartFreshAsync",
        "DatabaseKey.Save", "DatabaseKey.SetAside", "History.ImportRoutingLog", "Privacy.Rewrite", "SecretFile.Delete", "SecretFile.Save", "TokenCounter.Save", "VerifiedFiles.Save", "VoiceLog.Write",
        "MemoryFolder.SaveOutput", // its own results, in a folder only for those
        // Only the owner does these, with a button and a window of Windows. No rule may keep them from deleting what VoiceDash has about them.
        "KeptAnswers.ExportAsync", "Notebook.ExportAsync", "Privacy.Delete",
        // Only reads the file.
        "Browser.LastProfile", "Database.IsPlain", "MemoryFolder.Read", "TokenCounter.SafeLines", "VerifiedFiles.HashFile",
        // Asks GitHub which versions there are, so that the owner can be asked whether they want one.
        "Manager.AllAsync", "PublishedReleases.FindAsync",
        // Part of something that has looked at the permit.
        "Conversation.WriteAsync", // for a question, and to interrupt the answer
        "MemoryFolder.Write", // for a note, and its own results
        "PageFetcher.ConnectAsync",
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
        (typeof(IClaude), new ClaudeAssistant(), new FakeClaude()), (typeof(IClaude), new ClaudeCodeAssistant(), new FakeClaude()), (typeof(ICommandRunner), new CommandRunner(), new FakeCommands()),
        (typeof(IOnline), new Online(), new FakeOnline((_, _) => Task.FromResult<string?>(null), () => Task.FromResult(""), _ => Task.FromResult(""), (_, _) => Task.FromResult(""))),
        // These are the same in a test.
        (typeof(PageFetcher), new PageFetcher(), new PageFetcher()), (typeof(MemoryFolder), new MemoryFolder("x"), new MemoryFolder("x")), (typeof(Website), new Website("x", "x"), new Website("x", "x")),
    ];

    private static bool TakesPermit(MethodBase method) => method.GetParameters().Any(p => p.ParameterType == typeof(Permit));

    private static bool Touches(MemberInfo member) => member is ConstructorInfo { DeclaringType: { } made } maker ? made == typeof(FileStream) || made == typeof(StreamWriter) && maker.GetParameters()[0].ParameterType == typeof(string)
        : member is MethodInfo { DeclaringType: { } type, Name: var name } method && (
        method.Attributes.HasFlag(MethodAttributes.PinvokeImpl) ? !OnlyLook.Contains(name)
        : type == typeof(File) || type == typeof(Directory) || typeof(FileSystemInfo).IsAssignableFrom(type) ? Regex.IsMatch(name, "^(Write|Append|Create|Copy|Move|Replace|Delete|Set|set_|Encrypt|Decrypt|Open(?!Read|Text))")
        : type == typeof(ZipFile) || type == typeof(ZipFileExtensions) ? !name.StartsWith("OpenRead", StringComparison.Ordinal)
        : type == typeof(HttpClient) || type == typeof(HttpMessageInvoker) ? Regex.IsMatch(name, "^(Send|Get\\w+Async|GetAsync|Post|Put|Patch|Delete)")
        : type == typeof(Socket) ? Regex.IsMatch(name, "^(Connect|Send)")
        : type.Namespace?.StartsWith("Anthropic.Services", StringComparison.Ordinal) == true ? name.StartsWith("Create", StringComparison.Ordinal)
        : typeof(UpdateManager).IsAssignableFrom(type) ? method is { IsSpecialName: false, IsFamily: false }
        : type == typeof(Process) ? name is "Start" or "Kill" or "CloseMainWindow" or "get_StandardInput"
        : type == typeof(Processes) ? name == "get_Starter"
        : type == typeof(RegistryKey) ? Regex.IsMatch(name, "^(Set|Delete|Create)")
        : type == typeof(GlobalSystemMediaTransportControlsSession) ? Regex.IsMatch(name, "^Try(?!Get)")
        : type.IsImport ? name.StartsWith("Set", StringComparison.Ordinal) // a part of Windows, such as the volume
        : typeof(BasePattern).IsAssignableFrom(type) && method is { IsSpecialName: false, IsStatic: false }); // presses something in another program

    [Fact]
    public void Nothing_gets_out_without_a_permit() => StructureTests.Only(WithoutPermit, "This changes something outside VoiceDash or sends something, so it has to take a permit",
        TypeUse.Own.SelectMany(own => own).SelectMany(GetsOutWithoutPermit));

    private static IEnumerable<string> GetsOutWithoutPermit(Type type) =>
        from method in TypeUse.Methods(type)
        from use in TypeUse.Members(method)
        where Touches(use.Member)
        let written = WrittenAs(type, method)
        where !written.In.GetMembers(All).OfType<MethodBase>().Where(m => m.Name == written.Name).All(TakesPermit)
        select $"{written.In.Name}.{written.Name}";

    /// <summary>Having one isn't enough. These two only carry it.</summary>
    [Fact]
    public void Whoever_gets_a_permit_looks_at_it_before_doing_anything() => Assert.Equal([],
        TypeUse.Own.Where(own => own.Key != typeof(Permit) && own.Key != typeof(Ruling)).SelectMany(own => own).SelectMany(DoesntLookFirst));

    private static IEnumerable<string> DoesntLookFirst(Type type) =>
        from method in TypeUse.Methods(type)
        where TakesPermit(method) && method.GetMethodBody() is not null
        where Body(method).FirstOrDefault(member => Touches(member) || Looks(member)) is not { } first || Touches(first)
        select $"{type.Name}.{method.Name}";

    private static bool Looks(MemberInfo member) => member is MethodBase called && (TakesPermit(called) || called.DeclaringType == typeof(Permit) && called.Name is "Check" or "StillWanted" or "Again" or "Also");

    /// <summary>What a method does, in order. The compiler moves what a method does that waits, or what it hands on, to another one.</summary>
    private static IEnumerable<MemberInfo> Body(MethodBase method)
    {
        var body = method.GetCustomAttribute<AsyncStateMachineAttribute>() is { StateMachineType: var machine } ? machine.GetMethod("MoveNext", All)! : method;
        var members = TypeUse.Members(body).ToList();
        for (int i = 0; i < members.Count; i++)
        {
            if (members[i] is not (var does, MethodInfo part) || does != OpCodes.Ldftn || !part.Name.StartsWith('<')) { yield return members[i].Member; continue; }
            if (members.Skip(i + 1).Select(m => m.Member).OfType<MethodInfo>().FirstOrDefault() is { } to && TakesPermit(to)) yield return to; // what it's handed to looks first
            foreach (var inside in Body(part)) yield return inside;
        }
    }

    /// <summary>Ways around it that somebody could write without noticing.</summary>
    private static class Careless
    {
        public static void HasNone(string file) => File.Delete(file);
        public static async Task HasNoneAndWaits(HttpClient http, string page) { await Task.Yield(); await http.GetStringAsync(page); }
        public static Task HasNoneElsewhere(string file) => Task.Run(() => File.WriteAllText(file, "x"));
        public static void NeverLooks(Permit permit, string file) => File.Delete(file);
        public static async Task LooksAfterwards(Permit permit, string file) { await Task.Yield(); File.Delete(file); permit.StillWanted(); }
        public static void LooksAfterHandingItOn(Permit permit, string file) { Task.Run(() => File.Delete(file)); permit.StillWanted(); }
        public static void Careful(Permit permit, string file) { permit.StillWanted(); File.Delete(file); }
    }

    [Fact]
    public void A_way_around_it_is_found()
    {
        var types = typeof(Careless).GetNestedTypes(All).Append(typeof(Careless)).ToList();
        Assert.Equal(["Careless.HasNone", "Careless.HasNoneAndWaits", "Careless.HasNoneElsewhere"], types.SelectMany(GetsOutWithoutPermit).Distinct().Order());
        Assert.Equal(["Careless.LooksAfterHandingItOn", "Careless.LooksAfterwards", "Careless.NeverLooks"], types.SelectMany(DoesntLookFirst).Order());
    }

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
        Assert.Equal(Ports.Select(p => p.Port).Where(p => p.IsInterface).Distinct().Select(p => p.Name).Order(), TypeUse.Own.Select(o => o.Key).Where(t => t.IsInterface && t.GetMethods().Any(TakesPermit)).Select(t => t.Name).Order());
        foreach (var (port, real, standIn) in Ports)
            foreach (var door in port.GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(TakesPermit))
            {
                var name = $"{real.GetType().Name}.{door.Name}";
                // For the same reason:
                Assert.True(ChecksFirst(real.GetType().GetMethod(door.Name, door.GetParameters().Select(p => p.ParameterType).ToArray())!), $"{name} has to check the permit before it does anything.");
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
            if (member is MethodInfo { Name: "Check" } check && (check.DeclaringType == typeof(Policies) || check.DeclaringType == typeof(Permit))) return true;
            if (member is MethodInfo called && TakesPermit(called)) return ChecksFirst(called);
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
        : type == typeof(PolicyRules) ? Policies.Current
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
