using System.Runtime.InteropServices;
using System.Windows.Automation;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>The control that has the keyboard, read through UI Automation.</summary>
public static class FocusedBox
{
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(2);

    /// <summary>Unreadable when Windows or the app won't say.</summary>
    public static FieldInfo Read()
    {
        // An app that hangs would hang the question too.
        var reading = Task.Run(Ask);
        return reading.Wait(ReadTimeout) ? reading.Result : new FieldInfo(FieldKind.Unreadable);
    }

    private static FieldInfo Ask()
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
