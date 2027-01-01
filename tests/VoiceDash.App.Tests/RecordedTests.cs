using System.ComponentModel;
using System.Globalization;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using VoiceDash.App.Features;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Tests;

/// <summary>
/// What VoiceDash does, word for word. The files in Recorded hold conversations. A line at the margin is what the owner, the PC
/// or a model does, and the indented lines under it are all that came of it, in order: what was said, shown, done, saved and written
/// in the history. Moving code must not change a letter in them.
/// When a change is meant, or a conversation is added: set VOICEDASH_RECORD to 1, run these tests, and read what git says is
/// different before committing it.
/// </summary>
public class RecordedTests
{
    private static readonly string Folder = Path.Combine(TestData.Repository, "tests", "VoiceDash.App.Tests", "Recorded");
    private static bool Recording => Environment.GetEnvironmentVariable("VOICEDASH_RECORD") is not null;

    public static TheoryData<string> Files => [.. Directory.GetFiles(Folder, "*.txt").Select(f => Path.GetFileNameWithoutExtension(f)).Order()];

    [Theory, MemberData(nameof(Files))]
    public void Nothing_has_changed_in(string file)
    {
        var path = Path.Combine(Folder, file + ".txt");
        var was = File.ReadAllText(path).ReplaceLineEndings("\n").Trim().Split("\n\n");
        var now = was.Select(Play).ToList();
        if (Recording) { File.WriteAllText(path, string.Join("\n\n", now) + "\n"); return; }
        var different = was.Zip(now).Where(c => c.First != c.Second).Select(c => Difference(c.First.Split('\n'), c.Second.Split('\n'))).ToList();
        Assert.True(different.Count == 0, $"{different.Count} of {was.Length} conversations went differently.\n\n{string.Join("\n\n", different.Take(3))}");
    }

    /// <summary>The history writes "other" for a label it doesn't take, so one that VoiceDash made up itself has to be short and plain.</summary>
    [Fact]
    public void The_history_takes_every_label() =>
        Assert.Equal([], Directory.GetFiles(Folder, "*.txt").SelectMany(File.ReadLines).Where(l => l.StartsWith("    history: ") && l.Contains(": other")));

    private static string Difference(string[] was, string[] now)
    {
        int same = was.Zip(now).TakeWhile(l => l.First == l.Second).Count(), from = Math.Clamp(same - 3, 1, was.Length);
        static string Some(IEnumerable<string> lines) => string.Join('\n', lines.Take(6));
        return $"{was[0]}\n{Some(was[from..Math.Max(from, same)])}\n--- recorded:\n{Some(was.Skip(same))}\n--- now:\n{Some(now.Skip(same))}";
    }

    /// <summary>Plays one conversation again, in a VoiceDash of its own. Returns it with what came of it now.</summary>
    private static string Play(string conversation)
    {
        var steps = conversation.Split('\n').Where(l => !l.StartsWith(' ')).ToList();
        Assert.True(steps[0].StartsWith("# "), $"A conversation begins with a title, not with “{steps[0]}”.");
        var before = steps.Skip(1).TakeWhile(s => s.StartsWith("given ")).ToList(); // how things are when VoiceDash starts
        List<string> text = [steps[0], .. before];
        var start = Processes.Starter;
        try { Rig.Run(rig => PlayAsync(rig, steps.Skip(text.Count), text), rig => Prepare(rig, before)); }
        finally { Processes.Starter = start; ClearFolders(); }
        return string.Join('\n', text);
    }

    /// <summary>Of what a conversation, or another test, leaves behind.</summary>
    private static void ClearFolders() { foreach (var folder in new[] { SkillList.Folder, OwnersFolders.Websites.Path }) if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }

