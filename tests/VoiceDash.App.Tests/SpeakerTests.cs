using NAudio.Wave;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Tests;

public sealed class SpeakerTests : IDisposable
{
    private sealed class Engine(string name) : ISpeechEngine
    {
        public List<string> Spoken { get; } = [];
        public Exception? Fault;
        public int Unloads, Prepares;
        public ManualResetEventSlim? Hold;
        public string Name => name;
        public IReadOnlyList<string> Voices => [name + " voice"];
        public bool Ready { get; set; }
        public Task PrepareAsync(string voice, int rate, Action<string> notice, CancellationToken ct) { Prepares++; Ready = true; return Task.CompletedTask; }
        public void Speak(string text, Action<AudioPart> sound, CancellationToken ct)
        {
            if (Fault is not null) throw Fault;
            lock (Spoken) Spoken.Add(text);
            Hold?.Wait(ct);
            sound(new AudioPart(new float[2400], 24000)); // a tenth of a second
        }
        public void Unload() { Unloads++; Ready = false; }
        public void Dispose() { }
    }

    private sealed class Output : ISpeechOutput
    {
        public int Played, Stops;
        public TimeSpan Waiting => TimeSpan.Zero;
        public bool Play(AudioPart part, int volume) => Interlocked.Increment(ref Played) > 0;
        public void WhenHeard(Action done) => done();
        public void Stop() => Stops++;
        public void Dispose() { }
    }

    private readonly Engine _piper = new("Piper"), _pocket = new("Pocket"), _kokoro = new("Kokoro");
    private readonly Output _output = new();
    private readonly Speaker _speaker;
    private readonly List<string> _notices = [];
    private int _started, _finished;

    public SpeakerTests()
    {
        _speaker = new Speaker(_piper, [_pocket, _kokoro], _output, () => true);
        _speaker.Notice += n => { lock (_notices) _notices.Add(n); };
        _speaker.Started += () => Interlocked.Increment(ref _started);
        _speaker.Finished += () => Interlocked.Increment(ref _finished);
    }

    public void Dispose() => _speaker.Dispose();

