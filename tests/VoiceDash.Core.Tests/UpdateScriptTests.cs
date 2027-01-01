using System.Diagnostics;
using VoiceDash.Core;

namespace VoiceDash.Core.Tests;

/// <summary>Runs the real script against stand-ins for dotnet and VoiceDash, in a temporary folder.</summary>
public sealed class UpdateScriptTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("voicedash update ").FullName; // a space, as in many user names
    private string Source => Path.Combine(_root, "source");
    private string Output => Path.Combine(_root, "output");
    private string Backup => Path.Combine(_root, "backup");
    private string Marker => Path.Combine(_root, "restarted.txt");
    private string Calls => Path.Combine(_root, "calls.txt");

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void A_good_update_replaces_the_app_and_keeps_a_backup()
    {
        Assert.Equal(0, Run(testExit: 0, buildExit: 0));
        Assert.Equal("new", Read(Output));
        Assert.Equal("old", Read(Backup));
        AssertRestarted();
        Assert.Collection(File.ReadAllLines(Calls),
            first => Assert.StartsWith("test tests\\VoiceDash.Core.Tests", first),
            second => Assert.StartsWith("build src\\VoiceDash.App", second),
            third => Assert.StartsWith("test tests\\VoiceDash.App.Tests", third)); // after the backup: building these replaces the app
    }

    [Fact]
    public void Failing_tests_leave_the_app_alone_and_restart_it()
    {
        Assert.Equal(1, Run(testExit: 1, buildExit: 0));
        Assert.Equal("old", Read(Output));
        Assert.False(Directory.Exists(Backup));
        Assert.Single(File.ReadAllLines(Calls)); // never built
        AssertRestarted();
    }

    [Fact]
    public void A_failed_build_puts_the_old_app_back_and_restarts_it()
    {
        Assert.Equal(1, Run(testExit: 0, buildExit: 1));
        Assert.Equal("old", Read(Output));
        Assert.False(File.Exists(Path.Combine(Output, "half-built.txt")));
        AssertRestarted();
    }

    [Fact]
    public void An_app_that_fails_its_own_tests_is_not_kept()
    {
        Assert.Equal(1, Run(testExit: 0, buildExit: 0, appTestExit: 1));
        Assert.Equal("old", Read(Output));
        Assert.False(File.Exists(Path.Combine(Output, "half-built.txt")));
        Assert.Contains("The app's tests failed, so the previous version was put back.", _said);
        AssertRestarted();
    }

    [Fact]
    public void Lines_end_the_way_cmd_needs()
    {
        var script = UpdateScript.Create(@"C:\100% mine\", @"C:\out\", @"C:\backup", @"C:\out\VoiceDash.exe", 1);
        Assert.DoesNotContain("\n", script.Replace("\r\n", ""));
        Assert.Contains("cd /d \"C:\\100%% mine\"", script);
        Assert.Contains("robocopy \"C:\\out\" \"C:\\backup\"", script);
    }

    private static string Read(string folder) => File.ReadAllText(Path.Combine(folder, "app.txt")).Trim();

    private void AssertRestarted()
    {
        // "start" doesn't wait, so the stand-in may need a moment.
        for (int i = 0; i < 100 && !File.Exists(Marker); i++) Thread.Sleep(50);
        Assert.True(File.Exists(Marker), "VoiceDash wasn't started again.");
    }

    private string _said = "";

    private int Run(int testExit, int buildExit, int appTestExit = 0)
    {
        foreach (var dir in new[] { Source, Output, Path.Combine(_root, "tools") }) Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(Output, "app.txt"), "old");
        File.WriteAllText(Path.Combine(_root, "tools", "dotnet.cmd"),
            $"@echo off\r\necho %*>>\"{Calls}\"\r\nif \"%2\"==\"tests\\VoiceDash.App.Tests\" exit /b {appTestExit}\r\nif \"%1\"==\"test\" exit /b {testExit}\r\n" +
            $"echo new>\"{Output}\\app.txt\"\r\necho x>\"{Output}\\half-built.txt\"\r\nexit /b {buildExit}\r\n");
        var exe = Path.Combine(_root, "app.cmd");
        File.WriteAllText(exe, $"@echo x>\"{Marker}\" & exit\r\n"); // on one line: the folder may be gone before a second one is read
        var script = Path.Combine(_root, "update.cmd");
        File.WriteAllText(script, UpdateScript.Create(Source, Output + "\\", Backup, exe, pid: int.MaxValue)
            .Replace("start \"\" ", "start \"\" /b ", StringComparison.Ordinal)); // VoiceDash has no console, but the stand-in would open a window on the owner's screen

        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var psi = new ProcessStartInfo(Path.Combine(system, "cmd.exe"))
        {
            ArgumentList = { "/c", script },
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardInput = true, // closed below, so "pause" doesn't wait
        };
        psi.Environment["PATH"] = Path.Combine(_root, "tools") + ";" + system;
        using var process = Process.Start(psi)!;
        process.StandardInput.Close();
        // With a thread of its own: while many tests run, every shared one can be busy for seconds.
        var output = process.StandardOutput;
        var reader = new Thread(() => _said = output.ReadToEnd()) { IsBackground = true };
        reader.Start();
        if (!process.WaitForExit(30_000)) { process.Kill(entireProcessTree: true); Assert.Fail("The update script didn't finish."); }
        // The stand-in for VoiceDash has the output too, so this waits for that as well.
        Assert.True(reader.Join(30_000), "The stand-in for VoiceDash didn't finish.");
        return process.ExitCode;
    }
}
