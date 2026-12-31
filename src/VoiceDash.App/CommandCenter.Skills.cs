using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using VoiceDash.App.Features;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

/// <summary>A skill on the Skills page.</summary>
public sealed class SkillRow(Skill skill, bool on, string status, string last, Action<bool> turn) : Observable
{
    private bool _on = on;
    public Skill Skill => skill;
    public string Name => skill.SpokenName;
    public string Kind => skill.BuiltIn ? "BUILT IN" : "YOURS";
    public string Description => skill.Description;
    public string Say { get; } = "Say: " + string.Join(" or ", skill.Triggers.Select(t => $"“{t.Replace(Skill.Words, "…")}”"));
    public string Tools { get; } = "May use: " + (skill.Tools.Count == 0 ? "no tools" : string.Join(", ", skill.Tools));
    public string Status => status;
    public string Last => last;
    public bool On { get => _on; set { if (Set(ref _on, value)) turn(value); } }
}

/// <summary>Skills: routines from SKILL.md files, carried out by a model that may only use the tools a skill lists.</summary>
public sealed partial class CommandCenter
{
    public static string SkillsFolder => Path.Combine(AppPaths.Folder, "skills");

    private SkillLibrary _skills = new();
    private string _skillFiles = "?"; // what the folder looked like when it was read
    private SkillRun? _skillRun;

    /// <summary>A run under way.</summary>
    private sealed class SkillRun(Skill skill, bool planned, long? phrase, CancellationTokenSource stop)
    {
        public Skill Skill => skill;
        public bool Planned => planned;
        /// <summary>What started it, by its number in the history. Null when it runs by itself.</summary>
        public long? Phrase => phrase;
        public CancellationTokenSource Stop => stop;
        /// <summary>It has read text that others wrote.</summary>
        public bool Untrusted { get; set; }
        public List<string> Used { get; } = [];
        /// <summary>Everything it called, also what didn't work: that may have gone out all the same.</summary>
        public List<string> Asked { get; } = [];
        /// <summary>The one it runs with now.</summary>
        public string? Model { get; set; }
        public bool WentToClaude { get; set; }
        /// <summary>What the owner answered in this run, word for word.</summary>
        public List<(string Question, string Answer)> Answers { get; } = [];
    }

    public ObservableCollection<SkillRow> SkillRows { get; } = [];
    public ObservableCollection<SkillProblem> SkillProblems { get; } = [];
    public string? RunningSkill => _skillRun?.Skill.SpokenName ?? (_preparing ? "morning brief" : null);