    private static void Prepare(Rig rig, IEnumerable<string> before)
    {
        ClearFolders();
        new AppConfigStore(AppPaths.Apps).Save([new("Notepad", "notepad.exe"), new("Paint", "mspaint.exe"), new("Visual Studio", "devenv.exe"), new("Visual Studio Code", "code.exe")]);
        rig.SendDelay = rig.AfterSpeaking = TimeSpan.Zero; // these waits only cost time here
        rig.Pages = ListeningAndPrivacyTests.Pages(asked => asked.Contains(" /empty ") ? "<p>Hello" : asked.Contains(" /shop ") ? "<form action='/find'><input type='search' name='q'></form>"
            : $"<title>Garden</title><p>{ListeningAndPrivacyTests.LongText}</p>");
        rig.Search = (_, _) => Task.FromResult(CardsTests.Pages(2));
        foreach (var given in before) Given(rig, given[6..]);
    }

    private static async Task PlayAsync(Rig rig, IEnumerable<string> steps, List<string> text)
    {
        await rig.Quiet();
        using var came = new WhatCame(rig);
        Processes.Starter = info => { rig.LetOthersFinish(); came.Note("does: start " + info.FileName); return null; };
        came.Take(); // what the start says by itself isn't part of it
        foreach (var step in steps)
        {
            text.Add(step);
            try { await DoAsync(rig, step); }
            catch (ArgumentException ex) { Assert.Fail($"{text[0]}: {step}: {ex.Message} On screen: {string.Join(" / ", rig.Texts)}"); }
            await rig.Quiet();
            text.AddRange(came.Take().Select(l => "    " + l.ReplaceLineEndings(" / ")));
        }
    }

    private static async Task DoAsync(Rig rig, string step)
    {
        var (does, what) = step.Split(' ', 2) is [var d, var w] ? (d, w) : (step, "");
        switch (does)
        {
            case "given": Given(rig, what); break;
            case "types": rig.Center.HandleTyped(what); break;
            case "says": rig.Mic.Say(what); break;
            case "begins": rig.Mic.Begin(what["to say ".Length..]); break; // and isn't done yet
            case "claude": // it wants something done: the tool, and what with
                rig.Code.Actions.Clear();
                rig.Code.Actions.Add(what.Split(' ', 2) is [var tool, var target] ? target.EndsWith(" (Edge)") ? new(tool, target[..^7], "Edge") : new(tool, target) : new(what, ""));
                rig.Center.HandleTyped("hey claude, do it");
                break;
            case "clicks" when what is "Yes" or "No": rig.Center.AnswerConfirmation(what == "Yes"); break;
            case "clicks" when what == "Test voice": _ = rig.Center.Speaking.TryAsync(); break;
            case "clicks":
                var click = rig.Center.AnswerApprovalAsync(rig.Center.Log.LastOrDefault(e => e.Ticket is not null) ?? throw new ArgumentException("There's nothing to click."), what == "Approve", IntPtr.Zero);
                if (click.IsCompleted) await click; // otherwise Windows Hello is still asking
                break;
            case "chooses": rig.Center.Speaking.Choose(what["the voice ".Length..]); break;
            case "presses" when what == "Stop": rig.Center.EmergencyStop(); break;
            case "presses" when what == "the microphone button": rig.Center.Listening.ToggleMute(); break;
            case "presses" when what == "the hotkey": rig.Center.Listening.PushToTalk(); break;
            case "hears" when what == "it out": rig.Speaker.Speak(); break; // all that was said, from beginning to end
            case "waits": await rig.Later(TimeSpan.FromSeconds(int.Parse(what, CultureInfo.InvariantCulture))); break;
            case "sleeps": rig.Clock.Time += TimeSpan.FromSeconds(int.Parse(what, CultureInfo.InvariantCulture)); break; // the PC does, and VoiceDash hasn't noticed yet
            default: throw new ArgumentException($"Nobody can do “{step}”.");
        }
    }

