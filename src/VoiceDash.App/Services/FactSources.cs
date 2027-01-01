using System.Diagnostics;
using System.Net.Http;
using System.Text;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>Runs Git and gh: found by their full path, with arguments as a list, no window, no input and a time limit.</summary>
public sealed class CommandRunner : ICommandRunner
{
    private const int MostOutput = 4_000_000;

    /// <summary>In the folders Windows looks in, or where the program's installer puts it. Never in the current folder.</summary>
    internal static string? Find(string program)
    {
        var files = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(d => d.Trim('"')).Where(Path.IsPathFullyQualified)
            .Concat([Path.Combine(files, "Git", "cmd"), Path.Combine(files, "GitHub CLI")]);
        return folders.Select(d => Path.Combine(d, program)).FirstOrDefault(File.Exists);
    }

    public Task<CommandOutput?> GitAsync(Permit permit, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?> environment, TimeSpan timeout, CancellationToken ct)
    {
        // Whoever may look at GitHub may find out which of the projects here are there.
        Policies.Check(permit, permit.For == PolicyAction.ReadGitHub ? PolicyAction.ReadGitHub : PolicyAction.ReadGit);
        return RunAsync(permit, "git.exe", arguments, environment, timeout, ct);
    }

    public Task<CommandOutput?> GitHubAsync(Permit permit, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?> environment, TimeSpan timeout, CancellationToken ct)
    {
        Policies.Check(permit, PolicyAction.ReadGitHub);
        return RunAsync(permit, "gh.exe", arguments, environment, timeout, ct);
    }

    private static async Task<CommandOutput?> RunAsync(Permit permit, string program, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?> environment, TimeSpan timeout, CancellationToken ct)
    {
        if (Find(program) is not { } path) return null;
        var psi = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetTempPath(),
        };
        foreach (var argument in arguments) psi.ArgumentList.Add(argument);
        foreach (var (name, value) in environment) if (value is null) psi.Environment.Remove(name); else psi.Environment[name] = value;
        using var process = new Process { StartInfo = psi };
        permit.StillWanted();
        try { process.Start(); }
        catch (System.ComponentModel.Win32Exception) { return null; }
        using var job = new JobObject();
        try { job.Add(process); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { /* it may have ended already */ }
        process.StandardInput.Close();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            var (output, errors) = (ReadAsync(process.StandardOutput, limit.Token), ReadAsync(process.StandardError, limit.Token));
            await Task.WhenAll(output, errors);
            await process.WaitForExitAsync(limit.Token);
            return new CommandOutput(process.ExitCode, await output, await errors);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            ct.ThrowIfCancellationRequested();
            return new CommandOutput(-1, "", "", TimedOut: true);
        }
    }

    private static async Task<string> ReadAsync(StreamReader from, CancellationToken ct)
    {
        var text = new StringBuilder();
        var buffer = new char[8192];
        int n;
        while ((n = await from.ReadAsync(buffer, ct)) > 0) if (text.Length < MostOutput) text.Append(buffer, 0, n);
        return text.ToString();
    }
}

/// <summary>What VoiceDash looks up online by itself, without a model.</summary>
public interface IOnline
{
    /// <summary>A report for a city and a time such as "tomorrow". Null when there's no such place.</summary>
    Task<string?> WeatherAsync(Permit permit, string city, string? when, CancellationToken ct);
    /// <summary>The news feed as it comes.</summary>
    Task<string> NewsAsync(Permit permit, CancellationToken ct);
    /// <summary>A calendar as it comes.</summary>
    Task<string> CalendarAsync(Permit permit, Uri link, CancellationToken ct);
    /// <summary>What a search service finds for these words, as it comes: see <see cref="WebSearch"/>.</summary>
    Task<string> SearchAsync(Permit permit, string words, SearchKind kind, CancellationToken ct);
}

/// <summary>All of it comes only encrypted, also when the address leads on to another, without cookies, and only so much.</summary>
public sealed class Online : IOnline
{
    private const int Most = 10_000_000;
    private static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = Most };

    public Task<string?> WeatherAsync(Permit permit, string city, string? when, CancellationToken ct) => WeatherService.ReportAsync(permit, city, when, ct);

    public Task<string> NewsAsync(Permit permit, CancellationToken ct)
    {
        Policies.Check(permit, PolicyAction.ReadNews);
        return GetAsync(permit, NewsFeed.Address, ct);
    }

    public Task<string> CalendarAsync(Permit permit, Uri link, CancellationToken ct)
    {
        Policies.Check(permit, PolicyAction.ReadCalendar);
        return GetAsync(permit, link, ct);
    }

    public Task<string> SearchAsync(Permit permit, string words, SearchKind kind, CancellationToken ct)
    {
        bool pictures = kind == SearchKind.Pictures;
        var service = pictures ? WebSearch.Pictures(words) : WebSearch.Pages;
        Policies.Check(permit, PolicyAction.SearchWeb, site: service);
        return GetAsync(permit, service, ct, pictures ? null : WebSearch.PagesRequest(words, news: kind == SearchKind.News));
    }

    /// <param name="question">For a service that wants to be sent something.</param>
    private static async Task<string> GetAsync(Permit permit, Uri address, CancellationToken ct, string? question = null)
    {
        for (int i = 0; i < 4; i++)
        {
            permit.StillWanted();
            using var request = new HttpRequestMessage(question is null ? HttpMethod.Get : HttpMethod.Post, address);
            request.Headers.UserAgent.ParseAdd("VoiceDash/1.0");
            if (question is not null)
            {
                request.Content = new StringContent(question, Encoding.UTF8, "application/json");
                request.Headers.Accept.ParseAdd("application/json, text/event-stream");
            }
            using var response = await Http.SendAsync(request, ct);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } next)
            {
                address = new Uri(address, next);
                if (address.Scheme != "https") throw new HttpRequestException("Not encrypted.");
                continue;
            }
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync(ct);
        }
        throw new HttpRequestException("Too many redirects.");
    }
}
