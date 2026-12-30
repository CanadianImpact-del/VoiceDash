using System.Net.Http;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>The browser: searching, opening websites, and what's in its tabs.</summary>
internal sealed class Web(IDesktop desktop, PageFetcher pages, WindowWork windows, StopSwitch stop, Speaking speaking) : ICommandHandler, IToolHandler
{
    public IReadOnlyList<CommandKind> Kinds { get; } =
    [
        CommandKind.Search, CommandKind.OpenWebsite, CommandKind.NavigateTab, CommandKind.SiteSearch, CommandKind.FindInPage,
        CommandKind.Scroll, CommandKind.NewTab, CommandKind.CloseTab, CommandKind.SwitchTab, CommandKind.ListTabs,
    ];

    public IReadOnlyList<string> Tools { get; } =
        ["search", "open_website", "navigate_tab", "site_search", "find_in_page", "scroll", "new_tab", "close_tab", "switch_tab"];

    public Task<bool> RunAsync(VoiceCommand command, Phrase phrase)
    {
        var browser = command.Browser;
        return command.Kind switch
        {
            CommandKind.Search => Say(Search(command.Target, browser)),
            CommandKind.OpenWebsite => Say(Open(command.Target!, browser)),
            CommandKind.CloseTab => Say(desktop.CloseTab()),
            CommandKind.NewTab => int.TryParse(command.Text, out var n) && Math.Clamp(n, 1, 5) is > 1 and var count
                ? windows.SayAsync(() => NewTabs(count, command.Target)) : Say(desktop.NewTab(command.Target)),
            CommandKind.SwitchTab => InTab(() => SwitchTab(command.Target!, browser)),
            CommandKind.ListTabs => InTab(() => desktop.ListTabs(browser, countOnly: command.Text == "count")),
            CommandKind.Scroll => InTab(() => Scroll(command.Target!, command.Text, browser)),
            CommandKind.FindInPage => InTab(() => desktop.FindInPage(command.Target!, browser)),
            CommandKind.NavigateTab => InTab(() => Navigate(command.Target!, browser)),
            CommandKind.SiteSearch => InTab(() => SearchSite(command.Target!, command.Text, browser, phrase.Stop)),
            _ => throw new NotSupportedException($"{command.Kind}"),
        };

        Task<bool> Say((bool Ok, string Message) result) { speaking.Reply(result.Message); return Task.FromResult(true); }
        Task<bool> InTab(Func<(bool Ok, string Message)> action) => windows.SayAsync(action, phrase.PageLoads);
    }

    // Claude's own words already say what's happening.
    public async Task<ToolOutcome> RunAsync(ToolRequest request)
    {
        var (tool, target, browser) = request.Action;
        var pressed = stop.Token;
        return (tool switch
        {
            "search" => Search(target, browser),
            "open_website" => Open(target, browser),
            "new_tab" => desktop.NewTab(browser),
            "close_tab" => desktop.CloseTab(browser),
            "switch_tab" => desktop.SwitchTab(target, browser),
            "scroll" => Scroll(target, null, browser),
            "navigate_tab" => desktop.Navigate(AddressOf(target).Address, browser),
            "find_in_page" => desktop.FindInPage(target, browser),
            "site_search" => await windows.RunAsync(() => SearchSite(target, null, browser, pressed)), // it may have to wait for the page
            _ => throw new NotSupportedException(tool),
        }).ForModel();
    }

    private static Uri SearchFor(string words) => new("https://duckduckgo.com/?q=" + Uri.EscapeDataString(words));

    /// <summary>Where a website is. For a name that isn't an address ("my bank"), DuckDuckGo's "\" goes straight to the first result.</summary>
    private static (Uri Address, bool Known) AddressOf(string spoken) =>
        WebSites.Resolve(spoken) is { } known ? (known, true) : (SearchFor("\\" + spoken), false);

