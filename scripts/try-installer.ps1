<#
.SYNOPSIS
  Uses an installer as somebody would who downloaded it: installs, starts and talks to VoiceDash, goes back a version, updates, repairs, uninstalls.
.DESCRIPTION
  The Installer workflow runs this on a fresh Windows, for every release before there's a draft of it. To run it by hand, build two
  versions with build-release.ps1 and -PackageId VoiceDashInstallTest, which live beside a normal VoiceDash, and exit your own first.
  The data goes to a folder of its own. VoiceDash hears a recording, spoken by a voice of Windows, instead of a microphone.
.PARAMETER Release
  The folder with the version to try, as build-release.ps1 made it.
.PARAMETER Before
  The same with an earlier version, to go back to and to update from.
.PARAMETER ThrowAway
  Only for a PC that's thrown away afterwards: takes Microsoft's C++ runtime off first, because a new PC doesn't have it.
.EXAMPLE
  ./scripts/try-installer.ps1 -Release C:\temp\new -Before C:\temp\old
#>
param(
    [Parameter(Mandatory)][string]$Release,
    [Parameter(Mandatory)][string]$Before,
    [switch]$ThrowAway
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Speech

$setup = (Get-Item (Join-Path $Release '*-win-Setup.exe')).FullName
$olderSetup = (Get-Item (Join-Path $Before '*-win-Setup.exe')).FullName
$id = (Split-Path $setup -Leaf) -replace '-win-Setup\.exe$'
$folder = Join-Path $env:LOCALAPPDATA $id
$work = Join-Path ([System.IO.Path]::GetTempPath()) "voicedash-try-$PID"
$log = "$work\data\voice.log"
$runtime = "$env:SystemRoot\System32\msvcp140.dll"

function Get-Package([string]$From) { (Get-Content (Join-Path $From 'releases.win.json') -Raw | ConvertFrom-Json).Assets | Where-Object Type -eq 'Full' }
function Get-Entry { Get-ItemProperty "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$id" -ErrorAction SilentlyContinue }
function Get-Shortcut { Get-ChildItem ([Environment]::GetFolderPath('Programs')) -Filter *.lnk | Where-Object { (New-Object -ComObject WScript.Shell).CreateShortcut($_.FullName).TargetPath -like "$folder\*" } }
function Get-Runtime {
    $list = 'Microsoft\Windows\CurrentVersion\Uninstall\*'
    Get-ItemProperty "HKLM:\SOFTWARE\$list", "HKLM:\SOFTWARE\WOW6432Node\$list" |
        Where-Object { $_.DisplayName -match '^Microsoft Visual C\+\+ (?=.*x64).*(Redistributable|Minimum|Additional)' -and $_.DisplayVersion -like '14.*' }
}
# What Windows wrote down about VoiceDash crashing since this began.
function Get-Crash { Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = '.NET Runtime'; StartTime = $began } -ErrorAction SilentlyContinue | Where-Object Message -match 'VoiceDash' | ForEach-Object Message }
function Get-Running { Get-Process VoiceDash -ErrorAction SilentlyContinue | Where-Object Path -like "$folder\*" }

function Wait-For([string]$What, [int]$Seconds, [scriptblock]$Look) {
    $end = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $end) {
        if ($found = & $Look) { return $found }
        Start-Sleep -Milliseconds 250
    }
    throw "Not within $Seconds seconds: $What"
}

# ---------- VoiceDash's window, as a screen reader sees it ----------

$everything = New-Object System.Windows.Automation.CacheRequest
$everything.TreeFilter = [System.Windows.Automation.Automation]::RawViewCondition
function Find-All([string]$Type, [string]$Name) {
    $condition = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty), ([System.Windows.Automation.ControlType]::$Type)
    if ($Name) { $condition = New-Object System.Windows.Automation.AndCondition $condition, (New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty), $Name) }
    $active = $everything.Activate()
    try {
        foreach ($program in Get-Running) {
            $own = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ProcessIdProperty), $program.Id
            foreach ($window in [System.Windows.Automation.AutomationElement]::RootElement.FindAll('Children', $own)) { $window.FindAll('Descendants', $condition) }
        }
    }
    catch [System.Windows.Automation.ElementNotAvailableException] { } # it changed meanwhile
    finally { $active.Dispose() }
}
function Find-One([string]$Type, [string]$Name) {
    # One that's shown: every line of the conversation has an Approve button, which is hidden and has no size unless the line asks for it.
    Wait-For "$Type '$Name' on the screen" 60 { Find-All $Type $Name | Where-Object { $_.Current.IsEnabled -and $_.Current.BoundingRectangle.Width -gt 0 } | Select-Object -Last 1 }
}
function Push-Button([string]$Name) {
    $button = Find-One Button $Name
    Start-Sleep 1 # a question doesn't take a click in the first moment
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Send-Words([string]$Words) {
    (Find-One Edit 'Type a command').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Words)
    Push-Button 'Send'
}
function Wait-Text([string]$Pattern, [int]$Seconds = 30) {
    Wait-For "a text like '$Pattern'" $Seconds { Find-All Text | ForEach-Object { $_.Current.Name } | Where-Object { $_ -match $Pattern } | Select-Object -Last 1 }
}

