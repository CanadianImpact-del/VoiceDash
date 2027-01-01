using System.IO;
using System.Net.Http;
using System.Windows.Media;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>One thing that was found, with the number it's called by.</summary>
internal sealed class Card(int number, WebCard found, DateTimeOffset now) : Observable
{
    private ImageSource? _picture;
    private bool _waiting = found.Picture is not null;

    public WebCard Found => found;
    public int Number => number;
    public string Title => found.Title;
    public string Text => found.Text;
    public string Site => found.Site;
    /// <summary>The website, and how old it is when somebody knows.</summary>
    public string From { get; } = found.Ago(now) is { Length: > 0 } ago ? $"{found.Site} · {ago}" : found.Site;

    public ImageSource? Picture { get => _picture; set { if (Set(ref _picture, value)) { Raise(nameof(Cover)); Raise(nameof(HasPicture)); } } }
    /// <summary>The same, for filling the card up to its round corners.</summary>
    public Brush? Cover => _picture is null ? null : new ImageBrush(_picture) { Stretch = Stretch.UniformToFill };
    /// <summary>Its picture may still come.</summary>
    public bool Waiting { get => _waiting; set { if (Set(ref _waiting, value)) Raise(nameof(HasPicture)); } }
    /// <summary>It has one, as far as is known by now.</summary>
    public bool HasPicture => _waiting || _picture is not null;
}

/// <summary>
/// Numbered cards in the middle of the dashboard with what was found, so that no browser has to open for it. No model gets to see them.
/// They're only kept in memory, until the next ones come or the owner closes them.
/// </summary>
internal sealed class Cards(PageFetcher pages, Opener opener, WhoAsks who, StopSwitch stop, LastRequest lastRequest, Speaking speaking, TimeProvider clock) : Observable
{
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(8); // for a page, before it goes to the browser

    // Twice as wide as they're shown, for screens with small pixels.
    private const int SmallWidth = 700, LargeWidth = 2000;

    private CancellationTokenSource _current = new(); // ends when other cards come, and when these are closed
    private bool _shown, _looking, _pictures, _fetching;
    private string _title = "", _source = "";
    private IReadOnlyList<Card> _items = [];
    private Card? _open;
    private ImageSource? _large;
    private IReadOnlyList<ArticlePart> _article = [];

    /// <summary>The owner asked for something that's shown here, so the dashboard has to be where they can see it.</summary>
    public event Action? Wanted;
    /// <summary>They said "scroll down": where to, and how far.</summary>
    public event Action<string, string?>? Scrolled;

    public bool Shown { get => _shown; private set => Set(ref _shown, value); }
    /// <summary>The answer isn't there yet.</summary>
    public bool Looking { get => _looking; private set => Set(ref _looking, value); }
    public string Title { get => _title; private set => Set(ref _title, value); }
    /// <summary>Who found it.</summary>
    public string Source { get => _source; private set => Set(ref _source, value); }
    /// <summary>They're about the pictures, so those take up most of the card.</summary>
    public bool Pictures { get => _pictures; private set => Set(ref _pictures, value); }
    public IReadOnlyList<Card> Items { get => _items; private set => Set(ref _items, value); }
    /// <summary>The one that's shown large, if any.</summary>
    public Card? Open { get => _open; private set => Set(ref _open, value); }
    public ImageSource? Large { get => _large; private set => Set(ref _large, value); }
    /// <summary>What the open page says.</summary>
    public IReadOnlyList<ArticlePart> Article { get => _article; private set => Set(ref _article, value); }
    /// <summary>The open page isn't there yet.</summary>
    public bool Fetching { get => _fetching; private set => Set(ref _fetching, value); }

    /// <summary>The dashboard is the window that the owner is using.</summary>
    public bool InFront { get; set; }
    /// <summary>"Scroll down" is about these, and not about another window.</summary>
    public bool Scrolls => InFront && Shown && !(Pictures && Open is not null);

    // ---------- for whoever finds something ----------

    /// <summary>Makes room for them while they're being looked for.</summary>
    /// <returns>Cancelled once they aren't wanted any more.</returns>
    public CancellationToken Expect(string title, string source, bool pictures, CancellationToken stopped)
    {
        _current.Cancel();
        _current = CancellationTokenSource.CreateLinkedTokenSource(stopped);
        Back();
        Items = [];
        (Title, Source, Pictures, Looking, Shown) = (title, source, pictures, true, true);
        Wanted?.Invoke();
        return _current.Token;
    }

