<#
.SYNOPSIS
  Finds out whether a large local model is good enough at coding to be worth building into VoiceDash.
.DESCRIPTION
  Gives the model three small tasks in src/VoiceDash.Core, each in its own temporary worktree and branch, and runs the
  tests on what it writes. Nothing is pushed and your working folder isn't touched. The tests run code the model wrote,
  so each change is shown, and you're asked before a task's code runs for the first time.
.EXAMPLE
  .\scripts\test-local-coder.ps1 -LlamaServer C:\llama\llama-server.exe -Model D:\models\Qwen3.6-35B-A3B-Q4_K_M.gguf
#>
param(
    [Parameter(Mandatory = $true)][string]$LlamaServer,
    [Parameter(Mandatory = $true)][string]$Model,
    [ValidateRange(0, 256)][int]$Threads = 0,          # 0: one per physical core
    [ValidateRange(8192, 262144)][int]$ContextSize = 16384,
    [ValidateRange(1, 10)][int]$Retries = 3,           # attempts per task
    [switch]$AutoRun,                                  # run the model's code without asking
    [string]$TasksFolder,                              # default: local-coder-tasks, next to this script
    [string]$OutputFolder                              # default: %LocalAppData%\VoiceDash\local-coder
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'local-coder-lib.ps1')
# Not as parameter defaults: Windows PowerShell can leave $PSScriptRoot empty there.
if (-not $TasksFolder) { $TasksFolder = Join-Path $PSScriptRoot 'local-coder-tasks' }
if (-not $OutputFolder) { $OutputFolder = Join-Path $env:LOCALAPPDATA 'VoiceDash\local-coder' }

foreach ($file in $LlamaServer, $Model) { if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "There's no file at $file." } }
$LlamaServer = (Resolve-Path -LiteralPath $LlamaServer).ProviderPath
$Model = (Resolve-Path -LiteralPath $Model).ProviderPath
if ($Threads -eq 0) { $Threads = [int](Get-CimInstance Win32_Processor | Measure-Object NumberOfCores -Sum).Sum }

$ErrorActionPreference = 'Continue' # git writes progress to stderr, which Windows PowerShell would take for an error
$repo = [System.IO.Path]::GetFullPath((Invoke-Git $PSScriptRoot rev-parse --show-toplevel))
$ErrorActionPreference = 'Stop'

$stamp = (Get-Date -Format 'yyyyMMdd-HHmmss') + "-$PID"
$out = New-Item -ItemType Directory -Force (Join-Path $OutputFolder $stamp) | ForEach-Object FullName
$trees = Join-Path ([System.IO.Path]::GetTempPath()) "voicedash-coder-$stamp"
$answerTokens = 4096
$promptChars = [int](($ContextSize - $answerTokens) * 3) # code is a little over 3 characters per token

function Read-Task([string]$Folder) {
    $settings = Read-Text (Join-Path $Folder 'task.json') | ConvertFrom-Json
    $testFile = Get-ChildItem $Folder -Filter '*Tests.cs' | Select-Object -First 1
    [pscustomobject]@{
        Name = Split-Path $Folder -Leaf; Title = $settings.title; Allow = @($settings.allow); Context = @($settings.context | Where-Object { $_ })
        Seed = @($settings.seed | Where-Object { $_ }); Prompt = Read-Text (Join-Path $Folder 'prompt.md')
        TestFile = $testFile; Tests = Read-Text $testFile.FullName
    }
}

# The worktree a task starts from: the current commit, plus the task's bug and tests, committed on a branch of its own.
function New-TaskTree($Task) {
    $branch = "experiment/local-coder-$($Task.Name)-$stamp"
    $root = Join-Path $trees $Task.Name
    $script:cleanUp += "git -C `"$repo`" worktree remove --force `"$root`"", "git -C `"$repo`" branch -D $branch"
    $ErrorActionPreference = 'Continue'
    $null = Invoke-Git $repo worktree add -b $branch $root HEAD
    if ($Task.Seed.Count) {
        $null = Invoke-Edits @($Task.Seed | ForEach-Object { [pscustomobject]@{ File = $_.file; Search = $_.find; Replace = $_.replace } }) $root $Task.Allow
    }
    Copy-Item -LiteralPath $Task.TestFile.FullName (Join-Path $root 'tests\VoiceDash.Core.Tests')
    $null = Invoke-Git $root -c core.safecrlf=false add -A
    $null = Invoke-Git $root -c user.name=local-coder -c user.email=local-coder@localhost commit -q -m "Local coder experiment: $($Task.Name)"
    $root
}

function Get-Diff([string]$Root) {
    $ErrorActionPreference = 'Continue'
    $null = Invoke-Git $Root -c core.safecrlf=false add -A --intent-to-add
    (Invoke-Git $Root -c core.safecrlf=false diff --no-color --no-ext-diff) -join "`n"
}

# Every changed file must be one the model was allowed to edit, whatever the code it wrote did while the tests ran.
function Assert-OnlyAllowed([string]$Root, [string[]]$Allow) {
    $ErrorActionPreference = 'Continue'
    foreach ($line in @(Invoke-Git $Root -c core.safecrlf=false status --porcelain --untracked-files=all)) {
        if ($line.Length -gt 3 -and $Allow -notcontains $line.Substring(3).Trim('"')) { throw "A file that isn't allowed to change was changed: $($line.Substring(3))" }
    }
}

function Confirm-Run([string]$Title) {
    if ($AutoRun) { return $true }
    try { (Read-Host "Run the tests for '$Title'? This runs the code above, and any later attempts at this task [y/N]") -match '^\s*y(es)?\s*$' }
    catch { Write-Host 'Nobody can answer here, so the code was not run. Use -AutoRun to skip the question.'; $false }
}

