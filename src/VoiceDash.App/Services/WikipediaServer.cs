using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>
/// Finds articles in a copy of Wikipedia on this PC (a .zim file) through Kiwix's kiwix-serve, which does the searching.
/// Starts it for the first question and stops it after a while without any. Nothing is sent over the internet.
/// </summary>
public sealed class WikipediaServer : ILookUpSource, IDisposable
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(1);

    private readonly object _sync = new();
    private readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 8_000_000 };
    private readonly Timer _idleTimer;
    private bool _enabled, _disposed;
    private string _exe = "", _file = "";
    private TimeSpan _idle = TimeSpan.FromMinutes(5);
    private Process? _process;
    private JobObject? _job;
    private Uri? _address;
    private DateTime _lastUsed, _retryAt;

    public WikipediaServer() => _idleTimer = new Timer(_ => StopIfIdle(), null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));

    /// <summary>Something the user should know, in plain words.</summary>
    public event Action<string>? Problem;

    /// <summary>On, and not just failed: while it's broken, the model isn't offered it.</summary>
    public bool Enabled { get { lock (_sync) return _enabled && DateTime.UtcNow >= _retryAt; } }

    /// <summary>What's wrong with the two paths, or null when they look right.</summary>
    public static string? PathProblem(string exe, string file)
    {
        if (exe.Length == 0) return "Looking things up needs the path to kiwix-serve.exe.";
        if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(exe)) return $"There's no kiwix-serve.exe at {exe}.";
        if (file.Length == 0) return "Looking things up needs the path to a Wikipedia .zim file.";
        if (!file.EndsWith(".zim", StringComparison.OrdinalIgnoreCase) || !File.Exists(file)) return $"There's no Wikipedia .zim file at {file}.";
        return null;
    }

    public void Configure(bool enabled, string exe, string file, int idleMinutes)
    {
        (exe, file) = (LocalModelServer.CleanPath(exe), LocalModelServer.CleanPath(file));
        var problem = enabled ? PathProblem(exe, file) : null;
        lock (_sync)
        {
            if (_disposed) return;
            _idle = TimeSpan.FromMinutes(Math.Clamp(idleMinutes, 1, LocalModelServer.MaxIdleMinutes));
            enabled &= problem is null;
            if (problem is null && enabled == _enabled && exe == _exe && file == _file) return;
            (_enabled, _exe, _file, _retryAt) = (enabled, exe, file, default);
            StopProcess();
        }
        if (problem is not null) Problem?.Invoke(problem + " You can change it in Settings.");
    }

    public async Task<IReadOnlyList<Passage>> FindAsync(string topic, string question, CancellationToken ct)
    {
        try
        {
            var (process, address) = Start();
            var book = await WaitUntilReadyAsync(process, address, ct);

            // The article the model named, then whatever matches the words of the question.
            var suggest = GetAsync(address, $"/suggest?content={book}&count=5&term={Uri.EscapeDataString(topic)}", ct);
            var search = GetAsync(address, $"/search?books.name={book}&format=xml&pageLength={LookUp.MaxPassages}&pattern=" +
                Uri.EscapeDataString(LookUp.SearchWords(topic + " " + question)), ct);
            var links = new List<string>();
            if (LookUp.SuggestedPath(await suggest, topic) is { } path)
                links.Add($"/content/{book}/{string.Join('/', path.Split('/').Select(Uri.EscapeDataString))}");
            links.AddRange(LookUp.SearchLinks(await search).Where(l => l.StartsWith("/content/", StringComparison.Ordinal)));

            var pages = await Task.WhenAll(links.Distinct().Select(l => ReadAsync(address, l, ct)));
            return pages.OfType<Passage>().Where(p => p.Text.Length > 0).DistinctBy(p => p.Text).Take(LookUp.MaxPassages).ToList(); // two names can lead to one article
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            AppPaths.LogError("Looking something up", ex);
            throw;
        }
        finally { lock (_sync) _lastUsed = DateTime.UtcNow; }
    }

    private async Task<Passage?> ReadAsync(Uri address, string link, CancellationToken ct)
    {
        using var response = await _http.GetAsync(new Uri(address, link), ct).ConfigureAwait(false); // follows a redirect to the article's own name
        if (!response.IsSuccessStatusCode) return null;
        var html = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return new Passage(PageText.Extract(html).Title, LookUp.ArticleText(html));
    }

    private Task<string> GetAsync(Uri address, string path, CancellationToken ct) => _http.GetStringAsync(new Uri(address, path), ct);

    private (Process Process, Uri Address) Start()
    {
        lock (_sync)
        {
            if (_disposed || !_enabled) throw new InvalidOperationException("Looking things up is turned off.");
            _lastUsed = DateTime.UtcNow;
            if (_process is not null && _address is not null) return (_process, _address);

            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            var psi = new ProcessStartInfo(_exe) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(_exe)! };
            // The full path has backslashes; kiwix-serve can't open a file named with forward ones.
            foreach (var arg in new[] { "--address=127.0.0.1", $"--port={port}", Path.GetFullPath(_file) }) psi.ArgumentList.Add(arg);
            var job = new JobObject();
            try { _process = Process.Start(psi)!; }
            catch { job.Dispose(); throw; }
            _job = job;
            try { job.Add(_process); }
            catch { StopProcess(); throw; }
            _address = new Uri($"http://127.0.0.1:{port}");
            return (_process, _address);
        }
    }

    /// <returns>The name kiwix-serve gives the file's content in its addresses.</returns>
    private async Task<string> WaitUntilReadyAsync(Process process, Uri address, CancellationToken ct)
    {
        while (true)
        {
            bool ended;
            lock (_sync)
            {
                if (!ReferenceEquals(_process, process)) throw new InvalidOperationException("kiwix-serve was stopped.");
                ended = process.HasExited;
                if (ended) { StopProcess(); _retryAt = DateTime.UtcNow + RetryDelay; }
            }
            if (ended)
            {
                Problem?.Invoke("I couldn't open the copy of Wikipedia, so Claude is answering. Check the file in Settings.");
                throw new InvalidOperationException("kiwix-serve stopped by itself. Is the .zim file complete?");
            }
            try
            {
                if (LookUp.BookName(await GetAsync(address, "/catalog/v2/entries", ct)) is { } book) return book;
            }
            catch (HttpRequestException) { /* not listening yet */ }
            await Task.Delay(50, ct);
        }
    }

    private void StopIfIdle()
    {
        lock (_sync) if (_process is not null && DateTime.UtcNow - _lastUsed > _idle) StopProcess();
    }

    /// <summary>Called with the lock held.</summary>
    private void StopProcess()
    {
        var (process, job) = (_process, _job);
        (_process, _job, _address) = (null, null, null);
        if (process is null) return;
        try { process.Kill(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { /* already gone */ }
        job?.Dispose();
        process.Dispose();
    }

    public void Dispose()
    {
        _idleTimer.Dispose();
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            StopProcess();
        }
        _http.Dispose();
    }
}
