using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace VoiceDash.App.Services;

/// <summary>
/// Live readings for the System Overview panel: processor, memory, system drive, network speed and time since
/// Windows started. Read every two seconds, only while the window is showing.
/// </summary>
public sealed class SystemStats : Observable
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private ulong _idle, _kernel, _user;
    private long _netBytes;
    private DateTime _netAt;

    public SystemStats()
    {
        _timer.Tick += (_, _) => Read();
        Read();
    }

    public int Cpu { get; private set; }
    public int Memory { get; private set; }
    public int Disk { get; private set; }
    public string Network { get; private set; } = "—";
    public string Uptime { get; private set; } = "—";

    /// <summary>How busy the PC is overall: the average of processor and memory use.</summary>
    public int Load => (Cpu + Memory) / 2;

    /// <summary>The ring around Load: 0 to 360 degrees.</summary>
    public double LoadAngle => Math.Clamp(Load, 0, 100) * 3.6;

    public bool Running
    {
        set { if (value) { Read(); _timer.Start(); } else _timer.Stop(); }
    }

    private void Read()
    {
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            ulong i = Ticks(idle), k = Ticks(kernel), u = Ticks(user);
            ulong total = (k - _kernel) + (u - _user); // kernel time includes idle time
            if (_kernel != 0 && total > 0) Cpu = (int)Math.Round(100.0 * (total - (i - _idle)) / total);
            (_idle, _kernel, _user) = (i, k, u);
        }

        var mem = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (GlobalMemoryStatusEx(ref mem)) Memory = (int)mem.MemoryLoad;

        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
            Disk = (int)Math.Round(100.0 * (drive.TotalSize - drive.TotalFreeSpace) / drive.TotalSize);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }

        try
        {
            long bytes = 0;
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var s = nic.GetIPv4Statistics();
                bytes += s.BytesReceived + s.BytesSent;
            }
            var now = DateTime.UtcNow;
            if (_netBytes > 0 && bytes >= _netBytes)
            {
                double bitsPerSecond = (bytes - _netBytes) * 8 / Math.Max(0.5, (now - _netAt).TotalSeconds);
                Network = bitsPerSecond >= 1e6 ? $"{bitsPerSecond / 1e6:0.0} Mbps" : $"{bitsPerSecond / 1e3:0} Kbps";
            }
            (_netBytes, _netAt) = (bytes, now);
        }
        catch (NetworkInformationException) { }

        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        Uptime = up.TotalDays >= 1 ? $"{(int)up.TotalDays}d {up.Hours}h" : $"{up.Hours}h {up.Minutes}m";

        foreach (var name in new[] { nameof(Cpu), nameof(Memory), nameof(Disk), nameof(Network), nameof(Uptime), nameof(Load), nameof(LoadAngle) })
            Raise(name);
    }

    private static ulong Ticks(FileTime t) => ((ulong)t.High << 32) | t.Low;

    [StructLayout(LayoutKind.Sequential)] private struct FileTime { public uint Low, High; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