function Invoke-Task($Task, [hashtable]$Server) {
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    $result = [ordered]@{ task = $Task.Name; title = $Task.Title; passed = $false; attempts = 0; outcome = ''
        promptTokensPerSecond = $null; tokensPerSecond = $null; seconds = 0; worktree = '' }
    $sum = @{ PromptTokens = 0.0; PromptMs = 0.0; Tokens = 0.0; TokenMs = 0.0 }
    try {
        Write-Host "`n=== $($Task.Title) ==="
        $root = New-TaskTree $Task
        $result.worktree = $root
        $start = Invoke-Tests $root (Join-Path $out "$($Task.Name)-start.log")
        if ($start.TimedOut) { throw 'The tests did not finish before the model changed anything.' }
        if ($start.ExitCode -eq 0) { throw "The task's tests already pass, so there is nothing to do. The task needs updating." }

        $problem = ''; $agreed = $false
        while ($result.attempts -lt $Retries -and -not $result.passed) {
            $result.attempts++
            Write-Host "Attempt $($result.attempts) of ${Retries}: waiting for the model..."
            $reply = Invoke-Model $Server (New-Prompt $Task $root $problem $promptChars) $answerTokens
            foreach ($key in @($sum.Keys)) { $sum[$key] += $reply.$key }
            Write-Text (Join-Path $out "$($Task.Name)-reply$($result.attempts).txt") $reply.Text
            try {
                if ($reply.CutOff) { throw 'The reply was cut off because it was too long. Send only the edit blocks.' }
                $null = Invoke-Edits (Read-EditBlocks $reply.Text) $root $Task.Allow
            }
            catch {
                $problem = "None of your edits were applied: $($_.Exception.Message)"
                $result.outcome = $problem
                Write-Host $problem
                continue
            }

            $diff = Get-Diff $root
            Write-Text (Join-Path $out "$($Task.Name)-attempt$($result.attempts).diff") $diff
            Write-Host "`n$diff`n"
            if (-not $agreed) {
                if (-not (Confirm-Run $Task.Title)) { $result.outcome = 'You chose not to run it.'; break }
                $agreed = $true
            }
            $tests = Invoke-Tests $root (Join-Path $out "$($Task.Name)-attempt$($result.attempts).log")
            Assert-OnlyAllowed $root $Task.Allow
            if ($tests.ExitCode -eq 0) { $result.passed = $true; $result.outcome = 'All tests passed.' }
            else {
                $problem = if ($tests.TimedOut) { 'The tests did not finish in 5 minutes. Is there an endless loop?' } else { Get-FailureText $tests.Output $root }
                $result.outcome = 'The tests failed.'
                Write-Host $problem
            }
        }
    }
    catch {
        $result.passed = $false
        $result.outcome = "Stopped: $($_.Exception.Message)"
        Write-Host $result.outcome
    }
    $result.promptTokensPerSecond = Get-Rate $sum.PromptTokens $sum.PromptMs
    $result.tokensPerSecond = Get-Rate $sum.Tokens $sum.TokenMs
    $result.seconds = [math]::Round($clock.Elapsed.TotalSeconds, 1)
    foreach ($key in 'Tokens', 'TokenMs') { $script:total[$key] += $sum[$key] }
    [pscustomobject]$result
}

$server = @{}
$script:cleanUp = @()
$script:total = @{ Tokens = 0.0; TokenMs = 0.0 }
$tasks = @(Get-ChildItem $TasksFolder -Directory | Sort-Object Name | ForEach-Object { Read-Task $_.FullName })
if ($tasks.Count -eq 0) { throw "There are no tasks in $TasksFolder." }
try {
    Start-ModelServer $server $LlamaServer $Model $Threads $ContextSize $out
    $results = @($tasks | ForEach-Object { Invoke-Task $_ $server })
}
finally {
    Stop-Tree $server.Process
    if ($script:cleanUp.Count) {
        $script:cleanUp += "Remove-Item -Recurse `"$trees`""
        Write-Host "`nThe worktrees are still in $trees. To remove them and their branches:"
        $script:cleanUp | ForEach-Object { Write-Host "  $_" }
    }
}

$speed = Get-Rate $script:total.Tokens $script:total.TokenMs
$passed = @($results | Where-Object passed).Count
$verdict = Get-Verdict $passed $speed
[ordered]@{
    date = (Get-Date).ToString('s'); model = Split-Path $Model -Leaf; threads = $Threads; contextSize = $ContextSize; ubatch = $server.UBatch
    passed = $passed; tasks = $results.Count; tokensPerSecond = $speed; verdict = $verdict; results = $results
} | ConvertTo-Json -Depth 5 | ForEach-Object { Write-Text (Join-Path $out 'results.json') $_ }

$summary = @("# Local coder test: $(Split-Path $Model -Leaf)", '', "$passed of $($results.Count) tasks passed. $verdict", '',
    '| Task | Result | Attempts | Prompt tokens/s | Generated tokens/s | Seconds |', '|---|---|---|---|---|---|')
$summary += $results | ForEach-Object {
    "| $($_.title) | $(if ($_.passed) { 'pass' } else { 'fail' }) | $($_.attempts) | $($_.promptTokensPerSecond) | $($_.tokensPerSecond) | $($_.seconds) |" }
$summary += '', "Threads: $Threads. Context: $ContextSize. Micro-batch: $($server.UBatch)."
Write-Text (Join-Path $out 'summary.md') (($summary -join "`r`n") + "`r`n")
Write-Host "`n$($summary -join "`n")`n`nSaved in $out"
