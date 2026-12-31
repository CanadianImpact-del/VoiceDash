using System.Net;
using System.Net.Sockets;
using System.Text;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Tests;

public class ListeningAndPrivacyTests
{
    [Fact]
    public void The_microphone_starts_only_after_the_notice() => Rig.Run(async rig =>
    {
        int asked = 0;
        rig.Center.NoticeRequested += () => asked++;
        Assert.False(rig.Mic.Started);
        rig.Center.PushToTalk();
        rig.Center.ToggleMute();
        await rig.Say("Dwayne, what time is it");
        Assert.Equal(2, asked);
        Assert.False(rig.Mic.Started || rig.Center.MicLive);
        Assert.Empty(rig.Transcriber.Heard);
        await rig.Type("what time is it"); // typing works
        Assert.StartsWith("It's", rig.Last);

        rig.Center.AcceptNotice();
        await rig.Idle();
        Assert.True(rig.Mic.Started && rig.Center.MicLive);
        await rig.Say("Dwayne, open notepad");
        Assert.Equal(["launch Notepad"], rig.Programs.Did);
        Assert.Equal(Privacy.NoticeVersion, AppSettings.Load().NoticeAccepted);
    }, rig => rig.Settings.NoticeAccepted = 0);

    [Fact]
    public void Only_phrases_for_VoiceDash_count() => Rig.Run(async rig =>
    {
        await rig.Say("we could open notepad later");
        await rig.Say("Thank you.");
        Assert.Empty(rig.Center.Log);
        await rig.Say("Dwayne.");
        await rig.Say("Open notepad.");
        Assert.Equal(["launch Notepad"], rig.Programs.Did);
        rig.Center.ToggleMute();
        Assert.False(rig.Center.MicLive);
        await rig.Say("Dwayne, open paint");
        Assert.Single(rig.Programs.Did);
    });

    [Fact]
    public void With_the_wake_word_off_nothing_else_becomes_words() => Rig.Run(async rig =>
    {
        Assert.True(rig.Mic.Paused);
        Assert.False(rig.Center.MicLive);
        await rig.Say("Dwayne, open notepad and here is my private life");
        Assert.Empty(rig.Transcriber.Heard);

        rig.Center.PushToTalk();
        Assert.True(!rig.Mic.Paused && rig.Center.MicLive);
        await rig.Say("open notepad");
        Assert.Equal(["launch Notepad"], rig.Programs.Did);
        Assert.True(rig.Mic.Paused);

        // While a question waits for yes or no, too.
        rig.Programs.Running.Add("Notepad");
        await rig.Type("close notepad");
        Assert.False(rig.Mic.Paused);
        await rig.Say("yes");
        Assert.Contains("close Notepad", rig.Programs.Did);
        Assert.True(rig.Mic.Paused);
        await rig.Say("more private talk");
        Assert.Equal(["open notepad", "yes"], rig.Transcriber.Heard);
    }, rig => rig.Settings.WakeWordEnabled = false);

    [Fact]
    public void Words_are_written_down_only_when_asked() => Rig.Run(async rig =>
    {
        await rig.Say("Dwayne, open notepad");
        Assert.DoesNotContain("otepad", File.ReadAllText(VoiceLog.FilePath));
        rig.Settings.LogHeardWords = true;
        rig.Center.ApplySettings();
        await rig.Say("Dwayne, open notepad");
        Assert.Contains("open notepad", File.ReadAllText(VoiceLog.FilePath));
        rig.Settings.LogHeardWords = false;
        rig.Center.ApplySettings(); // turning it off takes them out again
        Assert.DoesNotContain("open notepad", File.ReadAllText(VoiceLog.FilePath));
    });

    [Fact]
    public void Old_logs_are_cleaned_once_and_the_routing_log_moves() => Rig.Run(async rig =>
    {
        Assert.DoesNotContain("diary", File.ReadAllText(VoiceLog.FilePath));
        Assert.DoesNotContain("token=1", File.ReadAllText(AppPaths.ErrorLog));
        Assert.True(rig.Settings.OldLogsCleaned);
        await rig.Until(() => !File.Exists(AppPaths.RoutingLog), "moving routing.log");
    }, _ =>
    {
        File.WriteAllText(VoiceLog.FilePath, "01:00:00.000 heard  399 ms  \"open my diary\"\r\n");
        File.WriteAllText(AppPaths.ErrorLog, "[x] Opening https://a.test/x?token=1: bad\r\n");
        File.WriteAllText(AppPaths.RoutingLog, "2026-12-26 18:00:00\tparser\t12 ms\tTime\tmy words\r\n");
    });