    /// <param name="permit">For getting their pictures.</param>
    public void Show(IReadOnlyList<WebCard> found, Permit permit)
    {
        (Items, Looking) = ([.. found.Select((c, i) => new Card(i + 1, c, clock.GetLocalNow()))], false);
        foreach (var card in Items) _ = LoadAsync(card, permit, _current.Token);
    }

    /// <summary>Nothing came. Others may be expected by now, and those stay.</summary>
    public void GiveUp(CancellationToken expected)
    {
        if (expected == _current.Token) Close();
    }

    // ---------- for the owner ----------

    public void Close()
    {
        _current.Cancel();
        Back();
        (Shown, Looking, Items) = (false, false, []);
    }

    /// <summary>To all of them.</summary>
    public void Back() => (Open, Large, Article, Fetching) = (null, null, [], false);

    public void Scroll(string where, string? howFar) => Scrolled?.Invoke(where, howFar);

    /// <summary>A click on one. They see what comes of it, unless that's somewhere else.</summary>
    public void Choose(Card card) => stop.Unwaited(ClickedAsync(card));

    private async Task ClickedAsync(Card card)
    {
        if (await ChooseAsync(card, who.AtTheScreen) is { Here: false } elsewhere) speaking.Show(elsewhere.Say);
    }

    /// <summary>A picture gets larger. The article of a page is shown to be read, and opens in the browser when it has none.</summary>
    /// <returns>Whether it's here, and what to say about it: nothing when the owner wants something else by then.</returns>
    public async Task<(bool Here, string Say)> ChooseAsync(Card card, Asker by)
    {
        if (!Pictures) return await ArticleAsync(card, Ruling.On(new(PolicyAction.OpenWebsite, by, Site: card.Found.Address)).Permit);
        (Open, Large) = (card, card.Picture);
        stop.Unwaited(EnlargeAsync(card, Ruling.On(new(PolicyAction.SearchWeb, by)), _current.Token));
        return (true, $"Number {card.Number}: {card.Title}.");
    }

    public string InBrowser(Card card)
    {
        lastRequest.Sent("what you asked for", LastRequest.Browser);
        opener.Page(card.Found.Address);
        return $"Opening {card.Title} in your browser.";
    }

    /// <returns>The next one, or the one before. After the last comes the first.</returns>
    public Card Neighbour(int by) => Open is { } now ? Items[(now.Number - 1 + by + Items.Count) % Items.Count] : by > 0 ? Items[0] : Items[^1];

    // ---------- a page ----------

    private async Task<(bool Here, string Say)> ArticleAsync(Card card, Permit permit)
    {
        (Open, Article, Fetching) = (card, [], true);
        IReadOnlyList<ArticlePart> article = [];
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_current.Token, permit.By.Stop);
        limit.CancelAfter(LongestWait);
        try { article = await lastRequest.PageAsync(pages.ArticleAsync(permit, card.Found.Address, Policies.Current, limit.Token)); }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or NotSupportedException or IOException or InputRefusedException) { } // many only let a browser in
        if (Open != card) return (true, "");
        if (article.Count > 0)
        {
            (Article, Fetching) = (article, false);
            return (true, $"Here it is, from {card.Site}: {card.Title}{(card.Title[^1] is '.' or '?' or '!' ? "" : ".")}");
        }
        Back();
        permit.By.Stop.ThrowIfCancellationRequested();
        InBrowser(card);
        return (false, "I can't show that page here, so I opened it in your browser.");
    }

    // ---------- pictures ----------

    private async Task LoadAsync(Card card, Permit permit, CancellationToken ct)
    {
        try { if (card.Found.Picture is { } address) card.Picture = await ReadAsync(permit, address, SmallWidth, ct); }
        finally { card.Waiting = false; }
    }

    private async Task EnlargeAsync(Card card, Ruling ruling, CancellationToken ct)
    {
        if (card.Found.Picture is not { } address || ruling.Given is not { } permit) return;
        lastRequest.Sent("a request for the picture", WebSearch.PicturesFrom);
        if (await ReadAsync(permit, WebSearch.Large(address), LargeWidth, ct) is { } large && Open == card) Large = large;
    }

    /// <summary>Null when it can't be had: then it's shown without it.</summary>
    private async Task<ImageSource?> ReadAsync(Permit permit, Uri address, int widest, CancellationToken ct)
    {
        try
        {
            var file = await pages.PictureAsync(permit.Again(), address, Policies.Current, ct);
            return await Task.Run(() => PictureReader.Read(file, widest), ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or NotSupportedException or IOException or InputRefusedException) { return null; }
    }
}