    /// <summary>The limit is only there so that a test ends some day: the Windows voice is the real one, and slow on a busy PC.</summary>
    private static async Task Until(Func<bool> done)
    {
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); !done() && clock.Elapsed < TimeSpan.FromMinutes(1);) await Task.Delay(10);
        Assert.True(done());
    }

    private async Task Choose(Engine engine) { _speaker.Configure(engine.Voices[0], 0, 0); await _speaker.WaitUntilReadyAsync(); }

    [Fact]
    public async Task Says_everything_in_order_with_the_chosen_voice()
    {
        await Choose(_pocket);
        _speaker.SetPronunciations(new Dictionary<string, string> { ["Siobhan"] = "Shi vawn" });
        _speaker.Say("It's **2:30 PM**.");
        _speaker.Say("Siobhan called.");
        await Until(() => !_speaker.IsSpeaking);
        Assert.Equal(["It's two thirty PM.", "Shi vawn called."], _pocket.Spoken);
        Assert.Equal(_started, _finished);
        Assert.Empty(_piper.Spoken);
        Assert.True(_piper.Unloads > 0 && _kokoro.Unloads > 0); // only the chosen one takes memory
    }

    [Fact]
    public async Task Stop_drops_everything()
    {
        await Choose(_pocket);
        _pocket.Hold = new ManualResetEventSlim();
        _speaker.Say("One."); _speaker.Say("Two."); _speaker.Say("Three.");
        await Until(() => _pocket.Spoken.Count == 1);
        _speaker.StopAll();
        await Until(() => !_speaker.IsSpeaking);
        Assert.Equal(["One."], _pocket.Spoken);
        Assert.Equal(0, _output.Played);
        Assert.True(_output.Stops > 0);
        Assert.Equal(1, _finished);
        _pocket.Hold.Set();
        _speaker.Say("Four.");
        await Until(() => !_speaker.IsSpeaking);
        Assert.Equal(["One.", "Four."], _pocket.Spoken);
        Assert.Empty(_notices);
    }

    /// <summary>
    /// Takes sound like a headset, only faster, and plays nothing. Unplugged, it does what NAudio does when Windows takes a real
    /// device away: it ends by itself, and leaves the sound that was waiting where it is.
    /// </summary>
    private sealed class Headset : IWavePlayer
    {
        public volatile int Part = 1920; // bytes it takes at a time: 40 ms
        public volatile bool CantStop; // Windows can't stop it any more
        public int Taken;
        private volatile PlaybackState _state;
        private IWaveProvider _sound = null!;
        public PlaybackState PlaybackState => _state;
        public void Init(IWaveProvider sound) => _sound = sound;
        public void Play()
        {
            _state = PlaybackState.Playing;
            new Thread(() => { for (; _state == PlaybackState.Playing; Thread.Sleep(5)) Take(Part); }) { IsBackground = true }.Start();
        }
        public void Take(int bytes) => Interlocked.Add(ref Taken, _sound.Read(new byte[1920], 0, bytes));
        public void Unplug() => _state = PlaybackState.Stopped;
        public void Stop()
        {
            if (_state == PlaybackState.Stopped) return;
            _state = PlaybackState.Stopped;
            if (CantStop) throw new NAudio.MmException(NAudio.MmResult.NoDriver, "waveOutReset");
        }
        public void Dispose() => Stop();
        public void Pause() { }
        public float Volume { get; set; }
        public WaveFormat OutputWaveFormat => _sound.WaveFormat;
        public event EventHandler<StoppedEventArgs>? PlaybackStopped { add { } remove { } }
    }

    /// <summary>A speaker with the real way to the sound device, and the device given.</summary>
    private async Task<(Speaker, SpeechOutput)> PlayOn(Func<IWavePlayer> device)
    {
        var output = new SpeechOutput { NewDevice = device };
        var speaker = new Speaker(_piper, [], output, () => true);
        speaker.Notice += n => { lock (_notices) _notices.Add(n); };
        speaker.Configure(_piper.Voices[0], 0, 0);
        await speaker.WaitUntilReadyAsync();
        return (speaker, output);
    }

    [Fact]
    public async Task Stop_works_when_the_headset_was_just_unplugged()
    {
        var headset = new Headset { Part = 0, CantStop = true };
        var (speaker, output) = await PlayOn(() => headset);
        using var _ = speaker;
        speaker.Say("One.");
        await Until(() => output.Waiting > TimeSpan.Zero);
        speaker.StopAll(); // Emergency stop has more to do after this
        await Until(() => !speaker.IsSpeaking);
    }

    [Fact]
    public void The_mic_comes_back_when_the_headset_is_unplugged_in_the_middle_of_a_reply()
    {
        var headset = new Headset { Part = 2 }; // so slow that the reply takes a while
        var output = new SpeechOutput { NewDevice = () => headset };
        Rig.Run(async rig =>
        {
            await rig.Type("what time is it?");
            await rig.Until(() => rig.Center.Listening.State == MicState.Speaking, "the answer");
            Assert.True(rig.Mic.Paused);
            headset.Unplug();
            output.Tick();
            Assert.Equal(TimeSpan.Zero, output.Waiting); // at once
            await rig.Until(() => rig.Center.Listening.State == MicState.Listening, "listening again");
            Assert.True(!rig.Mic.Paused && rig.Center.Listening.MicLive);
        }, rig => rig.Voice = new Speaker(_piper, [], output, () => true));
    }

    [Fact]
    public async Task Without_anything_to_play_on_it_says_so_once_until_there_is_again()
    {
        IWavePlayer Nothing() => new WaveOutEvent { DeviceNumber = 99 }; // Windows itself says there's no such device
        var (speaker, output) = await PlayOn(Nothing);
        using var _ = speaker;
        async Task Say(string text) { speaker.Say(text); await Until(() => !speaker.IsSpeaking); }
        for (int i = 0; i < 2; i++) Assert.False(output.Play(new AudioPart(new float[2400], 24000), 0));

        _piper.Hold = new ManualResetEventSlim();
        speaker.Say("One.");
        speaker.Say("Two.");
        _piper.Hold.Set();
        await Until(() => !speaker.IsSpeaking);
        await Say("Three.");
        Assert.Null(await speaker.PlayAsync(_piper.Voices[0], "Four.")); // for comparing voices: nobody heard it
        Assert.Contains("I can't play sound right now", Assert.Single(_notices));
        Assert.Equal(["One.", "Three.", "Four."], _piper.Spoken); // nobody would hear the rest of the first reply
        Assert.Equal((1, 0), (_piper.Prepares, _piper.Unloads)); // it isn't the voice's fault

        var headset = new Headset();
        output.NewDevice = () => headset;
        await Say("Five.");
        Assert.True(headset.Taken >= 4800); // a tenth of a second
        Assert.Single(_notices);

        headset.Unplug();
        output.Tick();
        output.NewDevice = Nothing;
        await Say("Six.");
        Assert.Equal(2, _notices.Count);
    }

    [Fact]
    public async Task Started_without_anything_to_play_on_it_speaks_once_there_is()
    {
        bool sound = false;
        using var speaker = new Speaker(_pocket, [], _output, () => sound);
        speaker.Configure(_pocket.Voices[0], 0, 0);
        speaker.Say("One.");
        Assert.False(speaker.IsSpeaking); // or the microphone would wait for the end of it
        Assert.Equal(0, _pocket.Prepares);
        sound = true;
        speaker.Say(""); // whatever comes first gets the voice ready
        await speaker.WaitUntilReadyAsync();
        speaker.Say("Two.");
        await Until(() => !speaker.IsSpeaking);
        Assert.Equal(["Two."], _pocket.Spoken);
    }

    [Fact]
    public async Task A_voice_that_breaks_is_replaced_and_says_so_once()
    {
        await Choose(_pocket);
        _piper.Ready = true;
        _pocket.Fault = new IOException("broken");
        foreach (var text in new[] { "One.", "Two.", "Three." }) _speaker.Say(text);
        await Until(() => !_speaker.IsSpeaking);
        Assert.Equal(["One.", "Two.", "Three."], _piper.Spoken); // nothing is lost
        Assert.Contains("Pocket voice stopped working, so I'm using Piper", Assert.Single(_notices));

        _piper.Fault = new IOException("broken too");
        _speaker.Say("Four.");
        await Until(() => !_speaker.IsSpeaking);
        Assert.True(_output.Played >= 4); // the Windows voice
        Assert.Single(_notices);

        (_pocket.Fault, _piper.Fault) = (null, null);
        await Choose(_pocket); // picked again
        _speaker.Say("Five.");
        await Until(() => !_speaker.IsSpeaking);
        Assert.Equal("Five.", _pocket.Spoken[^1]);
    }
}