    /// <summary>How things are: something about the PC, the models or the owner's files, or a setting by its name.</summary>
    private static void Given(Rig rig, string what)
    {
        var (name, value) = what.Split(" = ", 2) is [var n, var v] ? (n, v) : throw new ArgumentException($"What is given in “{what}”?");
        var parts = value.Split(" | ");
        static int Number(string text) => int.Parse(text, CultureInfo.InvariantCulture);
        switch (name)
        {
            case "running": rig.Programs.Running.Add(value); break;
            case "which apps run": rig.Programs.CanTell = value != "nobody knows"; break;
            case "installed": rig.Programs.Installed = new AppEntry(value, value + ".exe"); break;
            case "programs fail": rig.Programs.Fault = bool.Parse(value) ? new Win32Exception(2) : null; break;
            case "programs refuse": rig.Programs.Fault = new InputRefusedException(value); break;
            case "programs close": rig.Programs.Closing = Enum.Parse<CloseOutcome>(value); break;
            case "page": rig.Desktop.Page = value == "none" ? null : (new Uri(parts[0]), parts[1], "Edge"); break;
            case "link": rig.Desktop.Items.Add(new PageItem(value, PageItemKind.Link, "https://shop.test/in")); break;
            case "window": (rig.Desktop.Front, rig.Desktop.Box) = (new WindowInfo(1, parts[0], "Window", parts[1]), new FieldInfo(Enum.Parse<FieldKind>(parts[2]))); break; // the program, its title, and the box the cursor is in
            case "claude code's window": (rig.Features.BuildWindow, rig.Desktop.Front) = (new(1, value, "WindowsTerminal", ""), new WindowInfo(1, "WindowsTerminal", "CASCADIA_HOSTING_WINDOW_CLASS", value)); break;
            case "copied" when value == "another program is busy with it": rig.Copied = () => throw new COMException(value); break;
            case "copied": rig.Copied = () => value.Replace("\\n", "\r\n"); break;
            case "locked": rig.Windows.Locked = bool.Parse(value); break;
            case "do not disturb": rig.Windows.DoNotDisturb = bool.Parse(value); break;
            case "music": rig.Windows.Elsewhere = bool.Parse(value); break;
            case "player": rig.Windows.Player = value == "none" ? null : (false, value); break;
            case "players fail": rig.Windows.Busy = () => throw new InvalidOperationException(value); break;
            case "sound": rig.Windows.Sound = value == "none" ? null : (Number(value.Split(' ')[0]), value.EndsWith(" muted")); break;
            case "brightness": rig.Windows.Light = value == "none" ? null : Number(value); break;
            case "windows refuses": rig.Windows.Refuses = bool.Parse(value); break;
            case "battery": rig.Windows.Charge = value == "none" ? null : new(Number(value.Split(' ')[0]), value.EndsWith("plugged in"), null); break;
            case "a call": rig.Windows.MicUsedByOtherApp = bool.Parse(value); break;
            case "windows hello" when value == "asks": rig.HelloOpen = new(); break; // and waits for the owner
            case "windows hello": rig.HelloProblem = value == "yes" ? null : value; rig.HelloOpen?.TrySetResult(); break;
            case "the search finds": rig.Search = (_, _) => value == "nothing, it's offline" ? throw new HttpRequestException(value) : Task.FromResult(CardsTests.Pages(Number(value))); break;
            case "weather": rig.Weather = _ => value == "offline" ? throw new HttpRequestException(value) : Task.FromResult(value == "nobody knows" ? null : value); break;

            case "microphone": rig.Mic.Plug(value == "none" ? null : value); break;
            case "microphone level": rig.Windows.Mic = value == "muted" ? (80, true) : (Number(value), false); break;
            case "words show while they're said": rig.Transcriber.Fast = bool.Parse(value); break;
            case "the voice" when value == "is being downloaded": rig.Speaker.Loading = new(); break;
            case "the voice" when value == "is there": rig.Speaker.Loading?.TrySetResult(); break;
            case "the voice": rig.Speaker.Lifelike = value == "speaks at once"; break;
            case "the browser fails": rig.Desktop.Fault = new InvalidOperationException(value); break;
            case "the browser refuses": rig.Desktop.Fault = new InputRefusedException(value); break;
            case "the browser says no": rig.Desktop.Result = (false, value); break;

            case "claude": rig.Code.Reply = value; break;
            case "claude is there": rig.Code.IsConfigured = bool.Parse(value); break;
            case "claude fails": rig.Code.Fault = value switch { "offline" => new HttpRequestException(value), "for no known reason" => new InvalidOperationException(value), _ => new ClaudeCodeException(value) }; break;
            case "claude writes": rig.Code.SkillReplies.Enqueue(value); break;
            case "the local model": rig.Settings.LocalModelEnabled = true; rig.Local.Reply = () => Task.FromResult(value); break;
            case "the local model is ready": rig.Local.Ready = bool.Parse(value); break;

            case "a skill": // its name, what starts it, the tools it may use, and maybe when it runs by itself
                File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(SkillList.Folder, parts[0])).FullName, "SKILL.md"),
                    $"---\nname: {parts[0]}\ndescription: A test.\ntriggers: [\"{parts[1]}\"]\ntools: [{parts[2]}]\n{(parts.Length > 3 ? $"schedule: {parts[3]}\n" : "")}---\n1. Do it.\n");
                break;
            case "the organization approves": // which list, and what's on it
                rig.Policy.Values[parts[0]] = parts[1].Split(", ");
                rig.Center?.ApplySettings();
                break;
            default:
                var setting = typeof(AppSettings).GetProperty(name) ?? throw new ArgumentException($"There's no setting “{name}”.");
                setting.SetValue(rig.Settings, setting.PropertyType == typeof(List<string>) ? value.Split(", ").ToList() : TypeDescriptor.GetConverter(setting.PropertyType).ConvertFromInvariantString(value));
                rig.Center?.ApplySettings();
                break;
        }
    }

    /// <summary>Writes down everything that comes of a step.</summary>
    private sealed class WhatCame : IDisposable
    {
        private readonly List<string> _lines = [];
        private readonly Rig _rig;
        private string _status = "";
        private long _errors;
        private JsonObject _saved;
        private readonly int[] _written = new int[Tables.Length];
        private readonly Microsoft.Data.Sqlite.SqliteConnection _history = TestData.OpenHistory();

        public WhatCame(Rig rig)
        {
            _rig = rig;
            _saved = JsonSerializer.SerializeToNode(rig.Settings)!.AsObject();
            foreach (var did in new[] { rig.Desktop.Did, rig.Programs.Did, rig.Features.Did, rig.Windows.Did, rig.Updates.Did }) did.Added += what => { rig.LetOthersFinish(); Note("does: " + what); };
            rig.LookedUp.Added += what => Note("looks up: " + what);
            rig.Speaker.Said.Added += words => Note((rig.Speaker.Enabled ? "aloud: " : "not aloud, the voice is off: ") + words);
            rig.Speaker.Configured.Added += voice => Note("sets the voice: " + voice);
            rig.Code.Asked.Added += asked => Note($"asks Claude{(asked.OneOff ? ", apart from the conversation" : "")}: {asked.Question}");
            rig.Code.Outcomes.Added += outcome => Note($"tells Claude{(outcome.IsError ? " that it failed" : "")}: {outcome.Result}");
            rig.Local.Asked.Added += asked => Note("asks the local model: " + asked);
            rig.HelloComes = what => Note("Windows Hello comes up: " + what);
            rig.Center.NotificationRequested += (title, text) => Note($"notifies: {title}: {text}");
            rig.Center.ShowRequested += () => Note("comes to the front");
            rig.Center.HideRequested += () => Note("hides");
            rig.Center.ExitRequested += () => Note("quits");
            rig.Center.Dashboard.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Dashboard.LastHandled)) Note(rig.Center.Dashboard.LastHandled); };
            foreach (var entry in rig.Center.Log) Follow(entry);
            rig.Center.Log.CollectionChanged += (_, e) =>
            {
                foreach (LogEntry entry in e.NewItems ?? Array.Empty<LogEntry>())
                {
                    if (!entry.IsPending) Note(Shown(entry)); // Claude's answer comes bit by bit: that's written down when it's complete
                    Follow(entry);
                }
            };
        }

        public void Dispose() => _history.Dispose();

        public void Note(string line) { lock (_lines) _lines.Add(line.Replace(AppPaths.Folder, "<data>")); }

        private void Follow(LogEntry entry) => entry.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(LogEntry.IsPending)) Note(Shown(entry));
            else if (change.PropertyName == nameof(LogEntry.Answer)) Note($"the card says: {entry.Answer}");
            else if (change.PropertyName == nameof(LogEntry.Text) && !entry.IsPending) Note($"on screen that becomes: {entry.Text}");
        };

        private static string Shown(LogEntry entry) => (entry.Who == Who.You ? $"on screen{(entry.Spoken ? ", heard" : "")}: You: " : $"on screen{(entry.Spoken ? "" : " only")}: {(entry.IsClaude ? "Claude: " : "")}") + entry.Text +
            (entry.AwaitingClick ? "  [Approve] [Cancel]" : entry.AwaitingAnswer ? "  [Yes] [No]" : "");

        /// <summary>What has come since the last time. What was shown and said in the same words is one line.</summary>
        public List<string> Take()
        {
            List<string> lines;
            lock (_lines) { lines = [.. _lines]; _lines.Clear(); }
            for (int i = 0; i + 1 < lines.Count; i++)
                if (lines[i].StartsWith("on screen: ") && lines[i + 1] == "aloud: " + lines[i][11..]) { lines[i] = "answers: " + lines[i][11..]; lines.RemoveAt(i + 1); }

            var center = _rig.Center;
            var open = center.Log.Count(e => e.AwaitingAnswer || e.AwaitingClick);
            var status = $"{center.Listening.State}, microphone {(_rig.Mic.Paused ? "off" : "on")}: {center.Dashboard.StatusText}{(center.Dashboard.StatusHint is { Length: > 0 } hint ? $" ({hint})" : "")}{(open > 0 ? $", {open} open" : "")}{(center.Listening.Draft.Length > 0 ? $", in the box: {center.Listening.Draft}" : "")}";
            if (status != _status) lines.Add("now: " + (_status = status));
            if (History() is { Count: > 0 } history) lines.Add("history: " + string.Join("; ", history));
            lines.AddRange(Saved().Select(s => "saves the setting " + s));
            lines.AddRange(Errors().Select(e => "in the error log: " + e));
            return lines;
        }

        private static readonly string[] Tables =
        [
            "source || ' ' || kind FROM event", "source || ' ' || tool || ' ' || decision || ' ' || outcome FROM tool_call", "action || ' by ' || method || ': ' || outcome FROM approval",
            "route || ': ' || outcome FROM route", "kind || ' ' || outcome FROM job", "skill || ' ' || outcome FROM skill_run",
        ];

        /// <summary>What's new in the history, table by table, without the times.</summary>
        private List<string> History()
        {
            var lines = new List<string>();
            for (int i = 0; i < Tables.Length; i++)
            {
                using var command = _history.CreateCommand();
                command.CommandText = $"SELECT {Tables[i]} ORDER BY id";
                using var rows = command.ExecuteReader();
                int n = 0;
                while (rows.Read()) if (++n > _written[i]) lines.Add(rows.GetString(0));
                _written[i] = n;
            }
            return lines;
        }

        /// <summary>The settings that have another value now in the file, so that VoiceDash still knows them after a restart.</summary>
        private List<string> Saved()
        {
            if (!File.Exists(AppPaths.Settings)) return [];
            var (before, now) = (_saved, _saved = JsonNode.Parse(File.ReadAllText(AppPaths.Settings))!.AsObject());
            return [.. now.Where(s => !JsonNode.DeepEquals(s.Value, before[s.Key])).Select(s => $"{s.Key} = {s.Value?.ToJsonString() ?? "nothing"}")];
        }

        /// <summary>What went wrong without anybody being told: where, and what kind of failure.</summary>
        private IEnumerable<string> Errors()
        {
            var log = new FileInfo(AppPaths.ErrorLog);
            if (!log.Exists || log.Length == _errors) yield break;
            using var file = new StreamReader(new FileStream(log.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            file.BaseStream.Position = _errors;
            while (file.ReadLine() is { } line) if (line.StartsWith('[')) yield return line.Split(' ', 4)[3]; // after the date, the time and the version
            _errors = log.Length;
        }
    }
}
