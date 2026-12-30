using System.IO;
using NAudio;
using NAudio.Wave;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Tests;

/// <summary>A made-up microphone. Unplugged, it does what NAudio does when Windows takes a real one away: it ends by itself, with an error.</summary>
internal sealed class FakeDevice : IWaveIn
{
    public bool CantStart, CantStop, EndsLater;
    public int Disposed;
    public volatile bool Open;
    public WaveFormat WaveFormat { get; set; } = new(SpeechSegmenter.SampleRate, 16, 1);
    public event EventHandler<WaveInEventArgs>? DataAvailable;
    public event EventHandler<StoppedEventArgs>? RecordingStopped;
    public void StartRecording() { if (CantStart) throw new MmException(MmResult.AlreadyAllocated, "waveInOpen"); Open = true; }
    public void StopRecording()
    {
        if (!Open) return;
        if (CantStop) throw new MmException(MmResult.NoDriver, "waveInStop");
        if (!EndsLater) End();
    }
    public void End(Exception? why = null) { Open = false; RecordingStopped?.Invoke(this, new(why)); }
    public void Unplug() => End(new MmException(MmResult.NoDriver, "waveInAddBuffer"));
    /// <summary>32 ms of sound: what VoiceDash cuts speech up by.</summary>
    public void Hear(byte loud = 0)
    {
        var sound = new byte[SpeechSegmenter.FrameSamples * 2];
        Array.Fill(sound, loud);
        try { DataAvailable?.Invoke(this, new(sound, sound.Length)); }
        catch (Exception ex) { End(ex); }
    }
    public void Dispose() => Disposed++;
}

/// <summary>The microphone is found again by itself, whatever happens to it. Nothing is recorded here.</summary>
public sealed class MicInputTests : IDisposable
{
    private string? _windows = "desk"; // the microphone that Windows uses
    private Action<FakeDevice> _made = _ => { };
    private readonly List<FakeDevice> _devices = [];
    private readonly List<string?> _told = [];
    private readonly MicInput _input;
    private int _sounds;

    public MicInputTests()
    {
        _input = new MicInput
        {
            Wanted = () => _windows,
            Find = id => { var device = new FakeDevice(); _made(device); _devices.Add(device); return (device, id); },
        };
        _input.Changed += _told.Add;
        _input.Sound += (_, _) => _sounds++;
    }

    public void Dispose() => _input.Dispose();

    private FakeDevice Newest => _devices[^1];
    private void Look(int times = 1) { for (int i = 0; i < times; i++) _input.Look(); }
    private static int Logged() => File.Exists(AppPaths.ErrorLog) ? File.ReadLines(AppPaths.ErrorLog).Count(l => l.Contains(" The microphone: ")) : 0;

    [Fact]
    public void It_works_from_the_first_sound()
    {
        Look();
        Assert.Empty(_told);
        for (int i = 0; i < 30; i++) { Newest.Hear(); Look(); }
        Assert.Equal(["desk"], _told);
        Assert.Equal((1, 30), (_devices.Count, _sounds));
    }

    [Fact]
    public void Unplugged_and_plugged_in_again()
    {
        for (int i = 0; i < 2; i++)
        {
            _windows = "desk";
            Look();
            Newest.Hear();
            Newest.Unplug();
            _windows = null;
            Look(20);
        }
        Assert.Equal(["desk", null, "desk", null], _told); // once each time
        Assert.Equal([1, 1], _devices.Select(d => d.Disposed));
    }

    [Fact]
    public void Cut_off_for_a_moment()
    {
        Look();
        Newest.Hear();
        Newest.Unplug();
        Look(); // opens it again right away, without waiting for silence
        Newest.Hear();
        Assert.Equal(["desk", "desk"], _told); // told again, because half a phrase may have been lost
        Assert.Equal(2, _devices.Count);
    }

    [Fact]
    public void Another_one_takes_over()
    {
        Look();
        Newest.Hear();
        Newest.Unplug();
        _windows = "webcam";
        Look();
        Newest.Hear();
        Assert.Equal(["desk", "webcam"], _told); // it was never without
    }

    [Fact]
    public void It_goes_along_with_what_is_chosen_in_Windows()
    {
        _made = d => d.EndsLater = true; // as real ones do
        Look();
        var desk = Newest;
        desk.Hear();
        _windows = "headset";
        Look();
        desk.Hear(); // was still on its way
        Newest.Hear();
        desk.End();
        Look();
        Newest.Hear();
        Assert.Equal(["desk", "headset"], _told);
        Assert.Equal(3, _sounds);
        Assert.Equal([1, 0], _devices.Select(d => d.Disposed));
    }

