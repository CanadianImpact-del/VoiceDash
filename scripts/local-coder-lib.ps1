# Functions for test-local-coder.ps1. Works in Windows PowerShell 5.1 and later.

$script:Utf8 = New-Object System.Text.UTF8Encoding($false)

function Read-Text([string]$Path) { [System.IO.File]::ReadAllText($Path, $script:Utf8) }
function Write-Text([string]$Path, [string]$Text) { [System.IO.File]::WriteAllText($Path, $Text, $script:Utf8) }
function ConvertTo-Lf([string]$Text) { $Text.Replace("`r`n", "`n") }

# ---------- the model's edits ----------

# Reads blocks like this one out of a reply. Anything around them is ignored. Throws on a block that isn't complete.
#   FILE: src/VoiceDash.Core/Name.cs
#   <<<<<<< SEARCH
#   old lines
#   =======
#   new lines
#   >>>>>>> REPLACE
function Read-EditBlocks([string]$Reply) {
    $edits = New-Object System.Collections.Generic.List[object]
    $file = $null; $state = 'outside'; $search = $null; $replace = $null
    foreach ($line in (ConvertTo-Lf $Reply).Split("`n")) {
        $trimmed = $line.TrimEnd()
        switch ($state) {
            'outside' {
                if ($trimmed -match '^\W*FILE:\s*[`"'']?([^`"''*]+?)[`"''*]*\s*$') { $file = $Matches[1].Trim() }
                elseif ($trimmed -match '^<{5,9} ?SEARCH$') {
                    if (-not $file) { throw 'An edit block has no "FILE: path" line before it.' }
                    $search = New-Object System.Collections.Generic.List[string]
                    $replace = New-Object System.Collections.Generic.List[string]
                    $state = 'search'
                }
                elseif ($trimmed -match '^>{5,9} ?REPLACE$') { throw 'An edit block ends without having started.' }
            }
            'search' {
                if ($trimmed -match '^={5,9}$') { $state = 'replace' }
                elseif ($trimmed -match '^(<{5,9} ?SEARCH|>{5,9} ?REPLACE)$') { throw 'An edit block has no ======= line.' }
                else { $search.Add($line) }
            }
            'replace' {
                if ($trimmed -match '^>{5,9} ?REPLACE$') {
                    $edits.Add([pscustomobject]@{ File = $file; Search = ($search -join "`n"); Replace = ($replace -join "`n") })
                    $state = 'outside'
                }
                elseif ($trimmed -match '^<{5,9} ?SEARCH$' -or $trimmed -match '^={5,9}$') { throw 'An edit block has no >>>>>>> REPLACE line.' }
                else { $replace.Add($line) }
            }
        }
    }
    if ($state -ne 'outside') { throw 'The last edit block is cut off.' }
    if ($edits.Count -eq 0) { throw 'The reply has no edit blocks.' }
    , $edits.ToArray()
}

