using System.Net;
using System.Net.Sockets;
using System.Text;
using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class PageFetcherTests
{
    [Fact]
    public void Not_public() => Each(
    [
        "127.0.0.1", "127.9.9.9", "0.0.0.0", "10.1.2.3", "172.16.0.1", "172.31.255.255", "192.168.1.1", "169.254.169.254", "100.64.0.1",
        "192.0.2.5", "198.18.0.1", "224.0.0.1", "255.255.255.255", "::1", "::", "fe80::1", "fc00::1", "fd12:3456::1", "ff02::1",
        "2001:db8::1", "::ffff:127.0.0.1", "::ffff:10.0.0.1", "64:ff9b::a00:1", "2002:7f00:1::", "::127.0.0.1"
    ], address => Assert.False(PageRules.IsPublic(IPAddress.Parse(address))));

    [Fact]
    public void Public() => Each(["8.8.8.8", "172.32.0.1", "2606:4700::1111", "64:ff9b::808:808"], address =>
        Assert.True(PageRules.IsPublic(IPAddress.Parse(address))));

    [Fact]
    public void Only_the_plain_address_goes_to_Claude() => Each(
    [
        ("https://user:pw@example.com:8443/a/b?token=x#frag", "https://example.com:8443/a/b"),
        ("https://www.example.com/?q=me", "https://www.example.com/")
    ], (address, sent) => Assert.Equal(sent, PageRules.ForModel(new Uri(address))));

    [Fact]
    public void Blocked_sites() => Each(
    [
        ("https://example.com/", true), ("https://mail.example.com/x", true), ("https://EXAMPLE.com./", true),
        ("https://notexample.com/", false), ("https://example.com.evil.test/", false), ("https://bank.test/", true)
    ], (address, blocked) => Assert.Equal(blocked, PageRules.IsBlocked(new Uri(address), ["https://www.Example.com/login", "*.bank.test", "  ", "not a site"])));

    /// <summary>A small web server on this PC. The names in the tests lead to it through a made-up public address.</summary>
    private sealed class Server : IDisposable
    {
        private readonly TcpListener _tcp = new(IPAddress.Loopback, 0);
        public int Requests;
        public readonly TaskCompletionSource HungUp = new();
        public int Port => ((IPEndPoint)_tcp.LocalEndpoint).Port;
        /// <param name="drip">What is sent after the answer, again and again, until the other side hangs up.</param>
        public Server(Func<string, string> answer, Func<string>? drip = null)
        {
            _tcp.Start();
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    using var client = await _tcp.AcceptTcpClientAsync();
                    Interlocked.Increment(ref Requests);
                    try
                    {
                        var stream = client.GetStream();
                        var buffer = new byte[8192];
                        int n = await stream.ReadAsync(buffer);
                        if (n == 0) throw new IOException("It hung up without asking for anything.");
                        var request = Encoding.ASCII.GetString(buffer, 0, n);
                        await stream.WriteAsync(Encoding.UTF8.GetBytes(answer(request)));
                        while (drip is not null) { await stream.WriteAsync(Encoding.UTF8.GetBytes(drip())); await Task.Delay(20); }
                    }
                    catch (IOException) { HungUp.TrySetResult(); }
                }
            });
        }
        public void Dispose() => _tcp.Stop();
    }

    private static string Page(string body) => $"HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}";
    private static string To(string where) => $"HTTP/1.1 302 Found\r\nLocation: {where}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";

    private static PageFetcher Fetcher(Server server, TimeSpan? longest = null) => new(
        (host, _) => Task.FromResult<IPAddress[]>([IPAddress.Parse(host switch { "inside.test" => "192.168.1.1", "mixed.test" => "10.0.0.1", _ => "93.184.216.34" })]),
        async (_, ct) =>
        {
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            await socket.ConnectAsync(IPAddress.Loopback, server.Port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        })
    { Longest = longest ?? TimeSpan.FromSeconds(30) };

    private const string NeverEnds = "HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nConnection: close\r\n\r\n<p>Hello";

    /// <summary>The server begins to answer, and then sends a little now and then for as long as somebody listens.</summary>
    [Fact]
    public async Task Gives_up_on_a_page_that_never_ends()
    {
        bool comingIn = false;
        // On a slow PC the time can be over before the page has begun to come in. Then the next try gets more.
        for (int longest = 300; !comingIn; longest *= 2)
        {
            using var server = new Server(_ => NeverEnds, drip: () => { comingIn = true; return " there"; });
            using var pages = Fetcher(server, TimeSpan.FromMilliseconds(longest));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pages.ReadAsync(new Uri("http://a.test/"), [], default).WaitAsync(TimeSpan.FromSeconds(20)));
            if (comingIn) await server.HungUp.Task.WaitAsync(TimeSpan.FromSeconds(20)); // it doesn't go on in the background
        }
    }

    /// <summary>A connection that's gone a while before the request hears of the stop.</summary>
    private sealed class GoneFirst(Socket socket) : NetworkStream(socket, ownsSocket: true)
    {
        private int _closed;

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (Interlocked.Increment(ref _closed) == 1) Thread.Sleep(200);
        }
    }

    /// <summary>Whoever asked for the page wants it to stop. The connection is made in any case here: it can be there at the very same moment.</summary>
    [Theory]
    [InlineData("looks up the name")]
    [InlineData("connects")]
    [InlineData("waits for the answer")]
    [InlineData("reads the page")]
    public async Task Hangs_up_when_told_to_stop_while_it(string does)
    {
        using var stop = new CancellationTokenSource();
        void Now(string what) { if (what == does) stop.Cancel(); }
        bool stopped = false;
        using var server = new Server(_ => { Now("waits for the answer"); return NeverEnds; }, drip: () => { Now("reads the page"); return " there"; });
        using var pages = new PageFetcher(
            (_, _) => { Now("looks up the name"); return Task.FromResult<IPAddress[]>([IPAddress.Parse("93.184.216.34")]); },
            async (_, ct) =>
            {
                stopped = ct.IsCancellationRequested;
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
                await socket.ConnectAsync(IPAddress.Loopback, server.Port, CancellationToken.None);
                Now("connects");
                return new GoneFirst(socket);
            });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pages.ReadAsync(new Uri("http://a.test/"), [], stop.Token).WaitAsync(TimeSpan.FromSeconds(20)));
        await server.HungUp.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(does == "looks up the name", stopped); // it doesn't even begin to connect after that
    }

    [Fact]
    public async Task Hangs_up_on_a_site_that_connects_too_late()
    {
        var tooLate = new TaskCompletionSource();
        using var server = new Server(_ => NeverEnds);
        using var pages = new PageFetcher((_, _) => Task.FromResult<IPAddress[]>([IPAddress.Parse("93.184.216.34")]), async (_, _) =>
        {
            await tooLate.Task;
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            await socket.ConnectAsync(IPAddress.Loopback, server.Port, CancellationToken.None);
            return new NetworkStream(socket, ownsSocket: true);
        })
        { LongestWait = TimeSpan.FromMilliseconds(300) };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pages.ReadAsync(new Uri("http://a.test/"), [], default).WaitAsync(TimeSpan.FromSeconds(20)));
        tooLate.SetResult();
        await server.HungUp.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task Reads_a_public_page_and_says_where_it_ended_up()
    {
        using var server = new Server(r => r.StartsWith("GET /start", StringComparison.Ordinal) ? To("http://other.test/end") : Page("<title>T</title><p>Hello there</p>"));
        using var pages = Fetcher(server);
        var page = await pages.ReadAsync(new Uri("http://a.test/start"), [], default);
        Assert.Equal(("T", "other.test"), (page.Title, page.Address.Host));
        Assert.Contains("Hello there", page.Text);
    }

    /// <summary>The window's thread when it's busy: what is sent to it isn't done.</summary>
    private sealed class BusyThread : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) { }
    }

    [Fact]
    public async Task Needs_nothing_of_the_thread_that_asks()
    {
        using var server = new Server(_ => Page("<title>T</title><p>Hello there</p>"));
        using var pages = Fetcher(server);
        var before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new BusyThread());
        Task<FetchedPage> page;
        Task<string> html;
        try { (page, html) = (pages.ReadAsync(new Uri("http://a.test/"), [], default), pages.HtmlAsync(new Uri("http://a.test/"), default)); }
        finally { SynchronizationContext.SetSynchronizationContext(before); }
        Assert.Equal("T", (await page.WaitAsync(TimeSpan.FromSeconds(20))).Title);
        Assert.Contains("Hello there", await html.WaitAsync(TimeSpan.FromSeconds(20)));
    }

    [Theory]
    [InlineData("http://inside.test/")] // a name that leads inside
    [InlineData("http://a.test/redirect")] // a page that sends it there
    public async Task Refuses_the_local_network(string address)
    {
        using var server = new Server(_ => To("http://inside.test/router"));
        using var pages = Fetcher(server);
        await Assert.ThrowsAsync<PageRefusedException>(() => pages.ReadAsync(new Uri(address), [], default));
        Assert.True(server.Requests <= 1); // the inside address itself was never contacted
    }

    [Theory]
    [InlineData("http://127.0.0.1")]
    [InlineData("http://localhost")]
    [InlineData("http://[::1]")]
    [InlineData("http://[::ffff:127.0.0.1]")]
    [InlineData("http://2130706433")]
    public async Task Refuses_this_PC_for_real_unless_allowed(string host)
    {
        using var server = new Server(_ => Page("<p>secret admin page</p>"));
        using var pages = new PageFetcher();
        await Assert.ThrowsAsync<PageRefusedException>(() => pages.ReadAsync(new Uri($"{host}:{server.Port}/"), [], default));
        Assert.Equal(0, server.Requests);
        if (host != "http://127.0.0.1") return;
        pages.AllowPrivate = true;
        Assert.Contains("admin", (await pages.ReadAsync(new Uri($"{host}:{server.Port}/"), [], default)).Text);
        pages.AllowPrivate = false; // counts at once, also for a connection that was open
        await Assert.ThrowsAsync<PageRefusedException>(() => pages.ReadAsync(new Uri($"{host}:{server.Port}/"), [], default));
    }

    [Fact]
    public async Task Refuses_blocked_sites_also_after_a_redirect_and_never_ends_redirects()
    {
        using var server = new Server(r => r.Contains("Host: loop.test", StringComparison.Ordinal) ? To("/again") : To("http://www.bank.test/"));
        using var pages = Fetcher(server);
        Assert.Contains("bank.test", (await Assert.ThrowsAsync<PageRefusedException>(() => pages.ReadAsync(new Uri("http://a.test/"), ["bank.test"], default))).Message);
        await Assert.ThrowsAsync<PageRefusedException>(() => pages.ReadAsync(new Uri("http://loop.test/"), [], default));
        await Assert.ThrowsAsync<PageRefusedException>(() => pages.PictureAsync(Ruling.On(new(PolicyAction.SearchWeb, Asking.By(CommandSource.Voice))).Permit, new("http://a.test/car.jpg"), Asking.Developer, default)); // not encrypted
        // An article for the dashboard: the same, and nothing at all where pages aren't read.
        Task<IReadOnlyList<ArticlePart>> Article(PolicyRules rules) => pages.ArticleAsync(Ruling.On(new(PolicyAction.OpenWebsite, Asking.By(CommandSource.Voice))).Permit, new("http://a.test/"), rules, default);
        Assert.Contains("bank.test", (await Assert.ThrowsAsync<PageRefusedException>(() => Article(PolicyRules.From(new UserChoices { BlockedSites = ["bank.test"] })))).Message);
        using var odd = Fetcher(new Server(_ => To("file:///C:/Windows/win.ini")));
        await Assert.ThrowsAsync<PageRefusedException>(() => odd.ReadAsync(new Uri("http://a.test/"), [], default));
    }

    [Fact]
    public void When_sound_becomes_words() => Each(
    [
        (true, false, true, false, true),
        (true, false, false, false, false), // wake word off, and nothing expected
        (true, false, false, true, true), (true, true, true, true, false),
        (false, false, true, true, false) // the notice wasn't accepted
    ], (accepted, muted, wake, expecting, result) => Assert.Equal(result, Hearing.ShouldTranscribe(accepted, muted, wake, expecting)));
}
