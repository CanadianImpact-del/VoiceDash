using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Media;
using System.Net.Http;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>A natural-sounding Piper voice: free, open source, runs offline once downloaded.</summary>
public sealed record NaturalVoice(string Name, string Path)
{
    private const string Base = "https://huggingface.co/rhasspy/piper-voices/resolve/v1.0.0/";
    public string Id => System.IO.Path.GetFileName(Path);
    public string ModelUrl => Base + Path + ".onnx";
    public string ConfigUrl => Base + Path + ".onnx.json";

    public static readonly NaturalVoice[] All =
    [
        new("Lessac (natural voice, American woman)", "en/en_US/lessac/medium/en_US-lessac-medium"),
        new("Amy (natural voice, American woman)", "en/en_US/amy/medium/en_US-amy-medium"),
        new("Ryan (natural voice, American man)", "en/en_US/ryan/high/en_US-ryan-high"),
        new("Alba (natural voice, Scottish woman)", "en/en_GB/alba/medium/en_GB-alba-medium"),
        new("Northern English (natural voice, man)", "en/en_GB/northern_english_male/medium/en_GB-northern_english_male-medium"),
    ];

    public static NaturalVoice Default => All[0];
    public static NaturalVoice? Find(string? name) => All.FirstOrDefault(v => v.Name == name);
}

/// <summary>
/// Runs piper.exe once per voice and keeps it running: each sentence goes in on standard input and comes back
/// as a WAV file, which is played in order. About 0.15 s per sentence after a 2 s start.
/// </summary>
public sealed class PiperVoice : IDisposable
{
    private const string PiperUrl = "https://github.com/rhasspy/piper/releases/download/2023.11.14-2/piper_windows_amd64.zip";
    private static readonly string PiperExe = Path.Combine(AppPaths.Folder, "piper", "piper.exe");
    private static readonly string VoicesFolder = Path.Combine(AppPaths.Folder, "voices");
    private static readonly string OutFolder = Path.Combine(Path.GetTempPath(), "VoiceDash-speech");
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
    private static readonly SemaphoreSlim DownloadGate = new(1, 1);

    private readonly BlockingCollection<(string Text, int Generation)> _queue = new();
    private readonly SoundPlayer _player = new();
    private readonly Thread _worker;
    private readonly object _lock = new();
    private Process? _process;
    private int _generation, _volume = 100, _rate;

    /// <summary>Called once for every sentence passed to Say, after it played or was dropped.</summary>
    public event Action? SentenceDone;

    public NaturalVoice? Voice { get; private set; }
    public bool Ready { get; private set; }

    static PiperVoice() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("VoiceDash/1.0");

    public PiperVoice()
    {
        _worker = new Thread(Work) { IsBackground = true, Name = "Piper speech" };
        _worker.Start();
    }

    public static bool IsDownloaded(NaturalVoice voice) =>
        File.Exists(PiperExe) && File.Exists(ModelPath(voice)) && File.Exists(ModelPath(voice) + ".json");

    private static string ModelPath(NaturalVoice voice) => Path.Combine(VoicesFolder, voice.Id + ".onnx");

    /// <summary>Downloads Piper and the voice if needed (about 80 MB the first time), then starts it.</summary>
    public async Task UseAsync(NaturalVoice voice, int rate, int volume, Action downloading)
    {
        _volume = volume;
        lock (_lock)
            if (Voice == voice && _rate == rate && Ready && _process is { HasExited: false }) return; // already running as asked

        if (!IsDownloaded(voice))
        {
            downloading();
            await DownloadAsync(voice);
        }
        Restart(voice, rate);
    }

    public void SetVolume(int volume) => _volume = Math.Clamp(volume, 0, 100);