# Returns the path in its plain form when the model may edit it, and throws otherwise. Whatever a task allows, only
# C# files under src/VoiceDash.Core can ever be edited: no tests, project files or scripts.
function Resolve-EditPath([string]$File, [string[]]$Allow) {
    $path = $File.Trim().Replace('\', '/')
    while ($path.StartsWith('./')) { $path = $path.Substring(2) }
    if ($path -notmatch '^src/VoiceDash\.Core/([A-Za-z0-9_]+/)*[A-Za-z0-9_]+(\.[A-Za-z0-9_]+)*\.cs$') { throw "Editing $File isn't allowed." }
    $match = $Allow | Where-Object { $_ -eq $path } | Select-Object -First 1
    if (-not $match) { throw "Editing $File isn't allowed. You may only edit: $($Allow -join ', ')." }
    $match
}

# Applies every edit, or none of them if one is wrong. Returns the files that changed.
function Invoke-Edits([object[]]$Edits, [string]$Root, [string[]]$Allow) {
    $texts = @{}; $endings = @{}
    foreach ($edit in $Edits) {
        $path = Resolve-EditPath $edit.File $Allow
        $full = Join-Path $Root $path
        if (-not $texts.ContainsKey($path)) {
            if (Test-Path -LiteralPath $full) {
                $raw = Read-Text $full
                $endings[$path] = $raw.Contains("`r`n")
                $texts[$path] = ConvertTo-Lf $raw
            }
            else { $texts[$path] = $null; $endings[$path] = $true }
        }
        $text = $texts[$path]
        if ($edit.Search.Trim().Length -eq 0) {
            if ($null -ne $text) { throw "$path already exists, so its SEARCH part can't be empty." }
            $texts[$path] = $edit.Replace.TrimEnd("`n") + "`n"
            continue
        }
        if ($null -eq $text) { throw "$path doesn't exist yet. To create it, leave the SEARCH part empty." }
        $at = $text.IndexOf($edit.Search, [StringComparison]::Ordinal)
        $start = ($edit.Search.TrimStart("`n") -split "`n")[0].Trim()
        if ($at -lt 0) { throw "The SEARCH text starting with '$start' isn't in $path. Copy the lines exactly, with their spaces." }
        if ($text.IndexOf($edit.Search, $at + 1, [StringComparison]::Ordinal) -ge 0) {
            throw "The SEARCH text starting with '$start' is in $path more than once. Include more lines around it."
        }
        $texts[$path] = $text.Substring(0, $at) + $edit.Replace + $text.Substring($at + $edit.Search.Length)
    }
    foreach ($path in $texts.Keys) {
        $text = $texts[$path]
        if ($endings[$path]) { $text = $text.Replace("`n", "`r`n") }
        Write-Text (Join-Path $Root $path) $text
    }
    @($texts.Keys)
}

# ---------- what the model is told ----------

# A whole file, or the part from the line starting with $From up to the next line starting with $To.
function Get-Excerpt([string]$Path, [string]$From, [string]$To) {
    $text = ConvertTo-Lf (Read-Text $Path)
    if (-not $From) { return $text }
    $lines = $text.Split("`n")
    $first = -1
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($first -lt 0) { if ($lines[$i].StartsWith($From, [StringComparison]::Ordinal)) { $first = $i } }
        elseif ($lines[$i].StartsWith($To, [StringComparison]::Ordinal)) { return ($lines[$first..$i] -join "`n") }
    }
    throw "The lines from '$From' to '$To' aren't in $Path."
}

$script:SystemPrompt = @'
You are a careful C# developer working on VoiceDash, a .NET 10 app. Make the change you are asked for, and nothing else.
Answer only with edit blocks in exactly this form, one or more:

FILE: src/VoiceDash.Core/Name.cs
<<<<<<< SEARCH
lines copied exactly from the file, spaces included
=======
the lines to put in their place
>>>>>>> REPLACE

The SEARCH lines must be in the file exactly once, so include enough of them. To create a file, leave the SEARCH part empty.
Never edit tests, project files or scripts. The project has nullable reference types and implicit usings turned on.
'@

function New-Prompt($Task, [string]$Root, [string]$Problem, [int]$MaxChars) {
    $parts = New-Object System.Collections.Generic.List[string]
    $parts.Add("# Task`n`n" + $Task.Prompt.Trim())
    $parts.Add("You may edit only: " + ($Task.Allow -join ', '))
    $shown = @{}
    foreach ($c in $Task.Context) {
        $title = if ($c.from) { "Part of $($c.file)" } else { $c.file }
        $parts.Add("# $title, as it is now`n`n" + '```csharp' + "`n" + (Get-Excerpt (Join-Path $Root $c.file) $c.from $c.to).TrimEnd() + "`n" + '```')
        $shown[$c.file] = $true
    }
    foreach ($file in $Task.Allow) { # a file the model created in an earlier attempt
        $full = Join-Path $Root $file
        if (-not $shown[$file] -and (Test-Path -LiteralPath $full)) {
            $parts.Add("# $file, as it is now`n`n" + '```csharp' + "`n" + (ConvertTo-Lf (Read-Text $full)).TrimEnd() + "`n" + '```')
        }
    }
    $parts.Add("# The tests that must pass (you can't change them)`n`n" + '```csharp' + "`n" + (ConvertTo-Lf $Task.Tests).TrimEnd() + "`n" + '```')
    $prompt = $parts -join "`n`n"
    if ($Problem) {
        $room = $MaxChars - $prompt.Length - 100
        if ($room -lt 500) { $room = 500 }
        if ($Problem.Length -gt $room) { $Problem = $Problem.Substring(0, $room) + "`n..." }
        $prompt += "`n`n# Your last attempt didn't work`n`n$Problem"
    }
    $prompt
}