# ---------- what it wrote down ----------

$script:read = 0 # lines of voice.log that were looked at already
function Wait-Log([string]$Pattern, [int]$Seconds) {
    Wait-For "a line like '$Pattern' in voice.log" $Seconds {
        $lines = @(Get-Content $log -ErrorAction SilentlyContinue)
        for ($i = $script:read; $i -lt $lines.Count; $i++) {
            if ($lines[$i] -match $Pattern) { $script:read = $i + 1; return $lines[$i] }
        }
    }
}
function Wait-Start([string]$Version) {
    $null = Wait-Log " VoiceDash $([regex]::Escape($Version))(\+\S*)? starts$" 120
    $null = Find-One Edit 'Type a command'
    $file = (Get-Running).Path
    if ($file -ne "$folder\current\VoiceDash.exe") { throw "It's running from $file." }
}

function Invoke-Setup([string]$File) {
    $run = Start-Process $File "--silent --log `"$work\setup.log`"" -Wait -PassThru
    if ($run.ExitCode -ne 0) { throw "$(Split-Path $File -Leaf) ended with $($run.ExitCode)." }
    if (-not (Test-Path "$folder\current\VoiceDash.exe")) { throw "There's no VoiceDash in $folder." }
}

function Uninstall {
    # As Windows does it from its list of programs. The last thing the uninstaller does needs a console of its own, or it waits for ever.
    $null = (Get-Entry).QuietUninstallString -match '^"(?<file>[^"]+)" (?<arguments>.+)$'
    Start-Process $Matches.file $Matches.arguments -Wait
}

function Invoke-Step([string]$What, [scriptblock]$Do) {
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    $more = & $Do
    Write-Host ('{0,6:0.0} s  {1}{2}' -f $clock.Elapsed.TotalSeconds, $What, $(if ($more) { ": $more" }))
}

$new, $old = (Get-Package $Release), (Get-Package $Before)
if (Test-Path $folder) { throw "$folder is there already. Uninstall it first." }
if (Get-Process VoiceDash -ErrorAction SilentlyContinue) { throw 'Exit your own VoiceDash first: only one can run.' }
$null = New-Item -ItemType Directory -Force "$work\feed", "$work\data"
$began = Get-Date
$env:VOICEDASH_DATA, $env:VOICEDASH_UPDATES, $env:VOICEDASH_TEST_WAV = "$work\data", "$work\feed", "$work\talk.wav"
try {
    Invoke-Step 'The files are the ones that were built' {
        foreach ($from in $Release, $Before) {
            foreach ($line in Get-Content (Join-Path $from 'SHA256SUMS.txt')) {
                $hash, $name = $line -split '  ', 2
                if ((Get-FileHash (Join-Path $from $name) -Algorithm SHA256).Hash -ne $hash) { throw "$name isn't the file that was built." }
            }
        }
    }

    # As on the page with the releases: both versions can be had.
    Copy-Item (Join-Path $Release $new.FileName), (Join-Path $Before $old.FileName) "$work\feed"
    @{ Assets = @($new, $old) } | ConvertTo-Json -Depth 5 | Set-Content "$work\feed\releases.win.json" -Encoding ascii
    $voice = New-Object System.Speech.Synthesis.SpeechSynthesizer
    $voice.SetOutputToWaveFile("$work\talk.wav", (New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo 16000, 'Sixteen', 'Mono'))
    $talk = New-Object System.Speech.Synthesis.PromptBuilder
    # It goes on for two minutes, longer than any version runs here. So something is being said and understood whatever else happens, also when it closes.
    foreach ($time in 1..30) { $talk.AppendBreak([TimeSpan]::FromSeconds(2)); $talk.AppendText('Dwayne, what time is it?') }
    $talk.AppendBreak([TimeSpan]::FromSeconds(2))
    $voice.Speak($talk)
    $voice.Dispose()

    if ($ThrowAway) {
        Invoke-Step 'This PC has no C++ runtime, like a new one' {
            # The package first, and then its parts, which stay when another program wants them too. Visual Studio on GitHub's PCs does.
            foreach ($entry in Get-Runtime | Sort-Object { [bool]$_.WindowsInstaller }) {
                if ($entry.QuietUninstallString) { $null = cmd /c "$($entry.QuietUninstallString) /norestart" }
                else { Start-Process msiexec "/x $($entry.PSChildName) /qn /norestart IGNOREDEPENDENCIES=ALL" -Wait }
                $entry.DisplayName
            }
            # What's left is in use, or counted as shared. The ones with clr0400 in their name belong to Windows.
            Get-Item "$env:SystemRoot\System32\*140*.dll" | Where-Object Name -match '^(msvcp|vcruntime|concrt|vccorlib)140(?!.*clr0400)' | Rename-Item -NewName { "$($_.Name).away" }
            if ((Test-Path $runtime) -or (Get-Runtime)) { throw "It's still there: $((Get-Runtime).DisplayName -join ', ')" }
        }
    }

    Invoke-Step "Install $($new.Version)" {
        Invoke-Setup $setup
        if ((Get-Entry).DisplayVersion -ne $new.Version) { throw "Windows lists version $((Get-Entry).DisplayVersion)." }
        if (-not (Test-Path $runtime)) { throw 'The C++ runtime is missing.' }
        "C++ runtime $((Get-Item $runtime).VersionInfo.ProductVersion)"
    }
    Invoke-Step 'First start, from the Start menu: it asks before it listens' {
        Start-Process (Get-Shortcut).FullName
        $null = Find-One Button 'Start listening'
        if (Select-String 'microphone Listening' $log -Quiet) { throw 'It listened before it was allowed to.' }
        Push-Button 'Start listening'
        Wait-Start $new.Version
        foreach ($part in (Get-Running).Modules | Where-Object ModuleName -in 'coreclr.dll', 'wpfgfx_cor3.dll') {
            if ($part.FileName -notlike "$folder\*") { throw "$($part.FileName) isn't its own. A PC without .NET doesn't have it." }
        }
    }
    Invoke-Step 'It downloads its speech model and understands what it hears' {
        $null = Wait-Log 'microphone Listening' 300
        $heard = (Wait-Log ' heard ' 120) -replace '^.* heard +'
        if ([int]($heard -replace ' ms.*') -gt 15000) { throw "It understood after $heard. Nobody waits that long." } # this PC may have no graphics card
        $heard
    }
    Invoke-Step 'It remembers something' {
        Send-Words 'remember that the test bike is blue'
        Wait-Text 'bike is blue'
    }
    Invoke-Step "Go back to $($old.Version)" {
        Send-Words 'go back to the previous version'
        $null = Wait-Text "Go back from VoiceDash .* to $([regex]::Escape($old.Version))"
        Push-Button 'Approve'
        Wait-Start $old.Version
        if ($crash = Get-Crash) { throw "It crashed when it closed: $crash" } # the new version: it's the one that closed here
        Send-Words 'what do you know about the test bike'
        Wait-Text 'bike is blue'
    }
    Invoke-Step 'A package that was changed on the way is refused' {
        $package = "$work\feed\$($new.FileName)"
        $bytes = [System.IO.File]::ReadAllBytes($package)
        $middle = [int]($bytes.Length / 2)
        $bytes[$middle] = $bytes[$middle] -bxor 1
        [System.IO.File]::WriteAllBytes($package, $bytes)
        Send-Words 'update yourself'
        Push-Button 'Approve'
        $null = Wait-Text "I'm staying on this version" 60
        $bytes[$middle] = $bytes[$middle] -bxor 1
        [System.IO.File]::WriteAllBytes($package, $bytes)
    }
    Invoke-Step "Update to $($new.Version)" {
        Send-Words 'update yourself'
        $null = Wait-Text "Update from VoiceDash .* to $([regex]::Escape($new.Version))"
        Push-Button 'Approve'
        Wait-Start $new.Version
        Send-Words 'what do you know about the test bike'
        Wait-Text 'bike is blue'
    }
    Invoke-Step "Without its help, as if it didn't start any more: the installer of $($old.Version) goes back too" {
        Invoke-Setup $olderSetup
        Start-Process (Get-Shortcut).FullName
        Wait-Start $old.Version
        Send-Words 'what do you know about the test bike'
        Wait-Text 'bike is blue'
    }
    Invoke-Step 'Uninstall, while it runs: the program goes, the data stays' {
        Uninstall
        $null = Wait-For 'everything gone' 60 { -not (Get-Running) -and -not (Test-Path "$folder\current") -and -not (Get-Entry) -and -not (Get-Shortcut) }
        if (-not (Test-Path "$work\data\history.db")) { throw 'The data is gone too.' }
    }
}
catch {
    Write-Host "`n$_`n$($_.ScriptStackTrace)"
    Write-Host "`nOn the screen: $((Find-All Text | ForEach-Object { $_.Current.Name } | Select-Object -Unique) -join ' | ')"
    Get-Crash | Write-Host
    foreach ($file in "$work\setup.log", "$env:LOCALAPPDATA\velopack\velopack_$id.log", $log, "$work\data\errors.log") {
        Write-Host "`n$(Split-Path $file -Leaf):"
        Get-Content $file -Tail 30 -ErrorAction SilentlyContinue | Write-Host
    }
    throw
}
finally {
    Get-Running | Stop-Process -Force
    if (Get-Entry) { Uninstall }
    Start-Sleep 1
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
