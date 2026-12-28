namespace VoiceDash.Core;

public enum SegmentEvent { None, Started, Ended }

/// <summary>
/// Cuts a stream of 32 ms audio frames into phrases, from a voice-activity model's speech probability for
/// each frame. A phrase starts after a few frames of speech (keeping a little audio from just before, so the
/// first sound isn't clipped) and ends after a pause long enough to mean "done", or at a length limit.
/// </summary>
public sealed class SpeechSegmenter
{
    public const int FrameSamples = 512;           // 32 ms at 16 kHz
    public const int SampleRate = 16000;

    private readonly float _startThreshold, _endThreshold;
    private readonly int _startFrames, _endFrames, _preRollFrames, _maxFrames, _minSpeechFrames;
    private readonly Queue<short[]> _preRoll = new();
    private readonly List<short[]> _phrase = [];
    private int _speechRun, _silenceRun, _speechFrames;

    /// <param name="pauseMs">How long a pause ends a phrase. Shorter feels snappier; longer lets people stop to think.</param>
    public SpeechSegmenter(float startThreshold = 0.5f, float endThreshold = 0.35f, int pauseMs = 800,
                           int preRollMs = 320, int maxPhraseMs = 15000, int minSpeechMs = 160)
    {
        _startThreshold = startThreshold;
        _endThreshold = endThreshold;
        _startFrames = 2;
        _endFrames = Frames(pauseMs);
        _preRollFrames = Frames(preRollMs);
        _maxFrames = Frames(maxPhraseMs);
        _minSpeechFrames = Frames(minSpeechMs);
    }

    private static int Frames(int ms) => Math.Max(1, (int)Math.Ceiling(ms * SampleRate / 1000.0 / FrameSamples));

    public bool InSpeech { get; private set; }

    /// <summary>The finished phrase after Ended, as 16 kHz mono 16-bit samples.</summary>
    public short[] LastPhrase { get; private set; } = [];

    /// <summary>The phrase so far, while InSpeech (for showing words as they're said).</summary>
    public short[] Current() => Concat(_phrase);

    public SegmentEvent Push(short[] frame, float speechProbability)
    {
        if (frame.Length != FrameSamples) throw new ArgumentException($"Frames must be {FrameSamples} samples.", nameof(frame));

        if (!InSpeech)
        {
            _preRoll.Enqueue(frame);
            while (_preRoll.Count > _preRollFrames + _startFrames) _preRoll.Dequeue();
            _speechRun = speechProbability >= _startThreshold ? _speechRun + 1 : 0;
            if (_speechRun < _startFrames) return SegmentEvent.None;

            InSpeech = true;
            _phrase.Clear();
            _phrase.AddRange(_preRoll);
            _preRoll.Clear();
            _silenceRun = 0;
            _speechFrames = _speechRun;
            return SegmentEvent.Started;
        }

        _phrase.Add(frame);
        if (speechProbability < _endThreshold) _silenceRun++;
        else { _silenceRun = 0; if (speechProbability >= _startThreshold) _speechFrames++; }

        if (_silenceRun < _endFrames && _phrase.Count < _maxFrames) return SegmentEvent.None;

        InSpeech = false;
        _speechRun = 0;
        // Drop most of the trailing pause, keeping a little so the last word isn't cut.
        int trim = Math.Max(0, _silenceRun - Frames(200));
        var kept = _phrase.Take(_phrase.Count - trim).ToList();
        _phrase.Clear();
        if (_speechFrames < _minSpeechFrames) { LastPhrase = []; return SegmentEvent.None; } // a click or a cough
        LastPhrase = Concat(kept);
        return SegmentEvent.Ended;
    }

    /// <summary>Forgets everything (after muting, or while VoiceDash is talking).</summary>
    public void Reset()
    {
        InSpeech = false;
        _speechRun = _silenceRun = _speechFrames = 0;
        _preRoll.Clear();
        _phrase.Clear();
    }

    private static short[] Concat(IReadOnlyCollection<short[]> frames)
    {
        var all = new short[frames.Count * FrameSamples];
        int i = 0;
        foreach (var f in frames) { Array.Copy(f, 0, all, i, FrameSamples); i += FrameSamples; }
        return all;
    }

    /// <summary>Wraps samples as a 16 kHz mono 16-bit WAV file.</summary>
    public static byte[] ToWav(short[] samples)
    {
        var wav = new byte[44 + samples.Length * 2];
        var s = wav.AsSpan();
        "RIFF"u8.CopyTo(s);
        BitConverter.TryWriteBytes(s[4..], 36 + samples.Length * 2);
        "WAVEfmt "u8.CopyTo(s[8..]);
        BitConverter.TryWriteBytes(s[16..], 16);
        BitConverter.TryWriteBytes(s[20..], (short)1);
        BitConverter.TryWriteBytes(s[22..], (short)1);
        BitConverter.TryWriteBytes(s[24..], SampleRate);
        BitConverter.TryWriteBytes(s[28..], SampleRate * 2);
        BitConverter.TryWriteBytes(s[32..], (short)2);
        BitConverter.TryWriteBytes(s[34..], (short)16);
        "data"u8.CopyTo(s[36..]);
        BitConverter.TryWriteBytes(s[40..], samples.Length * 2);
        Buffer.BlockCopy(samples, 0, wav, 44, samples.Length * 2);
        return wav;
    }
}
