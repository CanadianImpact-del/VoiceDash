<#
.SYNOPSIS
  Tests VoiceDash with your own voice, room and microphone, and writes down the numbers.
.DESCRIPTION
  Starts VoiceDash with a data folder of its own, tells you what to say and do, and reads in voice.log what became of it. It takes about
  ten minutes, and you can skip any part. Your own VoiceDash, its settings and its history aren't touched, and nothing goes to Claude.
  No sound is kept. To see whether the words are right they're written down in that folder, which is deleted at the end. What stays is a
  page with numbers in Documents, and the phrases of this test that were missed or misheard. See docs/microphone-test.md.
.EXAMPLE
  .\scripts\microphone-test.ps1
#>
param(
    [string]$Exe,   # the VoiceDash.exe to test; default: the one that was built last in this folder
    [string]$Sheet, # where the numbers go; default: a new file in Documents
    [switch]$Keep   # keep the data folder of the test, to look something up
)
$ErrorActionPreference = 'Stop'
$name = 'Dwayne' # the wake word of a VoiceDash without settings

if (-not $Exe) {
    $built = Join-Path (Split-Path $PSScriptRoot) 'src\VoiceDash.App\bin\Release'
    $Exe = Get-ChildItem $built -Recurse -Filter VoiceDash.exe -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | Select-Object -Last 1 -ExpandProperty FullName
    if (-not $Exe) { throw 'There is no VoiceDash to test yet. Build it first: dotnet build -c Release' }
}
$Exe = (Resolve-Path -LiteralPath $Exe).ProviderPath
if (-not $Sheet) { $Sheet = Join-Path ([Environment]::GetFolderPath('MyDocuments')) "VoiceDash microphone test $(Get-Date -Format 'yyyy-MM-dd HH-mm').md" }

Add-Type -Namespace Win -Name Sound -MemberDefinition '[DllImport("winmm.dll")] public static extern int waveInGetNumDevs();'
$data = Join-Path ([IO.Path]::GetTempPath()) "voicedash-microphone-test-$PID"
$log = Join-Path $data 'voice.log'
$script:read = 0 # lines of voice.log that were looked at
$app = $null
$phrases = New-Object Collections.ArrayList
$others = New-Object Collections.ArrayList
$checks = New-Object Collections.ArrayList
$facts = [ordered]@{ Date = Get-Date -Format 'yyyy-MM-dd HH:mm'; Windows = [Environment]::OSVersion.Version.ToString() }

# ---------- voice.log ----------

# Only whole lines, and without keeping VoiceDash from writing.
function Read-Log {
    if (-not (Test-Path -LiteralPath $log)) { return }
    $file = [IO.File]::Open($log, 'Open', 'Read', 'ReadWrite, Delete')
    try { $text = (New-Object IO.StreamReader($file)).ReadToEnd() } finally { $file.Dispose() }
    $text.Substring(0, $text.LastIndexOf("`n") + 1) -split "`r?`n" | Where-Object { $_ }
}

function Skip-Log { $script:read = @(Read-Log).Count }

# The next line that fits, with its time. Nothing when it doesn't come.
function Wait-Log([string]$Pattern, [double]$Seconds) {
    $end = (Get-Date).AddSeconds($Seconds)
    while ($true) {
        $lines = @(Read-Log)
        while ($script:read -lt $lines.Count) {
            $line = $lines[$script:read++]
            if ($line.Length -gt 24 -and $line.Substring(24) -match $Pattern) {
                return [pscustomobject]@{ At = [datetime]::ParseExact($line.Substring(0, 23), 'yyyy-MM-dd HH:mm:ss.fff', [cultureinfo]::InvariantCulture); Text = $line.Substring(24) }
            }
        }
        if ($app.HasExited) { throw 'VoiceDash has ended, so the test ends too.' }
        if ((Get-Date) -ge $end) { return }
        Start-Sleep -Milliseconds 100
    }
}

