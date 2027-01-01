using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>The links and buttons of the page in the user's browser, through UI Automation. Slow on big pages, so use it off the UI thread.</summary>
public sealed class BrowserPage : IPageTarget
{
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(12), LoadTimeout = TimeSpan.FromSeconds(5), ClickTimeout = TimeSpan.FromSeconds(3);

    private static readonly Condition Clickable = new OrCondition(new[]
        { ControlType.Hyperlink, ControlType.Button, ControlType.SplitButton, ControlType.MenuItem, ControlType.TabItem, ControlType.CheckBox, ControlType.RadioButton }
        .Select(t => (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, t)).ToArray());

    public PageView? Read(string? browser)
    {
        if (Browser.WindowOf(browser) is not var (hwnd, name)) return null;
        if (Desktop.Inspect(hwnd) is not { } window) return null;
        if (ActionPolicy.WindowProblem(window) is { } problem) throw new InputRefusedException(problem);

        // A page that hangs would hang everything after it too.
        var reading = Task.Run(() => ReadPage(hwnd));
        if (!reading.Wait(ReadTimeout)) throw new InputRefusedException("That page takes too long to read, so I can't click on it.");
        var (address, items) = reading.Result;
        return new PageView(window, name, address, items);
    }

    /// <summary>Browsers only make this list once somebody asks for it, so the first time it takes a moment.</summary>
    internal static (Uri? Address, List<PageItem> Items) ReadPage(IntPtr hwnd)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            Uri? address = null;
            List<PageItem> items = [];
            try
            {
                if (WebDocument(AutomationElement.FromHandle(hwnd)) is var (document, uri)) (address, items) = (uri, ItemsOf(document));
            }
            catch (Exception ex) when (IsGone(ex)) { } // the page changed while it was read
            if (items.Count > 0 || clock.Elapsed > LoadTimeout) return (address, items);
            Thread.Sleep(300);
        }
    }

    /// <summary>The website itself: the largest document with a web address, so not developer tools, side panels or settings.</summary>
    private static (AutomationElement Document, Uri Address)? WebDocument(AutomationElement window)
    {
        (AutomationElement, Uri)? best = null;
        double largest = 0;
        foreach (AutomationElement d in window.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document)))
        {
            if (!d.TryGetCurrentPattern(ValuePattern.Pattern, out var value)) continue;
            if (!Uri.TryCreate(((ValuePattern)value).Current.Value, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) continue;
            var r = d.Current.BoundingRectangle;
            double size = r.IsEmpty ? 0 : r.Width * r.Height;
            if (best is not null && size <= largest) continue;
            (best, largest) = ((d, uri), size);
        }
        return best;
    }

    private static List<PageItem> ItemsOf(AutomationElement document)
    {
        // Everything in one go: asking each element by itself takes seconds.
        var request = new CacheRequest();
        foreach (var p in new[] { AutomationElement.NameProperty, AutomationElement.ControlTypeProperty, AutomationElement.IsOffscreenProperty, AutomationElement.IsEnabledProperty, ValuePattern.ValueProperty })
            request.Add(p);
        AutomationElementCollection found;
        using (request.Activate()) found = document.FindAll(TreeScope.Descendants, Clickable);

        var items = new List<PageItem>();
        foreach (AutomationElement e in found)
        {
            var c = e.Cached;
            if (!c.IsEnabled || string.IsNullOrWhiteSpace(c.Name)) continue;
            bool link = c.ControlType == ControlType.Hyperlink;
            var address = link ? e.GetCachedPropertyValue(ValuePattern.ValueProperty) as string ?? "" : "";
            items.Add(new PageItem(c.Name.Trim(), link ? PageItemKind.Link : PageItemKind.Button, address, !c.IsOffscreen, e));
        }
        return items;
    }

    public bool Click(Permit permit, PageView page, PageItem item)
    {
        Policies.Check(permit, PolicyAction.ClickPage, page.Window, item.IsTitle ? "" : item.Name);
        var hwnd = (IntPtr)page.Window.Handle;
        if (!Desktop.Focus(permit, hwnd)) throw new InputRefusedException($"I couldn't switch to {page.Browser}. Click on it and try again.");
        bool clicked = false;
        Desktop.Gate.Send(permit, () =>
        {
            if (Desktop.Foreground() != hwnd) throw new InputRefusedException("Another window came to the front, so I stopped.");
            // Some pages answer a click only after a question of their own is closed. By then it has been clicked.
            var clicking = Task.Run(() => Press(permit, (AutomationElement)item.Handle!, item.Name));
            clicked = Task.WaitAny([clicking], ClickTimeout) < 0 || clicking.GetAwaiter().GetResult();
        });
        return clicked;
    }

    private static bool Press(Permit permit, AutomationElement e, string name)
    {
        try
        {
            if (e.Current.Name.Trim() != name) return false; // it became something else
            permit.StillWanted(); // finding it can take a while
            if (e.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke)) ((InvokePattern)invoke).Invoke();
            else if (e.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle)) ((TogglePattern)toggle).Toggle();
            else if (e.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var select)) ((SelectionItemPattern)select).Select();
            else if (e.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var expand)) ((ExpandCollapsePattern)expand).Expand();
            else return false;
            return true;
        }
        catch (Exception ex) when (IsGone(ex)) { return false; }
    }

    private static bool IsGone(Exception ex) =>
        ex is ElementNotAvailableException or ElementNotEnabledException or InvalidOperationException or COMException or TimeoutException or ArgumentException;
}