    [Fact]
    public void There_was_none_at_the_start()
    {
        _windows = null;
        Look(20);
        Assert.Equal([null], _told);
        _windows = "desk";
        Look();
        Newest.Hear();
        Assert.Equal([null, "desk"], _told);
    }

    [Fact]
    public void One_that_ends_before_it_gave_any_sound_never_worked()
    {
        for (int i = 0; i < 5; i++) { Look(); Newest.Unplug(); }
        Assert.Equal([null], _told);
        Assert.Equal(5, _devices.Count); // each look tries again
    }

    [Fact]
    public void One_without_any_sound_is_as_good_as_none()
    {
        Look();
        Newest.Hear();
        Look(9);
        Assert.Equal(["desk"], _told);
        Look();
        Assert.Equal(["desk", null], _told);
        Look(9); // a new try gets as long
        Assert.Equal([1, 0], _devices.Select(d => d.Disposed));
        Newest.Hear();
        Look();
        Assert.Equal(["desk", null, "desk"], _told);
        Assert.Equal(2, _devices.Count);
    }

    [Fact]
    public void One_that_cant_be_opened_is_tried_again()
    {
        int logged = Logged();
        _made = d => d.CantStart = true; // another program has it to itself
        Look(20);
        Assert.Equal([null], _told);
        Assert.Equal(1, Logged() - logged);
        Assert.Equal(20, _devices.Sum(d => d.Disposed));
        _made = _ => { };
        Look();
        Newest.Hear();
        Assert.Equal([null, "desk"], _told);
    }

    [Fact]
    public void One_that_cant_be_stopped_isnt_in_the_way()
    {
        _made = d => d.CantStop = true;
        Look();
        Newest.Hear();
        _windows = "webcam";
        Look();
        Newest.Hear();
        Assert.Equal(["desk", "webcam"], _told);
    }

    [Fact]
    public void Windows_gives_no_answer()
    {
        _input.Wanted = () => _windows ?? throw new System.Runtime.InteropServices.COMException("The sound service isn't running.");
        Look();
        Newest.Hear();
        _windows = null;
        Look(20);
        Assert.Equal(["desk", null], _told);
        _windows = "desk";
        Look();
        Newest.Hear();
        Assert.Equal(["desk", null, "desk"], _told);
    }

    [Fact]
    public void Sound_that_nobody_can_use_is_as_good_as_none()
    {
        int logged = Logged();
        _input.Sound += (_, _) => throw new InvalidOperationException("The model for speech is broken.");
        for (int i = 0; i < 20; i++) { Look(); Newest.Hear(); }
        Assert.Equal([null], _told);
        Assert.Equal(1, Logged() - logged);
        Assert.Equal(20, _devices.Sum(d => d.Disposed));
    }

    [Fact]
    public void Nothing_comes_after_the_end()
    {
        Look();
        var desk = Newest;
        desk.Hear();
        _input.Dispose();
        desk.Hear();
        Look();
        _input.Wanted = () => throw new System.Runtime.InteropServices.COMException("Windows is shutting down.");
        Look();
        Assert.Equal(["desk"], _told);
        Assert.Equal((1, 1, 1), (_devices.Count, desk.Disposed, _sounds));
    }

    [Fact]
    public async Task It_looks_by_itself()
    {
        async Task<FakeDevice> Opened(int nth)
        {
            for (int i = 0; i < 1000 && (_devices.Count < nth || !_devices[nth - 1].Open); i++) await Task.Delay(10);
            return _devices[nth - 1];
        }
        _input.Start();
        (await Opened(1)).Unplug();
        Assert.True((await Opened(2)).Open);
    }

    /// <summary>Only asks Windows: nothing is opened. GitHub's machines have no microphone.</summary>
    [Fact]
    public void The_one_that_Windows_uses_is_found()
    {
        if (WindowsControls.DefaultMicrophone() is not { } id) return;
        var (device, name) = MicInput.FindInWindows(id)!.Value;
        using (device) Assert.NotEmpty(name);
        Assert.Null(MicInput.FindInWindows(id + "x"));
    }
}