    private static async Task DownloadAsync(NaturalVoice voice)
    {
        await DownloadGate.WaitAsync();
        try
        {
            if (!File.Exists(PiperExe))
            {
                var zip = Path.Combine(Path.GetTempPath(), "voicedash-piper.zip");
                await DownloadFileAsync(PiperUrl, zip);
                var staging = Path.Combine(AppPaths.Folder, "piper-new");
                if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
                ZipFile.ExtractToDirectory(zip, staging); // the zip holds a "piper" folder
                File.Delete(zip);
                var target = Path.Combine(AppPaths.Folder, "piper");
                if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
                Directory.Move(Path.Combine(staging, "piper"), target);
                Directory.Delete(staging, recursive: true);
            }
            Directory.CreateDirectory(VoicesFolder);
            if (!File.Exists(ModelPath(voice) + ".json")) await DownloadFileAsync(voice.ConfigUrl, ModelPath(voice) + ".json");
            if (!File.Exists(ModelPath(voice))) await DownloadFileAsync(voice.ModelUrl, ModelPath(voice));
        }
        finally
        {
            DownloadGate.Release();
        }
    }

    private static async Task DownloadFileAsync(string url, string path)
    {
        var part = path + ".part";
        using (var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
        {
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync();
            await using var file = File.Create(part);
            await source.CopyToAsync(file);
        }
        File.Move(part, path, overwrite: true);
    }

    private void Restart(NaturalVoice voice, int rate)
    {
        lock (_lock)
        {
            StopProcess();
            Directory.CreateDirectory(OutFolder);
            // Rate -10..10 maps to slower..faster speech.
            var lengthScale = Math.Clamp(1.0 - rate * 0.04, 0.5, 1.6).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            var psi = new ProcessStartInfo(PiperExe)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(PiperExe)!,
            };
            foreach (var arg in new[] { "--model", ModelPath(voice), "--output_dir", OutFolder, "--length_scale", lengthScale, "--quiet" })
                psi.ArgumentList.Add(arg);
            _process = Process.Start(psi) ?? throw new InvalidOperationException("Piper didn't start.");
            _process.ErrorDataReceived += (_, _) => { }; // drain, so a chatty error stream can't block it
            _process.BeginErrorReadLine();
            Voice = voice;
            _rate = rate;
            Ready = true;
        }
    }

    /// <summary>Stops Piper to free its memory (a Windows voice was chosen).</summary>
    public void Unload()
    {
        StopAll();
        lock (_lock) { StopProcess(); Ready = false; Voice = null; }
    }

    public void Say(string text)
    {
        // One sentence per line on Piper's input.
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        _queue.Add((line, Volatile.Read(ref _generation)));
    }

    public void StopAll()
    {
        Interlocked.Increment(ref _generation); // queued sentences are dropped
        try { _player.Stop(); } catch (InvalidOperationException) { }
    }

    private void Work()
    {
        foreach (var (text, generation) in _queue.GetConsumingEnumerable())
        {
            try
            {
                if (generation != Volatile.Read(ref _generation) || text.Length == 0) continue;
                var wav = Synthesize(text);
                if (wav is null || generation != Volatile.Read(ref _generation)) continue;
                WavAudio.ScaleVolume(wav, _volume);
                using var stream = new MemoryStream(wav);
                _player.Stream = stream;
                _player.PlaySync();
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or FormatException or TimeoutException)
            {
                AppPaths.LogError("Speaking with Piper", ex);
                lock (_lock) { Ready = false; StopProcess(); }
            }
            finally
            {
                SentenceDone?.Invoke();
            }
        }
    }

    private byte[]? Synthesize(string text)
    {
        Process process;
        lock (_lock)
        {
            if (_process is not { HasExited: false } p) { Ready = false; return null; }
            process = p;
        }
        process.StandardInput.WriteLine(text);
        process.StandardInput.Flush();
        var read = process.StandardOutput.ReadLineAsync();
        if (!read.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException("Piper didn't answer.");
        var path = read.Result;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try { return File.ReadAllBytes(path); }
        finally { try { File.Delete(path); } catch (IOException) { } }
    }

    private void StopProcess()
    {
        if (_process is null) return;
        try
        {
            if (!_process.HasExited)
            {
                _process.StandardInput.Close();
                if (!_process.WaitForExit(1000)) _process.Kill();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception) { }
        _process.Dispose();
        _process = null;
    }

    public void Dispose()
    {
        StopAll();
        _queue.CompleteAdding();
        lock (_lock) StopProcess();
        _player.Dispose();
    }
}