# The useful lines of a failed "dotnet test": compiler errors, or the failing tests and why.
function Get-FailureText([string]$Output, [string]$Root) {
    $lines = (ConvertTo-Lf $Output).Split("`n")
    $errors = @($lines | Where-Object { $_ -match '\berror [A-Z]+\d+:' } | ForEach-Object { ($_ -replace '\s*\[[^\]]*\]\s*$', '').Trim() } | Select-Object -Unique -First 15)
    $useful = if ($errors.Count) { @('It does not compile:') + $errors }
    else { @('These tests failed:') + @($lines | Where-Object { $_ -match '^\s*(Failed |Assert\.|Expected:|Actual:|System\.|\S*Exception)' } | Select-Object -First 45) }
    if ($useful.Count -lt 2) { $useful = $lines | Select-Object -Last 30 }
    ($useful -join "`n").Replace($Root + '\', '').Replace($Root.Replace('\', '/') + '/', '')
}

# ---------- programs ----------

# Quotes one argument the way Windows programs read it.
function ConvertTo-Argument([string]$Value) {
    if ($Value -notmatch '[\s"]' -and $Value.Length) { return $Value }
    '"' + (($Value -replace '(\\*)"', '$1$1\"') -replace '(\\+)$', '$1$1') + '"'
}

# Runs a program with a time limit; ends it and everything it started when time runs out.
function Invoke-Program([string]$File, [string[]]$Arguments, [string]$Folder, [int]$Seconds, [string]$Log) {
    $list = ($Arguments | ForEach-Object { ConvertTo-Argument $_ }) -join ' '
    $p = Start-Process -FilePath $File -ArgumentList $list -WorkingDirectory $Folder -NoNewWindow -PassThru `
        -RedirectStandardOutput $Log -RedirectStandardError "$Log.err"
    $null = $p.Handle # without this, ExitCode stays empty
    $done = $p.WaitForExit($Seconds * 1000)
    if (-not $done) { Stop-Tree $p }
    [pscustomobject]@{
        ExitCode = $(if ($done) { $p.ExitCode } else { -1 })
        TimedOut = -not $done
        Output = (Read-Shared $Log) + "`n" + (Read-Shared "$Log.err")
    }
}

function Read-Shared([string]$Path) { # a file another program may still have open
    if (-not (Test-Path -LiteralPath $Path)) { return '' }
    $stream = [System.IO.File]::Open($Path, 'Open', 'Read', 'ReadWrite')
    try { (New-Object System.IO.StreamReader($stream, $script:Utf8)).ReadToEnd() } finally { $stream.Dispose() }
}

function Stop-Tree($Process) {
    if ($Process -and -not $Process.HasExited) {
        & "$env:SystemRoot\System32\taskkill.exe" /T /F /PID $Process.Id 2>&1 | Out-Null
        $null = $Process.WaitForExit(10000)
    }
}

function Invoke-Git([string]$Folder) {
    $output = & git -C $Folder @args 2>&1 | ForEach-Object { "$_" }
    if ($LASTEXITCODE -ne 0) { throw "git $($args -join ' ') failed: $($output -join ' ')" }
    $output
}

function Invoke-Tests([string]$Root, [string]$Log) {
    # The solution isn't needed: the tasks only touch Core. Node reuse is off so nothing keeps the worktree locked.
    Invoke-Program 'dotnet' @('test', 'tests\VoiceDash.Core.Tests', '-c', 'Release', '--nologo', '-nodeReuse:false') $Root 300 $Log
}

# ---------- llama-server ----------

function Get-FreePort {
    $listener = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    try { $listener.LocalEndpoint.Port } finally { $listener.Stop() }
}

function Test-OutOfMemory([string]$Log) {
    $Log -match '(?i)out of (device )?memory|OutOfDeviceMemory|failed to allocate|unable to allocate|cudaMalloc|failed to fit'
}

