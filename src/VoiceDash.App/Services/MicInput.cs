using System.Runtime.InteropServices;
using System.Text;
using NAudio.Wave;
using VoiceDash.Core;

namespace VoiceDash.App.Services;

/// <summary>
/// Sound from the microphone Windows uses at the moment. It looks once a second which one that is, so a microphone that was
/// unplugged is used again when it's back, and another one as soon as it's chosen in Windows.
/// </summary>
public sealed class MicInput : IDisposable
{
    private const int Patience = 10; // seconds without any sound, not even silence: as good as gone. A wireless one may take a few to begin.
    private readonly object _lock = new();
    private readonly ManualResetEventSlim _over = new();
    private IWaveIn? _device;
    private string? _id;
    private int _quiet;
    private bool _gone; // and that was told

    /// <summary>The ID of the microphone Windows uses, or null when there's none, and how to get at it. Tests have their own.</summary>
    internal Func<string?> Wanted = WindowsControls.DefaultMicrophone;
    internal Func<bool> Forbidden = WindowsControls.MicrophoneBlocked;
    internal Func<string, (IWaveIn Device, string Name)?> Find = FindInWindows;

    /// <summary>16 kHz, 16 bit, mono, and how many bytes of it count.</summary>
    public event Action<byte[], int>? Sound;
    /// <summary>Sound comes from this microphone from now on, or from none. Nothing may be waited for in here.</summary>
    public event Action<string?>? Changed;

    /// <summary>Windows' privacy settings keep the microphone from programs like this one.</summary>
    public bool Blocked { get; private set; }

    public void Start() => new Thread(() => { do Look(); while (!_over.Wait(1000)); }) { IsBackground = true, Name = "Microphone" }.Start();

    internal void Look()
    {
        try
        {
            // Windows may take a moment, and sound goes on meanwhile.
            Blocked = Forbidden();
            var wanted = Blocked ? null : Wanted();
            lock (_lock) { if (!_over.IsSet) Use(wanted); }
        }
        catch (Exception ex) // nobody else would catch it on this thread, and the next look may go better
        {
            lock (_lock) { Close(); Gone(ex); }
        }
    }

    /// <summary>Goes on with the open microphone, or opens the one that Windows uses now.</summary>
    private void Use(string? wanted)
    {
        if (_device is not null && wanted == _id && ++_quiet < Patience) return;
        if (_quiet >= Patience) Gone(null);
        Close();
        (_id, _quiet) = (wanted, 0);
        if (wanted is not null && Find(wanted) is { } found) Open(found.Device, found.Name);
        else Gone(null);
    }

    private void Open(IWaveIn device, string name)
    {
        bool heard = false;
        device.DataAvailable += (_, e) =>
        {
            lock (_lock)
            {
                if (device != _device) return;
                _quiet = 0;
                Sound?.Invoke(e.Buffer, e.BytesRecorded);
                if (heard) return;
                (heard, _gone) = (true, false);
                Changed?.Invoke(name);
            }
        };
        device.RecordingStopped += (_, e) =>
        {
            lock (_lock)
            {
                if (device == _device)
                {
                    _device = null; // the next look opens it again, or another one
                    if (!heard) Gone(e.Exception);
                }
            }
            device.Dispose();
        };
        _device = device;
        try { device.StartRecording(); }
        catch { device.Dispose(); throw; }
    }

    private void Gone(Exception? why)
    {
        if (_gone || _over.IsSet) return;
        _gone = true;
        if (why is not null) AppPaths.LogError("The microphone", why);
        Changed?.Invoke(null);
    }

    private void Close()
    {
        var device = _device;
        _device = null;
        try { device?.StopRecording(); } // it's disposed of once it has stopped
        catch (NAudio.MmException) { }   // unplugged
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _over.Set();
            Close();
        }
    }

    /// <summary>Only finds it: nothing is opened yet.</summary>
    internal static (IWaveIn, string)? FindInWindows(string id)
    {
        for (int n = 0; n < WaveInEvent.DeviceCount; n++)
        {
            var text = new byte[1024];
            if (waveInMessage(n, 0x811, text, text.Length) != 0 || Encoding.Unicode.GetString(text).TrimEnd('\0') != id) continue; // DRV_QUERYFUNCTIONINSTANCEID
            var name = WaveInEvent.GetCapabilities(n).ProductName;
            return (new WaveInEvent { DeviceNumber = n, WaveFormat = new WaveFormat(SpeechSegmenter.SampleRate, 16, 1), BufferMilliseconds = 32, NumberOfBuffers = 4 },
                name.Length switch { 0 => "one without a name", < 31 => name, _ => name.TrimEnd() + "…" }); // Windows cuts it off there
        }
        return null;
    }

    [DllImport("winmm.dll")] private static extern int waveInMessage(IntPtr device, int message, [Out] byte[] text, IntPtr size);
}