# ---------- words ----------

$same = @{ one = '1'; two = '2'; nine = '9'; ten = '10' }

function Get-Words([string]$Text) {
    $clean = $Text.ToLowerInvariant() -replace "[^a-z0-9' ]", ' ' -replace '\bwhat is\b', "what's"
    foreach ($word in $clean -split '\s+') { if ($same.ContainsKey($word)) { $same[$word] } elseif ($word) { $word } }
}

# How many words are wrong, left out or too many. The name in front doesn't count, however it was written.
function Measure-Wrong([string]$Phrase, [string]$Said) {
    $want = @(Get-Words $Phrase); $got = @(Get-Words $Said); $best = [int]::MaxValue
    foreach ($skip in 0..2) {
        $rest = @($got | Select-Object -Skip $skip)
        $row = @(0..$rest.Count)
        for ($i = 1; $i -le $want.Count; $i++) {
            $before = $row; $row = @($i) + @(0) * $rest.Count
            for ($j = 1; $j -le $rest.Count; $j++) {
                $row[$j] = [Math]::Min([Math]::Min($before[$j], $row[$j - 1]) + 1, $before[$j - 1] + [int]($want[$i - 1] -ne $rest[$j - 1]))
            }
        }
        $best = [Math]::Min($best, $row[$rest.Count])
    }
    $best
}

# ---------- the kinds of tests ----------

function Start-Part([string]$Title, [string]$Text) {
    Write-Host ''
    Write-Host $Title -ForegroundColor Cyan
    Write-Host $Text
    (Read-Host 'Enter to begin, or s and Enter to skip this') -notmatch '^\s*s'
}

