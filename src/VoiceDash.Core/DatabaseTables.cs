namespace VoiceDash.Core;

/// <summary>The tables of all who keep something in the database, in the order they came. Each entry moves it one version on, so only ever add to the end.</summary>
public static class DatabaseTables
{
    public static IReadOnlyList<string> All { get; } = [History.Tables1, Alarms.Tables2, History.Tables3, Memory.Tables4, Conversations.Tables5, Schedules.Tables6];
}
