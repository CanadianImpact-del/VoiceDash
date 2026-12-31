using VoiceDash.App.Services;
using VoiceDash.Core;

namespace VoiceDash.App.Features;

/// <summary>What runs by itself at its time: the morning brief and skills with a schedule. Nobody asked for it just then, so it only looks things up and shows them.</summary>
/// <param name="idle">Nothing is being said, asked, answered or carried out.</param>
internal sealed class Planner(Schedules schedules, SkillList skills, SkillStarter starter, Models models, MorningBrief brief, BriefReader reader, IAnswering answering, Speaking speaking, AppSettings settings,
    TimeProvider clock, Func<bool> idle) : IFeature
{
    private readonly Queue<string> _due = new(); // waits until nothing else goes on
    private bool _loaded, _running;
    private DateTimeOffset _nextLook;

    private DateTimeOffset Now => clock.GetLocalNow();
    private TimeZoneInfo Zone => clock.LocalTimeZone;

    /// <summary>What's planned is known from the database, and set as the settings want.</summary>
    public bool Ready => _loaded && _nextLook != default;

    public async Task LoadAsync()
    {
        await schedules.LoadAsync();
        _loaded = true;
    }

    /// <summary>Called every second, also right after the PC wakes. Nothing here wakes it.</summary>
    public void Tick()
    {
        if (!_loaded) return;
        if (Now >= _nextLook || Now < _nextLook - TimeSpan.FromMinutes(5)) // or the clock was set back
        {
            _nextLook = Now + TimeSpan.FromSeconds(20);
            TimeZoneInfo.ClearCachedData(); // the PC may have been taken somewhere else
            SetSchedules();
            foreach (var name in schedules.TakeDue(Now, Zone, n => n == MorningBrief.Name)) _due.Enqueue(name);
        }
        if (_due.Count > 0 && idle() && !_running) _ = RunAsync(_due.Dequeue());
        reader.Tick();
    }

    private void SetSchedules()
    {
        if (!_loaded) return;
        var wanted = new List<(string, SkillSchedule)>();
        if (settings.BriefOn && !settings.SkillsOff.Contains(MorningBrief.Name)) wanted.Add((MorningBrief.Name, brief.Schedule));
        foreach (var skill in skills.Read().Skills)
            if (skill is { Schedule: { } when } && !skills.IsOff(skill)) wanted.Add((skill.Name, when));
        schedules.Set(wanted, Now, Zone);
    }

    private async Task RunAsync(string name)
    {
        _running = true;
        try
        {
            if (name == MorningBrief.Name) { await brief.PrepareAsync(planned: true); reader.OfferSoon(); return; }
            if (skills.Read().Skills.FirstOrDefault(s => s.Name == name) is not { } skill) return;
            if (!skill.BuiltIn && !skills.Approved(skill))
                speaking.Show($"The skill “{skill.SpokenName}” was due, but it's new or has changed. Run it once to see what it may do.");
            else if (!await starter.RunAsync(skill, "", CommandSource.Skill, planned: true) && models.For(skill, planned: true, out var missing).Count == 0)
                speaking.Show($"The skill “{skill.SpokenName}” was due, but couldn't run: {missing}");
        }
        catch (Exception ex) { AppPaths.LogError($"Scheduled {name}", ex); }
        finally { _running = false; }
    }

    // ---------- what the owner says about the brief ----------

    public IReadOnlyList<Ability> Abilities => [new(CommandKind.Brief, (c, phrase, _) => SaidAsync(c, phrase.Text))];

    private async Task<bool> SaidAsync(VoiceCommand command, string text)
    {
        switch (command.Target)
        {
            case "more":
                if (brief.Today?.More(command.Text!) is { } more) speaking.Reply(more);
                else answering.Ask(text);
                return true;
            case "off":
                brief.Turn(on: false);
                SetSchedules();
                reader.DontOffer();
                speaking.Reply("The morning brief is off. You can still say “give me my brief”.");
                return true;
            case "on":
                SkillSchedule? schedule = null;
                if (command.Text is { } at)
                {
                    if (SpokenTime.Moment(at, Now, Zone) is not { } when) { speaking.Reply("I didn't get the time. Say, for example, “turn on the morning brief at 7:30 AM”."); return false; }
                    schedule = new SkillSchedule(brief.Schedule.Days, TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(when.At, Zone).DateTime));
                }
                brief.Turn(on: true, schedule);
                SetSchedules();
                speaking.Reply($"Okay, I'll have your brief ready {Schedules.Say(brief.Schedule)}.");
                await skills.RefreshAsync();
                return true;
            default:
                SetSchedules();
                var all = schedules.All;
                speaking.Reply(all.Count == 0 ? "Nothing is scheduled. Say “turn on the morning brief”, if you'd like one." :
                    string.Join(" ", all.Select(s => $"{Wording.Capitalize(s.Name.Replace('-', ' '))}: {Schedules.Say(s.When)}, next {SpokenTime.Say(Schedules.Next(s.When, Now, Zone), Now, Zone)}.")));
                return true;
        }
    }
}
