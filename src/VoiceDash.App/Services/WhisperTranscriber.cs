using System.Diagnostics;
using System.Text;
using VoiceDash.Core;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace VoiceDash.App.Services;

/// <summary>Windows lacks something that VoiceDash needs. The message is for the user.</summary>
public sealed class MissingInWindowsException(string message) : Exception(message);

/// <summary>
/// Offline speech-to-text with Whisper. base.en (~150 MB) is always loaded, and is the only model on a PC
/// without a usable graphics card. With one (through Vulkan), medium.en (~515 MB) is downloaded too and
/// writes the final words of each phrase in under a second, while base.en shows words as they're spoken.
/// While the local language model is on, medium.en stays unloaded: a 4 GB card can't hold both. The PC's integrated
/// graphics can't take it instead: whisper.cpp's Vulkan code leaves integrated graphics out whenever there's a separate card,
/// and WhisperFactoryOptions.GpuDevice only picks from what's left.
/// </summary>
public sealed class WhisperTranscriber : ITranscriber
{
    private static readonly string Models = Path.Combine(AppPaths.Folder, "models");
    private static readonly string FastPath = Path.Combine(Models, "ggml-base.en.bin");
    private static readonly string AccuratePath = Path.Combine(Models, "ggml-medium.en-q5_0.bin");
    private readonly SemaphoreSlim _gate = new(1, 1); // one transcription at a time
    private WhisperFactory? _fast, _accurate;

    public bool Ready => _fast is not null;
    /// <summary>True when the graphics card does the work.</summary>
    public bool OnGpu { get; private set; }
    public bool AccurateReady => _accurate is not null;

    /// <summary>Loads base.en (downloading it if needed). Returns true when it had to download.</summary>
    public async Task<bool> InitializeAsync(Action downloading, CancellationToken ct)
    {
        if (!HasRuntime(Path.Combine(Environment.SystemDirectory, "msvcp140.dll")))
            throw new MissingInWindowsException("Windows is missing Microsoft's Visual C++ runtime, or has an old one. You can get it at aka.ms/vs/17/release/vc_redist.x64.exe.");
        bool downloaded = await LocalFiles.EnsureAsync(FastPath, Downloads.WhisperBase, downloading, ct);
        _fast = WhisperFactory.FromPath(FastPath);
        OnGpu = RuntimeOptions.LoadedLibrary is RuntimeLibrary.Vulkan or RuntimeLibrary.Cuda;
        VoiceLog.Write($"whisper runtime: {RuntimeOptions.LoadedLibrary}");
        return downloaded;
    }

    /// <summary>
    /// Is there a C++ runtime for the parts that recognize speech? The installer brings it, but a PC that VoiceDash was built on may not
    /// have it. They were built for 14.43 and 14.44, and with one from before 14.40 such parts can crash.
    /// </summary>
    internal static bool HasRuntime(string file) =>
        File.Exists(file) && FileVersionInfo.GetVersionInfo(file) is { FileMajorPart: 14, FileMinorPart: >= 40 };

    /// <summary>On a graphics card, loads medium.en (downloading it if needed). Returns true when it had to download.</summary>
    public async Task<bool> LoadAccurateAsync(Action downloading, CancellationToken ct)
    {
        if (!OnGpu) return false;
        bool downloaded = await LocalFiles.EnsureAsync(AccuratePath, Downloads.WhisperMedium, downloading, ct);
        _accurate = WhisperFactory.FromPath(AccuratePath);
        return downloaded;
    }

    /// <summary>Gives medium.en's graphics memory back; base.en takes over. Waits for a transcription that's running.</summary>
    public async Task UnloadAccurateAsync()
    {
        await _gate.WaitAsync();
        try
        {
            _accurate?.Dispose();
            _accurate = null;
        }
        finally { _gate.Release(); }
    }

    /// <summary>The final words of a phrase, with the most accurate model loaded. Null when no words came out.</summary>
    public Task<string?> TranscribeAsync(byte[] wav, string prompt, CancellationToken ct) =>
        RunAsync(accurate: true, wav, prompt, wait: true, ct);

    /// <summary>A quick guess at the words so far; null (rather than waiting) when a transcription is already running.</summary>
    public Task<string?> PreviewAsync(byte[] wav, string prompt, CancellationToken ct) =>
        RunAsync(accurate: false, wav, prompt, wait: false, ct);

    private async Task<string?> RunAsync(bool accurate, byte[] wav, string prompt, bool wait, CancellationToken ct)
    {
        if (_fast is null) return null;
        if (wait) await _gate.WaitAsync(ct);
        else if (!await _gate.WaitAsync(0, ct)) return null;
        try
        {
            // Picked here, where it can't be unloaded meanwhile.
            var factory = accurate ? _accurate ?? _fast : _fast;
            var builder = factory.CreateBuilder().WithLanguage("en");
            if (prompt.Length > 0) builder = builder.WithPrompt(prompt); // names it should expect: the wake word and the apps
            using var processor = builder.Build();
            using var audio = new MemoryStream(WavAudio.ToWhisperFormat(wav));
            var sb = new StringBuilder();
            await foreach (var segment in processor.ProcessAsync(audio, ct)) sb.Append(segment.Text);
            var text = Transcript.RemoveTags(sb.ToString()).Trim().TrimStart('-', ' ');
            return text.Length == 0 ? null : text; // callers filter phantom phrases ("yeah" is real after a question)
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        _accurate?.Dispose();
        _fast?.Dispose();
        _gate.Dispose();
    }
}
