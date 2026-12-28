using System.Runtime.InteropServices;
using System.Windows.Automation;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>The real windows and keyboard, for <see cref="GuardedKeyboard"/>. Waits for windows, so use it off the UI thread.</summary>
public sealed class DesktopKeyboard : IKeyboardTarget
{
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(2);

    public WindowInfo? Top() => Desktop.Top() is { } w ? Desktop.Inspect(w.Hwnd) : null;
    public WindowInfo? Foreground() => Desktop.Inspect(Desktop.Foreground());

    public bool Focus(WindowInfo window)
    {
        if (!Desktop.Focus((IntPtr)window.Handle)) return false;
        Thread.Sleep(120); // the window gives the keyboard back to the box that had it
        return true;
    }

    public void Type(WindowInfo window, string text) => Desktop.TypeText((IntPtr)window.Handle, text);

    public void Press(WindowInfo window, string key) => Desktop.Press((IntPtr)window.Handle, key switch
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

    public FieldInfo Field() => FocusedField();

    /// <summary>The control with the keyboard, read through UI Automation. Unreadable when Windows or the app won't say.</summary>
    public static FieldInfo FocusedField()
    {
        // An app that hangs would hang the question too.
        var reading = Task.Run(Read);
        return reading.Wait(ReadTimeout) ? reading.Result : new FieldInfo(FieldKind.Unreadable);
    }

    private static FieldInfo Read()
    {
        try
        {
            if (AutomationElement.FocusedElement is not { } focused) return new FieldInfo(FieldKind.Unreadable);
            var c = focused.Current;
            string labeledBy = "";
            try { labeledBy = c.LabeledBy?.Current.Name ?? ""; }
            catch (Exception ex) when (IsGone(ex)) { }
            var label = string.Join(' ', new[] { c.Name, c.AutomationId, c.HelpText, labeledBy }.Where(s => !string.IsNullOrWhiteSpace(s)));
            if (c.IsPassword) return new FieldInfo(FieldKind.Password, label);

            bool textBox = c.ControlType == ControlType.Edit || c.ControlType == ControlType.Document || c.ControlType == ControlType.ComboBox;
            if (!textBox || !c.IsEnabled) return new FieldInfo(FieldKind.Unreadable, label);
            string value = "";
            if (focused.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern))
            {
                var current = ((ValuePattern)pattern).Current;
                // A web page itself is a read-only "document": the keyboard isn't in a box.
                if (current.IsReadOnly) return new FieldInfo(FieldKind.Unreadable, label);
                value = current.Value ?? "";
            }
            else if (c.ControlType == ControlType.ComboBox) return new FieldInfo(FieldKind.Unreadable, label);
            return new FieldInfo(FieldKind.Text, label, value.Length > 200 ? value[..200] : value);
        }
        catch (Exception ex) when (IsGone(ex)) { return new FieldInfo(FieldKind.Unreadable); }
    }

    private static bool IsGone(Exception ex) =>
        ex is ElementNotAvailableException or ElementNotEnabledException or InvalidOperationException or COMException or TimeoutException or ArgumentException;
}
