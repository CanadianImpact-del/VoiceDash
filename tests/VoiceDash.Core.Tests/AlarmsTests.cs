using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public sealed class AlarmsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("vd-alarms").FullName;
    private readonly MemoryKey _key = new();
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 14, 30, 0, TimeSpan.FromHours(-5));

    public void Dispose() => TempFiles.DeleteFolder(_folder);
    private Database Open() => new(Path.Combine(_folder, "a.db"), _key, DatabaseTables.All, _ => { });

    [Fact]
    public async Task Survive_a_restart_and_are_taken_once()
    {
        using (var db = Open())
        {
            var alarms = new Alarms(db);
            await alarms.LoadAsync();
            alarms.Add(AlarmKind.Timer, "pasta", Now.AddMinutes(10), Now);
            alarms.Add(AlarmKind.Reminder, "call Sam", Now.AddHours(2), Now);
            await db.FlushAsync();
        }
        using (var db = Open())
        {
            var alarms = new Alarms(db);
            await alarms.LoadAsync();
            Assert.Equal(["pasta", "call Sam"], alarms.All.Select(a => a.Text));
            Assert.Equal(Now.AddMinutes(10), alarms.All[0].Due);
            Assert.Empty(alarms.TakeDue(Now));
            Assert.Equal("pasta", Assert.Single(alarms.TakeDue(Now.AddHours(1))).Text);
            Assert.Empty(alarms.TakeDue(Now.AddHours(1)));
            await db.FlushAsync();
        }
        using (var db = Open())
        {
            var alarms = new Alarms(db);
            await alarms.LoadAsync();
            Assert.Equal("call Sam", Assert.Single(alarms.All).Text);
        }
    }

    [Fact]
    public void Found_by_name_length_and_words()
    {
        using var db = Open();
        var alarms = new Alarms(db);
        alarms.Add(AlarmKind.Timer, "pasta", Now.AddMinutes(12), Now);
        alarms.Add(AlarmKind.Timer, "", Now.AddMinutes(10), Now);
        alarms.Add(AlarmKind.Reminder, "call Sam", Now.AddHours(1), Now);
        Assert.Equal("pasta", Assert.Single(alarms.Find(AlarmKind.Timer, "Pasta")).Text);
        Assert.Equal("10 minute timer", Assert.Single(alarms.Find(AlarmKind.Timer, "10 minute")).TimerName);
        Assert.Equal("call Sam", Assert.Single(alarms.Find(AlarmKind.Reminder, "sam")).Text);
        Assert.Empty(alarms.Find(AlarmKind.Reminder, "pasta"));
        Assert.Equal(2, alarms.Find(AlarmKind.Timer, null).Count);
    }

    [Fact]
    public async Task An_early_one_belongs_to_its_reminder()
    {
        using (var db = Open())
        {
            var alarms = new Alarms(db);
            foreach (var text in new[] { "dentist", "call Sam" }) alarms.AddEarly(alarms.Add(AlarmKind.Reminder, text, Now.AddDays(7), Now.AddTicks(7))!, Now.AddDays(6));
            await db.FlushAsync();
        }
        using (var db = Open())
        {
            var alarms = new Alarms(db);
            await alarms.LoadAsync();
            Assert.Equal(4, alarms.All.Count);
            var main = Assert.Single(alarms.Find(AlarmKind.Reminder, "dentist"));
            Assert.Equal((Now.AddDays(7), Now.AddDays(6)), (main.Due, alarms.EarlyOf(main)?.Due));
            alarms.Remove([main]);
            Assert.Equal(["call Sam", "call Sam"], alarms.All.Select(a => a.Text));

            var early = Assert.Single(alarms.TakeDue(Now.AddDays(6)));
            Assert.Equal(Now.AddDays(7), alarms.MainOf(early)?.Due); // that one still comes
            Assert.Null(alarms.MainOf(Assert.Single(alarms.TakeDue(Now.AddDays(7)))));
        }
    }

    [Fact]
    public void Both_overdue_is_one()
    {
        using var db = Open();
        var alarms = new Alarms(db);
        alarms.AddEarly(alarms.Add(AlarmKind.Reminder, "dentist", Now.AddDays(7), Now)!, Now.AddDays(6));
        Assert.Equal(Now.AddDays(7), Assert.Single(alarms.TakeDue(Now.AddDays(8))).Due);
        Assert.Empty(alarms.All);
    }

    [Fact]
    public void There_is_a_limit()
    {
        using var db = Open();
        var alarms = new Alarms(db);
        for (int i = 0; i < Alarms.Most; i++) Assert.NotNull(alarms.Add(AlarmKind.Timer, "", Now, Now));
        Assert.Null(alarms.Add(AlarmKind.Timer, "", Now, Now));
        Assert.Equal(Alarms.Most, alarms.All.Select(a => a.Id).Distinct().Count());
    }
}
