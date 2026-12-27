using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

public class AutoStartManagerTests
{
    private sealed class FakeRunKey : IRunKey
    {
        public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
        public int Deletes { get; private set; }
        public string? GetValue(string name) => Values.TryGetValue(name, out var v) ? v : null;
        public void SetValue(string name, string value) => Values[name] = value;
        public void DeleteValue(string name) { Deletes++; Values.Remove(name); }
    }

    private const string Exe = @"C:\Program Files\VoiceDash\VoiceDash.exe";

    [Fact]
    public void Off_by_default()
    {
        Assert.Equal(AutoStartState.Off, new AutoStartManager(new FakeRunKey(), Exe).State);
    }

    [Fact]
    public void Enable_writes_a_quoted_path_with_minimized_flag()
    {
        var key = new FakeRunKey();
        var mgr = new AutoStartManager(key, Exe);
        mgr.Enable();

        Assert.Equal("\"C:\\Program Files\\VoiceDash\\VoiceDash.exe\" --minimized", key.Values[AutoStartManager.ValueName]);
        Assert.Equal(AutoStartState.On, mgr.State);
    }

    [Fact]
    public void Already_quoted_path_is_not_double_quoted()
    {
        var mgr = new AutoStartManager(new FakeRunKey(), "\"" + Exe + "\"");
        Assert.StartsWith("\"C:\\", mgr.Command);
        Assert.DoesNotContain("\"\"", mgr.Command);
    }

    [Fact]
    public void Enable_twice_keeps_one_entry()
    {
        var key = new FakeRunKey();
        var mgr = new AutoStartManager(key, Exe);
        mgr.Enable();
        mgr.Enable();
        Assert.Single(key.Values);
    }

    [Fact]
    public void Disable_when_already_off_does_not_touch_the_registry()
    {
        var key = new FakeRunKey();
        new AutoStartManager(key, Exe).Disable();
        Assert.Equal(0, key.Deletes);
    }

    [Fact]
    public void Disable_removes_the_entry()
    {
        var key = new FakeRunKey();
        var mgr = new AutoStartManager(key, Exe);
        mgr.Enable();
        mgr.Disable();
        Assert.Equal(AutoStartState.Off, mgr.State);
    }

    [Fact]
    public void Uninstalling_one_copy_leaves_another_copys_entry()
    {
        var key = new FakeRunKey();
        new AutoStartManager(key, @"D:\Other\VoiceDash.exe").Enable();
        new AutoStartManager(key, Exe).DisableIfThisCopy();
        Assert.Single(key.Values);
        new AutoStartManager(key, @"D:\Other\VoiceDash.exe").DisableIfThisCopy();
        Assert.Empty(key.Values);
    }

    [Fact]
    public void Moved_app_needs_repair_and_repair_fixes_it()
    {
        var key = new FakeRunKey();
        key.SetValue(AutoStartManager.ValueName, "\"D:\\Old\\VoiceDash.exe\" --minimized");
        var mgr = new AutoStartManager(key, Exe);

        Assert.Equal(AutoStartState.NeedsRepair, mgr.State);
        Assert.True(mgr.RepairIfNeeded());
        Assert.Equal(AutoStartState.On, mgr.State);
    }

    [Fact]
    public void Repair_does_not_turn_auto_start_on()
    {
        var key = new FakeRunKey();
        var mgr = new AutoStartManager(key, Exe);
        Assert.False(mgr.RepairIfNeeded());
        Assert.Equal(AutoStartState.Off, mgr.State);
    }

    [Fact]
    public void Path_case_differences_still_count_as_on()
    {
        var key = new FakeRunKey();
        key.SetValue(AutoStartManager.ValueName, "\"c:\\program files\\voicedash\\voicedash.exe\" --minimized ");
        Assert.Equal(AutoStartState.On, new AutoStartManager(key, Exe).State);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Blank_exe_path_is_rejected(string path) =>
        Assert.Throws<ArgumentException>(() => new AutoStartManager(new FakeRunKey(), path));
}
