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
}