public class MicListenerTests
{
    /// <summary>The rest of it never comes, and with another microphone something else is said.</summary>
    [Fact]
    public async Task Half_a_phrase_is_forgotten_when_the_microphone_goes()
    {
        var (windows, device) = ("headset", new FakeDevice());
        var input = new MicInput { Wanted = () => windows, Find = id => (device = new FakeDevice(), id) };
        var listener = new MicListener(input) { Judge = frame => frame[0] == 0 ? 0 : 1 };
        var (phrases, told) = (new List<byte[]>(), new List<string?>());
        listener.PhraseEnded += phrases.Add;
        listener.Changed += told.Add;
        void Hear(int times, byte loud) { for (int i = 0; i < times; i++) device.Hear(loud); }

        await listener.StartAsync();
        input.Look();
        Hear(20, loud: 1);
        Assert.True(listener.InSpeech);
        Assert.NotNull(listener.CurrentPhrase());

        windows = "webcam";
        input.Look();
        Hear(1, loud: 1); // someone is still talking
        Assert.False(listener.InSpeech);
        Hear(60, loud: 0);
        Assert.Empty(phrases);

        Hear(20, loud: 2);
        Hear(60, loud: 0);
        Assert.DoesNotContain((byte)1, Assert.Single(phrases)[44..]); // after the header of the WAV
        Assert.Equal(20 * SpeechSegmenter.FrameSamples * 2, phrases[0][44..].Count(b => b == 2));
        Assert.Equal(["headset", "webcam"], told);

        listener.Dispose();
        Assert.Equal(1, device.Disposed);
    }
}

/// <summary>The screen and the MIC ON sign tell the truth about the microphone, whatever is going on, and typing works without one.</summary>
public class LostMicrophoneTests
{
    private const string Gone = "The microphone stopped working. Check that it's plugged in. I'll notice when it works, and you can type meanwhile.";

    /// <summary>Everything the screen shows from now on, also what's there for only a moment.</summary>
    private static List<(MicState State, bool Sign)> Watch(Rig rig)
    {
        var shown = new List<(MicState, bool)>();
        rig.Center.PropertyChanged += (_, _) => shown.Add((rig.Center.State, rig.Center.MicLive));
        return shown;
    }

    private static void NeverListened(List<(MicState State, bool Sign)> shown) =>
        Assert.DoesNotContain(shown, s => s.Sign || s.State is MicState.Listening or MicState.PushToTalk or MicState.AskingClaude or MicState.FollowUp);

    private static async Task Lose(Rig rig) { rig.Mic.Plug(null); await rig.Idle(); }

    /// <summary>Lets the voice finish, after which the screen goes back to this.</summary>
    private static async Task Spoken(Rig rig, MicState then)
    {
        rig.Speaker.Speak();
        await rig.Idle();
        await rig.Until(() => rig.Center.State == then, $"back to {then}");
    }

    [Fact]
    public void It_says_so_and_goes_on_when_it_works_again() => Rig.Run(async rig =>
    {
        rig.Mic.Plug("Desk microphone"); // opened once more, so quickly that nobody noticed
        await rig.Idle();
        Assert.Empty(rig.Texts);
        Assert.Equal((MicState.Listening, true), (rig.Center.State, rig.Center.MicLive));

        rig.Mic.Loud(70);
        await Lose(rig);
        Assert.Equal([Gone], rig.Texts);
        Assert.Equal((MicState.Unavailable, false, 0), (rig.Center.State, rig.Center.MicLive, rig.Center.Level));
        await rig.Type("open notepad");
        Assert.Equal(["launch Notepad"], rig.Programs.Did);

        rig.Mic.Plug("Webcam");
        await rig.Idle();
        Assert.Equal("The microphone is “Webcam” now.", rig.Last);
        Assert.Equal((MicState.Listening, true), (rig.Center.State, rig.Center.MicLive));
        Assert.DoesNotContain(rig.Speaker.Said, s => s.Contains("microphone")); // only on screen
        await rig.Say("Dwayne, open paint");
        Assert.Equal(["launch Notepad", "launch Paint"], rig.Programs.Did);
    });

    [Fact]
    public void The_sign_comes_on_with_the_first_sound() => Rig.Run(async rig =>
    {
        Assert.Equal((true, false), (rig.Mic.Started, rig.Center.MicLive));
        rig.Mic.Plug("Desk microphone");
        await rig.Idle();
        Assert.True(rig.Center.MicLive);
        Assert.Empty(rig.Texts); // that's how it always starts, so there's nothing to say
    }, rig => rig.Mic.StillOpening = true);

