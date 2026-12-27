using System.Runtime.InteropServices;

namespace VoiceDash.App.Tests;

/// <summary>Asks Windows which programs have a file open, so a test that fails over one can say who it was.</summary>
internal static class FileHolders
{
    public static string Of(string file)
    {
        if (RmStartSession(out var session, 0, Guid.NewGuid().ToString("N")) != 0) return "unknown";
        try
        {
            uint count = 10;
            var found = new ProcessInfo[count];
            if (RmRegisterResources(session, 1, [file], 0, IntPtr.Zero, 0, null) != 0 || RmGetList(session, out _, ref count, found, out _) != 0) return "unknown";
            return count == 0 ? "nobody any more" : string.Join(", ", found.Take((int)count).Select(p => p.Id == Environment.ProcessId ? "these tests" : p.Name));
        }
        finally { _ = RmEndSession(session); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessInfo
    {
        public int Id;
        public System.Runtime.InteropServices.ComTypes.FILETIME Started;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Service;
        public int Type;
        public uint Status, Session;
        [MarshalAs(UnmanagedType.Bool)] public bool Restartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint session, int flags, string key);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint session, uint files, string[] names, uint apps, IntPtr processes, uint services, string[]? serviceNames);
    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(uint session, out uint needed, ref uint count, [In, Out] ProcessInfo[] found, out uint reasons);
    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint session);
}
