using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Tests;

/// <summary>After Emergency stop, nothing that was still to come is done, asked or said out loud, wherever it was at that moment.</summary>
public class EmergencyStopTests
{
    private const string Note = "remember that I like tomatoes", Question = "Dwayne, what is the capital of Peru?", FromSource = "(a copy built from source)", NoBrowser = "(no browser window)";
    private List<string> _done = [];
    private ManualResetEventSlim _go = new(true); // for the other threads
    private readonly AsyncLocal<bool> _ours; // goes along with everything the phrase sets going
    private int _working; // other threads that are busy with it right now

    public EmergencyStopTests() => _ours = new(now => { if (Thread.CurrentThread.IsThreadPoolThread) Interlocked.Add(ref _working, now.CurrentValue ? 1 : -1); });

    /// <summary>
    /// Presses Stop at every moment a click can get through, until the phrase has once come to its end. That's when nothing
    /// else waits for the window's thread; what was waited for may just have come, without anybody having looked at it yet.
    /// </summary>
    /// <param name="last">The last thing that happens when nobody presses Stop.</param>
    /// <param name="before">What was said before.</param>
    /// <param name="claude">What Claude replies to skills and the like, one reply a line.</param>
    /// <param name="local">What the local model replies, when it's on.</param>
    [Theory]
    [InlineData("open notepad and type hello and press enter", "said: Typed")]
    [InlineData("Dwayne, press enter", "said: Pressed Enter.")]
    [InlineData("Dwayne, type hello", "said: Typed")]
    [InlineData("click sign in", "said: Clicked")]
    [InlineData("scroll down and open paint", "said: Opening Paint.")]
    [InlineData("next song", "said: Done.")]
    [InlineData("pause", "said: Paused.")]
    [InlineData("what's the weather in Paris", "said: It's sunny.")]
    [InlineData("how many tokens have I used", "said: VoiceDash has used")]
    [InlineData("give me my brief", "said: Good afternoon.")]
    [InlineData("Dwayne, remember that I like peppers", "said: I'll remember: “I like peppers”")]
    [InlineData("remember this page", "said: I'll remember: “Peppers”")]
    [InlineData("undo that", "said: Okay, I've dropped", Note)]
    [InlineData("what do you know about tomatoes", "said: Today you told me", Note)]
    [InlineData("forget about tomatoes", "said: Forgotten.", Note)]
    [InlineData("tidy my notes", "said: Done.", Note, """{"topics":[{"title":"Food","notes":[1],"summary":""}],"conflicts":[]}""")]
    [InlineData("what do I like to eat", "said: Tomatoes.", Note, "", """{"answer":"Tomatoes.","found":true}""")]
    [InlineData("I fancy drawing something", "launch Paint", "", "", """{"kind":"tool","name":"launch_app","args":{"target":"Paint"}}""")]
    [InlineData("Dwayne, why is the sky blue", "said: Sure.")]
    [InlineData("hey claude do it", "said: Sure.")]
    [InlineData("summarize this page", "said: Sure.")]
    [InlineData("summarize this page", "said: I don't see a browser window open.", NoBrowser)]
    [InlineData(Question, "said: You asked this", Question)]
    [InlineData("have I asked this before", "said: Not that I know of.", Question)]
    [InlineData("what did you say about Peru", "said: Earlier today you asked", Question)]
    [InlineData("forget that answer", "said: Forgotten.", Question)]
    [InlineData("clear my history", "said: Your history is empty.", Question)]
    [InlineData("learn my week", "said: Okay.", "", """
        {"kind":"tool","name":"ask_owner","args":{"target":"What comes first?"}}
        {"kind":"tool","name":"offer_note","args":{"target":"everything"}}
        {"kind":"answer","text":"Okay."}
        """)]
    [InlineData("make a skill for tea", "said: Saved.", "", """{"name":"tea","description":"Starts a tea timer.","triggers":["time for tea"],"tools":["timer"],"steps":"1. Start a timer for 4 minutes."}""")]
    [InlineData("make a website about my bakery", "said: Your website", "", "<!DOCTYPE html><html><head><title>Bakery</title></head><body><h1>Bread</h1></body></html>")]
    [InlineData("plan a website for my bakery", "said: Claude Code is opening.")]
    [InlineData("work on my coffee sales spreadsheet", "said: Claude Code is opening.")]
    [InlineData("add a feature that waters the plants", "said: Opening Claude Code.")]
    [InlineData("Dwayne, update yourself", "install 99.0.0")]
    [InlineData("Dwayne, update yourself", "said: Restarting.", FromSource)]
    public void Nothing_comes_after_it(string phrase, string last, string before = "", string claude = "", string local = "")
    {
        bool over = false;
        for (int moment = 0; !over; moment++)
        {
            Assert.True(moment < 60, $"It never came to “{last}”, only to: {string.Join(" | ", _done)}");
            int steps = moment;
            Rig.Run(async rig =>
            {
                try { over = await StopAfterAsync(rig, steps, phrase, last, before); }
                finally { _go.Set(); if (Directory.Exists(CommandCenter.SkillsFolder)) Directory.Delete(CommandCenter.SkillsFolder, recursive: true); }
            }, rig =>
            {
                _ours.Value = true;
                rig.Settings.SaveConversations = true;
                rig.SendDelay = TimeSpan.Zero;
                foreach (var reply in claude.Split('\n', StringSplitOptions.RemoveEmptyEntries)) rig.Code.SkillReplies.Enqueue(reply);
                if (phrase.StartsWith("hey claude")) rig.Code.Actions.Add(new ActionTag("launch_app", "Paint"));
                rig.Settings.LocalModelEnabled = local.Length > 0;
                rig.Local.Reply = () => Task.Run(() => local);
                rig.Weather = _ => Task.Run(() => (string?)"It's sunny.");
                rig.Windows.Elsewhere = phrase == "pause";
                rig.Windows.Busy = rig.Features.Downloading = rig.Updates.Looking = rig.Updates.Downloading = () => Task.Run(() => { }); // an answer from another thread
                (rig.Updates.IsInstalled, rig.Updates.Newer, rig.Features.Update) = (before != FromSource, "99.0.0", (true, "Restarting."));
                rig.Desktop.Page = before == NoBrowser ? null : (new Uri("http://garden.test/"), "Peppers", "Chrome");
                rig.Desktop.Items.Add(new PageItem("Sign in", PageItemKind.Link, "https://shop.test/in"));
                File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(AppPaths.Folder, "files")).FullName, "Coffee sales.csv"), "Month,Kg\n1,20\n");
            }, phrase == "summarize this page" ? ListeningAndPrivacyTests.Pages(_ => $"<p>{ListeningAndPrivacyTests.LongText}</p>") : null);
        }
    }

    /// <summary>True when the phrase had come to its end before Stop.</summary>
    private async Task<bool> StopAfterAsync(Rig rig, int steps, string phrase, string last, string before)
    {
        void Give(string words) { if (words.StartsWith("Dwayne")) rig.Mic.Say(words); else rig.Center.HandleTyped(words); }
        if (before is Note or Question)
        {
            Give(before);
            await rig.Until(() => rig.Speaker.Said.Count > 0, "what was said before");
            await StepsAsync(rig, 10);
        }
        await GoOnAsync(rig); // from here on other threads wait
        Give(phrase);
        await GoOnAsync(rig);
        var answered = new HashSet<LogEntry>();
        for (int i = 0; i < steps; i++)
        {
            if (rig.Center.Log.LastOrDefault(e => e.AwaitingClick || e.Text == "What comes first?") is { } asks && answered.Add(asks))
            {
                rig.Clock.Time += TimeSpan.FromSeconds(1);
                if (asks.AwaitingClick) _ = rig.Center.AnswerApprovalAsync(asks, approve: true, IntPtr.Zero); else rig.Center.HandleTyped("the garden");
            }
            else LetItCome(rig);
            await GoOnAsync(rig);
        }
        LetItCome(rig);
        var done = _done = Done(rig);
        rig.Center.EmergencyStop();
        await StepsAsync(rig, 8);
        Assert.True(Done(rig).SequenceEqual(done), $"Stop after {steps} steps, and then: {string.Join(" | ", Done(rig).Except(done))}");
        Assert.DoesNotContain(rig.Center.Log, e => e.AwaitingClick || e.AwaitingAnswer);
        return done.Any(d => d.StartsWith(last));
    }

    private async Task StepsAsync(Rig rig, int steps)
    {
        for (int i = 0; i < steps; i++) { LetItCome(rig); await GoOnAsync(rig); }
    }

    /// <summary>
    /// Whatever is ready goes on until it waits for something. Other threads begin nothing meanwhile: they're often so quick
    /// that Stop would never get in between here, but on a busy PC it can.
    /// </summary>
    private async Task GoOnAsync(Rig rig)
    {
        if (_go.IsSet)
        {
            var go = _go = new ManualResetEventSlim();
            for (int t = ThreadPool.ThreadCount + Environment.ProcessorCount; t > 0; t--) ThreadPool.UnsafeQueueUserWorkItem(_ => go.Wait(), null); // not ours
            rig.Center._database.Write(_ => go.Wait());
        }
        await Dispatcher.Yield(DispatcherPriority.Background);
    }

    /// <summary>The other threads finish what they were asked for. Nobody has looked at it yet when this returns.</summary>
    private void LetItCome(Rig rig)
    {
        _go.Set();
        Thread.Sleep(5);
        var limit = Stopwatch.StartNew();
        // Quiet three times in a row, because what the database has done can set another thread going, and the other way round.
        for (int quiet = 0; quiet < 3; Thread.Sleep(quiet > 0 ? 0 : 1))
        {
            Assert.True(rig.Center._database.FlushAsync().Wait(30_000) && limit.ElapsedMilliseconds < 30_000, "Another thread didn't finish.");
            quiet = ThreadPool.PendingWorkItemCount == 0 && Volatile.Read(ref _working) == 0 ? quiet + 1 : 0;
        }
    }

    private static List<string> Done(Rig rig) => [.. rig.Actions, .. rig.Updates.Did, .. rig.Speaker.Said.Select(s => "said: " + s), .. rig.Code.Asked.Select(a => "asked: " + a.Question), .. rig.Code.SkillHeard, .. rig.Local.Asked,
        .. Directory.GetFiles(AppPaths.Folder, "*.md", SearchOption.AllDirectories).Where(f => !f.EndsWith("morning brief.md")).Select(f => f + File.ReadAllText(f))]; // a brief that's being made is finished, but not read out

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Words_on_screen_that_havent_been_sent_yet(bool muted) => Rig.Run(async rig =>
    {
        rig.Mic.Say("Dwayne, open notepad");
        await rig.Until(() => rig.Center.Draft.Contains("notepad"), "the words on screen");
        if (muted) rig.Center.ToggleMute();
        rig.Center.EmergencyStop();
        Assert.False(rig.Center.Handling);
        Assert.Equal("", rig.Center.Draft);
        await rig.Idle();
        Assert.Empty(rig.Actions);
    }, rig => rig.SendDelay = TimeSpan.FromSeconds(5));

    [Fact]
    public void Words_that_are_still_being_recognized_also_when_the_microphone_is_on_again() => Rig.Run(async rig =>
    {
        var recognized = new TaskCompletionSource();
        rig.Transcriber.Busy = recognized.Task;
        rig.Mic.Say("Dwayne, open notepad");
        await rig.Until(() => rig.Transcriber.Heard.Count == 1, "recognizing the words");
        rig.Center.EmergencyStop();
        rig.Center.ToggleMute();
        Assert.False(rig.Center.Muted);
        recognized.SetResult();
        await rig.Idle(200);
        Assert.Empty(rig.Actions);
    });

    [Fact]
    public void A_question_also_when_the_microphone_is_off() => Rig.Run(async rig =>
    {
        rig.Center.ToggleMute();
        await rig.Type("start a timer");
        Assert.Equal("For how long?", rig.Last);
        rig.Center.EmergencyStop();
        await rig.Type("five minutes");
        Assert.DoesNotContain(rig.Texts, t => t.StartsWith("Timer set"));
    });

    [Theory]
    [InlineData("type hello", true)]
    [InlineData("press tab", true)]
    [InlineData("click sign in", true)]
    [InlineData("scroll down", false)]
    [InlineData("next song", false)]
    public void What_waits_for_its_turn(string phrase, bool told) => Rig.Run(async rig =>
    {
        using ManualResetEventSlim typing = new(), go = new();
        rig.Desktop.Items.Add(new PageItem("Sign in", PageItemKind.Link, "https://shop.test/in"));
        rig.Desktop.Typing = () => { typing.Set(); go.Wait(TimeSpan.FromSeconds(30)); };
        rig.Center.HandleTyped("type something long");
        await rig.Until(() => typing.IsSet, "typing");
        rig.Center.HandleTyped(phrase);
        await rig.Idle();
        rig.Center.EmergencyStop();
        go.Set();
        await rig.Until(() => !rig.Center.Handling, "the end of it");
        await rig.Idle();
        Assert.Equal(["type something long"], rig.Actions);
        Assert.Equal(told, rig.Texts.Contains("I didn't do that, because you pressed Stop."));
        Assert.Empty(rig.Speaker.Said);
    });

    [Fact]
    public void Typing_into_an_app_whose_window_isnt_there_yet() => Rig.Run(async rig =>
    {
        using ManualResetEventSlim waiting = new(), there = new();
        rig.Desktop.NewWindow = () => { waiting.Set(); there.Wait(TimeSpan.FromSeconds(30)); };
        rig.Center.HandleTyped("open notepad and type hello");
        await rig.Until(() => waiting.IsSet, "waiting for the window");
        rig.Center.EmergencyStop();
        there.Set();
        await rig.Until(() => rig.Center.LastHandled.Length > 0, "the end of it");
        Assert.Equal(["launch Notepad"], rig.Actions);
    });

    [Fact]
    public void Closing_an_app_that_waits_for_a_yes() => Rig.Run(async rig =>
    {
        rig.Programs.Running.Add("Notepad");
        await rig.Type("close notepad");
        var card = rig.Center.Log.Single(e => e.AwaitingAnswer);
        rig.Center.EmergencyStop();
        Assert.Equal("Stopped", card.Answer);
        rig.Center.ToggleMute();
        await rig.Say("yes");
        Assert.Empty(rig.Actions);
    });

    [Fact]
    public void A_skill_that_runs_by_itself() => Rig.Run(async rig =>
    {
        rig.Windows.Charge = new(50, PluggedIn: true, null); // on battery none does
        await rig.Center.RefreshSkillsAsync();
        var run = rig.Center.RunSkillAsync(rig.Center.SkillRows.Single(r => r.Skill.Name == "standup").Skill, "", CommandSource.Skill, planned: true);
        await rig.Until(() => rig.Code.SkillHeard.Count == 1, "asking Claude"); // who doesn't answer
        rig.Center.EmergencyStop();
        Assert.False(await run);
        Assert.Empty(rig.Speaker.Said);
    });

    [Fact]
    public async Task A_download_that_a_website_plan_needs()
    {
        using var stop = new CancellationTokenSource();
        var getting = WebsitePlanner.GetHelperAsync(async (_, _, _, ct) => { await Task.Delay(Timeout.Infinite, ct); return true; }, stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => getting.WaitAsync(TimeSpan.FromSeconds(30)));
    }
}