    /// <summary>The skills, read again when a file has changed.</summary>
    private SkillLibrary Skills()
    {
        string now;
        try
        {
            now = !Directory.Exists(SkillsFolder) ? "" : string.Join('|', Directory.GetDirectories(SkillsFolder).Take(SkillLibrary.MaxSkills + 1)
                .Select(d => new FileInfo(Path.Combine(d, SkillLibrary.FileName))).Select(f => $"{f.FullName} {(f.Exists ? $"{f.LastWriteTimeUtc.Ticks} {f.Length}" : "-")}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return _skills; }
        now += "|" + string.Join('|', Apps.SelectMany(a => a.SpokenNames())); // an app's name can take a trigger
        if (now == _skillFiles) return _skills;
        _skillFiles = now;
        return _skills = SkillLibrary.Load(SkillsFolder, Taken);
    }

    /// <summary>What these words do already, without skills. Null when they aren't a command.</summary>
    private string? Taken(string phrase)
    {
        var commands = _parser.ParseAll(phrase);
        if (commands.Count > 1) return "other commands";
        return commands[0] switch
        {
            { Kind: CommandKind.None or CommandKind.AskClaude } => null,
            // "run my standup" sounds like opening something, but there may be nothing with that name.
            { Kind: CommandKind.Launch, Target: { } app } => _appList.Match(app).Status != MatchStatus.NotFound || WebSites.IsKnown(app) ? $"opening {app}" : null,
            _ => "a built-in command",
        };
    }

    /// <summary>The command for a phrase that starts a skill; built-in commands go first.</summary>
    private VoiceCommand? SkillCommand(string text)
    {
        var said = _parser.WithoutWakeWord(text);
        return Skills().Find(said) is not null && Taken(said) is null ? new VoiceCommand(CommandKind.Skill, "trigger", Text: said) : null;
    }

    private bool IsOff(Skill skill) => _settings.SkillsOff.Contains(skill.Name);

    private async Task<bool> SkillCommandAsync(VoiceCommand command, CommandSource source)
    {
        var skills = Skills();
        if (command.Target == "list")
        {
            var on = skills.Skills.Where(s => !IsOff(s)).ToList();
            Reply(on.Count == 0 ? "I have no skills turned on. Say “make a skill for” and what it should do." :
                $"I have {on.Count} {(on.Count == 1 ? "skill" : "skills")}: {string.Join("; ", on.Select(s => $"{s.SpokenName}, say “{s.Triggers[0].Replace(Skill.Words, "something")}”"))}.");
            return true;
        }
        if (command.Target == "make") return await MakeSkillAsync(command.Text!);

        var (skill, words) = command.Target == "trigger" ? skills.Find(command.Text!) is { } hit ? (hit.Skill, hit.Words) : (null, "") : (skills.Named(command.Text!), "");
        if (skill is null)
        {
            var broken = skills.Problems.FirstOrDefault(p => p.Skill.Replace("-", "") == TextNormalizer.Compact(command.Text));
            Reply(broken is null ? $"I don't have a skill called {command.Text}." : $"I can't use {command.Text}. {broken.Message}");
            return false;
        }
        if (command.Target is "on" or "off") { TurnSkill(skill, command.Target == "on"); Reply($"The {skill.SpokenName} skill is {command.Target}."); return true; }
        return await RunSkillAsync(skill, words, source);
    }

    public void TurnSkill(Skill skill, bool on)
    {
        _settings.SkillsOff.RemoveAll(n => n == skill.Name);
        if (!on) _settings.SkillsOff.Add(skill.Name);
        _settings.Save();
        _ = RefreshSkillsAsync();
    }

    /// <summary>Starts it, after a click when its file is new. False when it didn't get to run.</summary>
    public async Task<bool> RunSkillAsync(Skill skill, string words, CommandSource source, bool planned = false)
    {
        var phrase = planned ? null : _history.Current; // others may come while it runs
        if (IsOff(skill)) { Reply($"The {skill.SpokenName} skill is turned off. Say “turn on the {skill.SpokenName} skill” first."); return false; }
        var trust = new SkillTrust(skill.BuiltIn, skill.Hash, _settings.ApprovedSkills.GetValueOrDefault(skill.Name) == skill.Hash);
        var allowed = ActionPolicy.Decide(new PolicyRequest(PolicyAction.RunSkill, By(source, _stop.Token), Skill: trust));
        if (allowed.Decision == PolicyDecision.Block) { if (!planned) Reply(allowed.Reason); return false; }
        if (skill is { BuiltIn: true, Name: BriefName }) return await ReadBriefAsync(); // put together by code
        if (allowed.Decision != PolicyDecision.Allow)
        {
            if (planned) return false; // nobody is there to look at it
            if (await _questions.ApproveAsync(PolicyAction.RunSkill, $"Let the skill “{skill.SpokenName}” run? {allowed.Reason}\n\n{skill.ForApproval()}") is null) return false;
            ApproveSkill(skill);
        }

        var models = SkillModels(skill, out var missing, planned);
        if (models.Count == 0) { if (!planned) Reply(missing); return false; }
        _skillRun?.Stop.Cancel();
        if (!planned) _claudeCts?.Cancel();
        var quiet = _stop.Token;
        using var stop = new CancellationTokenSource();
        var run = _skillRun = new SkillRun(skill, planned, phrase, stop);
        if (!planned) { _claudeCts = stop; _askingLocal = false; State = MicState.Thinking; }
        Raise(nameof(RunningNow));
        SkillResult result;
        try
        {
            result = await SkillRunner.RunAsync(skill, words, Now, models, (action, ct) => SkillToolAsync(run, action, ct), new SkillLimits(), stop.Token);
        }
        finally
        {
            if (ReferenceEquals(_skillRun, run)) _skillRun = null;
            if (ReferenceEquals(_claudeCts, stop)) _claudeCts = null;
            if (!planned && State == MicState.Thinking) State = Resting;
            Raise(nameof(RunningNow));
        }
        _history.SkillRun(skill.Name, planned, result);
        _ = RefreshSkillsAsync();
        SkillEnded(run, result, quiet);
        return result.Outcome == SkillOutcome.Done;
    }

    private void SkillEnded(SkillRun run, SkillResult result, CancellationToken quiet)
    {
        SkillHandled(run, result);
        if (run.Planned) _ = KeepOutputAsync(run.Skill, result);
        else Reply(result.Text, quiet);
        if (result.Model is not null)
            Show($"{Wording.Capitalize(run.Skill.SpokenName)}, worded by {result.Model}" +
                (run.Used.Count > 0 ? $", with {string.Join(", ", run.Used.Distinct())}." : ".") + (result.Model == "Claude" ? " What it found went to Claude." : " Nothing went to Claude."));
    }

    /// <summary>What a skill found while nobody was there: shown and saved, not spoken.</summary>
    private async Task KeepOutputAsync(Skill skill, SkillResult result)
    {
        Show($"{Wording.Capitalize(skill.SpokenName)}: {result.Text}");
        if (result.Outcome != SkillOutcome.Done) return;
        _speaking.Notify(Wording.Capitalize(skill.SpokenName), "It ran as scheduled. The result is in VoiceDash.");
        var (folder, name) = (_memory.Folder, $"{Today:yyyy-MM-dd} {skill.SpokenName}");
        try { await Task.Run(() => folder.SaveOutput(name, $"# {Wording.Capitalize(skill.SpokenName)}\n\n{WikiTidy.Escape(result.Text)}")); }
        catch (MemoryException ex) { AppPaths.LogError("Saving a result", ex); }
    }

    private void ApproveSkill(Skill skill)
    {
        _settings.ApprovedSkills[skill.Name] = skill.Hash;
        _settings.Save();
    }

    private List<Func<ISkillTalk>> SkillModels(Skill skill, out string missing, bool planned = false)
    {
        var models = new List<Func<ISkillTalk>>();
        bool local = _local.Enabled && Rules.LocalModel, claude = Rules.Claude && ClaudeConfigured;
        // By itself it loads no model, and on battery it only uses one on this PC that's loaded already.
        if (planned && _services.Windows.Battery() is { PluggedIn: false }) claude = false;
        if (local && !_local.Ready && !planned) _local.BeginLoading();
        if (local && _local.Ready && (skill.Model == SkillModel.Local || skill.Model == SkillModel.Auto && (SkillRunner.IsSimple(skill) || !claude))) models.Add(() => { Using("the local model"); return new LocalSkillTalk(_local); });
        if (claude && skill.Model != SkillModel.Local) models.Add(() => { Using("Claude"); return BeginClaude(); });
        missing = skill.Model == SkillModel.Local ? local ? "The local model is still loading. Try again in a moment." : "That skill needs the local model, which is turned off in Settings."
            : local ? "The local model is still loading. Try again in a moment." : "That skill needs Claude or the local model, and neither is set up.";
        return models;
    }

    private void Using(string model) => OnUi(() =>
    {
        if (_skillRun is not { } run) return;
        run.Model = model;
        run.WentToClaude |= model == "Claude";
        Raise(nameof(RunningNow));
    });

    private ISkillTalk BeginClaude(bool longReply = false) => (ViaClaudeCode ? _claudeCode : _claude).Begin(tokens => OnUi(() => _tokens.Add(tokens, unsaved: ViaClaudeCode)), longReply);

    /// <summary>Everything a skill does goes through here: the policy decides, with what the run has read so far.</summary>
    private async Task<SkillToolResult> SkillToolAsync(SkillRun run, ActionTag action, CancellationToken ct)
    {
        var by = new Asker(CommandSource.Skill, Rules, FollowUp: false, run.Planned, run.Untrusted, ct); // no skill starts without the wake word
        if (!run.Skill.Tools.Contains(action.Action) || ActionPolicy.RequestFor(action, by) is not { } request) return new("This skill may not use that.", Ok: false);
        var ruling = Ruling.On(request);
        var decision = ruling.Result;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var result = new SkillToolResult("That didn't work.", Ok: false);
        try
        {
            result = await Do();
            if (result.Untrusted) run.Untrusted = true;
            if (result.Ok) run.Used.Add(action.Action);
            return result;
        }
        catch (InputRefusedException ex) { return result = new(ex.Message, Ok: false); }
        catch (Exception ex) when (ex is not OperationCanceledException) { AppPaths.LogError($"Tool {action.Action}", ex); return result; }
        finally { _history.ToolCall(run.Phrase, CommandSource.Skill, action.Action, decision.Decision, result.Ok, clock.Elapsed); }

        async Task<SkillToolResult> Do()
        {
            if (decision.Decision == PolicyDecision.Block)
            {
                if (run.Planned) Suggest(run.Skill, action);
                return new(decision.Reason, Ok: false);
            }
            TimeSpan waited = default;
            if (decision.Decision == PolicyDecision.AskPhysically && action.Action is not ("offer_skill" or "offer_feature" or "offer_website" or "offer_work" or "offer_note")) // these show a card of their own
            {
                var yes = await _questions.ApproveAsync(request.Action, $"The skill “{run.Skill.SpokenName}” wants to use {action.Action}{(action.Target.Length > 0 ? $" with “{action.Target}”" : "")}. {decision.Reason}", noReply: null).WaitAsync(ct);
                waited = clock.Elapsed;
                if (yes is null) return new("The owner said no.", Ok: false, Waited: waited);
                ruling = Ruling.On(request, yes);
                State = MicState.Thinking;
            }
            if (await FactAsync(run, action, ct) is { } fact)
            {
                if (action.Action != "github_status" || !fact.Text.Contains(GitHubSource.Missing[..20], StringComparison.Ordinal)) run.Asked.Add(action.Action);
                return fact;
            }
            run.Asked.Add(action.Action);
            var outcome = await _abilities.CarryOutAsync(new ToolRequest(action, ModelSpeaks: true, _lastAsked), ruling);
            return new(outcome.Result, !outcome.IsError, Waited: waited);
        }
    }

    /// <summary>The tools only skills have. Null for any other.</summary>
    private async Task<SkillToolResult?> FactAsync(SkillRun run, ActionTag action, CancellationToken ct) => action.Action switch
    {
        "ask_owner" => await AskOwnerAsync(run, action.Target, ct),
        "offer_skill" => await OfferSkillAsync(action.Target, ct),
        "battery" => new(_pc.Battery()), // for the skill to say, not out loud by itself
        "git_activity" => Given(await GitAsync(action.Target, ct)),
        "github_status" => Given(await _gitHub.StatusAsync(_settings.ProjectFolders, action.Target, ct)),
        "calendar_today" => Given(await CalendarAsync(action.Target == "tomorrow" ? 1 : 0, ct)),
        "weather_today" => Given(await WeatherFactAsync(action.Target, ct)),
        "memory_search" => await MemoryFactAsync(action.Target),
        "offer_note" => await OfferNoteAsync(run, action.Target, ct),
        "history_summary" => Given(await HistoryFactAsync(action.Target)),
        _ => null,
    };

    // ---------- facts ----------

    private readonly GitSource _git;
    private readonly GitHubSource _gitHub;
    private readonly CalendarSource _calendar;

    /// <summary>Everything from these was, or could be, written by others.</summary>
    private static SkillToolResult Given<T>(Fact<T> fact) where T : class => new(fact.ToJson(), fact.Status is FactStatus.Found or FactStatus.NothingFound, Untrusted: true);

    private Task<Fact<IReadOnlyList<RepoActivity>>> GitAsync(string about, CancellationToken ct)
    {
        var (since, project) = Period.Read(about, Now);
        return _git.ActivityAsync(_settings.ProjectFolders, project, since, ct);
    }

    private Task<Fact<CalendarDay>> CalendarAsync(int daysOn, CancellationToken ct) =>
        _calendar.DayAsync(KeyStore.Calendar.Load(), DateOnly.FromDateTime(Now.LocalDateTime.Date.AddDays(daysOn)), Now, TimeZoneInfo.Local, ct);

    private async Task<Fact<WeatherFact>> WeatherFactAsync(string when, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_settings.HomeCity)) return Fact<WeatherFact>.Off("No city is set in Settings.");
        try
        {
            return await _services.Weather(_settings.HomeCity, when.Trim().ToLowerInvariant() is "" or "today" ? null : when.Trim().ToLowerInvariant(), ct) is { } report
                ? new(FactStatus.Found, new(report.Replace(WeatherService.Tip, ""))) : Fact<WeatherFact>.NotChecked("The weather service doesn't know the city in Settings.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException && !ct.IsCancellationRequested)
        {
            AppPaths.LogError("Weather", ex);
            return Fact<WeatherFact>.NotChecked("The weather couldn't be checked.");
        }
    }

    private async Task<Fact<HistoryCounts>> HistoryFactAsync(string period)
    {
        var (since, _) = Period.Read(period.Length == 0 ? "today" : period, Now);
        return await _history.CountsAsync(since, period.Length == 0 ? "today" : period) switch
        {
            null => Fact<HistoryCounts>.NotChecked("The history can't be read."),
            { Requests: 0 } none => new(FactStatus.NothingFound, none),
            var some => new(FactStatus.Found, some),
        };
    }

    private async Task<SkillToolResult> AskOwnerAsync(SkillRun run, string question, CancellationToken ct)
    {
        if (run.Planned) return new("Nobody is there to ask.", Ok: false);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var answer = new TaskCompletionSource<string?>();
        State = Resting; // or the time to answer wouldn't begin
        var asked = _questions.Ask(question, said => FollowUp.IsDone(said) || TextNormalizer.Normalize(said).Length == 0 ? null : () => answer.TrySetResult(said.Trim()), givenUp: () => answer.TrySetResult(null));
        try
        {
            var said = await answer.Task.WaitAsync(ct);
            State = MicState.Thinking;
            if (said is null) return new("The owner didn't answer.", Ok: false, Waited: clock.Elapsed);
            run.Answers.Add((question, said));
            return new(said, Waited: clock.Elapsed);
        }
        finally { _questions.Drop(asked); }
    }

    private async Task<SkillToolResult> OfferSkillAsync(string wish, CancellationToken ct)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        bool saved = await DraftSkillAsync(wish, noReply: null, ct);
        State = MicState.Thinking;
        return new(saved ? "The owner saved it." : "It wasn't saved: the owner said no, or it couldn't be made, for example because there is one like it. They were told which.", saved, Waited: clock.Elapsed);
    }

    private async Task<bool> MakeSkillAsync(string wish)
    {
        _claudeCts?.Cancel();
        using var stop = _claudeCts = new CancellationTokenSource();
        State = MicState.Thinking;
        try { return await DraftSkillAsync(wish, "Okay, I won't save it.", stop.Token); }
        catch (OperationCanceledException) { return false; }
        finally
        {
            if (ReferenceEquals(_claudeCts, stop)) _claudeCts = null;
            if (State == MicState.Thinking) State = Resting;
        }
    }

    /// <summary>Has Claude write a skill, shows all of it, and saves it after a click. That click is also its approval.</summary>
    private async Task<bool> DraftSkillAsync(string wish, string? noReply, CancellationToken ct)
    {
        var allowed = ActionPolicy.Decide(new PolicyRequest(PolicyAction.MakeSkill, By(CommandSource.Voice, _stop.Token)));
        if (allowed.Decision == PolicyDecision.Block) { Reply(allowed.Reason); return false; }
        if (Privacy.Filter.Clean(wish).Found) { Reply(Privacy.SecretInQuestion); return false; }
        if (!Rules.Claude || !ClaudeConfigured) { Reply("I need Claude to write a skill, and it isn't set up."); return false; }
        (Skill Skill, byte[] File) draft;
        try
        {
            using var claude = BeginClaude();
            var lines = new List<SkillLine> { new(false, "The owner's wish: " + System.Text.Json.JsonSerializer.Serialize(wish)) };
            for (int attempt = 0; ; attempt++)
            {
                var reply = await claude.NextAsync(SkillDraft.SystemPrompt(), lines, [], ct);
                ct.ThrowIfCancellationRequested();
                lines.Add(new(true, reply));
                try
                {
                    draft = SkillDraft.Read(reply);
                    if (Skills().Skills.Any(s => s.Name == draft.Skill.Name) || Directory.Exists(Path.Combine(SkillsFolder, draft.Skill.Name))) throw new SkillException($"There is already a skill called {draft.Skill.SpokenName}.");
                    if (draft.Skill.Triggers.FirstOrDefault(t => Taken(t.Replace(Skill.Words, "something")) is not null || Skills().Find(t.Replace(Skill.Words, "something")) is not null) is { } used)
                        throw new SkillException($"“{used}” already means something else.");
                    break;
                }
                catch (SkillException ex) when (attempt == 0) { lines.Add(new(false, ex.Message + " Try once more.")); }
            }
        }
        catch (SkillException ex) { Reply(ex.Message); return false; }
        catch (ClaudeCodeException ex) { Reply(ex.Message); return false; }
        catch (Exception ex) when (ex is not OperationCanceledException) { AppPaths.LogError("Writing a skill", ex); Reply("I couldn't write that skill."); return false; }

        if (await _questions.ApproveAsync(PolicyAction.MakeSkill, $"Save this new skill, “{draft.Skill.SpokenName}”?\n\n{draft.Skill.ForApproval()}", noReply).WaitAsync(ct) is null) return false;
        try { SkillLibrary.Save(SkillsFolder, draft.Skill, draft.File); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SkillException)
        {
            AppPaths.LogError("Saving a skill", ex);
            Reply(ex is SkillException ? ex.Message : "I couldn't save it.");
            return false;
        }
        ApproveSkill(draft.Skill);
        _ = RefreshSkillsAsync();
        Reply($"Saved. Say “{draft.Skill.Triggers[0].Replace(Skill.Words, "something")}” to run it.");
        return true;
    }

    /// <summary>A skill that ran by itself wanted more than it may: that's for the owner to do.</summary>
    private void Suggest(Skill skill, ActionTag action) =>
        Show($"The skill “{skill.SpokenName}” wanted to use {action.Action}{(action.Target.Length > 0 ? $" with “{action.Target}”" : "")}. It may not when it runs by itself, so that's up to you.");

    /// <summary>Stops the skill under way. False when there is none.</summary>
    private bool StopSkill()
    {
        if (_skillRun is not { Planned: false } run) return false;
        _questions.CancelClick("Stopped");
        run.Stop.Cancel();
        return true;
    }

    /// <summary>For the Skills page.</summary>
    public async Task RefreshSkillsAsync()
    {
        var last = await _history.LastRunsAsync();
        var skills = Skills();
        SkillRows.Clear();
        foreach (var skill in skills.Skills)
        {
            bool approved = skill.BuiltIn || _settings.ApprovedSkills.GetValueOrDefault(skill.Name) == skill.Hash;
            var ran = last.TryGetValue(skill.Name, out var l) ? $"Last run {l.At.ToLocalTime():ddd d MMM, h:mm tt}: {l.Outcome switch { "Done" => "done", "Stopped" => "stopped", "TooLong" => "took too long", _ => "didn't work" }}" : "Hasn't run yet";
            SkillRows.Add(new SkillRow(skill, !IsOff(skill), approved ? "" : "New or changed: it shows what it may do and asks for a click first.", ran, on => TurnSkill(skill, on)));
        }
        SkillProblems.Clear();
        foreach (var problem in skills.Problems) SkillProblems.Add(problem);
        Raise(nameof(SkillRows));
    }
}