    [Fact]
    public void Delete_my_data_deletes_it() => Rig.Run(async rig =>
    {
        await rig.Say("Dwayne, open notepad");
        await rig.Until(() => rig.Actions.Any(), "Notepad"); // on a busy PC it's carried out a little later
        AppPaths.LogError("Test", new InvalidOperationException("x"));
        File.WriteAllText(Path.Combine(AppPaths.Folder, "feature-requests.md"), "x");
        Assert.True(await rig.Center.DeleteDataAsync());
        Assert.False(File.Exists(VoiceLog.FilePath) || File.Exists(AppPaths.ErrorLog) || File.Exists(Path.Combine(AppPaths.Folder, "feature-requests.md")));
        Assert.Empty(rig.Center.Log);
        Assert.Equal(1, rig.Code.Resets);
        Assert.True(File.Exists(AppPaths.Settings) && File.Exists(AppPaths.Apps)); // these stay
        using var db = TestData.OpenHistory();
        using var count = db.CreateCommand();
        count.CommandText = "SELECT count(*) FROM event";
        Assert.Equal(0L, count.ExecuteScalar());
    });

    [Fact]
    public void The_history_ties_an_approval_to_its_command_without_words() => Rig.Run(async rig =>
    {
        await rig.Say("Dwayne, press enter");
        await rig.Click(approve: true);
        await rig.Idle();
        rig.Dispose();
        using var db = TestData.OpenHistory();
        using var read = db.CreateCommand();
        read.CommandText = "SELECT e.source || ' ' || e.outcome || ' ' || a.action || ' ' || a.method || ' ' || a.outcome FROM event e JOIN approval a ON a.event_id = e.id";
        Assert.Equal("Voice PressKey PressEnter click Approved", read.ExecuteScalar());
    });

    [Fact]
    public void The_history_knows_what_started_a_job() => Rig.Run(async rig =>
    {
        rig.Updates.Newer = "9.1.0";
        rig.Updates.Fault = new InvalidDataException("wrong hash");
        await FromTheTrayMenu(); // before anything was said
        await rig.Type("how much battery is left");
        await FromTheTrayMenu();
        rig.Updates.IsInstalled = false;
        await rig.Say("Dwayne, update yourself");
        await rig.Type("how much battery is left"); // before the click
        await rig.Click(approve: true);
        await rig.Type("add a feature that waters the plants");
        await rig.Say("Dwayne, how much battery is left");
        await rig.Click(approve: true);
        await rig.Until(() => rig.Features.Did.Count == 2, "the build"); // the update came before it
        rig.Dispose();
        Assert.DoesNotContain("SQLite", File.ReadAllText(AppPaths.ErrorLog)); // all of it was written down
        using var db = TestData.OpenHistory();
        using var read = db.CreateCommand();
        read.CommandText = "SELECT group_concat(line, ', ') FROM (SELECT j.kind || ' ' || ifnull(e.source || ' ' || e.outcome, 'nobody') AS line FROM job j LEFT JOIN event e ON e.id = j.event_id ORDER BY j.id)";
        Assert.Equal("Update nobody, Update nobody, Update Voice UpdateSelf (stopped), FeatureBuild Typed FeatureRequest", read.ExecuteScalar());

        async Task FromTheTrayMenu()
        {
            var installed = rig.Center.InstallPublishedAsync(previous: false);
            await rig.Until(() => rig.Card is not null, "the card");
            await rig.Click(approve: true);
            Assert.False(await installed);
        }
    }, rig => rig.Updates.IsInstalled = true);

    [Fact]
    public void A_skill_that_runs_by_itself_belongs_to_no_phrase() => Rig.Run(async rig =>
    {
        rig.Windows.Charge = new(50, PluggedIn: true, null); // on battery none does
        await rig.Center.RefreshSkillsAsync();
        var standup = rig.Center.SkillRows.Single(r => r.Skill.Name == "standup").Skill;
        int runs = 0;
        foreach (var planned in new[] { true, false, true }) // the first one before anything was said
        {
            runs++;
            rig.Code.SkillReplies.Enqueue("""{"kind":"tool","name":"git_activity","args":{}}""");
            rig.Code.SkillReplies.Enqueue("""{"kind":"answer","text":"All quiet."}""");
            if (planned) Assert.True(await rig.Center.RunSkillAsync(standup, "", CommandSource.Skill, planned: true));
            else await rig.Type("run my standup");
            await rig.Until(() => rig.Texts.Count(t => t.StartsWith("Standup, worded by Claude")) == runs, "the skill");
        }
        rig.Dispose();
        using var db = TestData.OpenHistory();
        using var read = db.CreateCommand();
        read.CommandText = "SELECT group_concat(line, ', ') FROM (SELECT t.tool || ' ' || ifnull(e.source, 'nobody') AS line FROM tool_call t LEFT JOIN event e ON e.id = t.event_id ORDER BY t.id)";
        Assert.Equal("git_activity nobody, git_activity Typed, git_activity nobody", read.ExecuteScalar());
    });

