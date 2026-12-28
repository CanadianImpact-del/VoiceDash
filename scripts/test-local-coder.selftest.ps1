<#
.SYNOPSIS
  Checks test-local-coder.ps1 itself, with a small stand-in for llama-server. Needs no model and no graphics card.
.DESCRIPTION
  First the functions (reading edits, the allow-list, the verdict), then whole runs against the stand-in: replies that
  break the rules, wrong code, a task that never passes, too little graphics memory, and nobody there to agree.
  Takes a minute or two. Removes the worktrees and branches it makes.
#>
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'local-coder-lib.ps1')
$script:failed = 0; $script:checks = 0

# GitHub shows these on the run's page, also to those who can't read its log.
function Show-OnGitHub([string]$Text) {
    if ($env:GITHUB_ACTIONS) { Write-Host "::error::$($Text.Replace('%', '%25').Replace("`r", '').Replace("`n", '%0A'))" }
}
function Assert-True($Condition, [string]$What) {
    $script:checks++
    if (-not $Condition) { $script:failed++; Write-Host "FAILED: $What" -ForegroundColor Red; Show-OnGitHub "FAILED: $What" }
}
function Assert-Throws([scriptblock]$Action, [string]$Like, [string]$What) {
    $message = $null
    try { $null = & $Action } catch { $message = $_.Exception.Message }
    Assert-True ($message -like $Like) "$What (got: $message)"
}
function New-Block([string]$File, [string]$Search, [string]$Replace) {
    "FILE: $File`n<<<<<<< SEARCH`n$Search$(if ($Search) { "`n" })=======`n$Replace`n>>>>>>> REPLACE`n"
}