    /// <param name="query">Null for "search this": whatever the owner copied.</param>
    public (bool Ok, string Message) Search(string? query, string? browser = null)
    {
        bool fromClipboard = false;
        if (query is null)
        {
            try
            {
                if (System.Windows.Clipboard.ContainsText())
                {
                    var clip = string.Join(' ', System.Windows.Clipboard.GetText().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                    if (clip.Length > 0) { query = clip.Length > 300 ? clip[..300] : clip; fromClipboard = true; }
                }
            }
            catch (System.Runtime.InteropServices.COMException) { /* clipboard busy */ }
        }

        if (query is null)
            return (false, "What should I search for? Copy some text and say “search this”, or say “search for” and the words.");

        var (ok, used) = desktop.Open(SearchFor(query), browser);
        if (!ok) return (false, used);
        var where = browser is null ? "" : $" in {used}";
        return (true, fromClipboard ? $"Searching for what you copied{where}." : $"Searching for {query}{where}.");
    }

    public (bool Ok, string Message) Open(string spoken, string? browser)
    {
        var (address, known) = AddressOf(spoken);
        var (ok, used) = desktop.Open(address, browser);
        if (!ok) return (false, used);
        var where = browser is null ? "" : $" in {used}";
        return (true, known ? $"Opening {address.Host.Replace("www.", "")}{where}." : $"Opening the top result for {spoken}{where}.");
    }

    /// <summary>In the tab that's open.</summary>
    private (bool Ok, string Message) Navigate(string spoken, string? browser)
    {
        var (address, known) = AddressOf(spoken);
        var result = desktop.Navigate(address, browser);
        return result.Ok && !known ? (true, $"Going to the top result for {spoken}.") : result;
    }

    private (bool Ok, string Message) NewTabs(int count, string? browser)
    {
        for (int i = 0; i < count; i++)
        {
            var result = desktop.NewTab(browser);
            if (!result.Ok) return result;
            Thread.Sleep(i == 0 ? 1500 : 300); // the first may have to start the browser
        }
        return (true, $"Opened {count} new tabs.");
    }

    private (bool Ok, string Message) SwitchTab(string tab, string? browser)
    {
        var result = desktop.SwitchTab(tab, browser);
        bool byName = tab is not ("next" or "previous" or "last") && !tab.All(char.IsDigit);
        // "switch to Blender": no tab by that name, but an app window.
        if (result.Ok || !byName || browser is not null || desktop.Find(tab) is not { } window) return result;
        return desktop.BringToFront(window);
    }

    /// <summary>Scrolls the window you were using (or the browser named) like a mouse wheel.</summary>
    private (bool Ok, string Message) Scroll(string direction, string? amount, string? browser)
    {
        var window = browser is null ? desktop.Top() : desktop.Find(browser);
        if (window is null) return (false, browser is null ? "I don't see a window to scroll." : $"I don't see {browser} open.");
        return desktop.Scroll(window, direction, amount);
    }

    /// <summary>
    /// Uses a website's own search: "search YouTube for cats", or the site you're on ("in the search bar type pirates").
    /// Known sites go straight to their results; any other site gets the address its search form would submit to.
    /// Runs in line with the other window work, off the UI thread, so waiting for the page here is fine.
    /// </summary>
    private (bool Ok, string Message) SearchSite(string words, string? site, string? browser, CancellationToken stop)
    {
        var current = desktop.CurrentPage(browser);
        if (site is not null)
        {
            if (WebSites.Resolve(site) is not { } home || SiteSearch.ForKnownSite(home, words) is not { } results)
                return (false, $"I don't know how to search {site}.");
            var name = results.Host.Replace("www.", "");
            // Already on that site: search in the same tab. Otherwise open the results in a new one.
            if (current?.Address is { } now && SameSite(now, results))
                return desktop.Navigate(results, browser) is { Ok: false } failed ? failed : (true, $"Searching {name} for {words}.");
            return desktop.Open(results, browser) is { Ok: false } error ? error : (true, $"Searching {name} for {words}.");
        }

        if (current is null) return (false, "I don't see a browser window open.");
        if (current.Value.Address is not { } page || page.Scheme is not ("http" or "https"))
            return (false, "That tab isn't a website, so it has no search box. Say “search for …” to search the web instead.");

        var target = SiteSearch.ForKnownSite(page, words);
        if (target is null)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                target = SiteSearch.FromPageForm(pages.HtmlAsync(page, timeout.Token).GetAwaiter().GetResult(), page, words);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or NotSupportedException or IOException) { }
        }
        if (stop.IsCancellationRequested) return WindowWork.Stopped;
        if (target is null)
            return (false, $"I couldn't find a search box I can use on {page.Host.Replace("www.", "")}. Click in it, then say “type {words} and press enter”.");
        return desktop.Navigate(target, browser) is { Ok: false } nav ? nav : (true, $"Searching {page.Host.Replace("www.", "")} for {words}.");
    }

    private static bool SameSite(Uri a, Uri b)
    {
        static string Root(Uri u) => string.Join('.', u.Host.Split('.').TakeLast(2));
        return Root(a).Equals(Root(b), StringComparison.OrdinalIgnoreCase);
    }
}
