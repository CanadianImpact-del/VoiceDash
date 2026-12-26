using System.Net.Http;
using System.Security.Cryptography;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using NAudio.Wave;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>
/// Records the microphone and cuts it into phrases with Silero VAD (a small speech-detection model,
/// downloaded once, ~2 MB). Raises PhraseStarted while someone talks and PhraseEnded with the audio when
/// they stop. What the words are, and whether they were meant for VoiceDash, is decided by the caller.
/// </summary>
public sealed class MicListener : IDisposable
{
    private const string ModelUrl = "https://github.com/snakers4/silero-vad/raw/v5.1.2/src/silero_vad/data/silero_vad.onnx";
    private const string ModelSha256 = "2623A2953F6FF3D2C1E61740C6CDB7168133479B267DFEF114A4A3CC5BDD788F";
    private static readonly string ModelPath = Path.Combine(AppPaths.Folder, "models", "silero_vad.onnx");
    private const int Context = 64; // Silero v5 looks at the end of the previous frame too

    private readonly object _lock = new();
    private readonly SpeechSegmenter _segmenter = new();
    private InferenceSession? _vad;
    private float[] _state = new float[2 * 128];
    private readonly float[] _context = new float[Context];
    private readonly List<short> _pending = new(SpeechSegmenter.FrameSamples * 2);
    private WaveInEvent? _mic;
    private Thread? _testFeeder;
    private volatile bool _disposed;
    private bool _paused;

    public event Action? PhraseStarted;
    /// <summary>The phrase as a 16 kHz mono WAV.</summary>
    public event Action<byte[]>? PhraseEnded;
    public event Action<int>? Level;
    public event Action<string>? Failed;

    public bool InSpeech { get { lock (_lock) return _segmenter.InSpeech; } }

    /// <summary>While paused (muted, or VoiceDash is talking) audio is dropped and any phrase in progress is forgotten.</summary>
    public bool Paused
    {
        get => _paused;
        set { lock (_lock) { _paused = value; if (value) ResetLocked(); } }
    }

    /// <summary>The phrase so far as a WAV, while someone is talking.</summary>
    public byte[]? CurrentPhrase()
    {
        lock (_lock) return _segmenter.InSpeech ? SpeechSegmenter.ToWav(_segmenter.Current()) : null;
    }

    /// <summary>Downloads the VAD model if needed and starts the microphone.</summary>
    public async Task StartAsync()
    {
        if (!File.Exists(ModelPath)) await DownloadModelAsync();
        _vad = new InferenceSession(ModelPath, new SessionOptions { InterOpNumThreads = 1, IntraOpNumThreads = 1 });

        // For testing without a microphone: VOICEDASH_TEST_WAV=<file> plays that recording at real speed.
        var testWav = Environment.GetEnvironmentVariable("VOICEDASH_TEST_WAV");
        if (testWav is not null && File.Exists(testWav))
        {
            var samples = WavAudio.ToWhisperFormat(File.ReadAllBytes(testWav), 0);
            _testFeeder = new Thread(() => FeedTestRecording(samples)) { IsBackground = true, Name = "Test recording" };
            _testFeeder.Start();
            return;
        }

        try
        {
            _mic = new WaveInEvent { WaveFormat = new WaveFormat(SpeechSegmenter.SampleRate, 16, 1), BufferMilliseconds = 32, NumberOfBuffers = 4 };
            _mic.DataAvailable += (_, e) => OnAudio(e.Buffer, e.BytesRecorded);
            _mic.RecordingStopped += (_, e) => { if (e.Exception is not null && !_disposed) Failed?.Invoke("The microphone stopped working. Check it's plugged in, then restart VoiceDash."); };
            _mic.StartRecording();
        }
        catch (NAudio.MmException ex)
        {
            AppPaths.LogError("Starting the microphone", ex);
            Failed?.Invoke("No microphone found. Plug one in, then reopen VoiceDash. You can still type commands.");
        }
    }

