using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using VoiceDash.Core;
using Windows.Devices.Enumeration;
using Windows.Media.Control;
using PlaybackStatus = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace VoiceDash.App.Services;

/// <param name="MinutesLeft">Null while charging, or when Windows doesn't know yet.</param>
public sealed record BatteryLevel(int Percent, bool PluggedIn, int? MinutesLeft);

/// <summary>The PC itself: its volume, players, screen, battery and lock, and what Windows says about interrupting the user.</summary>
public interface IWindowsControls
{
    /// <summary>0 to 100 and whether it's muted. Null without a speaker.</summary>
    (int Percent, bool Muted)? Volume();
    bool SetVolume(Permit permit, int percent);
    bool Mute(Permit permit, bool on);
    /// <summary>Presses a button of whatever is playing. Null when there's no player.</summary>
    Task<(bool Ok, string Player)?> MediaAsync(Permit permit, string action);
    /// <summary>Is something other than Spotify playing, and Spotify not?</summary>
    Task<bool> PlayingElsewhereAsync();
    /// <summary>0 to 100, or null when the screen can't be controlled.</summary>
    int? Brightness();
    bool SetBrightness(Permit permit, int percent);
    BatteryLevel? Battery();
    bool Lock(Permit permit);
    bool Locked { get; }
    bool DoNotDisturb { get; }
    bool MicUsedByOtherApp { get; }
    /// <summary>The microphone's level in Windows. Null when there's none. Only ever read.</summary>
    (int Percent, bool Muted)? MicLevel();
    void Chime();
}

public sealed class WindowsControls : IWindowsControls
{
    // ---------- sound ----------

    public (int Percent, bool Muted)? Volume() => Endpoint(capture: false, Read);
    public (int Percent, bool Muted)? MicLevel() => Endpoint(capture: true, Read);

    public bool SetVolume(Permit permit, int percent)
    {
        Policies.Check(permit, PolicyAction.Media);
        return Endpoint<bool?>(false, v =>
        {
            var none = Guid.Empty;
            Check(v.SetMasterVolumeLevelScalar(Math.Clamp(percent, 0, 100) / 100f, ref none));
            if (percent > 0) Check(v.SetMute(false, ref none)); // "volume to 40" while muted means to hear something
            return true;
        }) == true;
    }

    public bool Mute(Permit permit, bool on)
    {
        Policies.Check(permit, PolicyAction.Media);
        return Endpoint<bool?>(false, v => { var none = Guid.Empty; Check(v.SetMute(on, ref none)); return true; }) == true;
    }

    private static (int, bool)? Read(IAudioEndpointVolume v)
    {
        Check(v.GetMasterVolumeLevelScalar(out var level));
        Check(v.GetMute(out var muted));
        return ((int)Math.Round(level * 100), muted);
    }

    /// <summary>The ID of the microphone Windows uses at the moment. Null when there's none.</summary>
    internal static string? DefaultMicrophone() => Device(capture: true, d => { Check(d.GetId(out var id)); return id; });

    /// <summary>Do Windows' privacy settings keep the microphone from desktop programs?</summary>
    internal static bool MicrophoneBlocked()
    {
        try { return DeviceAccessInformation.CreateFromDeviceClass(DeviceClass.AudioCapture).CurrentStatus is DeviceAccessStatus.DeniedByUser or DeviceAccessStatus.DeniedBySystem; }
        catch (Exception) { return false; } // a Windows that can't tell: then opening it shows
    }

