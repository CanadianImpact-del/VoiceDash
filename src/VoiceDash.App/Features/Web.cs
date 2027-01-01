using System.Net.Http;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>The browser: searching, opening websites, and what's in its tabs. What's said and what a model asks for are done by the same lines.</summary>
/// <param name="copied">The text the owner copied last.</param>
internal sealed class Web(IDesktop desktop, PageFetcher pages, Func<string> copied, WindowWork windows, LastRequest lastRequest, Speaking speaking) : IFeature
{
    public IReadOnlyList<Ability> Abilities =>
    [
        Both("search", (c, p) => Search(p, c.Target!, c.Browser)),
        Both("open_website", (c, p) => Open(p, c.Target!, c.Browser)),
        Both("new_tab", (c, p) => Opened(NewTabs(p, int.TryParse(c.Text, out var count) ? Math.Clamp(count, 1, 5) : 1, c.Target ?? c.Browser))),
        Both("close_tab", (c, p) => desktop.CloseTab(p, c.Browser)),
        Both("switch_tab", (c, p) => SwitchTab(p, c.Target!, c.Browser), onPage: true),
        Both("scroll", (c, p) => Scroll(p, c.Target!, c.Text, c.Browser), onPage: true),
        Both("find_in_page", (c, p) => desktop.FindInPage(p, c.Target!, c.Browser), onPage: true),
        Both("navigate_tab", (c, p) => Website(Navigate(p, c.Target!, c.Browser)), onPage: true),
        Both("site_search", (c, p) => Website(SearchSite(p, c.Target!, c.Text, c.Browser)), onPage: true),
        new(CommandKind.ListTabs, (c, _, _) => windows.SayAsync(() => desktop.ListTabs(c.Browser, countOnly: c.Text == "count"), onPage: true)),
    ];

    /// <summary>VoiceDash says how it went. A model only gets to know it: its own words already say what's happening.</summary>
    private Ability Both(string tool, Func<VoiceCommand, Permit, (bool Ok, string Message)> act, bool onPage = false) => new(tool,
        (command, _, ruling) =>
        {
            var permit = ruling.Permit;
            return command is { Kind: CommandKind.Search, Target: null } ? SearchCopiedAsync(permit, command.Browser) : windows.SayAsync(() => act(command, permit), onPage);
        },
        async (request, ruling) =>
        {
            var ((_, target, browser), permit) = (request.Action, ruling.Permit);
            return (await windows.RunAsync(() => act(new(CommandKind.None, target.Length > 0 ? target : null, Browser: browser), permit), onPage)).ForModel();
        });

    /// <summary>"Search this".</summary>
    private Task<bool> SearchCopiedAsync(Permit permit, string? browser)
    {
        if (WhatWasCopied() is { Length: > 0 } words) return windows.SayAsync(() => Search(permit, words, browser, "what you copied"));
        speaking.Reply("What should I search for? Copy some text and say “search this”, or say “search for” and the words.");
        return Task.FromResult(true);
    }

    /// <summary>What needs the page that's there now gives it a moment to load first.</summary>
    private (bool Ok, string Message) Opened((bool Ok, string Message) result)
    {
        if (result.Ok) windows.PageOpened();
        return result;
    }

    /// <summary>The same for a website, which gets the owner's words.</summary>
    private (bool Ok, string Message) Website((bool Ok, string Message) result)
    {
        if (result.Ok) lastRequest.Sent("what you asked for", LastRequest.Browser);
        return Opened(result);
    }

    private static Uri SearchFor(string words) => new("https://duckduckgo.com/?q=" + Uri.EscapeDataString(words));

    /// <summary>Where a website is. For a name that isn't an address ("my bank"), DuckDuckGo's "\" goes straight to the first result.</summary>
    private static (Uri Address, bool Known) AddressOf(string spoken) =>
        WebSites.Resolve(spoken) is { } known ? (known, true) : (SearchFor("\\" + spoken), false);