    private static async Task DownloadModelAsync()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("VoiceDash/1.0");
        var bytes = await http.GetByteArrayAsync(ModelUrl);
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(ModelSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The downloaded speech-detection model didn't match the expected file.");
        Directory.CreateDirectory(Path.GetDirectoryName(ModelPath)!);
        await File.WriteAllBytesAsync(ModelPath + ".part", bytes);
        File.Move(ModelPath + ".part", ModelPath, overwrite: true);
    }

    private void FeedTestRecording(byte[] wav)
    {
        const int chunk = SpeechSegmenter.FrameSamples * 2;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        long sent = 0;
        var silence = new byte[chunk];
        while (!_disposed)
        {
            long due = clock.ElapsedMilliseconds * 32; // bytes per ms at 16 kHz, 16-bit
            if (sent + chunk > due) { Thread.Sleep(10); continue; }
            int offset = 44 + (int)sent;
            if (offset + chunk <= wav.Length) OnAudio(wav[offset..(offset + chunk)], chunk);
            else OnAudio(silence, chunk);
            sent += chunk;
        }
    }

    private void OnAudio(byte[] buffer, int count)
    {
        if (_disposed || _vad is null) return;
        int peak = 0;
        for (int i = 0; i + 1 < count; i += 2)
        {
            short s = (short)(buffer[i] | buffer[i + 1] << 8);
            peak = Math.Max(peak, Math.Abs((int)s));
        }
        Level?.Invoke(Math.Min(100, peak * 100 / 12000));

        SegmentEvent ev = SegmentEvent.None;
        byte[]? phrase = null;
        lock (_lock)
        {
            if (_paused) return;
            for (int i = 0; i + 1 < count; i += 2) _pending.Add((short)(buffer[i] | buffer[i + 1] << 8));
            while (_pending.Count >= SpeechSegmenter.FrameSamples)
            {
                var frame = _pending.GetRange(0, SpeechSegmenter.FrameSamples).ToArray();
                _pending.RemoveRange(0, SpeechSegmenter.FrameSamples);
                var e = _segmenter.Push(frame, SpeechProbability(frame));
                if (e == SegmentEvent.Started) ev = SegmentEvent.Started;
                if (e == SegmentEvent.Ended) { ev = SegmentEvent.Ended; phrase = SpeechSegmenter.ToWav(_segmenter.LastPhrase); }
            }
        }
        if (ev == SegmentEvent.Started) PhraseStarted?.Invoke();
        if (phrase is not null) PhraseEnded?.Invoke(phrase);
    }

    private float SpeechProbability(short[] frame)
    {
        var x = new float[Context + frame.Length];
        Array.Copy(_context, x, Context);
        for (int i = 0; i < frame.Length; i++) x[Context + i] = frame[i] / 32768f;
        Array.Copy(x, x.Length - Context, _context, 0, Context);

        var inputs = new[]
        {
            NamedOnnxValue.CreateFromTensor("input", new DenseTensor<float>(x, [1, x.Length])),
            NamedOnnxValue.CreateFromTensor("state", new DenseTensor<float>(_state, [2, 1, 128])),
            NamedOnnxValue.CreateFromTensor("sr", new DenseTensor<long>(new long[] { SpeechSegmenter.SampleRate }, [])),
        };
        using var results = _vad!.Run(inputs);
        float p = 0;
        foreach (var r in results)
        {
            if (r.Name == "output") p = r.AsTensor<float>().GetValue(0);
            else if (r.Name == "stateN") _state = r.AsTensor<float>().ToArray();
        }
        return p;
    }

    private void ResetLocked()
    {
        _segmenter.Reset();
        _pending.Clear();
        _state = new float[2 * 128];
        Array.Clear(_context);
    }

    public void Dispose()
    {
        _disposed = true;
        try { _mic?.StopRecording(); } catch (NAudio.MmException) { }
        _mic?.Dispose();
        _vad?.Dispose();
    }
}

/// <summary>voice.log in %AppData%\VoiceDash: what was heard and what was done with it. Kept on this PC only.</summary>
public static class VoiceLog
{
    public static void Write(string line)
    {
        try
        {
            var path = Path.Combine(AppPaths.Folder, "voice.log");
            if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) File.Delete(path);
            File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} {line}{Environment.NewLine}");
        }
        catch (IOException) { }
    }
}
