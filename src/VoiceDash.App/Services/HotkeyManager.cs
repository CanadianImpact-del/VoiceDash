using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace VoiceDash.App.Services;

/// <summary>Registers a system-wide hotkey (Ctrl+Alt+Space) that works even while VoiceDash is hidden.</summary>
public sealed class HotkeyManager : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int Id = 0x5644; // "VD"
    private const uint ModAlt = 0x1, ModControl = 0x2, ModNoRepeat = 0x4000;
    private const uint VkSpace = 0x20;

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private readonly HwndSource _source;
    public event Action? Pressed;
    public bool Registered { get; }

    public HotkeyManager(IntPtr windowHandle)
    {
        _source = HwndSource.FromHwnd(windowHandle) ?? throw new InvalidOperationException("Window has no handle.");
        _source.AddHook(Hook);
        // Fails if another app already owns Ctrl+Alt+Space; the app still works with the wake word.
        Registered = RegisterHotKey(windowHandle, Id, ModControl | ModAlt | ModNoRepeat, VkSpace);
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == Id)
        {
            Pressed?.Invoke();
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (Registered) UnregisterHotKey(_source.Handle, Id);
        _source.RemoveHook(Hook);
    }
}