    /// <summary>For "search this", on one line and not too long. Empty when it's nothing, or something else than text.</summary>
    private string WhatWasCopied()
    {
        try
        {
            var words = string.Join(' ', copied().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return words.Length > 300 ? words[..300] : words;
        }
        catch (System.Runtime.InteropServices.COMException) { return ""; } // another program is busy with the clipboard
    }

    /// <param name="called">How to say what's searched for, when that isn't by the words themselves.</param>
    public (bool Ok, string Message) Search(Permit permit, string words, string? browser = null, string? called = null)
    {
        var (ok, used) = Website(desktop.Open(permit, SearchFor(words), browser));
        return ok ? (true, $"Searching for {called ?? words}{(browser is null ? "" : $" in {used}")}.") : (false, used);
    }

    public (bool Ok, string Message) Open(Permit permit, string spoken, string? browser)
    {
        var (address, known) = AddressOf(spoken);
        var (ok, used) = Website(desktop.Open(permit, address, browser));
        if (!ok) return (false, used);
        var where = browser is null ? "" : $" in {used}";
        return (true, known ? $"Opening {address.Host.Replace("www.", "")}{where}." : $"Opening the top result for {spoken}{where}.");
    }

    /// <summary>In the tab that's open.</summary>
    private (bool Ok, string Message) Navigate(Permit permit, string spoken, string? browser)
    {
        var (address, known) = AddressOf(spoken);
        var result = desktop.Navigate(permit, address, browser);
        return result.Ok && !known ? (true, $"Going to the top result for {spoken}.") : result;
    }

    private (bool Ok, string Message) NewTabs(Permit permit, int count, string? browser)
    {
        for (int i = 1; i < count; i++)
        {
            if (desktop.NewTab(permit.Again(), browser) is { Ok: false } failed) return failed;
            Thread.Sleep(i == 1 ? 1500 : 300); // the first may have to start the browser
        }
        var last = desktop.NewTab(permit, browser);
        return last.Ok && count > 1 ? (true, $"Opened {count} new tabs.") : last;
    }

    private (bool Ok, string Message) SwitchTab(Permit permit, string tab, string? browser)
    {
        var result = desktop.SwitchTab(permit, tab, browser);
        bool byName = tab is not ("next" or "previous" or "last") && !tab.All(char.IsDigit);
        // "switch to Blender": no tab by that name, but an app window.
        if (result.Ok || !byName || browser is not null || desktop.Find(tab) is not { } window) return result;
        return desktop.BringToFront(permit.Also(PolicyAction.WindowControl), window);
    }

    /// <summary>Scrolls the window you were using (or the browser named) like a mouse wheel.</summary>
    private (bool Ok, string Message) Scroll(Permit permit, string direction, string? amount, string? browser)
    {
        var window = browser is null ? desktop.Top() : desktop.Find(browser);
        if (window is null) return (false, browser is null ? "I don't see a window to scroll." : $"I don't see {browser} open.");
        return desktop.Scroll(permit, window, direction, amount);
    }

    /// <summary>
    /// Uses a website's own search: "search YouTube for cats", or the site you're on ("in the search bar type pirates").
    /// Known sites go straight to their results; any other site gets the address its search form would submit to.
    /// This runs off the UI thread, so waiting for the page here is fine.
    /// </summary>
    private (bool Ok, string Message) SearchSite(Permit permit, string words, string? site, string? browser)
    {
        var current = desktop.CurrentPage(browser);
        if (site is not null)
        {
            if (WebSites.Resolve(site) is not { } home || SiteSearch.ForKnownSite(home, words) is not { } results)
                return (false, $"I don't know how to search {site}.");
            var name = results.Host.Replace("www.", "");
            // Already on that site: search in the same tab. Otherwise open the results in a new one.
            if (current?.Address is { } now && SameSite(now, results))
                return desktop.Navigate(permit, results, browser) is { Ok: false } failed ? failed : (true, $"Searching {name} for {words}.");
            return desktop.Open(permit, results, browser) is { Ok: false } error ? error : (true, $"Searching {name} for {words}.");
        }

        if (current is null) return (false, "I don't see a browser window open.");
        if (current.Value.Address is not { } page || page.Scheme is not ("http" or "https"))
            return (false, "That tab isn't a website, so it has no search box. Say “search for …” to search the web instead.");

        var target = SiteSearch.ForKnownSite(page, words);
        if (target is null)
        {
            try { target = SiteSearch.FromPageForm(lastRequest.PageAsync(pages.HtmlAsync(permit.Again(), page, Policies.Current, permit.By.Stop)).GetAwaiter().GetResult(), page, words); }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or NotSupportedException or IOException) { }
        }
        permit.StillWanted();
        if (target is null)
            return (false, $"I couldn't find a search box I can use on {page.Host.Replace("www.", "")}. Click in it, then say “type {words} and press enter”.");
        return desktop.Navigate(permit, target, browser) is { Ok: false } nav ? nav : (true, $"Searching {page.Host.Replace("www.", "")} for {words}.");
    }

    private static bool SameSite(Uri a, Uri b)
    {
        static string Root(Uri u) => string.Join('.', u.Host.Split('.').TakeLast(2));
        return Root(a).Equals(Root(b), StringComparison.OrdinalIgnoreCase);
    }
}