# Shows the phrases, and ticks each one off that was heard. Ends a while after the last one, also when a television goes on talking.
# A phrase may be followed by how to say it: 'what time is it | quietly'.
function Test-Phrases([string]$Part, [string[]]$List, [int]$Patience = 20) {
    $open = New-Object Collections.ArrayList
    foreach ($entry in $List) {
        $say, $how = $entry -split ' \| '
        [void]$open.Add([pscustomobject]@{ Say = $say; How = $how })
        Write-Host '   ' -NoNewline
        Write-Host """$name, $say""" -ForegroundColor White -NoNewline
        Write-Host $(if ($how) { "  ($how)" })
    }
    Write-Host "Say each of them once, also when nothing happens, with a short break after each."
    Skip-Log
    $result = [pscustomobject]@{ Part = $Part; Said = $List.Count; Heard = 0; Nameless = 0; Words = 0; Wrong = 0; Times = @(); Longest = 0.0; Misheard = @(); Missed = @() }
    $end = (Get-Date).AddSeconds($Patience)
    while ($open.Count) {
        if (-not ($line = Wait-Log '^(heard|ignored) ' ($end - (Get-Date)).TotalSeconds)) { break }
        if ((Get-Date) -gt $end) { break }
        if ($line.Text -match 'without my name$') { $result.Nameless++; Write-Host '    ... it heard a command, and missed the name' -ForegroundColor Red; continue }
        if ($line.Text -match 'not addressed to me$') { Write-Host '    ... it heard talk, and no name' -ForegroundColor DarkYellow; continue }
        if ($line.Text -notmatch '^heard +(?<ms>\d+) ms for (?<length>[\d.]+) s +(?:"(?<said>.*)"|for VoiceDash)(?<name> \(listening\))?' -or $Matches.name) { continue } # a noise, or only the name so far
        $ms, $length, $said = [int]$Matches.ms, [double]::Parse($Matches.length, [cultureinfo]::InvariantCulture), $Matches.said
        $phrase = $open | Sort-Object { if ($said) { (Measure-Wrong $_.Say $said) / @(Get-Words $_.Say).Count } else { 0 } } | Select-Object -First 1
        $open.Remove($phrase)
        $end = (Get-Date).AddSeconds($Patience)
        $result.Heard++; $result.Times += $ms; $result.Longest = [Math]::Max($result.Longest, $length)
        if ($said) {
            $count = @(Get-Words $phrase.Say).Count; $wrong = [Math]::Min($count, (Measure-Wrong $phrase.Say $said))
            $result.Words += $count; $result.Wrong += $wrong
            if ($wrong) { $result.Misheard += """$($phrase.Say)""$(if ($phrase.How) { " ($($phrase.How))" }) as ""$said""" }
        }
        Write-Host ("    heard after {0:0.00} s: {1}" -f ($ms / 1000), $said) -ForegroundColor Green
    }
    foreach ($phrase in $open) { $result.Missed += """$($phrase.Say)""$(if ($phrase.How) { " ($($phrase.How))" })"; Write-Host "    missed: $($phrase.Say)" -ForegroundColor Red }
    [void]$phrases.Add($result)
}

# Counts what VoiceDash takes for itself while nobody talks to it.
function Test-Others([string]$Part, [int]$Seconds) {
    Skip-Log
    $result = [pscustomobject]@{ Part = $Part; Seconds = $Seconds; Woken = 0; Talk = 0; Noise = 0 }
    $end = (Get-Date).AddSeconds($Seconds)
    while (($left = ($end - (Get-Date)).TotalSeconds) -gt -4) { # the last words may take a moment
        Write-Progress -Activity $Part -Status $(if ($left -gt 0) { "$([int]$left) seconds left" } else { 'Done, one moment' })
        if (-not ($line = Wait-Log '^(heard|ignored) ' 1)) { continue }
        if ($line.Text -like 'heard*') { $result.Woken++; Write-Host '    it took that for itself' -ForegroundColor Red }
        elseif ($line.Text -like '*no words') { $result.Noise++ } else { $result.Talk++ }
    }
    Write-Progress -Activity $Part -Completed
    Write-Host "    woken $($result.Woken) times"
    [void]$others.Add($result)
}

function Add-Check([string]$What, [string]$Result, [bool]$Good) {
    [void]$checks.Add([pscustomobject]@{ What = $What; Result = $Result; Good = $Good })
    Write-Host "    $Result" -ForegroundColor $(if ($Good) { 'Green' } else { 'Red' })
}

# When Windows has fewer or more microphones than before. Nothing when that doesn't happen.
function Wait-Microphones([scriptblock]$Until, [int]$Seconds) {
    $end = (Get-Date).AddSeconds($Seconds)
    while (-not (& $Until ([Win.Sound]::waveInGetNumDevs()))) { if ((Get-Date) -ge $end) { return }; Start-Sleep -Milliseconds 50 }
    Get-Date
}

function Get-Seconds([datetime]$From, [datetime]$To) { '{0:0.0} s' -f [Math]::Max(0.0, ($To - $From).TotalSeconds) }

function Save-Sheet {
    $page = @("# Microphone test, $($facts.Date)", '', '| | |', '|---|---|')
    foreach ($fact in $facts.Keys) { if ($fact -ne 'Date') { $page += "| $fact | $($facts[$fact]) |" } }
    if ($phrases.Count) {
        $page += '', '## Phrases for VoiceDash', '', '| | Said | Heard | Without the name | Words right | Recognized in: middle, longest | Longest phrase |', '|---|---:|---:|---:|---:|---:|---:|'
        foreach ($p in $phrases) {
            $times = @($p.Times | Sort-Object)
            $page += '| {0} | {1} | {2} | {3} | {4} | {5} | {6:0.0} s |' -f $p.Part, $p.Said, $p.Heard, $p.Nameless, $(if ($p.Words) { '{0:0}%' -f (100 * (1 - $p.Wrong / $p.Words)) } else { '-' }),
                $(if ($times.Count) { '{0:0.00} s, {1:0.00} s' -f ($times[[int][Math]::Floor($times.Count / 2)] / 1000), ($times[-1] / 1000) } else { '-' }), $p.Longest
        }
        $page += '', 'Recognizing starts 0.8 seconds after the last word: VoiceDash waits that long to be sure that you have finished.'
        $page += '"Without the name": it understood a command and ignored it, because the name was cut off or misheard.', ''
        foreach ($p in $phrases) { foreach ($m in $p.Missed) { $page += "- Missed, $($p.Part.ToLower()): $m" }; foreach ($m in $p.Misheard) { $page += "- Misheard, $($p.Part.ToLower()): $m" } }
    }
    if ($others.Count) {
        $page += '', '## Talk and noise that was not for VoiceDash', '', '| | Seconds | Woken | Talk it left alone | Noise taken for talk |', '|---|---:|---:|---:|---:|'
        foreach ($o in $others) { $page += "| $($o.Part) | $($o.Seconds) | $($o.Woken) | $($o.Talk) | $($o.Noise) |" }
    }
    if ($checks.Count) {
        $page += '', '## Coming, going and stopping', '', '| | | |', '|---|---|---|'
        foreach ($c in $checks) { $page += "| $($c.What) | $(if ($c.Good) { 'Good' } else { 'Not good' }) | $($c.Result) |" }
    }
    Set-Content -LiteralPath $Sheet -Value $page -Encoding utf8
    Write-Host ''
    Write-Host "The numbers are in $Sheet" -ForegroundColor Cyan
}

# ---------- the test ----------

function Test-OwnRuns {
    $mutex = $null
    $runs = [Threading.Mutex]::TryOpenExisting('Local\VoiceDash.SingleInstance', [ref]$mutex)
    if ($mutex) { $mutex.Dispose() }
    $runs
}
while (Test-OwnRuns) { [void](Read-Host 'Your own VoiceDash would answer too. Right-click its icon next to the clock, choose Exit VoiceDash, and press Enter') }

try {
    $models = New-Item -ItemType Directory (Join-Path $data 'models')
    # Saves downloading them. VoiceDash checks them as it does its own.
    Get-ChildItem (Join-Path $env:APPDATA 'VoiceDash\models') -File -ErrorAction SilentlyContinue | Where-Object Name -Match '^(ggml-.+\.bin|silero_vad\.onnx)$' | Copy-Item -Destination $models.FullName
    @{ SpeakReplies = $false; ClaudeEnabled = $false; LogHeardWords = $true; FullScreen = $false; StartMinimized = $false } | ConvertTo-Json | Set-Content (Join-Path $data 'settings.json') -Encoding ascii

    $before = $env:VOICEDASH_DATA
    $env:VOICEDASH_DATA = $data
    try { $app = Start-Process -FilePath $Exe -PassThru } finally { $env:VOICEDASH_DATA = $before }
    $line = Wait-Log '^VoiceDash .+ starts$' 60
    if (-not $line) { throw 'This VoiceDash is from before the test. Update it first.' }
    $facts.VoiceDash = $line.Text -replace '^VoiceDash | starts$'

    Write-Host ''
    Write-Host 'VoiceDash shows what it hears, keeps and sends. Accept that to go on.' -ForegroundColor Cyan
    $accepted = Wait-Log '^microphone Starting' 900
    if (-not $accepted) { throw 'The notice was not accepted.' }
    Write-Host 'It is getting ready. If it has to download the speech models first, this takes a few minutes.'
    while ($true) {
        $line = Wait-Log '^microphone (Listening|Unavailable)' 1800
        if (-not $line) { throw 'VoiceDash was not ready to listen after half an hour.' }
        if ($line.Text -like '*Listening') { break }
        Write-Host 'It has no microphone, or could not start. Read what it says. The test goes on by itself when it listens.' -ForegroundColor Yellow
    }
    $facts['From accepting until it listens'] = Get-Seconds $accepted.At $line.At
    $facts.'Microphone and room' = (Read-Host 'It listens. In a few words, which microphone and what kind of room? For example: headset, quiet room') -replace '\|', '/'

    if (Start-Part '1. As you would normally talk to it' 'Six phrases, from where you usually sit.') {
        Test-Phrases 'Normal' 'what time is it', "what's the date", 'set a timer for two hours', 'cancel the timer', 'remind me to water the plants tomorrow at nine', 'how much battery do I have'
    }
    if (Start-Part '2. Across the room' 'Look at the four phrases below after pressing Enter, and then say them from about three meters away.') {
        Test-Phrases 'Three meters away' 'what time is it', "what's the date", 'set a timer for two hours', 'cancel the timer' -Patience 45
    }
    if (Start-Part '3. With noise' 'Turn on a fan, music or a television, as loud as it sometimes is with you.') {
        Test-Phrases 'With noise' 'what time is it', "what's the date", 'set a timer for two hours', 'cancel the timer' -Patience 30
    }
    if (Start-Part '4. Other ways to talk' 'Turn the noise off again. Seven phrases, and behind each of them how to say it.') {
        Test-Phrases 'Other ways' 'what time is it | quietly', "what's the date | fast", 'remind me to water the plants tomorrow at nine | slowly, with a short break now and then',
            'remind me to call the dentist on Monday at ten and to bring the insurance card, the old pictures and the list with all my questions | in one go, it is long on purpose',
            "how much battery do I have | say only ""$name"", wait until the screen says ""Go ahead"", and then the rest",
            'cancel the timer | without the name: press Ctrl + Alt + Space first', 'set a timer for two hours | with "I think so" right before it, without a break' -Patience 30
    }
    if (Start-Part '5. Talk that is not for it' 'After pressing Enter, read the text aloud, at your own speed. Half a minute.') {
        Write-Host '    The train was late again this morning, so we walked along the river to the market. A woman sold warm bread, and her dog'
        Write-Host '    slept under the table. We talked about the weather, the holidays and the price of coffee. Later it began to rain, and'
        Write-Host '    everybody ran for the nearest door. Nobody had an umbrella, and that was the best part of the day.'
        Test-Others 'Reading aloud' 30
    }
    if (Start-Part '6. Words that sound like the name' 'After pressing Enter, read the sentences aloud, with a short break after each.') {
        foreach ($sentence in 'Wayne, come over here.', 'Do win this one for me.', 'The drain is blocked again.', 'They went down the lane.') { Write-Host "    $sentence" }
        Test-Others 'Four sentences with sound-alikes' 20
    }
    if (Start-Part '7. Television' 'Turn on a television, a video or a podcast in which people talk. One minute, in which you say nothing.') { Test-Others 'Television' 60 }
    if (Start-Part '8. Typing' 'Type on your keyboard for a quarter of a minute, in another window, and say nothing.') { Test-Others 'Typing' 15 }

    if (Start-Part '9. Emergency stop in the middle of a phrase' 'You start a phrase, and press the red button "Emergency stop" in VoiceDash while you are still talking. Put the mouse on it already.') {
        for ($again = 0; $again -lt 3; $again++) {
            Skip-Log
            Write-Host "    ""$name, remind me to water the plants tomorrow at nine and again the day after"""
            $line = Wait-Log '^(microphone Muted|heard )' 60
            if (-not $line) { Add-Check 'Emergency stop' 'not tested: it was not pressed' $false; break }
            if ($line.Text -notlike 'heard*') {
                $still = Wait-Log '^heard ' 5
                Add-Check 'Emergency stop while you talk' $(if ($still) { 'the phrase still counted' } else { 'nothing of the phrase was heard' }) (-not $still)
                Write-Host 'Now press Resume.'
                if (-not (Wait-Log '^microphone Listening' 120)) { Add-Check 'Resume' 'it does not listen again' $false; break }
                Test-Phrases 'After Emergency stop' 'what time is it'
                break
            }
            Write-Host 'That was too late: it had heard everything. Once more, and press the button sooner.'
        }
    }
    if (Start-Part '10. Unplug it' 'You unplug the microphone, or switch the headset off, and a moment later you plug it in again. Skip this if it is built in.') {
        $count = [Win.Sound]::waveInGetNumDevs()
        Skip-Log
        Write-Host 'Unplug it now.'
        $at = Wait-Microphones { param($now) $now -lt $count } 60
        if (-not $at) { Add-Check 'Unplugged' 'not tested: Windows still has as many microphones' $false }
        else {
            $line = Wait-Log '^microphone (Unavailable|changed)' 20
            if ($line) { Add-Check 'Unplugged' "noticed after $(Get-Seconds $at $line.At)$(if ($line.Text -like '*changed') { ', and went on with another one' })" $true }
            else { Add-Check 'Unplugged' 'not noticed within 20 seconds' $false }
            Write-Host 'Plug it in again.'
            $at = Wait-Microphones { param($now) $now -ge $count } 180
            $line = if ($at) { Wait-Log '^microphone (Listening|changed)' 30 }
            if ($line) { Add-Check 'Plugged in again' "hears again after $(Get-Seconds $at $line.At)" $true }
            else { Add-Check 'Plugged in again' 'no change within 30 seconds (or Windows stayed with another one)' $false }
            Test-Phrases 'After plugging it in again' 'what time is it'
        }
    }
    if (Start-Part '11. Another microphone' 'Only with two of them. After pressing Enter, choose the other one in Windows: Settings > System > Sound > Input.') {
        Skip-Log
        $line = Wait-Log '^microphone (changed|Listening)' 120
        Add-Check 'Another one chosen in Windows' $(if ($line) { 'VoiceDash went along' } else { 'no change within two minutes' }) ([bool]$line)
        Test-Phrases 'With the other microphone' 'what time is it'
    }
    if (Start-Part '12. Sleep' 'Only if nothing else needs the PC now. Put it to sleep, wake it after ten seconds and sign in. Then press Enter here.') {
        Test-Phrases 'After sleep' 'what time is it'
    }
    if (Start-Part '13. Not allowed by Windows' 'After pressing Enter, turn off "Let desktop apps access your microphone" in Windows: Settings > Privacy & security > Microphone.') {
        Skip-Log
        $line = Wait-Log '^microphone Unavailable' 120
        Add-Check 'Not allowed by Windows' $(if (-not $line) { 'not noticed within two minutes' } elseif ($line.Text -like '*blocked by Windows') { 'VoiceDash says so' } else { 'VoiceDash says that there is no microphone' }) ($line.Text -like '*blocked by Windows')
        Write-Host 'Turn it on again, and leave it on.'
        $line = Wait-Log '^microphone Listening' 300
        Add-Check 'Allowed again' $(if ($line) { 'hears again by itself' } else { 'still does not hear' }) ([bool]$line)
    }
}
finally {
    if ($app -and -not $app.HasExited) { [void]$app.CloseMainWindow(); if (-not $app.WaitForExit(15000)) { $app.Kill(); $app.WaitForExit() } }
    $errors = Join-Path $data 'errors.log'
    if ((Test-Path -LiteralPath $errors) -and ($count = @(Get-Content -LiteralPath $errors | Where-Object { $_ -like '`[*' }).Count)) { $facts.'Written to errors.log' = "$count $(if (-not $Keep) { '(run the test with -Keep to read them)' })".Trim() }
    if ($phrases.Count + $others.Count + $checks.Count) { Save-Sheet }
    if ($Keep) { Write-Host "The data folder of the test is $data" } elseif (Test-Path -LiteralPath $data) { Remove-Item -LiteralPath $data -Recurse -Force }
    Write-Host 'You can start your own VoiceDash again.'
}