    [Fact]
    public void There_was_none_at_the_start() => Rig.Run(async rig =>
    {
        Assert.Equal(["I can't find a microphone. Check that it's plugged in. I'll notice when it works, and you can type meanwhile."], rig.Texts);
        Assert.Equal((MicState.Unavailable, false), (rig.Center.State, rig.Center.MicLive));
        rig.Mic.Plug("Desk microphone");
        await rig.Idle();
        Assert.Equal((MicState.Listening, true), (rig.Center.State, rig.Center.MicLive));
    }, rig => rig.Mic.Plugged = null);

    /// <summary>Each of these goes back to the resting state in a place of its own.</summary>
    /// <param name="end">What it says at the end.</param>
    [Theory]
    [InlineData("what time is it", "It's 2:30 PM.", false)]
    [InlineData("why is the sky blue", "Sure.")]
    [InlineData("I fancy drawing something", "Opened Paint.", true, "", """{"kind":"tool","name":"launch_app","args":{"target":"Paint"}}""")]
    [InlineData("give me my brief", "Good afternoon.")]
    [InlineData("tidy my notes", "Done.", true, """{"topics":[{"title":"Food","notes":[1],"summary":""}],"conflicts":[]}""")]
    [InlineData("learn my week", "Okay.", true, """
        {"kind":"tool","name":"ask_owner","args":{"target":"What comes first?"}}
        {"kind":"answer","text":"Okay."}
        """)]
    [InlineData("make a skill for tea", "Saved.", true, """{"name":"tea","description":"Starts a tea timer.","triggers":["time for tea"],"tools":["timer"],"steps":"1. Start a timer for 4 minutes."}""")]
    public void Without_one_it_never_says_it_listens(string phrase, string end, bool thinks = true, string claude = "", string local = "") => Rig.Run(async rig =>
    {
        try
        {
            if (phrase == "tidy my notes") { await rig.Type("remember that I like tomatoes"); await Spoken(rig, MicState.Listening); }
            await Lose(rig);
            var shown = Watch(rig);
            await rig.Type(phrase);
            if (rig.Last == "What comes first?") { await Spoken(rig, MicState.Unavailable); await rig.Type("the garden"); }
            if (rig.Card is not null) await rig.Click(approve: true);
            await Spoken(rig, MicState.Unavailable);
            Assert.StartsWith(end, rig.Speaker.Said[^1]);
            NeverListened(shown);
            Assert.Equal(thinks, shown.Contains((MicState.Thinking, false)));
            Assert.Contains((MicState.Speaking, false), shown);
            Assert.Empty(rig.Code.SkillReplies);
        }
        finally { if (Directory.Exists(CommandCenter.SkillsFolder)) Directory.Delete(CommandCenter.SkillsFolder, recursive: true); }
    }, rig =>
    {
        rig.Speaker.Lifelike = true;
        foreach (var reply in claude.Split('\n', StringSplitOptions.RemoveEmptyEntries)) rig.Code.SkillReplies.Enqueue(reply);
        rig.Settings.LocalModelEnabled = local.Length > 0;
        rig.Local.Reply = async () => { await Task.Yield(); return local; }; // not at once, or it wouldn't show that it thinks
    });

    [Theory]
    [InlineData("the hotkey", MicState.PushToTalk)]
    [InlineData("its name", MicState.AskingClaude)]
    [InlineData("an answer", MicState.FollowUp)]
    public void Lost_while_it_waits_for_words(string after, MicState before) => Rig.Run(async rig =>
    {
        if (after == "the hotkey") rig.Center.PushToTalk();
        else await rig.Say(after == "its name" ? "Dwayne" : "Dwayne, what time is it?");
        if (after == "an answer") await rig.Spoken();
        rig.Mic.Begin("what day is it");
        await rig.Until(() => rig.Center.Draft.EndsWith("what day is it…"), "the words so far");
        Assert.Equal(before, rig.Center.State);
        await Lose(rig);
        Assert.Equal((MicState.Unavailable, false, ""), (rig.Center.State, rig.Center.FollowUpOpen, rig.Center.Draft));
        rig.Mic.Plug("Webcam");
        await rig.Idle();
        await rig.Say("open paint"); // it was for nobody: the name is needed again
        Assert.Empty(rig.Programs.Did);
        Assert.Equal((MicState.Listening, ""), (rig.Center.State, rig.Center.Draft));
    }, rig => rig.Transcriber.OnGpu = true);

