using System.Globalization;
using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App;

// What runs by itself: the morning brief and scheduled skills. Nobody asked for it just then, so it only looks things up and shows them.
public sealed partial class CommandCenter
{
    private const string BriefName = "morning-brief";
    private static readonly TimeSpan Stale = TimeSpan.FromMinutes(30);

    private readonly Schedules _schedules;
    private readonly Queue<string> _planned = new(); // due, and waiting until nothing else goes on
    /// <summary>Known from the database, and set as the settings want.</summary>
    internal bool SchedulesSet => _schedulesLoaded && _nextLook != default;
    private bool _schedulesLoaded, _preparing, _runningPlanned;
    private DateTimeOffset _nextLook;
    private Brief? _brief;
    private DateOnly? _briefWaiting; // the day of a brief that's ready and hasn't been offered yet
    private int _briefTries;
    private bool _readingBrief;

    /// <summary>Today's brief, or null.</summary>
    public Brief? TodaysBrief => _brief is { } b && b.Day == Today ? b : null;
    private DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(Now, _services.Clock.LocalTimeZone).DateTime);
    private SkillSchedule BriefSchedule => SkillSchedule.Parse(_settings.BriefSchedule) ?? SkillSchedule.Parse("daily 07:00")!;

    // ---------- the clock ----------

    /// <summary>Called every second, also right after the PC wakes. Nothing here wakes it.</summary>
    private void ScheduleTick()
    {
        if (!_schedulesLoaded) return;
        if (Now >= _nextLook || Now < _nextLook - TimeSpan.FromMinutes(5)) // or the clock was set back
        {
            _nextLook = Now + TimeSpan.FromSeconds(20);
            TimeZoneInfo.ClearCachedData(); // the PC may have been taken somewhere else
            SetSchedules();
            foreach (var name in _schedules.TakeDue(Now, _services.Clock.LocalTimeZone, n => n == BriefName)) _planned.Enqueue(name);
        }
        if (_planned.Count > 0 && Idle && !_runningPlanned) _ = RunPlannedAsync(_planned.Dequeue());
        if (_briefWaiting is not null) OfferBrief();
    }

    /// <summary>Nothing is being said, asked, answered or carried out.</summary>
    private bool Idle => _skillRun is null && _claudeCts is null && _question is null && _gate.Pending is null && !Desktop.Gate.Pending && !InWindow && !_pushToTalk && !FollowUpOpen
        && !_speaker.IsSpeaking && _listener?.InSpeech != true && State is not (MicState.Thinking or MicState.Heard or MicState.Speaking);

    private void SetSchedules()
    {
        var wanted = new List<(string, SkillSchedule)>();
        if (_settings.BriefOn && !_settings.SkillsOff.Contains(BriefName)) wanted.Add((BriefName, BriefSchedule));
        foreach (var skill in Skills().Skills)
            if (skill is { Schedule: { } when } && !IsOff(skill)) wanted.Add((skill.Name, when));
        _schedules.Set(wanted, Now, _services.Clock.LocalTimeZone);
    }

    private async Task RunPlannedAsync(string name)
    {
        _runningPlanned = true;
        try
        {
            if (name == BriefName) { await PrepareBriefAsync(); _briefWaiting = Today; _briefTries = 0; return; }
            if (Skills().Skills.FirstOrDefault(s => s.Name == name) is not { } skill) return;
            if (!skill.BuiltIn && _settings.ApprovedSkills.GetValueOrDefault(skill.Name) != skill.Hash)
                Log.Add(new LogEntry(Who.VoiceDash, $"The skill “{skill.SpokenName}” was due, but it's new or has changed. Run it once to see what it may do.", spoken: false));
            else if (!await RunSkillAsync(skill, "", CommandSource.Skill, planned: true) && SkillModels(skill, out var missing, planned: true).Count == 0)
                Log.Add(new LogEntry(Who.VoiceDash, $"The skill “{skill.SpokenName}” was due, but couldn't run: {(_services.Windows.Battery() is { PluggedIn: false } ? "on battery I only use the local model, when it's loaded already." : missing)}", spoken: false));
        }
        catch (Exception ex) { AppPaths.LogError($"Scheduled {name}", ex); }
        finally { _runningPlanned = false; }
    }

    // ---------- the brief ----------

    /// <summary>Looks everything up, at the same time. Each source is asked only when it's allowed.</summary>
    private async Task<Brief> PrepareBriefAsync()
    {
        _preparing = true;
        Raise(nameof(RunningNow));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            async Task<Fact<T>> From<T>(PolicyAction source, Func<Task<Fact<T>>> ask) where T : class
            {
                if (ActionPolicy.Decide(new PolicyRequest(source, ByItself)) is { Decision: not PolicyDecision.Allow } no) return Fact<T>.Off(no.Reason);
                try { return await ask(); }
                catch (Exception ex) { if (ex is not OperationCanceledException) AppPaths.LogError($"Brief: {source}", ex); return new(FactStatus.CouldNotCheck, null); }
            }
            var calendar = From(PolicyAction.ReadCalendar, () => CalendarAsync(0, limit.Token));
            var weather = From(PolicyAction.ReadWeather, () => WeatherFactAsync("", limit.Token));
            var news = From(PolicyAction.ReadNews, () => NewsAsync(limit.Token));
            var hub = From(PolicyAction.ReadGitHub, () => _settings.ProjectFolders.Count == 0 ? Task.FromResult(Fact<GitHubStatus>.Off("No project folders are chosen in Settings.")) : _gitHub.StatusAsync(_settings.ProjectFolders, "", limit.Token));
            var git = From(PolicyAction.ReadGit, () => GitAsync("last working day", limit.Token));
            var folder = _memory.Folder;
            var notes = MayRead(PolicyAction.ReadMemory, ByItself) ? await Task.Run(() => Brief.FromMemory(folder.Notes().Where(n => !Privacy.Filter.Clean(n.Text).Found), Today)) : [];
            var due = _alarms.Of(AlarmKind.Reminder).Where(a => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(a.Due, _services.Clock.LocalTimeZone).DateTime) == Today)
                .Select(a => $"{a.Text}, at {TimeZoneInfo.ConvertTime(a.Due, _services.Clock.LocalTimeZone).ToString("h:mm tt", CultureInfo.InvariantCulture)}");
            var brief = Brief.Build(new(Today, Now, await calendar, await weather, await hub, await git, [.. due, .. notes], await news));
            _brief = brief;
            try { await Task.Run(() => folder.SaveOutput($"{brief.Day:yyyy-MM-dd} morning brief", brief.Markdown)); }
            catch (MemoryException ex) { AppPaths.LogError("Saving the brief", ex); }
            _history.SkillRun(BriefName, planned: _runningPlanned, new SkillResult(SkillOutcome.Done, "", null, 0, clock.Elapsed));
            Raise(nameof(TodaysBrief));
            BriefHandled(brief);
            _ = RefreshSkillsAsync();
            return brief;
        }
        finally { _preparing = false; Raise(nameof(RunningNow)); }
    }

    private async Task<Fact<IReadOnlyList<Headline>>> NewsAsync(CancellationToken ct)
    {
        if (!_settings.BriefNews) return Fact<IReadOnlyList<Headline>>.Off("The news is turned off in Settings.");
        try { return NewsFeed.Read(await _services.News(ct)); }
        catch (Exception ex)
        {
            AppPaths.LogError("News", ex);
            return Fact<IReadOnlyList<Headline>>.NotChecked("The news from CBC couldn't be reached.");
        }
    }

    /// <summary>Offers a brief that's ready once somebody is there and nothing is going on. What's in it isn't said unasked.</summary>
    private void OfferBrief()
    {
        var windows = _services.Windows;
        if (_briefWaiting != Today) { _briefWaiting = null; return; } // its day is over
        if (_preparing || !Idle || windows.Locked || windows.DoNotDisturb || windows.MicUsedByOtherApp) return;
        // Made hours ago, or before the network was back after sleep.
        bool retry = TodaysBrief is { NotChecked.Count: > 0 } b && _briefTries < 3 && Now - b.At > TimeSpan.FromSeconds(30);
        if (retry || TodaysBrief is null || Now - TodaysBrief.At > Stale) { _briefTries++; _ = PrepareBriefAsync(); return; }
        if (TodaysBrief.NotChecked.Count > 0 && _briefTries < 3) return; // the next try is about to come
        _briefWaiting = null;
        const string ready = "Your morning brief is ready.";
        NotificationRequested?.Invoke("Morning brief", ready + " It's on the dashboard.");
        _answering = false;
        Ask(ready + " Shall I read it?", said => TextNormalizer.Normalize(said) is "skip" or "skip it" or "not now" or "later" ? () => Reply("Okay.") : _parser.Parse(said).Kind switch
        {
            CommandKind.Confirm => () => Unwaited(ReadBriefAsync()),
            CommandKind.Deny => () => Reply("Okay."),
            _ => null,
        }, buttons: true);
    }

    /// <summary>Reads today's brief, made just now if need be.</summary>
    private async Task<bool> ReadBriefAsync()
    {
        _briefWaiting = null;
        if (TodaysBrief is not { } brief || Now - brief.At > Stale || brief.NotChecked.Count > 0 && Now - brief.At > TimeSpan.FromMinutes(1))
        {
            State = MicState.Thinking;
            try { brief = await UnlessStopped(PrepareBriefAsync()); }
            finally { if (State == MicState.Thinking) State = _muted ? MicState.Muted : _listener is null ? MicState.Unavailable : MicState.Listening; }
        }
        _readingBrief = true;
        Reply(brief.Spoken);
        return true;
    }

    /// <summary>"Skip" while the brief is being read or offered. Otherwise it means the next song.</summary>
    private bool SkipBrief(string text)
    {
        if (TextNormalizer.Normalize(_parser.WithoutWakeWord(text)) is not ("skip" or "skip it" or "skip the brief" or "skip my brief") || !_readingBrief || !_speaker.IsSpeaking) return false;
        _readingBrief = false;
        _speaker.StopAll();
        return true;
    }

    private async Task<bool> BriefCommandAsync(VoiceCommand command, string text)
    {
        switch (command.Target)
        {
            case "more":
                if (TodaysBrief?.More(command.Text!) is { } more) Reply(more);
                else Execute(new VoiceCommand(CommandKind.AskClaude, Text: _parser.WithoutWakeWord(text)), text);
                return true;
            case "off":
                _settings.BriefOn = false;
                _settings.Save();
                SetSchedules();
                _briefWaiting = null;
                Raise(nameof(NextUp));
                Reply("The morning brief is off. You can still say “give me my brief”.");
                return true;
            case "on":
                if (command.Text is { } at)
                {
                    if (SpokenTime.Moment(at, Now, _services.Clock.LocalTimeZone) is not { } when) { Reply("I didn't get the time. Say, for example, “turn on the morning brief at 7:30 AM”."); return false; }
                    var local = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(when.At, _services.Clock.LocalTimeZone).DateTime);
                    _settings.BriefSchedule = new SkillSchedule(BriefSchedule.Days, local).ToString();
                }
                _settings.BriefOn = true;
                _settings.SkillsOff.Remove(BriefName);
                _settings.Save();
                if (_schedulesLoaded) SetSchedules();
                Raise(nameof(NextUp));
                Reply($"Okay, I'll have your brief ready {Schedules.Say(BriefSchedule)}.");
                await RefreshSkillsAsync();
                return true;
            default:
                if (_schedulesLoaded) SetSchedules();
                var all = _schedules.All;
                Reply(all.Count == 0 ? "Nothing is scheduled. Say “turn on the morning brief”, if you'd like one." :
                    string.Join(" ", all.Select(s => $"{Capitalize(s.Name.Replace('-', ' '))}: {Schedules.Say(s.When)}, next {SpokenTime.Say(Schedules.Next(s.When, Now, _services.Clock.LocalTimeZone), Now, _services.Clock.LocalTimeZone)}.")));
                return true;
        }
    }

    /// <summary>For the dashboard: when the brief comes next.</summary>
    public string NextUp => !_settings.BriefOn ? "Off. Say “turn on the morning brief”." : $"Next {SpokenTime.Say(Schedules.Next(BriefSchedule, Now, _services.Clock.LocalTimeZone), Now, _services.Clock.LocalTimeZone)}.";
}
