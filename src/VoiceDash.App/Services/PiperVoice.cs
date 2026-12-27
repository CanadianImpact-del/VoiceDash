using System.Collections.Concurrent;
using System.Diagnostics;
using System.Media;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>
/// A natural-sounding Piper voice: free, open source, runs offline once downloaded.
/// NewFormat voices (trained with newer Piper, e.g. Mike) need the current Piper, which only ships for Python.
/// </summary>
public sealed record NaturalVoice(string Name, string Id, bool NewFormat = false)
{
    public Downloads.Voice Files => Downloads.PiperVoices[Id];

    public static readonly NaturalVoice[] All =
    [
        new("Mike (natural voice, American man)", "en_US-mike-medium", NewFormat: true),
        new("Lessac (natural voice, American woman)", "en_US-lessac-medium"),
        new("Amy (natural voice, American woman)", "en_US-amy-medium"),
        new("Ryan (natural voice, American man)", "en_US-ryan-high"),
        new("Alba (natural voice, Scottish woman)", "en_GB-alba-medium"),
        new("Northern English (natural voice, man)", "en_GB-northern_english_male-medium"),
    ];

    /// <summary>The voices allowed on this PC: without the ones that run in Python when a policy or the restricted profile rules them out.</summary>
    public static IEnumerable<NaturalVoice> Available => All.Where(v => !v.NewFormat || Policies.Current.PythonVoice);
    public static NaturalVoice Default => Available.First();
    /// <summary>The voice by name, or the default when it isn't allowed. Null when it's not one of these.</summary>
    public static NaturalVoice? Find(string? name) => All.FirstOrDefault(v => v.Name == name) is { } voice ? (Available.Contains(voice) ? voice : Default) : null;
}

/// <summary>
/// Runs piper.exe once per voice and keeps it running: each sentence goes in on standard input and comes back
/// as a WAV file, which is played in order. About 0.15 s per sentence after a 2 s start.
/// </summary>
public sealed class PiperVoice : IDisposable
{
    private static readonly string PiperExe = Path.Combine(AppPaths.Folder, "piper", "piper.exe");
    private static readonly string VoicesFolder = Path.Combine(AppPaths.Folder, "voices");
    private static readonly string OutFolder = Path.Combine(Path.GetTempPath(), "VoiceDash-speech");

    // The current Piper (piper-tts on PyPI), in a private Python environment of its own. Every package is pinned by hash.
    private static readonly string PyEnv = Path.Combine(AppPaths.Folder, "piper-py");
    private static readonly string PyExe = Path.Combine(PyEnv, "Scripts", "python.exe");
    private static readonly string PyReady = Path.Combine(PyEnv, $"voicedash-{RequirementsHash[..16]}.ok");
    private static readonly string PyScript = Path.Combine(PyEnv, "voicedash_tts.py");

    private static string Requirements
    {
        get
        {
            using var reader = new StreamReader(typeof(PiperVoice).Assembly.GetManifestResourceStream("piper-requirements.txt")!);
            return reader.ReadToEnd();
        }
    }

