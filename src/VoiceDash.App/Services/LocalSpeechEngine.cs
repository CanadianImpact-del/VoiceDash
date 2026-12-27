using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>Pocket TTS or Kokoro: very natural voices that run on the processor, in a process of their own.</summary>
public sealed class LocalSpeechEngine(LocalSpeech engine) : ISpeechEngine
{
    private static readonly string Root = Path.Combine(AppPaths.Folder, "speech");
    private static readonly string Runtime = Path.Combine(Root, "sherpa-2.0.4");
    private static readonly SemaphoreSlim DownloadGate = new(1, 1);
    private static readonly TimeSpan LoadTime = TimeSpan.FromSeconds(60), Silence = TimeSpan.FromSeconds(12);

    private string Models => Path.Combine(Root, engine.ToString().ToLowerInvariant());
    private readonly object _lock = new();
    private Process? _process;
    private JobObject? _job;
    private LocalVoice? _voice;
    private int _rate, _sampleRate;

    public string Name => LocalVoice.EngineName(engine);
    public IReadOnlyList<string> Voices { get; } = [.. LocalVoice.All.Where(v => v.Engine == engine).Select(v => v.Name)];
    public bool Ready { get; private set; }

    /// <summary>The bytes still to download for a voice. 0 when it's all here.</summary>
    public static long Missing(LocalVoice voice)
    {
        var models = Path.Combine(Root, voice.Engine.ToString().ToLowerInvariant());
        long files = voice.Files.Where(f => !LocalFiles.IsGood(Path.Combine(models, f.Path), f.Item)).Sum(f => f.Item.Size);
        return files + (RuntimeHere ? 0 : Downloads.SpeechRuntime.Size);
    }

    private static bool RuntimeHere => Downloads.SpeechRuntimeFiles.All(f => LocalFiles.IsGood(Path.Combine(Runtime, f.Path), f.Item));

