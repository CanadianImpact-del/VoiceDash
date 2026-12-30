using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VoiceDash.Core;

/// <summary>A download that isn't the expected file. The message is for the user.</summary>
public sealed class DownloadRejectedException(string message) : IOException(message);

/// <summary>
/// The only way VoiceDash downloads files to keep: over HTTPS all the way, no larger than expected, and with the hash
/// checked before the file gets its real name. Whatever goes wrong, nothing is left behind.
/// </summary>
public sealed class VerifiedDownloader : IDisposable
{
    private const int MaxRedirects = 5;
    private readonly TimeSpan _patience;
    private readonly HttpClient _http;

    /// <param name="handler">For tests. It must not follow redirects itself.</param>
    /// <param name="patience">How long a server may stay silent, before its answer or halfway.</param>
    public VerifiedDownloader(HttpMessageHandler? handler = null, TimeSpan? patience = null)
    {
        _patience = patience ?? TimeSpan.FromSeconds(60);
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("VoiceDash/1.0");
    }

    public async Task DownloadAsync(DownloadItem item, string path, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var part = $"{path}.{Guid.NewGuid():N}.part";
        try
        {
            using (var response = await GetAsync(new Uri(item.Url), ct))
            {
                if (response.Content.Headers.ContentLength is { } length && length != item.Size) throw WrongSize(item);
                using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using var source = await response.Content.ReadAsStreamAsync(ct);
                await using var file = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                var buffer = new byte[128 * 1024];
                long total = 0;
                while (true)
                {
                    stall.CancelAfter(_patience);
                    int read;
                    try { read = await source.ReadAsync(buffer, stall.Token); }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException("The download stopped making progress."); }
                    if (read == 0) break;
                    if ((total += read) > item.Size) throw WrongSize(item);
                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), ct);
                }
                if (total != item.Size) throw WrongSize(item);
                if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(item.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new DownloadRejectedException($"The downloaded {item.Name} isn't the file VoiceDash expects, so it wasn't kept.");
            }
            File.Move(part, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(part); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static DownloadRejectedException WrongSize(DownloadItem item) =>
        new($"The downloaded {item.Name} doesn't have the expected size, so it wasn't kept.");

    private async Task<HttpResponseMessage> GetAsync(Uri address, CancellationToken ct)
    {
        for (int i = 0; i <= MaxRedirects; i++)
        {
            if (address.Scheme != Uri.UriSchemeHttps) throw new DownloadRejectedException("A download was sent to an address that isn't secure, so I stopped.");
            using var connecting = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connecting.CancelAfter(_patience);
            HttpResponseMessage response;
            try { response = await _http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, connecting.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException("The download server didn't answer."); }
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } next)
            {
                response.Dispose();
                address = new Uri(address, next);
                continue;
            }
            try { return response.EnsureSuccessStatusCode(); }
            catch { response.Dispose(); throw; }
        }
        throw new DownloadRejectedException("A download was redirected too many times.");
    }

    public void Dispose() => _http.Dispose();
}

/// <summary>
/// Checks files that are already on the PC against their hash. A file that passed is only checked again when its size
/// or modified time changes, so starting VoiceDash doesn't read hundreds of megabytes every time.
/// </summary>
public sealed class VerifiedFiles(string statePath)
{
    private readonly object _lock = new();
    private Dictionary<string, string>? _passed; // path -> what it looked like, and the hash it passed

    public bool IsGood(string path, DownloadItem item)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length != item.Size) return false;
        return IsGood(path, $"{file.Length}|{file.LastWriteTimeUtc.Ticks}", item.Sha256, () => HashFile(path));
    }

    /// <summary>The same for a folder: its files must be exactly the expected ones.</summary>
    public bool IsGoodFolder(string folder, string treeHash)
    {
        if (!Directory.Exists(folder)) return false;
        var look = new StringBuilder();
        foreach (var (name, path) in Files(folder)) { var f = new FileInfo(path); look.Append($"{name}|{f.Length}|{f.LastWriteTimeUtc.Ticks}\n"); }
        return IsGood(folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(look.ToString()))), treeHash, () => TreeHash(folder));
    }

    private bool IsGood(string path, string look, string expected, Func<string> hash)
    {
        var state = $"{look}|{expected}".ToLowerInvariant();
        lock (_lock)
            if (Passed().TryGetValue(path, out var before) && before == state) return true;
        bool good = hash().Equals(expected, StringComparison.OrdinalIgnoreCase);
        lock (_lock)
        {
            if (good) Passed()[path] = state; else Passed().Remove(path);
            Save();
        }
        return good;
    }

    public static string HashFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    /// <summary>One hash for a folder: of its files' names and hashes, in order.</summary>
    public static string TreeHash(string folder)
    {
        var lines = Files(folder).Select(f => $"{f.Name}:{HashFile(f.Path)}\n");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(lines)))).ToLowerInvariant();
    }

    private static IEnumerable<(string Name, string Path)> Files(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(p => (Name: Path.GetRelativePath(folder, p).Replace('\\', '/'), Path: p)).OrderBy(f => f.Name, StringComparer.Ordinal);

    private Dictionary<string, string> Passed()
    {
        if (_passed is not null) return _passed;
        try { _passed = File.Exists(statePath) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(statePath)) : null; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return _passed = new(_passed ?? [], StringComparer.OrdinalIgnoreCase);
    }

    private void Save()
    {
        try
        {
            File.WriteAllText(statePath + ".tmp", JsonSerializer.Serialize(_passed));
            File.Move(statePath + ".tmp", statePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // it's only checked again next time
    }
}

public static class SafeZip
{
    /// <summary>Extracts a zip into a new folder. Checks every entry first, and extracts nothing when one points outside it or it's too big.</summary>
    public static void Extract(string zip, string folder, long maxBytes = 500_000_000, int maxFiles = 10_000)
    {
        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (Directory.Exists(root)) throw new IOException("The folder to extract to already exists.");
        using var archive = ZipFile.OpenRead(zip);
        if (archive.Entries.Count > maxFiles || archive.Entries.Sum(e => e.Length) > maxBytes) throw new InvalidDataException("The zip holds more than it should.");
        foreach (var entry in archive.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            const int symlink = 0xA000;
            if (name.Length == 0 || name.StartsWith('/') || name.Contains(':') || name.Split('/').Contains("..") || name.Any(char.IsControl)
                || ((entry.ExternalAttributes >> 16) & 0xF000) == symlink
                || !Path.GetFullPath(Path.Combine(root, name)).StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The zip has a file that points outside its folder.");
        }
        try { archive.ExtractToDirectory(root); }
        catch { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); throw; }
    }
}