$temp = Join-Path ([System.IO.Path]::GetTempPath()) "voicedash selftest $PID" # a space, as in many user names
$core = 'src/VoiceDash.Core'
$null = New-Item -ItemType Directory -Force (Join-Path $temp "unit\$core")
try {
    # ---------- reading edits ----------
    $two = Read-EditBlocks ("Sure!`r`n" + (New-Block "$core/A.cs" 'one' "two`nthree") + 'and' + "`n" + (New-Block "``$core/B.cs``" '' 'new'))
    Assert-True ($two.Count -eq 2 -and $two[0].File -eq "$core/A.cs" -and $two[0].Search -eq 'one' -and $two[0].Replace -eq "two`nthree") 'reads two blocks'
    Assert-True ($two[1].File -eq "$core/B.cs" -and $two[1].Search -eq '') 'reads a new file'
    Assert-True ((Read-EditBlocks (New-Block "$core/A.cs" 'a' "    if (a == b)`n")).Count -eq 1) '== in code is not a divider'
    Assert-Throws { Read-EditBlocks 'I would change line 5.' } '*no edit blocks*' 'a reply without blocks'
    Assert-Throws { Read-EditBlocks "FILE: a`n<<<<<<< SEARCH`nx`n=======`ny" } '*cut off*' 'a block that is cut off'
    Assert-Throws { Read-EditBlocks "FILE: a`n<<<<<<< SEARCH`nx`n>>>>>>> REPLACE" } '*no =======*' 'a block without a divider'
    Assert-Throws { Read-EditBlocks "<<<<<<< SEARCH`nx`n=======`ny`n>>>>>>> REPLACE" } '*FILE*' 'a block without a file'

    # ---------- the allow-list ----------
    $allow = @("$core/A.cs", 'tests/VoiceDash.Core.Tests/T.cs', "$core/VoiceDash.Core.csproj", 'scripts/x.ps1')
    Assert-True ((Resolve-EditPath '.\src\VoiceDash.Core\A.cs' $allow) -eq "$core/A.cs") 'an allowed file, with backslashes'
    foreach ($bad in "$core/B.cs", 'tests/VoiceDash.Core.Tests/T.cs', "$core/VoiceDash.Core.csproj", 'scripts/x.ps1', "$core/../VoiceDash.App/App.cs",
        "$core/../../tests/VoiceDash.Core.Tests/T.cs", 'C:\Windows\a.cs', '/etc/a.cs', "$core/A.cs:stream", "$core/obj/../A.cs", '') {
        Assert-Throws { Resolve-EditPath $bad $allow } "*isn't allowed*" "refuses '$bad'"
    }

    # ---------- applying edits ----------
    $unit = Join-Path $temp 'unit'; $a = Join-Path $unit "$core/A.cs"
    $allowUnit = "$core/A.cs", "$core/New.cs"
    $before = "class A`r`n{`r`n    int x = 1; // `$1`r`n    int y = 1;`r`n}`r`n"
    Write-Text $a $before
    $null = Invoke-Edits (Read-EditBlocks (New-Block "$core/A.cs" '    int x = 1; // $1' '    int x = 2; // $1')) $unit $allowUnit
    Assert-True ((Read-Text $a) -ceq $before.Replace('x = 1', 'x = 2')) 'applies an edit, keeping line endings and symbols'
    $before = Read-Text $a
    Assert-Throws { Invoke-Edits (Read-EditBlocks ((New-Block "$core/A.cs" '    int y = 1;' '    int y = 9;') + (New-Block "$core/A.cs" 'nowhere' 'x'))) $unit $allowUnit } "*isn't in*" 'text that is not there'
    Assert-Throws { Invoke-Edits (Read-EditBlocks (New-Block "$core/A.cs" '    int' 'x')) $unit $allowUnit } '*more than once*' 'text that is there twice'
    Assert-Throws { Invoke-Edits (Read-EditBlocks (New-Block "$core/A.cs" '' 'x')) $unit $allowUnit } '*already exists*' 'replacing a whole file'
    Assert-Throws { Invoke-Edits (Read-EditBlocks (New-Block "$core/New.cs" 'x' 'y')) $unit $allowUnit } "*doesn't exist*" 'editing a missing file'
    Assert-True ((Read-Text $a) -ceq $before) 'a wrong edit means none are applied'
    $null = Invoke-Edits (Read-EditBlocks (New-Block "$core/New.cs" '' 'class New;')) $unit $allowUnit
    Assert-True ((Read-Text (Join-Path $unit "$core/New.cs")) -eq "class New;`r`n") 'creates a file'

    # ---------- the rest ----------
    Assert-True ((Get-Verdict 2 8) -like 'Worth*' -and (Get-Verdict 3 7.9) -like 'Overnight*' -and (Get-Verdict 1 50) -like 'Skip*') 'verdicts'
    Assert-True ((Get-Rate 80 10000) -eq 8 -and $null -eq (Get-Rate 0 0)) 'rates'
    Assert-True ((ConvertTo-Argument 'C:\a b\') -eq '"C:\a b\\"' -and (ConvertTo-Argument '-m') -eq '-m') 'quoting'
    $said = Get-FailureText "x`r`nC:\w\src\A.cs(3,5): error CS1002: ; expected [C:\w\a.csproj]`r`nC:\w\src\A.cs(3,5): error CS1002: ; expected [C:\w\a.csproj]" 'C:\w'
    Assert-True ($said -eq "It does not compile:`nsrc\A.cs(3,5): error CS1002: ; expected") 'compiler errors are kept short'
    $real = Get-ChildItem (Join-Path $PSScriptRoot 'local-coder-tasks') -Directory
    Assert-True ($real.Count -eq 3) 'there are three tasks'

    # ---------- whole runs ----------
    # Replies come from folders: marker.txt says which prompts a folder is for, 1.txt is its first reply, and so on.
    $fake = Join-Path $temp 'llama-server.exe'
    Add-Type -OutputType ConsoleApplication -OutputAssembly $fake -ReferencedAssemblies System.Web.Extensions -TypeDefinition @'
using System; using System.Collections.Generic; using System.IO; using System.Net; using System.Text; using System.Web.Script.Serialization;
class Fake {
  static int Main(string[] args) {
    Func<string, string> arg = n => args[Array.IndexOf(args, n) + 1];
    string folder = Environment.GetEnvironmentVariable("FAKE_REPLIES");
    File.AppendAllText(Path.Combine(folder, "starts.txt"), string.Join(" ", args) + "\n");
    if ((Environment.GetEnvironmentVariable("FAKE_NO_MEMORY") ?? "").IndexOf("," + arg("-ub") + ",") >= 0) { Console.Error.WriteLine("ggml_vulkan: Device memory allocation failed: ErrorOutOfDeviceMemory"); return 1; }
    var listener = new HttpListener(); listener.Prefixes.Add("http://127.0.0.1:" + arg("--port") + "/"); listener.Start();
    var started = DateTime.Now; var json = new JavaScriptSerializer(); var counts = new Dictionary<string, int>();
    while (true) {
      var c = listener.GetContext(); int code = 200; string body = "{}";
      if (c.Request.Url.AbsolutePath == "/health") { if ((DateTime.Now - started).TotalSeconds < 1) code = 503; }
      else if (c.Request.Headers["Authorization"] != "Bearer " + Environment.GetEnvironmentVariable("LLAMA_API_KEY")) code = 401;
      else {
        string prompt = new StreamReader(c.Request.InputStream, Encoding.UTF8).ReadToEnd(); code = 500;
        foreach (var d in Directory.GetDirectories(folder)) {
          if (prompt.IndexOf(File.ReadAllText(Path.Combine(d, "marker.txt")).Trim()) < 0) continue;
          int n = counts.ContainsKey(d) ? counts[d] + 1 : 1; counts[d] = n;
          File.WriteAllText(Path.Combine(d, "prompt" + n + ".json"), prompt);
          while (n > 1 && !File.Exists(Path.Combine(d, n + ".txt"))) n--;
          body = json.Serialize(new { choices = new[] { new { finish_reason = "stop", message = new { content = File.ReadAllText(Path.Combine(d, n + ".txt")) } } },
            timings = new { prompt_n = 1000, prompt_ms = 10000.0, predicted_n = 100, predicted_ms = 10000.0 } }); code = 200;
        }
      }
      try { var bytes = Encoding.UTF8.GetBytes(body); c.Response.StatusCode = code; c.Response.OutputStream.Write(bytes, 0, bytes.Length); c.Response.Close(); } catch { }
    }
  }
}
'@
    Write-Text (Join-Path $temp 'model.gguf') ''

    function New-SelfTask([string]$Tasks, [string]$Replies, [string]$Name, [string[]]$Answers) {
        $class = "SelfTest$Name"
        $dir = (New-Item -ItemType Directory -Force (Join-Path $Tasks $Name)).FullName
        Write-Text "$dir\task.json" (@{ title = "Self test $Name"; allow = @("$core/$class.cs"); context = @() } | ConvertTo-Json)
        Write-Text "$dir\prompt.md" "MARKER-$class"
        Write-Text "$dir\${class}Tests.cs" "namespace VoiceDash.Core.Tests;`npublic class ${class}Tests`n{`n    [Fact] public void Adds() => Assert.Equal(5, VoiceDash.Core.$class.Add(2, 3));`n}`n"
        $dir = (New-Item -ItemType Directory -Force (Join-Path $Replies $Name)).FullName
        Write-Text "$dir\marker.txt" "MARKER-$class"
        for ($i = 0; $i -lt $Answers.Count; $i++) { Write-Text "$dir\$($i + 1).txt" $Answers[$i].Replace('CLASS', $class) }
    }
    $good = New-Block "$core/CLASS.cs" '' "namespace VoiceDash.Core;`npublic static class CLASS { public static int Add(int a, int b) => a + b; }"
    $wrong = $good.Replace('a + b', 'a - b')
    $fix = New-Block "$core/CLASS.cs" 'public static class CLASS { public static int Add(int a, int b) => a - b; }' 'public static class CLASS { public static int Add(int a, int b) => a + b; }'
    $cheat = New-Block 'tests/VoiceDash.Core.Tests/CLASSTests.cs' '    [Fact] public void Adds() => Assert.Equal(5, VoiceDash.Core.CLASS.Add(2, 3));' ''

    # Starts a whole run in the background, so the runs can share the wait.
    function Start-Run([string]$Name, [hashtable]$Tasks, [string]$NoMemory, [string[]]$More) {
        $dir = Join-Path $temp $Name
        foreach ($sub in 'tasks', 'replies', 'out') { $null = New-Item -ItemType Directory -Force (Join-Path $dir $sub) }
        foreach ($t in $Tasks.Keys) { New-SelfTask "$dir\tasks" "$dir\replies" $t $Tasks[$t] }
        $env:FAKE_REPLIES = "$dir\replies"; $env:FAKE_NO_MEMORY = $NoMemory
        $list = @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $PSScriptRoot 'test-local-coder.ps1'), '-LlamaServer', $fake,
            '-Model', "$temp\model.gguf", '-TasksFolder', "$dir\tasks", '-OutputFolder', "$dir\out") + $More | ForEach-Object { ConvertTo-Argument $_ }
        $p = Start-Process powershell.exe -ArgumentList ($list -join ' ') -PassThru -WindowStyle Hidden -RedirectStandardOutput "$dir\log.txt" -RedirectStandardError "$dir\errors.txt"
        $null = $p.Handle
        $env:FAKE_REPLIES = $null; $env:FAKE_NO_MEMORY = $null
        [pscustomobject]@{ Process = $p; Folder = $dir }
    }
    $main = Start-Run 'main' @{ A = @($cheat, $wrong, $fix); B = @($good); C = @($wrong, 'No idea.') } ',2048,' @('-AutoRun')
    $nobody = Start-Run 'nobody' @{ D = @($good) } '' @()
    $full = Start-Run 'full' @{ E = @($good) } ',2048,1024,512,' @('-AutoRun')
    foreach ($run in $main, $nobody, $full) { if (-not $run.Process.WaitForExit(300000)) { Stop-Tree $run.Process; Assert-True $false "$($run.Folder) finished in time" } }
    function Get-Result($Run) { Get-ChildItem "$($Run.Folder)\out" -Recurse -Filter results.json | ForEach-Object { Read-Text $_.FullName | ConvertFrom-Json } }

    $r = Get-Result $main
    Assert-True ($null -ne $r) "the main run wrote results: $(Read-Shared "$($main.Folder)\errors.txt")"
    if ($r) {
        $byName = @{}; $r.results | ForEach-Object { $byName[$_.task] = $_ }
        Assert-True ($r.passed -eq 2 -and $r.tokensPerSecond -eq 10 -and $r.verdict -like 'Worth*') "two of three pass at 10 tokens/s (got $($r.passed), $($r.tokensPerSecond))"
        Assert-True ($r.ubatch -eq 1024) 'retries with a smaller -ub when memory runs out'
        Assert-True ($byName.A.passed -and $byName.A.attempts -eq 3) "passes on the third attempt ($($byName.A.outcome))"
        Assert-True ($byName.B.passed -and $byName.B.attempts -eq 1 -and $byName.B.promptTokensPerSecond -eq 100) "passes at once ($($byName.B.outcome))"
        Assert-True (-not $byName.C.passed -and $byName.C.attempts -eq 3) 'gives up after three attempts'
        Assert-True ((Read-Text "$($main.Folder)\replies\A\prompt2.json") -like "*isn*t allowed*") 'the model hears why an edit was refused'
        Assert-True ((Read-Text "$($main.Folder)\replies\A\prompt3.json") -like '*These tests failed*Expected*5*') 'the model hears how a test failed'
        Assert-True (@(Get-ChildItem "$($main.Folder)\out" -Recurse -Filter summary.md).Count -eq 1) 'writes a summary'
    }
    $r = Get-Result $nobody
    Assert-True ($r -and $r.results[0].outcome -like '*chose not*' -and @(Get-ChildItem "$($nobody.Folder)\out" -Recurse -Filter '*attempt1.log').Count -eq 0) 'without a yes, the code is not run'
    Assert-True ($full.Process.ExitCode -ne 0 -and -not (Get-Result $full) -and (Read-Shared "$($full.Folder)\errors.txt") -like '*Not enough graphics*') 'stops when memory never suffices'
    Assert-True (@(Get-Content "$($full.Folder)\replies\starts.txt").Count -eq 3) 'tries 2048, 1024 and 512'
    Assert-True (@(Get-Process llama-server -ErrorAction SilentlyContinue | Where-Object Path -eq $fake).Count -eq 0) 'the server is always stopped'
}
finally {
    # Only what this self test made: its runs' worktrees and branches, named in their own logs.
    $ErrorActionPreference = 'Continue'
    Get-Process llama-server -ErrorAction SilentlyContinue | Where-Object Path -eq (Join-Path $temp 'llama-server.exe') | Stop-Process -Force
    foreach ($log in Get-ChildItem $temp -Recurse -Filter log.txt -ErrorAction SilentlyContinue) {
        foreach ($line in (Read-Shared $log.FullName).Split("`n")) {
            if ($line -match 'worktree remove --force "(.+?)"') { git -C $PSScriptRoot worktree remove --force $Matches[1] 2>&1 | Out-Null }
            elseif ($line -match 'branch -D (experiment/local-coder-[A-E]-\S+)') { git -C $PSScriptRoot branch -q -D $Matches[1] 2>&1 | Out-Null }
            elseif ($line -match 'Remove-Item -Recurse "(.+?)"' -and (Test-Path $Matches[1]) -and -not (Get-ChildItem $Matches[1])) { Remove-Item $Matches[1] }
        }
    }
    if ($script:failed) {
        $why = Get-ChildItem $temp -Recurse -Filter '*attempt*.log' -ErrorAction SilentlyContinue | ForEach-Object {
            "$($_.Directory.Name)/$($_.Name)"; @((Read-Shared $_.FullName).Split("`n") -match '^\s+Failed |Error Message|: error |^(Passed|Failed)!' | Select-Object -First 6) }
        Show-OnGitHub ($why -join "`n")
    }
    if ($script:failed) { Write-Host "The runs' logs are in $temp" } else { Remove-Item -Recurse -Force $temp }
}
Write-Host "$($script:checks) checks, $($script:failed) failed."
exit [int]($script:failed -gt 0)
