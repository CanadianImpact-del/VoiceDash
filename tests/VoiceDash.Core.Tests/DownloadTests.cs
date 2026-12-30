using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public sealed class DownloadTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("vd-download").FullName;
    private static readonly byte[] Good = Encoding.UTF8.GetBytes("the right file");
    private static readonly DownloadItem Item = new("test file", "https://example.test/file", Good.Length, Convert.ToHexString(SHA256.HashData(Good)));
    private string Target => Path.Combine(_folder, "sub", "file.bin");

    public void Dispose() => TempFiles.DeleteFolder(_folder);

    /// <summary>Without an answer it stays silent.</summary>
    private sealed class Server(Func<Uri, HttpResponseMessage>? answer) : HttpMessageHandler
    {
        public List<Uri> Asked = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(request.RequestUri!);
            if (answer is null) await Task.Delay(Timeout.Infinite, ct);
            return answer!(request.RequestUri!);
        }
    }

    private static HttpResponseMessage Serve(byte[] body, bool tellLength = true)
    {
        HttpContent content = tellLength ? new ByteArrayContent(body) : new StreamContent(new Endless(body));
        return new(HttpStatusCode.OK) { Content = content };
    }

    /// <summary>A body whose length isn't known beforehand, optionally breaking off, or going silent without an end.</summary>
    private sealed class Endless(byte[] body, bool breaks = false, bool goesSilent = false) : Stream
    {
        private int _at;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (goesSilent && _at >= body.Length) await Task.Delay(Timeout.Infinite, ct);
            return await base.ReadAsync(buffer, ct);
        }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_at >= body.Length) return breaks ? throw new IOException("connection lost") : 0;
            int n = Math.Min(count, Math.Min(4, body.Length - _at));
            Array.Copy(body, _at, buffer, offset, n);
            _at += n;
            return n;
        }
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private async Task<Exception?> Download(Func<Uri, HttpResponseMessage>? answer, TimeSpan? patience = null, CancellationToken ct = default)
    {
        using var downloader = new VerifiedDownloader(new Server(answer), patience);
        return await Record.ExceptionAsync(() => downloader.DownloadAsync(Item, Target, ct).WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None));
    }

    private void NothingLeft() => Assert.Empty(Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories));

    [Fact]
    public async Task The_right_file_is_kept()
    {
        Assert.Null(await Download(_ => Serve(Good)));
        Assert.Equal(Good, File.ReadAllBytes(Target));
        Assert.Single(Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task A_wrong_hash_leaves_nothing()
    {
        var wrong = (byte[])Good.Clone();
        wrong[0]++;
        Assert.IsType<DownloadRejectedException>(await Download(_ => Serve(wrong)));
        NothingLeft();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_wrong_size_leaves_nothing(bool tellLength)
    {
        Assert.IsType<DownloadRejectedException>(await Download(_ => Serve([.. Good, 1], tellLength)));
        Assert.IsType<DownloadRejectedException>(await Download(_ => Serve(Good[..^1], tellLength)));
        NothingLeft();
    }

    [Fact]
    public async Task An_interrupted_download_leaves_the_old_file_alone()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
        File.WriteAllText(Target, "old");
        Assert.IsAssignableFrom<IOException>(await Download(_ => new(HttpStatusCode.OK) { Content = new StreamContent(new Endless(Good[..5], breaks: true)) }));
        Assert.Equal("old", File.ReadAllText(Target));
        Assert.Single(Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task A_silent_server_is_given_up_on()
    {
        static HttpResponseMessage HalfOfIt(Uri _) => new(HttpStatusCode.OK) { Content = new StreamContent(new Endless(Good[..5], goesSilent: true)) };
        var soon = TimeSpan.FromMilliseconds(200);
        Assert.Equal("The download server didn't answer.", Assert.IsType<IOException>(await Download(null, soon)).Message);
        Assert.Equal("The download stopped making progress.", Assert.IsType<IOException>(await Download(HalfOfIt, soon)).Message);
        NothingLeft();

        // Stopped by the user: that's no fault of the server.
        using var stop = new CancellationTokenSource(soon);
        Assert.IsAssignableFrom<OperationCanceledException>(await Download(HalfOfIt, ct: stop.Token));
        NothingLeft();
    }

    [Fact]
    public async Task A_redirect_is_followed_only_to_a_secure_address()
    {
        static HttpResponseMessage To(string where) => new(HttpStatusCode.Found) { Headers = { Location = new Uri(where, UriKind.RelativeOrAbsolute) } };
        Assert.Null(await Download(u => u.Host == "example.test" ? To("https://cdn.test/x") : Serve(Good)));
        File.Delete(Target);

        var server = new Server(u => u.Scheme == "https" ? To("http://cdn.test/x") : Serve(Good));
        using var downloader = new VerifiedDownloader(server);
        await Assert.ThrowsAsync<DownloadRejectedException>(() => downloader.DownloadAsync(Item, Target));
        Assert.All(server.Asked, u => Assert.Equal("https", u.Scheme)); // it was never even asked
        Assert.IsType<DownloadRejectedException>(await Download(_ => To("/again")));
        NothingLeft();
    }

    [Fact]
    public async Task A_server_error_leaves_nothing()
    {
        Assert.IsType<HttpRequestException>(await Download(_ => new(HttpStatusCode.NotFound)));
        NothingLeft();
    }

    [Fact]
    public void An_installed_file_is_checked_again_only_when_it_changes()
    {
        var file = Path.Combine(_folder, "a.bin");
        var state = Path.Combine(_folder, "state.json");
        File.WriteAllBytes(file, Good);
        Assert.True(new VerifiedFiles(state).IsGood(file, Item));

        // Same size and time: not read again. (That's the trade for a quick start.)
        var time = File.GetLastWriteTimeUtc(file);
        var bad = (byte[])Good.Clone();
        bad[0]++;
        File.WriteAllBytes(file, bad);
        File.SetLastWriteTimeUtc(file, time);
        Assert.True(new VerifiedFiles(state).IsGood(file, Item));

        File.SetLastWriteTimeUtc(file, time.AddSeconds(5));
        Assert.False(new VerifiedFiles(state).IsGood(file, Item));
        Assert.False(new VerifiedFiles(state).IsGood(file, Item));
        File.WriteAllBytes(file, Good);
        Assert.True(new VerifiedFiles(state).IsGood(file, Item));
        Assert.False(new VerifiedFiles(state).IsGood(file, Item with { Sha256 = new string('0', 64) })); // a new version of the manifest
        Assert.False(new VerifiedFiles(state).IsGood(file + ".missing", Item));

        File.WriteAllText(state, "not json");
        Assert.True(new VerifiedFiles(state).IsGood(file, Item));
    }

    [Fact]
    public void A_folder_must_hold_exactly_the_expected_files()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_folder, "tool", "data")).Parent!.FullName;
        File.WriteAllText(Path.Combine(folder, "a.exe"), "a");
        File.WriteAllText(Path.Combine(folder, "data", "b.txt"), "b");
        var hash = VerifiedFiles.TreeHash(folder);
        var files = new VerifiedFiles(Path.Combine(_folder, "state.json"));
        Assert.True(files.IsGoodFolder(folder, hash));
        File.WriteAllText(Path.Combine(folder, "extra.dll"), "x");
        Assert.False(files.IsGoodFolder(folder, hash));
        File.Delete(Path.Combine(folder, "extra.dll"));
        File.WriteAllText(Path.Combine(folder, "a.exe"), "changed");
        Assert.False(files.IsGoodFolder(folder, hash));
        Assert.False(files.IsGoodFolder(folder + "-missing", hash));
    }

    [Theory]
    [InlineData("../evil.txt")]
    [InlineData("ok/../../evil.txt")]
    [InlineData("..\\evil.txt")]
    [InlineData("/evil.txt")]
    [InlineData("C:/evil.txt")]
    [InlineData("ok.txt:stream")]
    public void A_zip_that_points_outside_is_not_extracted_at_all(string name)
    {
        var zip = Zip(("fine.txt", "fine"), (name, "evil"));
        var target = Path.Combine(_folder, "out");
        Assert.Throws<InvalidDataException>(() => SafeZip.Extract(zip, target));
        Assert.False(Directory.Exists(target));
        Assert.Equal([zip], Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void A_good_zip_is_extracted_and_a_huge_one_is_not()
    {
        var zip = Zip(("piper/piper.exe", "x"), ("piper/data/a", "y"));
        SafeZip.Extract(zip, Path.Combine(_folder, "out"));
        Assert.Equal("y", File.ReadAllText(Path.Combine(_folder, "out", "piper", "data", "a")));
        Assert.Throws<InvalidDataException>(() => SafeZip.Extract(zip, Path.Combine(_folder, "out2"), maxBytes: 1));
        Assert.Throws<InvalidDataException>(() => SafeZip.Extract(zip, Path.Combine(_folder, "out3"), maxFiles: 1));
    }

    private string Zip(params (string Name, string Text)[] files)
    {
        var path = Path.Combine(_folder, "test.zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, text) in files)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(text);
        }
        return path;
    }

    [Fact]
    public void Every_download_is_pinned()
    {
        Assert.Equal(35, Downloads.All.Count());
        foreach (var item in Downloads.All)
        {
            Assert.StartsWith("https://", item.Url);
            Assert.Matches("/(?:[0-9a-f]{40}|releases/download/[^/]+|org.k2fsa.sherpa.onnx.runtime.win-x64/[0-9.]+)/", item.Url); // a commit, a named release, or a package version, which nuget.org never changes: never a branch
            Assert.Matches("^[0-9a-f]{64}$", item.Sha256);
            Assert.InRange(item.Size, 1, 1_000_000_000);
        }
        Assert.Matches("^[0-9a-f]{64}$", Downloads.PiperFolderHash);
    }
}
