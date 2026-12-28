namespace VoiceDash.Core;

/// <summary>
/// The batch file that updates VoiceDash after it quits: test, back up the current version, build, test the app itself, and
/// put the backup back if either fails. Whatever happens, it starts VoiceDash again at the end.
/// </summary>
public static class UpdateScript
{
    /// <param name="source">The folder with VoiceDash.sln.</param>
    /// <param name="output">The folder the running copy was built to, which the build overwrites.</param>
    /// <param name="backup">Where the copy of the current version goes. Replaced on every update.</param>
    /// <param name="exe">The program to start at the end.</param>
    /// <param name="pid">The running copy, which has to quit first.</param>
    public static string Create(string source, string output, string backup, string exe, int pid)
    {
        // Only the test project without the app is built first: building the app's tests overwrites the current version, so they wait for the backup.
        // robocopy's exit codes below 8 all mean success. "start" comes before "pause", so VoiceDash is back even if nobody is at the keyboard.
        var script = $"""
            @echo off
            setlocal
            chcp 65001 >nul
            title Updating VoiceDash
            echo Waiting for VoiceDash to close...
            :wait
            tasklist /FI "PID eq {pid}" 2>nul | find "{pid}" >nul && (timeout /t 1 /nobreak >nul & goto wait)
            cd /d {Quote(source)}
            if errorlevel 1 (set "problem=The source folder is missing, so nothing was changed." & goto failed)

            echo Testing the new version...
            call dotnet test tests\VoiceDash.Core.Tests -c Release
            if errorlevel 1 (set "problem=The tests failed, so VoiceDash was not updated. Ask Claude Code to fix it." & goto failed)

            echo Backing up the current version...
            robocopy {Quote(output)} {Quote(backup)} /MIR /R:3 /W:1 /NFL /NDL /NJH /NJS /NP >nul
            if errorlevel 8 (set "problem=The backup failed, so VoiceDash was not updated." & goto failed)

            echo Building the new version...
            call dotnet build src\VoiceDash.App -c Release
            if errorlevel 1 (set "problem=The build failed" & goto restore)

            echo Testing the app itself. This takes a few minutes...
            call dotnet test tests\VoiceDash.App.Tests -c Release
            if not errorlevel 1 goto done
            set "problem=The app's tests failed"

            :restore
            echo Putting the previous version back...
            robocopy {Quote(backup)} {Quote(output)} /MIR /R:3 /W:1 /NFL /NDL /NJH /NJS /NP >nul
            if errorlevel 8 (set "problem=%problem% and the previous version could not be put back. A copy of it is in the backup folder." & goto failed)
            set "problem=%problem%, so the previous version was put back. Ask Claude Code to fix it."

            :failed
            start "" {Quote(exe)}
            echo.
            echo %problem%
            pause
            exit /b 1

            :done
            start "" {Quote(exe)}
            exit /b 0
            """;
        return script.ReplaceLineEndings("\r\n") + "\r\n"; // cmd can miss labels in a file with bare line feeds
    }

    // A backslash before the closing quote would escape it for robocopy; a percent sign would start a variable.
    private static string Quote(string path) => "\"" + path.TrimEnd('\\', '/').Replace("%", "%%") + "\"";
}