    [Fact]
    public void Lost_while_it_thinks_and_talks() => Rig.Run(async rig =>
    {
        rig.Code.Hold = new TaskCompletionSource();
        await Task.WhenAny(rig.Say("Dwayne, why is the sky blue?"), rig.Until(() => rig.Center.State == MicState.Thinking, "thinking"));
        await Lose(rig);
        Assert.Equal(MicState.Thinking, rig.Center.State);
        var shown = Watch(rig);
        rig.Code.Hold.SetResult();
        await rig.Until(() => rig.Speaker.IsSpeaking, "the answer");
        await Spoken(rig, MicState.Unavailable);
        Assert.Equal([(MicState.Speaking, false), (MicState.Unavailable, false)], shown.Distinct().Where(s => s.State != MicState.Thinking));
    }, rig => rig.Speaker.Lifelike = true);

    [Fact]
    public void Lost_just_after_something_was_heard() => Rig.Run(async rig =>
    {
        rig.Settings.SpeakReplies = false;
        string? words = null;
        rig.Center.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CommandCenter.State) && rig.Center.State == MicState.Heard) rig.Mic.Plug(null);
            if (e.PropertyName == nameof(CommandCenter.MicLive)) words ??= rig.Center.Draft;
        };
        rig.Mic.Say("Dwayne, open paint");
        await rig.Until(() => rig.Programs.Did.Count > 0, "it's still done");
        Assert.Equal("Dwayne, open paint", words); // it stayed on screen for its moment
        await rig.Until(() => rig.Center.State == MicState.Unavailable, "the end");
    }, rig => rig.SendDelay = TimeSpan.FromMilliseconds(300));

    [Fact]
    public void Lost_while_its_muted() => Rig.Run(async rig =>
    {
        rig.Mic.Loud(70);
        await rig.Idle();
        rig.Center.ToggleMute();
        Assert.Equal(0, rig.Center.Level);
        await Lose(rig);
        Assert.Equal(MicState.Muted, rig.Center.State);
        rig.Center.ToggleMute();
        Assert.Equal((MicState.Unavailable, false), (rig.Center.State, rig.Center.MicLive));
        rig.Center.ToggleMute();
        rig.Mic.Plug("Desk microphone");
        await rig.Idle();
        Assert.Equal((MicState.Muted, false), (rig.Center.State, rig.Center.MicLive));
        rig.Center.ToggleMute();
        Assert.Equal((MicState.Listening, true), (rig.Center.State, rig.Center.MicLive));
    });

    [Fact]
    public void Muted_it_never_says_it_listens_either() => Rig.Run(async rig =>
    {
        rig.Center.ToggleMute();
        var shown = Watch(rig);
        await rig.Type("why is the sky blue");
        await Spoken(rig, MicState.Muted);
        NeverListened(shown);
        Assert.Equal("Mic off", rig.Center.StatusText);
    }, rig => rig.Speaker.Lifelike = true);

    [Fact]
    public void Muted_and_unmuted_while_it_talks() => Rig.Run(async rig =>
    {
        await rig.Type("what time is it");
        Assert.True(rig.Speaker.IsSpeaking);
        rig.Center.ToggleMute();
        Assert.Equal(MicState.Muted, rig.Center.State);
        rig.Center.ToggleMute();
        Assert.Equal((MicState.Speaking, false), (rig.Center.State, rig.Center.MicLive));
        await Spoken(rig, MicState.Listening);
        Assert.True(rig.Center.MicLive);
    }, rig => rig.Speaker.Lifelike = true);

    [Fact]
    public void Before_the_notice_is_accepted_it_never_says_it_listens() => Rig.Run(async rig =>
    {
        Assert.Equal(MicState.NotAccepted, rig.Center.State);
        var shown = Watch(rig);
        await rig.Type("why is the sky blue");
        await Spoken(rig, MicState.NotAccepted);
        NeverListened(shown);
        Assert.False(rig.Mic.Started);
        rig.Center.AcceptNotice();
        await rig.Idle();
        Assert.Equal((MicState.Listening, true), (rig.Center.State, rig.Center.MicLive));
    }, rig => { rig.Settings.NoticeAccepted = 0; rig.Speaker.Lifelike = true; });

    /// <summary>Without a microphone a question can still be answered by typing. Muting gives it up, as it always did.</summary>
    [Theory]
    [InlineData(false, MicState.Unavailable, "the garden")]
    [InlineData(true, MicState.Muted, "The owner didn't answer.")]
    public void Lost_or_muted_while_a_question_is_open(bool mute, MicState state, string answer) => Rig.Run(async rig =>
    {
        await rig.Say("Dwayne, learn my week");
        await rig.Until(() => rig.Last == "What comes first?", "the question");
        await rig.Spoken();
        Assert.Equal(MicState.FollowUp, rig.Center.State);
        if (mute) rig.Center.ToggleMute(); else await Lose(rig);
        Assert.False(rig.Center.FollowUpOpen);
        if (!mute) await rig.Type("the garden");
        await rig.Until(() => rig.Texts.Contains("Okay."), "the end");
        Assert.Contains(answer, rig.Code.SkillHeard[^1]);
        await Spoken(rig, state);
    }, rig =>
    {
        rig.Code.SkillReplies.Enqueue("""{"kind":"tool","name":"ask_owner","args":{"target":"What comes first?"}}""");
        rig.Code.SkillReplies.Enqueue("""{"kind":"answer","text":"Okay."}""");
    });

    [Fact]
    public void The_hotkey_stops_the_voice_and_says_that_nothing_can_be_heard() => Rig.Run(async rig =>
    {
        await Lose(rig);
        var shown = Watch(rig);
        rig.Speaker.IsSpeaking = true;
        rig.Center.PushToTalk();
        Assert.Equal(1, rig.Speaker.Stops);
        Assert.Equal("I can't listen at the moment, but you can type.", rig.Speaker.Said[^1]);
        await Spoken(rig, MicState.Unavailable);
        NeverListened(shown);
    });

    [Fact]
    public void Another_one_goes_on_with_what_was_waited_for_but_not_with_half_a_phrase() => Rig.Run(async rig =>
    {
        rig.Center.PushToTalk();
        rig.Mic.Begin("open pai");
        await rig.Until(() => rig.Center.Draft == "open pai…", "the words so far");
        rig.Mic.Plug("Webcam");
        await rig.Idle();
        Assert.Equal((MicState.PushToTalk, ""), (rig.Center.State, rig.Center.Draft));
        await rig.Say("open notepad");
        Assert.Equal(["launch Notepad"], rig.Programs.Did);

        await rig.Say("Dwayne");
        rig.Mic.Begin("open pai");
        await rig.Until(() => rig.Center.Draft == "Dwayne, open pai…", "the words so far");
        rig.Mic.Plug("Desk microphone");
        await rig.Idle();
        Assert.Equal((MicState.AskingClaude, "Dwayne, …"), (rig.Center.State, rig.Center.Draft));
    }, rig => rig.Transcriber.OnGpu = true);

    /// <summary>Someone goes on talking while the words before are still being worked out.</summary>
    [Fact]
    public void The_next_phrase_goes_on_showing_when_the_one_before_was_for_nobody() => Rig.Run(async rig =>
    {
        var before = new TaskCompletionSource();
        rig.Transcriber.Busy = before.Task;
        rig.Mic.Say("the weather was nice");
        await rig.Idle();
        rig.Mic.Begin("Dwayne, open pai");
        await rig.Until(() => rig.Center.Draft == "Dwayne, open pai…", "the words so far");
        before.SetResult();
        await rig.Until(() => rig.Center.Draft == "", "the end of the one before");
        await rig.Until(() => rig.Center.Draft == "Dwayne, open pai…", "the words so far, still");
    }, rig => rig.Transcriber.OnGpu = true);

    [Fact]
    public void Another_one_that_is_turned_down_is_noticed() => Rig.Run(async rig =>
    {
        rig.Windows.Mic = (5, false);
        rig.Mic.Plug("Webcam");
        await rig.Idle();
        Assert.StartsWith("Windows has your microphone turned down to 5 percent.", rig.Last);
    });

    [Fact]
    public void Voice_that_couldnt_start_isnt_listening_either() => Rig.Run(async rig =>
    {
        var shown = Watch(rig);
        await rig.Type("why is the sky blue");
        await Spoken(rig, MicState.Unavailable);
        rig.Center.PushToTalk();
        await Spoken(rig, MicState.Unavailable);
        NeverListened(shown);
        Assert.Contains((MicState.Speaking, false), shown);
    }, rig => rig.Transcriber.Fault = new IOException("no internet"));
}
