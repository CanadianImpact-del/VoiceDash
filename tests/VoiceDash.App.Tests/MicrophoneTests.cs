using System.IO;
using NAudio;
using NAudio.Wave;
using VoiceDash.App.Features;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Tests;

/// <summary>A made-up microphone. Unplugged, it does what NAudio does when Windows takes a real one away: it ends by itself, with an error.</summary>
internal sealed class FakeDevice : IWaveIn
{
    public bool CantStart, EndsLater;
    public int Disposed;
    public volatile bool Open;
    public WaveFormat WaveFormat { get; set; } = new(SpeechSegmenter.SampleRate, 16, 1);
    public event EventHandler<WaveInEventArgs>? DataAvailable;
    public event EventHandler<StoppedEventArgs>? RecordingStopped;
    public void StartRecording() { if (CantStart) throw new MmException(MmResult.AlreadyAllocated, "waveInOpen"); Open = true; }
    public void StopRecording() { if (Open && !EndsLater) End(); }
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
    private bool _blocked;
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
            Forbidden = () => _blocked,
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
    public void One_that_Windows_blocks_is_left_alone_until_its_allowed()
    {
        _blocked = true;
        Look(20);
        Assert.Equal((0, true), (_devices.Count, _input.Blocked));
        _blocked = false;
        Look();
        Newest.Hear();
        _blocked = true; // while it's in use
        Look();
        Newest.Hear();
        Assert.Equal([null, "desk", null], _told);
        Assert.Equal(1, _sounds);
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
    /// <summary>The rest of it never comes, and with another microphone something else is said. Emergency stop and mute pause it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Half_a_phrase_is_forgotten_when_the_microphone_goes_or_is_paused(bool paused)
    {
        var (windows, device) = ("headset", new FakeDevice());
        var input = new MicInput { Wanted = () => windows, Forbidden = () => false, Find = id => (device = new FakeDevice(), id) };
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

        if (paused) listener.Paused = true;
        else windows = "webcam";
        input.Look();
        listener.Paused = false; // on again at once
        Hear(1, loud: 1); // someone is still talking
        Assert.False(listener.InSpeech);
        Hear(60, loud: 0);
        Assert.Empty(phrases);

        Hear(20, loud: 2);
        Hear(60, loud: 0);
        Assert.DoesNotContain((byte)1, Assert.Single(phrases)[44..]); // after the header of the WAV
        Assert.Equal(20 * SpeechSegmenter.FrameSamples * 2, phrases[0][44..].Count(b => b == 2));
        Assert.Equal(paused ? ["headset"] : ["headset", "webcam"], told);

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
        rig.Center.Listening.PropertyChanged += (_, _) => shown.Add((rig.Center.Listening.State, rig.Center.Listening.MicLive));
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
        await rig.Until(() => rig.Center.Listening.State == then, $"back to {then}");
    }

    [Fact]
    public void It_says_so_and_goes_on_when_it_works_again() => Rig.Run(async rig =>
    {
        rig.Mic.Plug("Desk microphone"); // opened once more, so quickly that nobody noticed
        await rig.Idle();
        Assert.Empty(rig.Texts);
        Assert.Equal((MicState.Listening, true), (rig.Center.Listening.State, rig.Center.Listening.MicLive));

        rig.Mic.Loud(70);
        await Lose(rig);
        Assert.Equal([Gone], rig.Texts);
        Assert.Equal((MicState.Unavailable, false, 0), (rig.Center.Listening.State, rig.Center.Listening.MicLive, rig.Center.Listening.Level));
        await rig.Type("open notepad");
        Assert.Equal(["launch Notepad"], rig.Programs.Did);

        rig.Mic.Plug("Webcam");
        await rig.Idle();
        Assert.Equal("The microphone is “Webcam” now.", rig.Last);
        Assert.Equal((MicState.Listening, true), (rig.Center.Listening.State, rig.Center.Listening.MicLive));
        Assert.DoesNotContain(rig.Speaker.Said, s => s.Contains("microphone")); // only on screen
        await rig.Say("Dwayne, open paint");
        Assert.Equal(["launch Notepad", "launch Paint"], rig.Programs.Did);
    });

    [Fact]
    public void There_was_none_at_the_start() => Rig.Run(async rig =>
    {
        Assert.Equal(["I can't find a microphone. Check that it's plugged in. I'll notice when it works, and you can type meanwhile."], rig.Texts);
        Assert.Equal((MicState.Unavailable, false), (rig.Center.Listening.State, rig.Center.Listening.MicLive));
        rig.Mic.Plug("Desk microphone");
        await rig.Idle();
        Assert.Equal((MicState.Listening, true), (rig.Center.Listening.State, rig.Center.Listening.MicLive));
    }, rig => rig.Mic.Plugged = null);

    [Fact]
    public void Blocked_by_Windows_it_says_so_and_opens_the_right_settings() => Rig.Run(async rig =>
    {
        var card = rig.Center.Log[^1];
        Assert.StartsWith("Windows doesn't let VoiceDash use the microphone.", card.Text);
        Assert.Equal((MicState.Unavailable, false), (rig.Center.Listening.State, rig.Center.Listening.MicLive));
        Assert.True(card.AwaitingAnswer);
        rig.Mic.Plug("Desk microphone");
        await rig.Idle();
        Assert.False(card.AwaitingAnswer); // there's nothing to change any more
        Assert.Equal((MicState.Listening, true), (rig.Center.Listening.State, rig.Center.Listening.MicLive));

        rig.Mic.Plug(null);
        await rig.Idle();
        var (opened, real) = (new List<string>(), Processes.Starter);
        Processes.Starter = p => { opened.Add(p.FileName); return null; };
        try { rig.Center.AnswerConfirmation(yes: true); }
        finally { Processes.Starter = real; }
        Assert.Equal(["ms-settings:privacy-microphone"], opened);

        // What can be looked up later: when, and nothing about which microphone it is.
        var log = File.ReadAllLines(VoiceLog.FilePath);
        Assert.Equal(["microphone Starting", "microphone Unavailable, blocked by Windows", "microphone Listening", "microphone Unavailable, blocked by Windows"], log.Select(line => line[24..]));
        Assert.All(log, line => Assert.True(DateTime.TryParse(line[..23], out _)));
    }, rig => (rig.Mic.Blocked, rig.Mic.Plugged) = (true, null));

    [Fact]
    public void It_says_that_it_listens_only_once_it_does()
    {
        var loaded = new TaskCompletionSource();
        Rig.Run(async rig =>
        {
            Assert.Equal((MicState.Starting, false), (rig.Center.Listening.State, rig.Center.Listening.MicLive));
            rig.Center.Listening.PushToTalk();
            Assert.Equal("I'm still getting ready to listen. You can type meanwhile.", rig.Last);
            await rig.Type("what time is it");
            await Spoken(rig, MicState.Starting);
            loaded.SetResult();
            await rig.Until(() => rig.Center.Listening.State == MicState.Listening, "listening");
            Assert.True(rig.Center.Listening.MicLive);
        }, rig => (rig.Speaker.Lifelike, rig.Transcriber.Loading) = (true, () => loaded.Task));
    }

    /// <summary>A file that isn't the right one would be 150 MB again and again, and Windows doesn't get its missing part by waiting.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("That isn't the file.")]
    [InlineData("Windows is missing something.")]
    public void Without_internet_it_tries_again_by_itself_and_not_for_anything_else(string? why)
    {
        int tries = 0;
        Rig.Run(async rig =>
        {
            Assert.Equal(MicState.Unavailable, rig.Center.Listening.State);
            Assert.Contains(why is null ? "I'll keep trying" : why + " Restart VoiceDash to try again.", Assert.Single(rig.Texts));
            await rig.Later(TimeSpan.FromMinutes(1));
            await rig.Later(TimeSpan.FromMinutes(2));
            Assert.Equal(why is null ? 3 : 1, tries);
            Assert.Single(rig.Texts);
            Assert.Equal(why is null ? MicState.Listening : MicState.Unavailable, rig.Center.Listening.State);
        }, rig => rig.Transcriber.Loading = () => ++tries == 3 ? Task.CompletedTask
            : throw (why is null ? new System.Net.Http.HttpRequestException("No such host is known.")
                : why.Contains("Windows") ? new MissingInWindowsException(why) : new DownloadRejectedException(why)));
    }

    [Fact]
    public void It_knows_whether_windows_has_the_cpp_runtime()
    {
        Assert.False(WhisperTranscriber.HasRuntime(Path.Combine(Path.GetTempPath(), "there isn't one.dll")));
        Assert.False(WhisperTranscriber.HasRuntime(Path.Combine(Environment.SystemDirectory, "kernel32.dll"))); // 10.0
        Assert.True(WhisperTranscriber.HasRuntime(Path.Combine(Environment.SystemDirectory, "msvcp140.dll"))); // as on every PC that hears
    }

    /// <summary>With the voice off, nothing says that the words are dealt with.</summary>
    [Theory]
    [InlineData("Dwayne, press enter")]
    [InlineData("Dwayne, close notepad")]
    public void Words_dont_stay_on_screen_while_a_card_waits(string phrase) => Rig.Run(async rig =>
    {
        await rig.Say(phrase);
        Assert.True(rig.Center.Log[^1] is { AwaitingClick: true } or { AwaitingAnswer: true });
        Assert.Equal(MicState.Listening, rig.Center.Listening.State);
    }, rig => { rig.Settings.SpeakReplies = false; rig.Programs.Running.Add("Notepad"); });

    /// <summary>Each of these goes back to the resting state in a place of its own.</summary>
    /// <param name="end">What it says at the end.</param>
    [Theory]
    [InlineData("what time is it", "It's 2:30 PM.", false)]
    [InlineData("why is the sky blue", "Sure.")]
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
        finally { if (Directory.Exists(SkillList.Folder)) Directory.Delete(SkillList.Folder, recursive: true); }
    }, rig =>
    {
        rig.Speaker.Lifelike = true;
        foreach (var reply in claude.Split('\n', StringSplitOptions.RemoveEmptyEntries)) rig.Code.SkillReplies.Enqueue(reply);
        rig.Settings.LocalModelEnabled = local.Length > 0;
        rig.Local.Reply = async () => { await Task.Yield(); return local; }; // not at once, or it wouldn't show that it thinks
    });

    [Fact]
    public void Lost_while_its_muted() => Rig.Run(async rig =>
    {
        rig.Mic.Loud(70);
        await rig.Idle();
        rig.Center.Listening.ToggleMute();
        Assert.Equal(0, rig.Center.Listening.Level);
        await Lose(rig);
        Assert.Equal(MicState.Muted, rig.Center.Listening.State);
        rig.Center.Listening.ToggleMute();
        Assert.Equal((MicState.Unavailable, false), (rig.Center.Listening.State, rig.Center.Listening.MicLive));
        rig.Center.Listening.ToggleMute();
        rig.Mic.Plug("Desk microphone");
        await rig.Idle();
        Assert.Equal((MicState.Muted, false), (rig.Center.Listening.State, rig.Center.Listening.MicLive));
        rig.Center.Listening.ToggleMute();
        Assert.Equal((MicState.Listening, true), (rig.Center.Listening.State, rig.Center.Listening.MicLive));
    });

    [Fact]
    public void Muted_it_never_says_it_listens_either() => Rig.Run(async rig =>
    {
        rig.Center.Listening.ToggleMute();
        var shown = Watch(rig);
        await rig.Type("why is the sky blue");
        await Spoken(rig, MicState.Muted);
        NeverListened(shown);
        Assert.Equal("Mic off", rig.Center.Dashboard.StatusText);
    }, rig => rig.Speaker.Lifelike = true);

    [Fact]
    public void Before_the_notice_is_accepted_it_never_says_it_listens() => Rig.Run(async rig =>
    {
        Assert.Equal(MicState.NotAccepted, rig.Center.Listening.State);
        var shown = Watch(rig);
        await rig.Type("why is the sky blue");
        await Spoken(rig, MicState.NotAccepted);
        NeverListened(shown);
        Assert.False(rig.Mic.Started);
        rig.Center.Listening.AcceptNotice();
        await rig.Idle();
        Assert.Equal((MicState.Listening, true), (rig.Center.Listening.State, rig.Center.Listening.MicLive));
    }, rig => { rig.Settings.NoticeAccepted = 0; rig.Speaker.Lifelike = true; });
}