    public async Task PrepareAsync(string name, int rate, Action<string> notice, CancellationToken ct)
    {
        var voice = LocalVoice.Find(name) ?? throw new ArgumentException("No such voice.", nameof(name));
        lock (_lock)
            if (Ready && _voice == voice && _rate == rate && _process is { HasExited: false }) return;

        if (Missing(voice) is > 0 and var missing)
            notice($"Downloading the {name[..name.IndexOf(" (", StringComparison.Ordinal)]} voice ({Math.Max(1, missing / 1_000_000)} MB, one time). I'll use another voice until it's ready.");
        await DownloadGate.WaitAsync(ct);
        try
        {
            if (!RuntimeHere) await GetRuntimeAsync(ct);
            foreach (var (path, item) in voice.Files) await LocalFiles.EnsureAsync(Path.Combine(Models, path), item, null, ct);
        }
        finally { DownloadGate.Release(); }
        await Task.Run(() => Start(voice, rate), ct);
    }

    /// <summary>Takes the two files needed out of the package. They're checked again on their own.</summary>
    private static async Task GetRuntimeAsync(CancellationToken ct)
    {
        var zip = Runtime + ".zip";
        try
        {
            await LocalFiles.Downloader.DownloadAsync(Downloads.SpeechRuntime, zip, ct);
            Directory.CreateDirectory(Runtime);
            using var package = ZipFile.OpenRead(zip);
            foreach (var (file, item) in Downloads.SpeechRuntimeFiles)
            {
                var target = Path.Combine(Runtime, file);
                package.GetEntry("runtimes/win-x64/native/" + file)!.ExtractToFile(target, overwrite: true);
                if (!LocalFiles.IsGood(target, item)) throw new DownloadRejectedException("The speech program's files aren't what they should be, so they aren't used.");
            }
        }
        finally { File.Delete(zip); }
    }

    private void Start(LocalVoice voice, int rate)
    {
        lock (_lock)
        {
            StopProcess();
            var psi = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "VoiceDash.exe"), SpeechWorker.Argument)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            _job ??= new JobObject();
            var process = _process = Process.Start(psi) ?? throw new InvalidOperationException("The speech process didn't start.");
            _job.Add(process); // ends with VoiceDash, whatever happens
            process.ErrorDataReceived += (_, _) => { };
            process.BeginErrorReadLine();
            process.StandardInput.WriteLine(JsonSerializer.Serialize(new SpeechWorkerStart(voice.Engine, Runtime, Models, voice.Id, voice.British, Speed(rate))));
            process.StandardInput.Flush();
            while (Read(process, LoadTime, default) is var (kind, data) && kind != SpeechWorker.Ready || Take(data)) { }
            (_voice, _rate, Ready) = (voice, rate, true);
        }
        bool Take(byte[] data) { _sampleRate = BitConverter.ToInt32(data); return false; }
    }

    /// <summary>-10 to 10 as in Settings, the same steps as Piper's.</summary>
    private static double Speed(int rate) => 1 / Math.Clamp(1.0 - rate * 0.04, 0.5, 1.6);

    /// <summary>The memory and processor time its process has used, for comparing voices.</summary>
    public (long Memory, TimeSpan Processor)? Usage()
    {
        lock (_lock)
        {
            if (_process is not { HasExited: false } p) return null;
            p.Refresh();
            return (p.PeakWorkingSet64, p.TotalProcessorTime);
        }
    }

    public void Speak(string text, Action<AudioPart> sound, CancellationToken ct)
    {
        var process = _process;
        if (!Ready || process is not { HasExited: false }) throw new InvalidOperationException("The speech process isn't running.");
        var stretch = engine == LocalSpeech.Pocket ? new TimeStretch(Speed(_rate), _sampleRate) : null; // Kokoro does this itself
        try
        {
            process.StandardInput.WriteLine(JsonSerializer.Serialize(text));
            process.StandardInput.Flush();
            using var stop = ct.Register(() => { try { process.StandardInput.WriteLine(); process.StandardInput.Flush(); } catch (Exception ex) when (ex is IOException or InvalidOperationException) { } });
            while (true)
            {
                var (kind, data) = Read(process, Silence, default);
                if (kind == SpeechWorker.Done) break;
                if (kind != SpeechWorker.Sound || ct.IsCancellationRequested) continue;
                var samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(data);
                sound(new AudioPart(stretch?.Push(samples) ?? samples.ToArray(), _sampleRate));
            }
            ct.ThrowIfCancellationRequested();
            if (stretch?.Push([], last: true) is { Length: > 0 } rest) sound(new AudioPart(rest, _sampleRate));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Unload(); // what's in the pipe can't be trusted any more
            throw;
        }
    }

    private static (byte Kind, byte[] Data) Read(Process process, TimeSpan patience, CancellationToken ct)
    {
        var stream = process.StandardOutput.BaseStream;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(patience);
        var late = timeout.Token.Register(() => { try { process.Kill(); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { } });
        try
        {
            var head = new byte[5];
            stream.ReadExactly(head);
            int length = BitConverter.ToInt32(head, 1);
            if (length is < 0 or > 50_000_000) throw new IOException("The speech process sent something unexpected.");
            var data = new byte[length];
            stream.ReadExactly(data);
            return head[0] == SpeechWorker.Failed ? throw new InvalidOperationException(Encoding.UTF8.GetString(data)) : (head[0], data);
        }
        catch (EndOfStreamException) { throw new IOException(timeout.IsCancellationRequested ? "The speech process didn't answer." : "The speech process ended."); }
        finally { late.Dispose(); }
    }

    public void Unload() { lock (_lock) StopProcess(); }

    private void StopProcess()
    {
        Ready = false;
        _voice = null;
        if (_process is not { } p) return;
        _process = null;
        try { p.StandardInput.Close(); if (!p.WaitForExit(300)) p.Kill(); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception) { }
        p.Dispose();
    }

    public void Dispose()
    {
        Unload();
        _job?.Dispose();
    }
}
