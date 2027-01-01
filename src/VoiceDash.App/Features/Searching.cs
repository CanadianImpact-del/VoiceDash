using System.Globalization;
using System.Net;
using System.Net.Http;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>
/// Searches the web without a browser and without a model, and puts what was found on the dashboard's cards. A model may ask for a search too, but only
/// hears that it's there. What can't be shown that way opens in the browser.
/// </summary>
/// <param name="inBrowser">Opens a search there: the words, which browser, how to call them, and whether it's for pictures.</param>
/// <param name="copied">The text the owner copied last.</param>
internal sealed class Searching(AppSettings settings, IOnline online, Cards cards, Func<Permit, string, string?, string?, bool, (bool Ok, string Message)> inBrowser, Func<string> copied,
    WindowWork windows, LastRequest lastRequest, Speaking speaking) : IFeature
{
    // You.com lets everybody search, but not all at once. The next moment it mostly works.
    private static readonly double[] Pauses = [0.6, 1.2, 2.4];

    public IReadOnlyList<Ability> Abilities =>
    [
        new("search", (c, _, r) => ForOwnerAsync(c, r.Permit), (request, r) => ForModelAsync(request.Action, r.Permit)),
        new(CommandKind.Card, async (c, _, r) =>
        {
            if (await AboutCardsAsync(c, r.By) is { Length: > 0 } answer) speaking.Reply(answer);
            return true;
        }),
    ];

    // ---------- the cards that are there ----------

    /// <summary>What the words mean as long as there are cards. Null when they're about something else.</summary>
    /// <param name="otherwise">What they mean without any.</param>
    public VoiceCommand? Means(string words, IReadOnlyList<VoiceCommand> otherwise) => cards.Items.Count == 0 ? null
        : otherwise is [{ Kind: CommandKind.Scroll, Browser: null } scroll] && cards.Scrolls ? new(CommandKind.Card, scroll.Target, Detail: scroll.Text)
        : CardPhrases.Parse(words);

    /// <returns>What to say about it.</returns>
    private async Task<string> AboutCardsAsync(VoiceCommand c, Asker by)
    {
        if (c.Target is "down" or "up" or "top" or "bottom")
        {
            cards.Scroll(c.Target, c.Detail);
            return c.Target is "down" or "up" ? $"Scrolled {c.Target}." : $"At the {c.Target}.";
        }
        if (c.Target == "all" || c.Target == "close one" && cards.Open is not null) { cards.Back(); return "Here are all of them."; }
        if (c.Target is "close" or "close one") { cards.Close(); return "Okay."; }
        var which = c switch
        {
            { Target: "next" } => cards.Neighbour(1),
            { Target: "previous" } => cards.Neighbour(-1),
            { Detail: null } => cards.Open,
            { Detail: "last" } => cards.Items[^1],
            _ => cards.Items.FirstOrDefault(i => i.Number.ToString(CultureInfo.InvariantCulture) == c.Detail),
        };
        if (which is null) return c.Detail is null ? "Which one? Say for example “open the second one in the browser”." : cards.Items.Count == 1 ? "There's only one." : $"There are only {cards.Items.Count}.";
        return c.Target == "browser" ? cards.InBrowser(which) : (await cards.ChooseAsync(which, by)).Say;
    }

    // ---------- finding more ----------

    /// <param name="Called">How to say what's searched for.</param>
    private sealed record Wish(string Words, string Called, SearchKind Kind, string? Browser = null, bool InBrowser = false)
    {
        public bool Pictures => Kind == SearchKind.Pictures;
        /// <summary>"pictures of cars".</summary>
        public string Said => $"{Kind switch { SearchKind.Pictures => "pictures of", SearchKind.News => "news about", _ => "results for" }} {Called}";
    }

    /// <param name="Answer">What to say about it: nothing when the owner closed it meanwhile. Without an answer it's for the browser.</param>
    /// <param name="Problem">Why, when something went wrong.</param>
    private readonly record struct Result(string? Answer, string? Problem = null, int Found = 0);

    private async Task<bool> ForOwnerAsync(VoiceCommand c, Permit permit)
    {
        var words = c.Target ?? WhatWasCopied();
        if (words.Length == 0)
        {
            speaking.Reply("What should I search for? Copy some text and say “search this”, or say “search for” and the words.");
            return true;
        }
        return await ShowAsync(permit, new(words, c.Target is null ? "what you copied" : words, c.Text == SearchPhrases.Pictures ? SearchKind.Pictures : SearchKind.Pages,
            c.Browser, c.Browser is not null || c.Detail == SearchPhrases.InBrowser));
    }

    /// <summary>"Any news about the ferry?"</summary>
    public Task<bool> NewsAsync(Permit permit, string topic) => ShowAsync(permit, new($"{topic} news", topic, SearchKind.News));

    private async Task<bool> ShowAsync(Permit permit, Wish wish)
    {
        var result = await FindAsync(permit, wish);
        if (result.Answer is null) return await windows.SayAsync(() => OpenSearch(permit, wish, result.Problem));
        if (result.Answer.Length > 0) speaking.Reply(result.Answer);
        return true;
    }

    private async Task<ToolOutcome> ForModelAsync(ActionTag asked, Permit permit)
    {
        var wish = new Wish(asked.Target, asked.Target, SearchKind.Pages, asked.Browser, InBrowser: asked.Browser is not null);
        var result = await FindAsync(permit, wish);
        return result.Answer is null ? (await windows.RunAsync(() => OpenSearch(permit, wish, result.Problem))).ForModel()
            : result.Answer.Length == 0 ? (false, "The user closed the search.").ForModel()
            : (true, $"{result.Found} results are on the user's dashboard. You can't see them.").ForModel(spoken: result.Answer);
    }

    /// <summary>"Search this", on one line and not too long. Empty when it's nothing, or something else than text.</summary>
    private string WhatWasCopied()
    {
        try
        {
            var words = string.Join(' ', copied().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return words.Length > 300 ? words[..300] : words;
        }
        catch (System.Runtime.InteropServices.COMException) { return ""; } // another program is busy with the clipboard
    }

    private (bool Ok, string Message) OpenSearch(Permit permit, Wish wish, string? problem)
    {
        try { if (permit.For != PolicyAction.OpenWebsite) permit = permit.Also(PolicyAction.OpenWebsite); }
        catch (InputRefusedException refused) { return (false, problem ?? refused.Message); }
        var result = inBrowser(permit, wish.Words, wish.Browser, wish.Kind == SearchKind.News ? wish.Said : wish.Called, wish.Pictures);
        return result.Ok && problem is not null ? (true, $"{problem} I opened the search in your browser instead.") : result;
    }

    private async Task<Result> FindAsync(Permit permit, Wish wish)
    {
        if (wish.InBrowser || !settings.ResultsHere) return default;
        Permit toService;
        try { toService = permit.For == PolicyAction.SearchWeb ? permit : permit.Also(PolicyAction.SearchWeb); }
        catch (InputRefusedException) when (!permit.By.Stop.IsCancellationRequested) { return default; } // an organization may only allow the browser
        if (Privacy.Filter.Clean(wish.Words).Found)
            return new("That looks like it has a password, key or card number in it, so I didn't send it to a search service. To search for it anyway, say “in Chrome” after it.");

        var from = wish.Pictures ? WebSearch.PicturesFrom : WebSearch.PagesFrom;
        var wanted = cards.Expect(char.ToUpperInvariant(wish.Said[0]) + wish.Said[1..], wish.Pictures ? $"Made with {from}, but not endorsed or certified by it" : $"Found by {from}", wish.Pictures, permit.By.Stop);
        Fact<IReadOnlyList<WebCard>> found;
        try
        {
            found = await AskAsync(toService, wish, from, wanted);
            wanted.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (!permit.By.Stop.IsCancellationRequested) { return new(""); }
        catch (Exception) { cards.GiveUp(wanted); throw; }
        if (found.Data is { Count: > 0 } all)
        {
            cards.Show(all, toService);
            return new(Describe(wish, all), Found: all.Count);
        }
        cards.GiveUp(wanted);
        return found.Status == FactStatus.NothingFound ? new($"I found no {wish.Said}.") : new(null, found.Problem);
    }

    private async Task<Fact<IReadOnlyList<WebCard>>> AskAsync(Permit permit, Wish wish, string from, CancellationToken wanted)
    {
        try
        {
            lastRequest.Sent("what you searched for", from);
            for (int i = 0; ; i++)
            {
                var answer = await online.SearchAsync(permit.Again(), wish.Words, wish.Kind, wanted);
                var found = wish.Pictures ? WebSearch.ReadPictures(answer) : WebSearch.ReadPages(answer);
                if (found.Status != FactStatus.CouldNotCheck || i == Pauses.Length) return found;
                await Task.Delay(TimeSpan.FromSeconds(Pauses[i]), wanted);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !wanted.IsCancellationRequested)
        {
            AppPaths.LogError("Searching the web", ex);
            return Fact<IReadOnlyList<WebCard>>.NotChecked(ex is HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } ? $"{from} takes no more searches for now." : $"I couldn't reach {from}.");
        }
    }

    private static string Describe(Wish wish, IReadOnlyList<WebCard> found) => (wish.Kind, found.Count) switch
    {
        (SearchKind.Pictures, 1) => $"Here's a picture of {wish.Called}.",
        (SearchKind.Pictures, var n) => $"Here are {n} {wish.Said}.",
        (SearchKind.News, _) => $"Here's {wish.Said}. The first is {found[0].Title}, from {found[0].Site}.",
        (_, 1) => $"I found one thing for {wish.Called}: {found[0].Title}, from {found[0].Site}.",
        (_, var n) => $"Here are {n} {wish.Said}. The first is {found[0].Title}, from {found[0].Site}.",
    };
}