# Starts the server and waits for the model to load. $Holder.Process is set at once, so the caller can always stop it.
function Start-ModelServer([hashtable]$Holder, [string]$Exe, [string]$Model, [int]$Threads, [int]$Context, [string]$Folder, [int]$LoadMinutes = 15) {
    foreach ($ub in 2048, 1024, 512) {
        $port = Get-FreePort
        $log = Join-Path $Folder "server-ub$ub.log"
        $list = @('-m', $Model, '-ngl', 'all', '--cpu-moe', '-c', $Context, '-fa', 'on', '-ctk', 'q8_0', '-ctv', 'q8_0', '-b', 2048, '-ub', $ub,
            '-t', $Threads, '--reasoning', 'off', '--host', '127.0.0.1', '--port', $port) | ForEach-Object { ConvertTo-Argument "$_" }
        Write-Host "Loading the model (-ub $ub). This can take a few minutes..."
        $before = $env:LLAMA_API_KEY
        $Holder.Key = [guid]::NewGuid().ToString('N')
        $env:LLAMA_API_KEY = $Holder.Key # so nothing else on this PC can use the server
        try {
            $Holder.Process = Start-Process -FilePath $Exe -ArgumentList ($list -join ' ') -PassThru -WindowStyle Hidden `
                -RedirectStandardOutput $log -RedirectStandardError "$log.err"
        }
        finally { $env:LLAMA_API_KEY = $before }
        $null = $Holder.Process.Handle
        $Holder.Url = "http://127.0.0.1:$port"
        $Holder.UBatch = $ub

        $clock = [System.Diagnostics.Stopwatch]::StartNew()
        while (-not $Holder.Process.HasExited) {
            if ($clock.Elapsed.TotalMinutes -gt $LoadMinutes) { throw "The model didn't load in $LoadMinutes minutes. See $log.err" }
            try { $null = Invoke-Http "$($Holder.Url)/health" $null $null 5; return }
            catch { Start-Sleep -Milliseconds 500 } # not listening yet, or 503 while it loads
        }
        $output = (Read-Shared $log) + (Read-Shared "$log.err")
        if (-not (Test-OutOfMemory $output)) { throw "llama-server stopped while loading. See $log.err" }
        Write-Host "Not enough graphics memory with -ub $ub."
    }
    throw 'Not enough graphics memory, even with -ub 512. Close other apps that use the graphics card and try again.'
}

function Invoke-Http([string]$Url, [string]$Json, [string]$Key, [int]$Seconds) {
    $request = [System.Net.HttpWebRequest]::Create($Url)
    $request.Proxy = $null
    $request.Timeout = $Seconds * 1000
    $request.ReadWriteTimeout = $Seconds * 1000
    if ($Key) { $request.Headers.Add('Authorization', "Bearer $Key") }
    if ($Json) {
        $bytes = $script:Utf8.GetBytes($Json)
        $request.Method = 'POST'
        $request.ContentType = 'application/json'
        $body = $request.GetRequestStream()
        try { $body.Write($bytes, 0, $bytes.Length) } finally { $body.Dispose() }
    }
    $response = $request.GetResponse()
    try { (New-Object System.IO.StreamReader($response.GetResponseStream(), $script:Utf8)).ReadToEnd() } finally { $response.Dispose() }
}

function Invoke-Model([hashtable]$Server, [string]$Prompt, [int]$MaxTokens) {
    $json = @{
        messages = @(@{ role = 'system'; content = $script:SystemPrompt }, @{ role = 'user'; content = $Prompt })
        temperature = 0.2; max_tokens = $MaxTokens; stream = $false
    } | ConvertTo-Json -Depth 5 -Compress
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    $reply = Invoke-Http "$($Server.Url)/v1/chat/completions" $json $Server.Key 3600 | ConvertFrom-Json
    $t = $reply.timings
    [pscustomobject]@{
        Text = [string]$reply.choices[0].message.content
        CutOff = $reply.choices[0].finish_reason -eq 'length'
        PromptTokens = [double]$t.prompt_n; PromptMs = [double]$t.prompt_ms
        Tokens = [double]$t.predicted_n; TokenMs = [double]$t.predicted_ms
        Seconds = $clock.Elapsed.TotalSeconds
    }
}

# ---------- results ----------

function Get-Rate([double]$Tokens, [double]$Ms) { if ($Ms -gt 0) { [math]::Round($Tokens * 1000 / $Ms, 1) } else { $null } }

function Get-Verdict([int]$Passed, $TokensPerSecond) {
    if ($Passed -lt 2) { return 'Skip the 35B: fewer than 2 of 3 tasks passed.' }
    if ($null -eq $TokensPerSecond) { return 'Good enough at coding, but the server reported no speed, so the speed is unknown.' }
    if ($TokensPerSecond -ge 8) { return 'Worth integrating: at least 2 of 3 tasks passed, at 8 or more tokens per second.' }
    'Overnight jobs only: at least 2 of 3 tasks passed, but at under 8 tokens per second.'
}