    // In the marker's name, so a changed list, or an environment from before packages were checked, is installed again.
    private static string RequirementsHash => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Requirements)));

    // Same protocol as piper.exe --output_dir: one sentence per input line, the WAV file's path per output line.
    private const string Script = """
        import argparse, os, sys, wave
        from piper_tts import PiperVoice, SynthesisConfig

        args = argparse.ArgumentParser()
        args.add_argument("--model", required=True)
        args.add_argument("--output_dir", required=True)
        args.add_argument("--length_scale", type=float, default=1.0)
        a = args.parse_args()
        sys.stdin.reconfigure(encoding="utf-8")
        sys.stdout.reconfigure(encoding="utf-8")
        voice = PiperVoice.load(a.model)
        config = SynthesisConfig(length_scale=a.length_scale)
        count = 0
        for line in sys.stdin:
            text = line.strip()
            if not text:
                continue
            count += 1
            path = os.path.join(a.output_dir, f"{os.getpid()}-{count}.wav")
            with wave.open(path, "wb") as w:
                voice.synthesize_wav(text, w, syn_config=config)
            print(path, flush=True)
        """;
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

    public PiperVoice()
    {
        _worker = new Thread(Work) { IsBackground = true, Name = "Piper speech" };
        _worker.Start();
    }

    private static string PiperFolder => Path.GetDirectoryName(PiperExe)!;

    /// <summary>Is everything the voice needs here, and the right files?</summary>
    public static bool IsDownloaded(NaturalVoice voice) =>
        (voice.NewFormat ? File.Exists(PyReady) && File.Exists(PyExe) : LocalFiles.Checked.IsGoodFolder(PiperFolder, Downloads.PiperFolderHash))
        && LocalFiles.IsGood(ModelPath(voice), voice.Files.Model) && LocalFiles.IsGood(ModelPath(voice) + ".json", voice.Files.Config);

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
        if (voice.NewFormat && !Policies.Current.PythonVoice) throw new PiperSetupException("That voice is turned off on this PC.");
        await DownloadGate.WaitAsync();
        try
        {
            if (voice.NewFormat) await InstallPiperTtsAsync();
            else if (!LocalFiles.Checked.IsGoodFolder(PiperFolder, Downloads.PiperFolderHash)) await InstallPiperAsync();
            await LocalFiles.EnsureAsync(ModelPath(voice) + ".json", voice.Files.Config, null);
            await LocalFiles.EnsureAsync(ModelPath(voice), voice.Files.Model, null);
        }
        finally
        {
            DownloadGate.Release();
        }
    }

    private static async Task InstallPiperAsync()
    {
        if (Directory.Exists(PiperFolder)) LocalFiles.Damaged("Piper voice program");
        // In VoiceDash's own folder: other programs can write to the shared temporary one.
        var zip = Path.Combine(AppPaths.Folder, "piper-new.zip");
        var staging = Path.Combine(AppPaths.Folder, "piper-new");
        try
        {
            await LocalFiles.Downloader.DownloadAsync(Downloads.Piper, zip);
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            SafeZip.Extract(zip, staging); // the zip holds a "piper" folder
            if (!VerifiedFiles.TreeHash(Path.Combine(staging, "piper")).Equals(Downloads.PiperFolderHash, StringComparison.OrdinalIgnoreCase))
                throw new DownloadRejectedException("Piper's files aren't what they should be, so they weren't kept.");
            if (Directory.Exists(PiperFolder)) Directory.Delete(PiperFolder, recursive: true);
            Directory.Move(Path.Combine(staging, "piper"), PiperFolder);
        }
        finally
        {
            File.Delete(zip);
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }

    /// <summary>Makes a private Python environment with piper-tts in it. Needs Python 3.11 or newer on the PC.</summary>
    private static async Task InstallPiperTtsAsync()
    {
        if (File.Exists(PyReady)) return;
        var python = FindPython() ?? throw new PiperSetupException(
            "The Mike voice needs Python (3.11 or newer). Install it from python.org, or pick a different voice in Settings.");
        // From nothing, so no package from an earlier, unchecked install stays.
        await RunAsync(python.Exe, [.. python.Args, "-m", "venv", "--clear", PyEnv], "making the Python environment");
        var list = Path.Combine(PyEnv, "piper-requirements.txt");
        File.WriteAllText(list, Requirements);
        // --isolated: no other package index from the user's own pip settings. Ready-made packages only, so no setup scripts run.
        await RunAsync(PyExe, ["-m",
            "pip",
            "install",
            "--isolated",
            "--index-url",
            "https://pypi.org/simple",
            "--require-hashes",
            "--only-binary",
            ":all:",
            "--no-cache-dir",
            "--disable-pip-version-check",
            "--quiet",
            "-r",
            list], "installing Piper");
        File.WriteAllText(PyReady, DateTime.Now.ToString("O"));
    }

    private static (string Exe, string[] Args)? FindPython()
    {
        foreach (var (exe, args) in new[] { ("py", new[] { "-3" }), ("python", Array.Empty<string>()) })
        {
            try
            {
                var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
                foreach (var a in args) psi.ArgumentList.Add(a);
                psi.ArgumentList.Add("-c");
                psi.ArgumentList.Add("import sys; print(sys.version_info >= (3, 11))");
                using var p = Process.Start(psi);
                if (p is null) continue;
                var output = p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(15000)) { p.Kill(); continue; }
                if (p.ExitCode == 0 && output.Trim() == "True") return (exe, args);
            }
            catch (System.ComponentModel.Win32Exception) { /* not installed */ }
        }
        return null;
    }

    private static async Task RunAsync(string exe, string[] args, string what)
    {
        var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new PiperSetupException($"Setting up the voice failed while {what}.");
        var output = p.StandardOutput.ReadToEndAsync();
        var errors = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        if (p.ExitCode != 0)
        {
            AppPaths.LogError("Setting up the voice", new InvalidOperationException($"{what}: exit {p.ExitCode}: {await errors} {await output}"));
            throw new PiperSetupException($"Setting up the voice failed while {what}. The details are in errors.log.");
        }
    }

    private void Restart(NaturalVoice voice, int rate)
    {
        lock (_lock)
        {
            StopProcess();
            Directory.CreateDirectory(OutFolder);
            // Rate -10..10 maps to slower..faster speech.
            var lengthScale = Math.Clamp(1.0 - rate * 0.04, 0.5, 1.6).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            var psi = new ProcessStartInfo(voice.NewFormat ? PyExe : PiperExe)
            {
                StandardInputEncoding = new System.Text.UTF8Encoding(false),
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(PiperExe)!,
            };
            string[] args = voice.NewFormat
                ? [PyScript, "--model", ModelPath(voice), "--output_dir", OutFolder, "--length_scale", lengthScale]
                : ["--model", ModelPath(voice), "--output_dir", OutFolder, "--length_scale", lengthScale, "--quiet"];
            if (voice.NewFormat)
            {
                File.WriteAllText(PyScript, Script); // kept in step with this version of VoiceDash
                psi.WorkingDirectory = PyEnv;
            }
            foreach (var arg in args) psi.ArgumentList.Add(arg);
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
                if (!_process.WaitForExit(2000)) _process.Kill(entireProcessTree: true); // Python runs as launcher + worker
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

/// <summary>A voice setup problem to show the user as is.</summary>
public sealed class PiperSetupException(string message) : Exception(message);