    /// <summary>A page server on this PC, reached through a made-up public address.</summary>
    internal static PageFetcher Pages(Func<string, string> body, TimeSpan? longest = null)
    {
        var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                using var client = await tcp.AcceptTcpClientAsync();
                var buffer = new byte[8192];
                int n = await client.GetStream().ReadAsync(buffer);
                var bytes = Encoding.UTF8.GetBytes(body(Encoding.ASCII.GetString(buffer, 0, n)));
                await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"));
                await client.GetStream().WriteAsync(bytes);
            }
        });
        return new PageFetcher((_, _) => Task.FromResult<IPAddress[]>([IPAddress.Parse("93.184.216.34")]), async (_, ct) =>
        {
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            await socket.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)tcp.LocalEndpoint).Port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        })
        { Longest = longest ?? TimeSpan.FromSeconds(30) };
    }

    internal static readonly string LongText = string.Concat(Enumerable.Repeat("This page is about growing tomatoes in pots. ", 10));

    [Fact]
    public void A_page_question_sends_the_page_without_what_is_private() => Rig.Run(async rig =>
    {
        rig.Desktop.Page = (new Uri("http://user:pw1234@garden.test/tomatoes?session=abc#me"), "Tomatoes", "Chrome");
        await rig.Type("summarize this page");
        await rig.Until(() => rig.Code.Asked.Count == 1, "asking");
        var (question, oneOff) = rig.Code.Asked[0];
        Assert.True(oneOff);
        Assert.Contains("growing tomatoes", question);
        Assert.Contains("address=\"http://garden.test/tomatoes\"", question);
        foreach (var secret in new[] { "session=abc", "pw1234", "hunter22", "#me" }) Assert.DoesNotContain(secret, question);
        Assert.Contains(rig.Texts, t => t.Contains("garden.test to Claude") && t.Contains("password"));
        await rig.Until(() => rig.Center.LastHandled == "Last request: Claude. Left this PC: your question and the page, to Claude.", "the line about what left the PC");
    }, pages: Pages(_ => $"<title>T</title><p>{LongText}</p><p>Password: hunter22</p>"));

    [Fact]
    public void Blocked_private_and_empty_pages_arent_sent() => Rig.Run(async rig =>
    {
        rig.Desktop.Page = (new Uri("https://my.bank.test/account"), "Bank", "Chrome");
        await rig.Type("summarize this page");
        await rig.Until(() => rig.Last.Contains("list of sites"), "the block");
        rig.Desktop.Page = (new Uri("http://127.0.0.1:9/"), "Router", "Chrome");
        await rig.Type("summarize this page");
        await rig.Until(() => rig.Last.Contains("your own network"), "the refusal");
        rig.Desktop.Page = (new Uri("chrome://settings"), "Settings", "Chrome");
        await rig.Type("summarize this page");
        await rig.Until(() => rig.Last.Contains("browser's own pages"), "the refusal");
        rig.Desktop.Page = null;
        await rig.Type("summarize this page");
        await rig.Until(() => rig.Last.Contains("don't see a browser"), "the answer");
        Assert.Empty(rig.Code.Asked);
    }, rig => rig.Settings.BlockedSites = ["bank.test"]);

    [Fact]
    public void A_question_with_a_secret_isnt_sent_or_repeated() => Rig.Run(async rig =>
    {
        rig.Desktop.Page = (new Uri("http://garden.test/"), "Tomatoes", "Chrome");
        foreach (var question in new[] { "hey claude my password is hunter22, is that a good one", "hey claude what bank has card 4111 1111 1111 1111" })
        {
            int before = rig.Code.Asked.Count;
            await rig.Type(question);
            Assert.Equal(before, rig.Code.Asked.Count);
            Assert.Contains("didn't send it", rig.Last);
            Assert.DoesNotContain("hunter22", rig.Last);
        }
    });

    [Fact]
    public void Words_for_a_password_box_are_gone_before_the_answer() => Rig.Run(async rig =>
    {
        (rig.Desktop.Front, rig.Desktop.Box) = (new WindowInfo(1, "keepass", "Window", "Sign in"), new FieldInfo(FieldKind.Password));
        string status = "", onScreen = "";
        rig.Center.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(rig.Center.StatusText)) status = rig.Center.StatusText; }; // as the window does it
        rig.Speaker.Said.Added += _ => onScreen = status + string.Concat(rig.Texts);
        await rig.Say("Dwayne, type hunter22");
        await rig.Until(() => onScreen.Length > 0, "the answer");
        Assert.DoesNotContain("hunter22", onScreen);
    });

    [Fact]
    public void VoiceDashs_own_key_never_leaves() => Rig.Run(async rig =>
    {
        KeyStore.Save("odd-looking-own-key");
        rig.Center.ApplySettings();
        Assert.Equal("odd-looking-own-key", rig.Api.Key);
        await rig.Type("hey claude what is odd-looking-own-key");
        Assert.Empty(rig.Code.Asked);
        AppPaths.LogError("Test", new InvalidOperationException("failed with odd-looking-own-key"));
        Assert.DoesNotContain("own-key", File.ReadAllText(AppPaths.ErrorLog));
        Assert.DoesNotContain("own-key", Encoding.Latin1.GetString(File.ReadAllBytes(AppPaths.ClaudeKey))); // encrypted on disk
    });
}