    private static T? Endpoint<T>(bool capture, Func<IAudioEndpointVolume, T?> use)
    {
        object? volume = null;
        try
        {
            return Device(capture, d =>
            {
                var id = typeof(IAudioEndpointVolume).GUID;
                Check(d.Activate(ref id, 23, IntPtr.Zero, out volume));
                return use((IAudioEndpointVolume)volume);
            });
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { AppPaths.LogError("The volume", ex); return default; }
        finally { if (volume is not null) Marshal.ReleaseComObject(volume); }
    }

    /// <summary>For the speaker or microphone Windows uses at the moment.</summary>
    private static T? Device<T>(bool capture, Func<IMMDevice, T?> use)
    {
        object? enumerator = null, device = null;
        try
        {
            enumerator = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))!);
            if (((IMMDeviceEnumerator)enumerator!).GetDefaultAudioEndpoint(capture ? 1 : 0, 1, out var found) != 0) return default;
            device = found;
            return use(found);
        }
        finally { foreach (var com in new[] { device, enumerator }) if (com is not null) Marshal.ReleaseComObject(com); }
    }

    private static void Check(int result) => Marshal.ThrowExceptionForHR(result);

    public void Chime() => System.Media.SystemSounds.Exclamation.Play();

    // ---------- players ----------

    public async Task<(bool Ok, string Player)?> MediaAsync(Permit permit, string action)
    {
        Policies.Check(permit, PolicyAction.Media);
        var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        var sessions = manager.GetSessions().ToList();
        // The one that's playing, or else the one Windows would control with the media keys.
        var session = sessions.FirstOrDefault(IsPlaying) ?? manager.GetCurrentSession() ?? sessions.FirstOrDefault();
        if (session is null) return null;
        bool ok = action switch
        {
            "play" => IsPlaying(session) || await session.TryPlayAsync(),
            "pause" => !IsPlaying(session) || await session.TryPauseAsync(),
            "next" => await session.TrySkipNextAsync(),
            _ => await session.TrySkipPreviousAsync(),
        };
        return (ok, session.SourceAppUserModelId);
    }

    public async Task<bool> PlayingElsewhereAsync()
    {
        var playing = (await GlobalSystemMediaTransportControlsSessionManager.RequestAsync()).GetSessions().Where(IsPlaying).ToList();
        return playing.Count > 0 && !playing.Any(s => s.SourceAppUserModelId.Contains("spotify", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsPlaying(GlobalSystemMediaTransportControlsSession s) => s.GetPlaybackInfo()?.PlaybackStatus == PlaybackStatus.Playing;

    // ---------- screen ----------

    private const uint SupportedBrightness = 0x230494, QueryBrightness = 0x230498, ChangeBrightness = 0x23049C;

    public int? Brightness()
    {
        using var screen = OpenScreen();
        var now = new byte[3]; // policy, on mains, on battery
        if (screen.IsInvalid || !DeviceIoControl(screen, QueryBrightness, null, 0, now, 3, out int got, IntPtr.Zero) || got < 3) return null;
        return now[OnMains ? 1 : 2];
    }

    public bool SetBrightness(Permit permit, int percent)
    {
        Policies.Check(permit, PolicyAction.System);
        using var screen = OpenScreen();
        var levels = new byte[256];
        if (screen.IsInvalid || !DeviceIoControl(screen, SupportedBrightness, null, 0, levels, levels.Length, out int count, IntPtr.Zero) || count == 0) return false;
        var nearest = levels[..count].MinBy(l => Math.Abs(l - percent));
        return DeviceIoControl(screen, ChangeBrightness, [3, nearest, nearest], 3, null, 0, out _, IntPtr.Zero);
    }

    private static SafeFileHandle OpenScreen() => CreateFile(@"\\.\LCD", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);

    // ---------- battery and lock ----------

    private static bool OnMains => !GetSystemPowerStatus(out var p) || p.Line == 1;

    public BatteryLevel? Battery() =>
        GetSystemPowerStatus(out var p) && p.Percent <= 100 && (p.Flag & 128) == 0
            ? new BatteryLevel(p.Percent, p.Line == 1, p.Line == 1 || p.SecondsLeft < 0 ? null : p.SecondsLeft / 60)
            : null;

    public bool Lock(Permit permit)
    {
        Policies.Check(permit, PolicyAction.System);
        return LockWorkStation();
    }

    public bool Locked
    {
        get
        {
            if (!WTSQuerySessionInformation(IntPtr.Zero, -1, 25, out var info, out int size)) return false;
            // WTSINFOEXW: the level, then the session, its state and its flags. 0 is locked.
            try { return size >= 16 && Marshal.ReadInt32(info) == 1 && Marshal.ReadInt32(info, LevelOffset + 8) == 0; }
            finally { WTSFreeMemory(info); }
        }
    }

    private const int LevelOffset = 8; // the data holds 64-bit times, so it starts at a multiple of 8

    // ---------- may it speak or listen ----------

    public bool DoNotDisturb
    {
        get
        {
            // 2 to 4: full screen, a game or a presentation. 6: quiet hours.
            if (SHQueryUserNotificationState(out int state) == 0 && state is >= 2 and <= 4 or 6) return true;
            try
            {
                // Windows has no documented way to ask about Do Not Disturb itself. This is what its own settings page shows: 0 is off.
                ulong name = 0x0D83063EA3BF1C75;
                int size = 4;
                return NtQueryWnfStateData(ref name, IntPtr.Zero, IntPtr.Zero, out _, out int profile, ref size) == 0 && size >= 4 && profile > 0;
            }
            catch (EntryPointNotFoundException) { return false; }
        }
    }

    public bool MicUsedByOtherApp
    {
        get
        {
            const string path = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
            var own = (Environment.ProcessPath ?? "").Replace('\\', '#');
            try
            {
                using var root = Registry.CurrentUser.OpenSubKey(path);
                return root is not null && InUse(root);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }

            // An app that's using it has a start time and no stop time.
            bool InUse(RegistryKey key) => key.GetSubKeyNames().Any(name =>
            {
                using var app = key.OpenSubKey(name);
                if (app is null || name.Equals(own, StringComparison.OrdinalIgnoreCase)) return false;
                return app.GetValue("LastUsedTimeStart") is long and > 0 && app.GetValue("LastUsedTimeStop") is long and 0 || InUse(app);
            });
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus { public byte Line, Flag, Percent, Saver; public int SecondsLeft, SecondsFull; }

    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out PowerStatus status);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool LockWorkStation();
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
    [DllImport("ntdll.dll")] private static extern int NtQueryWnfStateData(ref ulong name, IntPtr type, IntPtr scope, out int stamp, out int data, ref int size);
    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "WTSQuerySessionInformationW")] private static extern bool WTSQuerySessionInformation(IntPtr server, int session, int what, out IntPtr info, out int size);
    [DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(IntPtr memory);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? input, int inputSize, byte[]? output, int outputSize, out int returned, IntPtr overlapped);

    // The first methods of the interfaces, in their order; the rest isn't needed.
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int states, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid id, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        [PreserveSig] int OpenPropertyStore(int access, out IntPtr properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr client);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr client);
        [PreserveSig] int GetChannelCount(out int count);
        [PreserveSig] int SetMasterVolumeLevel(float decibels, ref Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float decibels);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(int channel, float decibels, ref Guid context);
        [PreserveSig] int SetChannelVolumeLevelScalar(int channel, float level, ref Guid context);
        [PreserveSig] int GetChannelVolumeLevel(int channel, out float decibels);
        [PreserveSig] int GetChannelVolumeLevelScalar(int channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
