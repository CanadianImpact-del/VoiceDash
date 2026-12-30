using NAudio.Wave;

namespace VoiceDash.App.Services;

/// <summary>
/// Plays speech as it comes in, one sentence after the other without gaps. When there's nothing to play yet it's silent
/// instead of stopping. Stop is immediate.
/// </summary>
public interface ISpeechOutput : IDisposable
{
    /// <summary>Sound that's waiting to be played.</summary>
    TimeSpan Waiting { get; }
    void Play(AudioPart part, int volume);
    /// <summary>Calls back when everything handed over so far has been heard, or was dropped by Stop.</summary>
    void WhenHeard(Action done);
    void Stop();
}

public sealed class SpeechOutput : ISpeechOutput
{
    private const int Latency = 120; // milliseconds in the sound card's queue
    private readonly object _lock = new();
    private readonly Queue<(long At, Action Done)> _marks = new();
    private readonly System.Threading.Timer _timer;
    private IWavePlayer? _device;
    private BufferedWaveProvider? _buffer;
    private long _written;
    private int _idle;

    /// <summary>The device Windows uses at this moment. Tests have their own.</summary>
    internal Func<IWavePlayer> NewDevice = () => new WaveOutEvent { DesiredLatency = Latency, NumberOfBuffers = 3 };

    public SpeechOutput() => _timer = new System.Threading.Timer(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);

    public TimeSpan Waiting { get { lock (_lock) return _buffer?.BufferedDuration ?? TimeSpan.Zero; } }

    public void Play(AudioPart part, int volume)
    {
        var bytes = new byte[part.Samples.Length * 2];
        float scale = Math.Clamp(volume, 0, 100) / 100f * 32767;
        for (int i = 0; i < part.Samples.Length; i++)
            BitConverter.TryWriteBytes(bytes.AsSpan(i * 2), (short)(Math.Clamp(part.Samples[i], -1f, 1f) * scale));

        for (int at = 0; at < bytes.Length;)
        {
            lock (_lock)
            {
                if (_buffer is null || _buffer.WaveFormat.SampleRate == part.Rate)
                {
                    if (_buffer is null) Open(part.Rate);
                    int room = Math.Min(bytes.Length - at, (_buffer!.BufferLength - _buffer.BufferedBytes) / 2 * 2);
                    if (room > 0) { _buffer.AddSamples(bytes, at, room); _written += room; at += room; _idle = 0; }
                }
                else if (_buffer.BufferedBytes == 0 && _idle >= 5) Close(); // another voice: when this one has finished
            }
            if (at < bytes.Length) Thread.Sleep(20);
        }
    }

    private void Open(int rate)
    {
        _buffer = new BufferedWaveProvider(new WaveFormat(rate, 16, 1)) { BufferDuration = TimeSpan.FromSeconds(30), ReadFully = true };
        _device = NewDevice();
        _device.Init(_buffer);
        _device.Play();
        _written = 0;
        _idle = 0;
        _timer.Change(20, 20);
    }

    private void Close()
    {
        _timer.Change(Timeout.Infinite, Timeout.Infinite);
        _device?.Dispose();
        (_device, _buffer) = (null, null);
        _written = 0;
    }

    public void WhenHeard(Action done)
    {
        lock (_lock)
        {
            if (_buffer is not null) { _marks.Enqueue((_written, done)); return; }
        }
        done();
    }

    private void Tick()
    {
        var heard = new List<Action>();
        lock (_lock)
        {
            if (_buffer is null) return;
            _idle = _buffer.BufferedBytes == 0 ? _idle + 1 : 0;
            // What left the buffer still has to pass through the sound card.
            long inCard = _idle > Latency / 20 ? 0 : (long)_buffer.WaveFormat.AverageBytesPerSecond * Latency / 1000;
            long played = _written - _buffer.BufferedBytes - inCard;
            while (_marks.TryPeek(out var mark) && mark.At <= played) { heard.Add(mark.Done); _marks.Dequeue(); }
            if (_idle > 100 && _marks.Count == 0) Close(); // two seconds of nothing: let go of the device
        }
        foreach (var done in heard) done();
    }

    public void Stop()
    {
        List<Action> dropped;
        lock (_lock)
        {
            dropped = [.. _marks.Select(m => m.Done)];
            _marks.Clear();
            try { _device?.Stop(); }
            catch (NAudio.MmException) { } // a headset that was just unplugged: it's silent already, and what comes next has to happen
            Close();
        }
        foreach (var done in dropped) done();
    }

    public void Dispose()
    {
        Stop();
        _timer.Dispose();
    }
}
