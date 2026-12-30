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
        public int Faults = int.MaxValue; // how often it goes wrong
        public int Unloads, Prepares, DelayMs;
        public ManualResetEventSlim? Hold;
        public int Parts = 1;
        public Action<int>? Meanwhile; // happens before each part, and after the last
        public Exception? Thrown; // when it handed a part over
        public string Name => name;
        public IReadOnlyList<string> Voices => [name + " voice"];
        public bool Ready { get; set; }
        public Task PrepareAsync(string voice, int rate, Action<string> notice, CancellationToken ct) { Prepares++; Ready = true; return Task.CompletedTask; }
        public void Speak(string text, Action<AudioPart> sound, CancellationToken ct)
        {
            if (Fault is not null && Faults-- > 0) throw Fault;
            lock (Spoken) Spoken.Add(text);
            Hold?.Wait(ct);
            Thread.Sleep(DelayMs);
            for (int i = 0; i < Parts; i++)
            {
                Meanwhile?.Invoke(i);
                try { sound(new AudioPart(new float[2400], 24000)); } // a tenth of a second
                catch (Exception ex) { Thrown = ex; throw; }
            }
            Meanwhile?.Invoke(Parts);
        }
        public void Unload() { Unloads++; Ready = false; }
        public void Dispose() { }
    }

    private sealed class Output : ISpeechOutput
    {
        public int Played, Stops;
        private readonly List<Action> _waiting = [];
        public bool Instant = true;
        public TimeSpan Waiting => TimeSpan.Zero;
        public bool Play(AudioPart part, int volume) => Interlocked.Increment(ref Played) > 0;
        public void WhenHeard(Action done) { if (Instant) done(); else lock (_waiting) _waiting.Add(done); }
        public void Stop() { Stops++; Release(); }
        public void Release() { Action[] all; lock (_waiting) { all = [.. _waiting]; _waiting.Clear(); } foreach (var a in all) a(); }
        public void Dispose() { }
    }

    private readonly Engine _piper = new("Piper"), _pocket = new("Pocket"), _kokoro = new("Kokoro");
    private readonly Output _output = new();
    private readonly Speaker _speaker;
    private readonly List<string> _notices = [];
    private int _started, _finished;

    public SpeakerTests()
    {
        _speaker = new Speaker(_piper, [_pocket, _kokoro], _output, hasSound: true);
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
    public async Task Finished_comes_when_it_was_heard_not_when_it_was_made()
    {
        await Choose(_kokoro);
        _output.Instant = false;
        _speaker.Say("One.");
        _speaker.Say("Two.");
        await Until(() => _output.Played >= 2); // the second is made while the first plays
        await Task.Delay(30);
        Assert.True(_speaker.IsSpeaking);
        Assert.Equal(0, _finished);
        _output.Release();
        await Until(() => _finished == 1);
        Assert.False(_speaker.IsSpeaking);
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
        var speaker = new Speaker(_piper, [], output, hasSound: true);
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
            await rig.Until(() => rig.Center.State == MicState.Speaking, "the answer");
            Assert.True(rig.Mic.Paused);
            headset.Unplug();
            output.Tick();
            Assert.Equal(TimeSpan.Zero, output.Waiting); // at once
            await rig.Until(() => rig.Center.State == MicState.Listening, "listening again");
            Assert.True(!rig.Mic.Paused && rig.Center.MicLive);
        }, rig => rig.Voice = new Speaker(_piper, [], output, hasSound: true));
    }

    [Fact]
    public async Task A_slow_headset_is_waited_for_but_not_one_that_takes_no_sound_at_all()
    {
        var headset = new Headset { Part = 0, CantStop = true };
        var (speaker, output) = await PlayOn(() => headset);
        using var _ = speaker;
        speaker.Say("One.");
        await Until(() => output.Waiting > TimeSpan.Zero);
        for (int i = 0; i < 400; i++) { headset.Take(2); output.Tick(); } // eight seconds
        for (int i = 0; i < 150; i++) output.Tick(); // three seconds: a wireless one may need a moment
        Assert.True(speaker.IsSpeaking);
        for (int i = 0; i < 150; i++) output.Tick();
        await Until(() => !speaker.IsSpeaking);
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

    /// <summary>Pocket TTS and Kokoro run in a process of their own. What's left of a sentence there would be heard in place of the next one.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task After_Stop_a_voice_can_hand_over_the_rest_but_nothing_is_played(int moment)
    {
        await Choose(_pocket);
        _pocket.Parts = 2;
        int before = -1;
        _pocket.Meanwhile = i => { if (i == moment) { _speaker.StopAll(); before = _output.Played; } };
        _speaker.Say("One.");
        await Until(() => !_speaker.IsSpeaking);
        Assert.Null(_pocket.Thrown);
        Assert.Equal(before, _output.Played);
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

    [Fact]
    public async Task Marks_without_words_never_reach_a_voice()
    {
        await Choose(_pocket);
        foreach (var text in new[] { "?", "One.", "...", "?!" }) _speaker.Say(text);
        await Until(() => !_speaker.IsSpeaking);
        Assert.Equal(["One."], _pocket.Spoken);
        Assert.Empty(_notices);
    }

    [Fact]
    public async Task One_hiccup_doesnt_cost_the_chosen_voice()
    {
        await Choose(_pocket);
        _piper.Ready = true;
        (_pocket.Fault, _pocket.Faults) = (new IOException("The speech process didn't answer."), 1);
        foreach (var text in new[] { "One.", "Two." }) _speaker.Say(text);
        await Until(() => !_speaker.IsSpeaking);
        Assert.Equal(["One.", "Two."], _pocket.Spoken);
        Assert.Empty(_piper.Spoken);
        Assert.Empty(_notices);
        Assert.Equal(2, _pocket.Prepares);

        _pocket.Faults = 1; // again so soon: now it's replaced
        _speaker.Say("Three.");
        await Until(() => !_speaker.IsSpeaking);
        Assert.Equal(["Three."], _piper.Spoken);
        Assert.Contains("stopped working", Assert.Single(_notices));
    }

    [Fact]
    public async Task A_voice_that_cant_keep_up_is_replaced()
    {
        await Choose(_kokoro);
        _piper.Ready = true;
        _kokoro.DelayMs = 1200;
        foreach (var text in new[] { "One.", "Two.", "Three." }) _speaker.Say(text);
        await Until(() => !_speaker.IsSpeaking);
        Assert.Equal(["One.", "Two."], _kokoro.Spoken);
        Assert.Equal(["Three."], _piper.Spoken);
        Assert.Contains("can't keep up", Assert.Single(_notices));
    }

    [Fact]
    public async Task Comparing_leaves_the_choice_alone_until_it_ends()
    {
        await Choose(_piper);
        await _speaker.PrepareToCompareAsync(_pocket.Voices[0], default);
        await _speaker.PrepareToCompareAsync(_kokoro.Voices[0], default);
        Assert.True(_piper.Ready && _pocket.Ready && _kokoro.Ready);
        var measure = await _speaker.PlayAsync(_kokoro.Voices[0], "Version 1.2.0.");
        Assert.Equal(TimeSpan.FromSeconds(0.1), measure!.Length);
        Assert.Equal(["Version one point two point zero."], _kokoro.Spoken);
        _speaker.EndCompare(_piper.Voices[0]);
        await _speaker.WaitUntilReadyAsync();
        Assert.True(_piper.Ready);
        Assert.False(_pocket.Ready || _kokoro.Ready);
    }

    [Fact]
    public async Task The_speech_process_ends_when_it_gets_nonsense()
    {
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "VoiceDash.exe"), SpeechWorker.Argument)
        { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        p.StandardInput.WriteLine("""{"Engine":0,"Runtime":"nowhere","Models":"nowhere","Voice":"x","British":false,"Speed":1}""");
        p.StandardInput.Close();
        var head = new byte[5];
        await p.StandardOutput.BaseStream.ReadExactlyAsync(head);
        Assert.Equal(SpeechWorker.Failed, head[0]);
        Assert.True(p.WaitForExit(20000));
        Assert.Equal(1, p.ExitCode);
    }

    [Fact]
    public void The_compare_page_hides_the_names() => Rig.Run(rig =>
    {
        var row = new HiddenVoice("Pocket Ivy", 'B');
        Assert.Equal(("Play voice B", ""), (row.Label, row.Details));
        row.Add(new VoiceMeasure(TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)), 600_000_000);
        Assert.Equal("heard", row.Details);
        row.Show();
        Assert.Equal("Pocket Ivy. First sound after 0.5 s, 3.0 times as fast as it speaks, 600 MB of memory.", row.Details);
        var window = new CompareVoicesWindow(rig.Speaker, null);
        Assert.Null(window.Picked);
        window.Close();
        Assert.Null(rig.Speaker.Compared); // opened and closed without trying: nothing changes
        return Task.CompletedTask;
    });
}
