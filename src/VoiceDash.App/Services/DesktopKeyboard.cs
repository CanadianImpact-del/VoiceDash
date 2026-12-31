using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>The real windows and keyboard, for <see cref="GuardedKeyboard"/>. Waits for windows, so use it off the UI thread.</summary>
public sealed class DesktopKeyboard : IKeyboardTarget
{
    public WindowInfo? Top() => Desktop.Top() is { } w ? Desktop.Inspect(w.Hwnd) : null;
    public WindowInfo? Foreground() => Desktop.Inspect(Desktop.Foreground());

    public bool Focus(Permit permit, WindowInfo window)
    {
        Policies.Check(permit, PolicyAction.WindowControl, window);
        if (!Desktop.Focus(permit, (IntPtr)window.Handle)) return false;
        Thread.Sleep(120); // the window gives the keyboard back to the box that had it
        return true;
    }

    public void Type(Permit permit, WindowInfo window, string text)
    {
        Policies.Check(permit, PolicyAction.TypeText, window, text);
        Desktop.TypeText(permit, (IntPtr)window.Handle, text);
    }

    public void Press(Permit permit, WindowInfo window, string key)
    {
        Policies.Check(permit, key == "enter" ? PolicyAction.PressEnter : PolicyAction.PressKey, window, key: key);
        Desktop.Press(permit, (IntPtr)window.Handle, key switch
        {
            "enter" => Desktop.VkReturn,
            "tab" => Desktop.VkTab,
            "escape" => Desktop.VkEscape,
            "backspace" => Desktop.VkBack,
            "space" => Desktop.VkSpace,
            "delete" => Desktop.VkDelete,
            "up" => Desktop.VkUp,
            "down" => Desktop.VkDown,
            "left" => Desktop.VkLeft,
            "right" => Desktop.VkRight,
            _ => throw new ArgumentOutOfRangeException(nameof(key)),
        });
    }

    public FieldInfo Field() => FocusedBox.Read();
}
