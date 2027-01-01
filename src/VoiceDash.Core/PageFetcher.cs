using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;

namespace VoiceDash.Core;

/// <summary>A page VoiceDash won't read, with why in words for the user.</summary>
public sealed class PageRefusedException(string message) : IOException(message);

/// <param name="Address">Where the page was in the end, after any redirects.</param>
public sealed record FetchedPage(Uri Address, string Title, string Text);

/// <summary>
/// Downloads a web page and keeps its readable text. Pages behind a sign-in come back as their sign-in page.
/// It only talks to addresses on the public internet. That's checked on the address each connection really goes to,
/// so a name that leads to the home or office network, or a page that redirects there, doesn't get through.
/// All the work is done on a background thread, whoever asks: a page can be large.
/// </summary>
public sealed class PageFetcher : IDisposable
{
    private const int MaxBytes = 4_000_000, MaxPictureBytes = 3_000_000, MaxRedirects = 10;
    private static readonly HttpRequestOptionsKey<CancellationToken> Until = new("until");
    private readonly HttpClient _http;

    /// <summary>Also read pages on this PC and the local network.</summary>
    public bool AllowPrivate { get; set; }

    /// <param name="resolve">For tests: names to addresses.</param>
    /// <param name="connect">For tests: opens the connection to an address that passed the check.</param>
    public PageFetcher(Func<string, CancellationToken, Task<IPAddress[]>>? resolve = null, Func<IPEndPoint, CancellationToken, Task<Stream>>? connect = null)
    {
        resolve ??= Dns.GetHostAddressesAsync;
        connect ??= ConnectAsync;
        _http = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = false,
            UseProxy = false, // through a proxy, the address behind it couldn't be checked
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.Zero, // so a change of the setting counts at once
            ConnectCallback = async (context, giveUp) =>
            {
                // A connection is made apart from its request. By itself it would still be made after a stop, and then stay open.
                context.InitialRequestMessage.Options.TryGetValue(Until, out var until);
                using var either = CancellationTokenSource.CreateLinkedTokenSource(giveUp, until);
                var ct = either.Token;
                var found = await resolve(context.DnsEndPoint.Host, ct);
                var allowed = AllowPrivate ? found : found.Where(PageRules.IsPublic).ToArray();
                if (found.Length > 0 && allowed.Length == 0)
                    throw new PageRefusedException("That page is on this PC or your own network, so I didn't read it. You can allow that in Settings.");
                Exception? last = null;
                foreach (var address in allowed)
                    try
                    {
                        var connection = await connect(new IPEndPoint(address, context.DnsEndPoint.Port), ct);
                        until.Register(connection.Dispose);
                        return connection;
                    }
                    catch (SocketException ex) { last = ex; }
                throw last ?? new SocketException((int)SocketError.HostNotFound);
            },
        })
        { Timeout = TimeSpan.FromSeconds(15) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36");
        _http.DefaultRequestHeaders.AcceptLanguage.Add(new StringWithQualityHeaderValue("en"));
    }

    private static async Task<Stream> ConnectAsync(IPEndPoint to, CancellationToken ct)
    {
        var socket = new Socket(to.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try { await socket.ConnectAsync(to, ct); return new NetworkStream(socket, ownsSocket: true); }
        catch { socket.Dispose(); throw; }
    }

    /// <summary>For one page, from the first request to the last byte. Without it, a server that sends a little now and then never lets go.</summary>
    public TimeSpan Longest { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Until a site begins to answer.</summary>
    public TimeSpan LongestWait { init => _http.Timeout = value; }

    /// <summary>For a question about the page. Not from a blocked site, also not after a redirect.</summary>
    /// <param name="now">The rules in force by now.</param>
    public Task<FetchedPage> ReadAsync(Permit permit, Uri address, PolicyRules now, CancellationToken ct)
    {
        permit.Check(PolicyAction.ReadPage, now, site: address);
        return Task.Run(async () =>
        {
            var (final, bytes, sent) = await DownloadAsync(permit, address, now, now.BlockedSites, ct);
            var (body, type) = (Words(bytes, sent), sent?.MediaType ?? "text/html");
            var (title, text) = type.Contains("html", StringComparison.OrdinalIgnoreCase) || type.Contains("xml", StringComparison.OrdinalIgnoreCase)
                ? PageText.Extract(body)
                : ("", body.Length > PageText.MaxChars ? body[..PageText.MaxChars] : body);
            return new FetchedPage(final, title, text);
        }, ct);
    }

    /// <summary>The page's HTML as served (before any scripts run), to find its search box before another page of that site is opened.</summary>
    public Task<string> HtmlAsync(Permit permit, Uri address, PolicyRules now, CancellationToken ct)
    {
        permit.Check(PolicyAction.OpenWebsite, now, site: address);
        return Task.Run(async () => { var (_, bytes, sent) = await DownloadAsync(permit, address, now, [], ct); return Words(bytes, sent); }, ct);
    }

    /// <summary>An article for the owner to read on the dashboard. No model gets it. Not from a blocked site either.</summary>
    /// <returns>Empty when the page has none.</returns>
    public Task<IReadOnlyList<ArticlePart>> ArticleAsync(Permit permit, Uri address, PolicyRules now, CancellationToken ct)
    {
        permit.Check(PolicyAction.OpenWebsite, now, site: address);
        if (!now.Pages || now.Profile == PolicyProfile.Restricted) throw new PageRefusedException("Reading web pages is turned off on this PC.");
        return Task.Run(async () => { var (_, bytes, sent) = await DownloadAsync(permit, address, now, now.BlockedSites, ct); return ArticleText.Read(Words(bytes, sent)); }, ct);
    }

    /// <summary>A picture for a card on the dashboard, as it comes. Whoever shows it has to look at what it really is.</summary>
    public Task<byte[]> PictureAsync(Permit permit, Uri address, PolicyRules now, CancellationToken ct)
    {
        permit.Check(permit.For == PolicyAction.ReadNews ? PolicyAction.ReadNews : PolicyAction.SearchWeb, now, site: address); // the news has pictures of its own
        if (address.Scheme != "https") throw new PageRefusedException("That picture isn't sent encrypted.");
        return Task.Run(async () => (await DownloadAsync(permit, address, now, now.BlockedSites, ct, picture: true)).Bytes, ct);
    }

    private async Task<(Uri Address, byte[] Bytes, MediaTypeHeaderValue? Type)> DownloadAsync(Permit permit, Uri address, PolicyRules now, IReadOnlyCollection<string> blocked, CancellationToken stop, bool picture = false)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(Longest);
        try { return await FollowAsync(permit, address, now, blocked, picture, limit.Token); }
        // A stop closes the connection. The request may notice that before it hears of the stop.
        catch (Exception ex) when (limit.IsCancellationRequested && ex is not OperationCanceledException) { throw new OperationCanceledException(ex.Message, ex, limit.Token); }
        finally { limit.Cancel(); } // whatever is still going on for it, such as a site that only now lets itself be reached
    }

    private async Task<(Uri Address, byte[] Bytes, MediaTypeHeaderValue? Type)> FollowAsync(Permit permit, Uri address, PolicyRules now, IReadOnlyCollection<string> blocked, bool picture, CancellationToken ct)
    {
        for (int i = 0; i <= MaxRedirects; i++)
        {
            if (i > 0) permit.Again().Check(permit.For, now, site: address);
            if (address.Scheme is not ("http" or "https")) throw new PageRefusedException("That page sent me to an address I can't read.");
            if (PageRules.IsBlocked(address, blocked)) throw new PageRefusedException($"{PageRules.SiteName(address)} is on your list of sites I don't read.");
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Options.Set(Until, ct);
            if (picture) request.Headers.Accept.ParseAdd("image/jpeg, image/png, */*;q=0.5"); // some refuse without the last one
            HttpResponseMessage response;
            try { response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct); }
            catch (HttpRequestException ex) when (ex.InnerException is PageRefusedException refused) { throw refused; }
            using (response)
            {
                if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } next)
                {
                    var to = new Uri(address, next);
                    if (address.Scheme == "https" && to.Scheme == "http") throw new PageRefusedException("That page sent me to an address that isn't secure, so I stopped.");
                    address = to;
                    continue;
                }
                response.EnsureSuccessStatusCode();
                return (address, await BodyAsync(response, picture, ct), response.Content.Headers.ContentType);
            }
        }
        throw new PageRefusedException("That page kept sending me somewhere else.");
    }

    private static async Task<byte[]> BodyAsync(HttpResponseMessage response, bool picture, CancellationToken ct)
    {
        var type = response.Content.Headers.ContentType?.MediaType ?? "text/html";
        bool fits = picture ? type.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
            : type.StartsWith("text/", StringComparison.OrdinalIgnoreCase) || type.Contains("xml", StringComparison.OrdinalIgnoreCase);
        if (!fits) throw new NotSupportedException(type);

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read, most = picture ? MaxPictureBytes : MaxBytes;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0 && buffer.Length < most) buffer.Write(chunk, 0, read);
        if (picture && read > 0) throw new NotSupportedException("The picture is too large."); // the start of a page is good for something, the start of a picture isn't
        return buffer.ToArray();
    }

    private static string Words(byte[] bytes, MediaTypeHeaderValue? type)
    {
        Encoding encoding;
        try { encoding = type?.CharSet is { Length: > 0 } cs ? Encoding.GetEncoding(cs.Trim('"')) : Encoding.UTF8; }
        catch (ArgumentException) { encoding = Encoding.UTF8; }
        return encoding.GetString(bytes);
    }

    public void Dispose() => _http.Dispose();
}
