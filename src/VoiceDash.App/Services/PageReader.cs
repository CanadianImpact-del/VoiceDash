using System.Net.Http;
using System.Text;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>Downloads a web page and keeps its readable text. Pages behind a sign-in come back as their sign-in page.</summary>
public static class PageReader
{
    private const int MaxBytes = 4_000_000;
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(15),
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36");
        http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
        return http;
    }

    public static async Task<(string Title, string Text)> ReadAsync(Uri address, CancellationToken ct)
    {
        var (body, type) = await DownloadAsync(address, ct);
        return type.Contains("html", StringComparison.OrdinalIgnoreCase) || type.Contains("xml", StringComparison.OrdinalIgnoreCase)
            ? PageText.Extract(body)
            : ("", body.Length > PageText.MaxChars ? body[..PageText.MaxChars] : body);
    }

    /// <summary>The page's HTML as served (before any scripts run).</summary>
    public static async Task<string> HtmlAsync(Uri address, CancellationToken ct) => (await DownloadAsync(address, ct)).Body;

    private static async Task<(string Body, string Type)> DownloadAsync(Uri address, CancellationToken ct)
    {
        using var response = await Http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var type = response.Content.Headers.ContentType?.MediaType ?? "text/html";
        if (!type.StartsWith("text/", StringComparison.OrdinalIgnoreCase) && !type.Contains("xml", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException(type);

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0 && buffer.Length < MaxBytes) buffer.Write(chunk, 0, read);

        Encoding encoding;
        try { encoding = response.Content.Headers.ContentType?.CharSet is { Length: > 0 } cs ? Encoding.GetEncoding(cs.Trim('"')) : Encoding.UTF8; }
        catch (ArgumentException) { encoding = Encoding.UTF8; }
        return (encoding.GetString(buffer.GetBuffer(), 0, (int)buffer.Length), type);
    }
}
