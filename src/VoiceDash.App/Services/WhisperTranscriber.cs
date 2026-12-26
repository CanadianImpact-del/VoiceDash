using System.Text;
using VoiceDash.Core;
using Whisper.net;
using Whisper.net.Ggml;

namespace VoiceDash.App.Services;

/// <summary>
/// Offline speech-to-text with Whisper (base.en model). Much more accurate than Windows' built-in dictation.
/// The model (~150 MB) downloads once to %AppData%\VoiceDash\models; until then callers fall back to Windows' text.
/// </summary>
public sealed class WhisperTranscriber : IDisposable
{
    private static readonly string ModelPath = Path.Combine(AppPaths.Folder, "models", "ggml-base.en.bin");
    private readonly SemaphoreSlim _gate = new(1, 1); // one transcription at a time
    private WhisperFactory? _factory;

    public bool Ready => _factory is not null;


    /// <summary>Loads the model, downloading it first if needed. Returns true when it had to download.</summary>
    public async Task<bool> InitializeAsync(Action downloading, CancellationToken ct)
    {
        bool downloaded = false;
        if (!File.Exists(ModelPath))
        {
            downloading();
            downloaded = true;
            Directory.CreateDirectory(Path.GetDirectoryName(ModelPath)!);
            var part = ModelPath + ".part";
            await using (var source = await WhisperGgmlDownloader.Default.GetGgmlModelAsync(GgmlType.BaseEn, cancellationToken: ct))
            await using (var file = File.Create(part))
            {
                await source.CopyToAsync(file, ct);
            }
            File.Move(part, ModelPath, overwrite: true);
        }
        _factory = WhisperFactory.FromPath(ModelPath);
        return downloaded;
    }

    /// <summary>Transcribes a WAV recording (16 kHz mono). Returns null when no words came out.</summary>
    public async Task<string?> TranscribeAsync(byte[] wav, string prompt, CancellationToken ct)
    {
        if (_factory is null) return null;
        await _gate.WaitAsync(ct);
        try
        {
            var builder = _factory.CreateBuilder().WithLanguage("en");
            if (prompt.Length > 0) builder = builder.WithPrompt(prompt); // names it should expect: the wake word and the apps
            using var processor = builder.Build();
            using var audio = new MemoryStream(wav);
            var sb = new StringBuilder();
            await foreach (var segment in processor.ProcessAsync(audio, ct)) sb.Append(segment.Text);

            var text = Transcript.RemoveTags(sb.ToString());
            return text.Length == 0 ? null : text; // callers filter phantom phrases ("yeah" is real after a question)
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        _factory?.Dispose();
        _gate.Dispose();
    }
}
