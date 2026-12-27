using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

public enum LocalModelState { Off, Loading, Ready, Error }

/// <summary>
/// Runs llama.cpp's llama-server for the local model: starts it on first use, ends it after a while without questions and
/// when VoiceDash exits. Ending the process, rather than the server's own sleep mode, gives all its graphics memory back.
/// Only ever stops the process it started itself.
/// </summary>
public sealed class LocalModelServer : ILocalModel, IDisposable
{
    public const int MaxIdleMinutes = 240;
    private static readonly TimeSpan LoadLimit = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(1); // after a failure, so a broken setup isn't started again on every phrase

    private readonly object _sync = new();
    // No proxy: this never leaves the PC.
    private readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly Timer _idleTimer;

    private bool _enabled, _disposed;
    private string _exe = "", _model = "";
    private TimeSpan _idle = TimeSpan.FromMinutes(5);
    private LocalModelState _state;
    private Process? _process;
    private JobObject? _job;
    private Uri? _address;
    private string _key = "";
    private int _busy;
    private DateTime _lastUsed, _retryAt;

    public LocalModelServer() => _idleTimer = new Timer(_ => StopIfIdle(), null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));

    /// <summary>Something the user should know, in plain words. Raised on a background thread.</summary>
    public event Action<string>? Problem;

    /// <summary>Questions to ask while loading, so the first real one isn't slow.</summary>
    public Func<IReadOnlyList<LocalRequest>>? WarmUp { get; set; }

    public bool Enabled { get { lock (_sync) return _enabled; } }
    public bool Ready { get { lock (_sync) return _state == LocalModelState.Ready; } }
    public LocalModelState State { get { lock (_sync) return _state; } }

    /// <summary>A path as pasted from Explorer's "Copy as path", without the quotes.</summary>
    public static string CleanPath(string? path) => (path ?? "").Trim().Trim('"').Trim();

    /// <summary>What's wrong with the two paths, or null when they look right.</summary>
    public static string? PathProblem(string exe, string model)
    {
        if (exe.Length == 0) return "The local model needs the path to llama-server.exe.";
        if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(exe)) return $"There's no llama-server.exe at {exe}.";
        if (model.Length == 0) return "The local model needs the path to a .gguf model file.";
        if (!model.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) || !File.Exists(model)) return $"There's no .gguf model file at {model}.";
        return null;
    }

    public void Configure(bool enabled, string exe, string model, int idleMinutes)
    {
        (exe, model) = (CleanPath(exe), CleanPath(model));
        string? problem;
        lock (_sync)
        {
            if (_disposed) return;
            _idle = TimeSpan.FromMinutes(Math.Clamp(idleMinutes, 1, MaxIdleMinutes));
            if (enabled == _enabled && exe == _exe && model == _model) return;
            (_enabled, _exe, _model) = (enabled, exe, model);
            StopProcess();
            problem = enabled ? PathProblem(exe, model) : null;
            _retryAt = problem is null ? default : DateTime.UtcNow + RetryDelay; // said once below, not again on the next phrase
            _state = problem is null ? LocalModelState.Off : LocalModelState.Error;
        }
        if (problem is not null) Problem?.Invoke(problem + " You can change it in Settings.");
    }

    public void BeginLoading()
    {
        Process process;
        Uri address;
        var tail = new Queue<string>();
        try
        {
            lock (_sync)
            {
                if (_disposed || !_enabled || _state is LocalModelState.Loading or LocalModelState.Ready) return;
                if (_state == LocalModelState.Error && DateTime.UtcNow < _retryAt) return;
                if (PathProblem(_exe, _model) is { } problem) throw new FileNotFoundException(problem);
                _state = LocalModelState.Loading;
                process = Start(tail);
                address = _address!;
            }
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Starting the local model", ex);
            Fail(null, ex is FileNotFoundException ? ex.Message + " You can change it in Settings." : "I couldn't start the local model. The details are in errors.log.");
            return;
        }
        _ = Task.Run(() => WaitUntilReadyAsync(process, address, tail));
    }

    /// <summary>Called with the lock held.</summary>
    private Process Start(Queue<string> tail)
    {
        int port = FreePort();
        // winget can put a link on the PATH; run the real file, which has its libraries next to it.
        var exe = File.ResolveLinkTarget(_exe, returnFinalTarget: true)?.FullName ?? _exe;
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
        };
        foreach (var arg in new[]
                 {
                     "-m", _model, "--host", "127.0.0.1", "--port", port.ToString(), "-ngl", "all", "-c", "4096",
                     "-fa", "on", "-ctk", "q8_0", "-ctv", "q8_0", "--reasoning", "off",
                 })
            psi.ArgumentList.Add(arg);
        // A key of its own, so other programs and web pages on this PC can't use the server. Not an argument: those are visible to everyone.
        _key = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        psi.Environment["LLAMA_API_KEY"] = _key;

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        // Read all it prints, or it would stop when the pipe fills up. The last lines explain a failure.
        void Keep(string? line)
        {
            if (line is null) return;
            lock (tail) { tail.Enqueue(line); if (tail.Count > 30) tail.Dequeue(); }
        }
        process.OutputDataReceived += (_, e) => Keep(e.Data);
        process.ErrorDataReceived += (_, e) => Keep(e.Data);
        process.Exited += (_, _) => Task.Run(() => Fail(process, "The local model stopped by itself, so Claude is answering. The details are in errors.log.", tail));

        var job = new JobObject();
        try
        {
            process.Start();
            (_process, _job) = (process, job); // from here on StopProcess ends it
            job.Add(process);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }
        catch
        {
            if (_process is null) { job.Dispose(); process.Dispose(); }
            throw;
        }
        _address = new Uri($"http://127.0.0.1:{port}");
        return process;
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
        finally { listener.Stop(); }
    }

    private async Task WaitUntilReadyAsync(Process process, Uri address, Queue<string> tail)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < LoadLimit)
        {
            lock (_sync) if (!ReferenceEquals(_process, process)) return; // stopped or failed meanwhile
            try
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                using var health = await _http.GetAsync(new Uri(address, "/health"), limit.Token);
                if (health.IsSuccessStatusCode) // 503 while it loads
                {
                    await WarmUpAsync(process, address, tail, LoadLimit - clock.Elapsed);
                    lock (_sync)
                    {
                        if (!ReferenceEquals(_process, process)) return;
                        _state = LocalModelState.Ready;
                        _lastUsed = DateTime.UtcNow;
                    }
                    return;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { /* not listening yet */ }
            await Task.Delay(250);
        }
        Fail(process, "The local model took too long to load. The details are in errors.log.", tail);
    }

    /// <summary>
    /// Asks questions nobody sees. The graphics driver may compile programs for the first ones (over half a minute, the first
    /// time ever), and the server keeps the instructions it read. If it fails, the process is stopped and never becomes ready.
    /// </summary>
    private async Task WarmUpAsync(Process process, Uri address, Queue<string> tail, TimeSpan limit)
    {
        if (WarmUp is not { } requests) return;
        string key;
        lock (_sync) key = _key;
        using var timeout = new CancellationTokenSource(limit > TimeSpan.Zero ? limit : TimeSpan.FromSeconds(1));
        try
        {
            foreach (var r in requests()) await PostAsync(address, key, r.System, r.Phrase, r.Schema, timeout.Token);
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Warming up the local model", ex);
            Fail(process, "The local model loaded but couldn't answer. The details are in errors.log.", tail);
        }
    }

    /// <summary>Stops everything and shows an error, unless the process is one that was already replaced or stopped on purpose.</summary>
    private void Fail(Process? process, string message, Queue<string>? tail = null)
    {
        string output = "";
        if (tail is not null) lock (tail) output = string.Join(Environment.NewLine, tail);
        lock (_sync)
        {
            if (_disposed || !_enabled || (process is not null && !ReferenceEquals(_process, process))) return;
            StopProcess();
            _state = LocalModelState.Error;
            _retryAt = DateTime.UtcNow + RetryDelay;
        }
        if (tail is not null) AppPaths.LogError("The local model", new InvalidOperationException(output));
        Problem?.Invoke(message);
    }

    public async Task<string> CompleteAsync(string system, string phrase, JsonObject schema, CancellationToken ct)
    {
        Uri address;
        string key;
        lock (_sync)
        {
            if (_state != LocalModelState.Ready) throw new InvalidOperationException("The local model isn't loaded.");
            (address, key) = (_address!, _key);
            _busy++;
        }
        try { return await PostAsync(address, key, system, phrase, schema, ct).ConfigureAwait(false); }
        finally
        {
            lock (_sync) { _busy--; _lastUsed = DateTime.UtcNow; }
        }
    }

    private async Task<string> PostAsync(Uri address, string key, string system, string phrase, JsonObject schema, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = system },
                new JsonObject { ["role"] = "user", ["content"] = phrase },
            },
            ["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject { ["name"] = "route", ["strict"] = true, ["schema"] = schema },
            },
            ["temperature"] = 0,
            ["max_tokens"] = 256,
            ["stream"] = false,
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(address, "/v1/chat/completions"))
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", key) },
        };
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var error = new HttpRequestException($"llama-server answered {(int)response.StatusCode}: {(text.Length > 500 ? text[..500] : text)}");
            AppPaths.LogError("Asking the local model", error);
            throw error;
        }
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
    }

    private void StopIfIdle()
    {
        lock (_sync)
        {
            if (_state != LocalModelState.Ready || _busy > 0 || DateTime.UtcNow - _lastUsed < _idle) return;
            StopProcess();
            _state = LocalModelState.Off;
        }
    }

    /// <summary>Called with the lock held.</summary>
    private void StopProcess()
    {
        var (process, job) = (_process, _job);
        (_process, _job, _address) = (null, null, null);
        if (process is null) return;
        try { process.Kill(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { /* already gone */ }
        job?.Dispose(); // ends it too, if Kill couldn't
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
            _state = LocalModelState.Off;
        }
        _http.Dispose();
    }
}
