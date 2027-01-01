<#
.SYNOPSIS
  Builds the installer and the update package of one version, with their hashes and the list of what's in them (SBOM).
.DESCRIPTION
  The release workflow runs this on a tag. Run it by hand to try an installer. It publishes nothing.
  Without -AzureSigningFile the files aren't signed, and Windows warns whoever downloads them.
.PARAMETER PackageId
  The app goes to a folder of this name in %LocalAppData%. Not "VoiceDash": test-local-coder.ps1 keeps its results there,
  and uninstalling deletes the whole folder. Another name makes an installer that lives beside a normal VoiceDash, for testing.
.EXAMPLE
  ./scripts/build-release.ps1 -Version 1.2.0 -Output C:\temp\release
#>
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$')][string]$Version,
    [Parameter(Mandatory)][string]$Output,
    [string]$PackageId = 'VoiceDashApp',
    [string]$ReleaseNotes,
    [string]$AzureSigningFile,
    [switch]$SkipSbom
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$app = Join-Path $root 'src\VoiceDash.App\VoiceDash.App.csproj'
$work = Join-Path ([System.IO.Path]::GetTempPath()) "voicedash-release-$PID"
function Invoke-Step([string]$What, [scriptblock]$Command) {
    Write-Host "== $What"
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "$What failed." }
}
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if (Test-Path (Join-Path $Output "$PackageId-$Version-full.nupkg")) { throw "Version $Version is already in $Output." }
$null = New-Item -ItemType Directory -Force $Output, $work
Push-Location $root # the versions of the tools are in .config/dotnet-tools.json
try {
    Invoke-Step 'Tools' { dotnet tool restore }
    # Its own output folder: the usual one may hold a VoiceDash that's running.
    Invoke-Step 'Publish' {
        dotnet publish $app -c Release -r win-x64 --self-contained -p:RestoreLockedMode=true "-p:ReleaseVersion=$Version" "-p:OutputPath=$work\build\" -p:DebugType=none -o "$work\app"
    }
    # Speech recognition brings its files for every system along; only Windows x64 is published.
    foreach ($other in 'win-x86', 'win-arm64', 'vulkan\linux-x64') { Remove-Item "$work\app\runtimes\$other" -Recurse -Force -ErrorAction SilentlyContinue }
    Remove-Item "$work\app\*.lib", "$work\app\runtimes\win-x64\native\*.lib" -ErrorAction SilentlyContinue # for C++ developers
    foreach ($file in 'LICENSE', 'THIRD_PARTY_NOTICES.md', 'PRIVACY.md') {
        if (Test-Path $file) { Copy-Item $file "$work\app" }
    }
    $pack = @('pack', '--packId', $PackageId, '--packTitle', $(if ($PackageId -eq 'VoiceDashApp') { 'VoiceDash' } else { $PackageId }), '--packAuthors', 'VoiceDash', '--packVersion', $Version,
        '--packDir', "$work\app", '--mainExe', 'VoiceDash.exe', '--runtime', 'win-x64', '--outputDir', $Output,
        '--delta', 'None', '--noPortable', '--shortcuts', 'StartMenuRoot',
        # Recognizing speech, Piper and llama.cpp need Microsoft's C++ runtime, which a new Windows doesn't have. Older ones than this crash.
        '--framework', 'vcredist144-x64')
    if ($ReleaseNotes) { $pack += '--releaseNotes', $ReleaseNotes }
    if ($AzureSigningFile) { $pack += '--azureTrustedSignFile', $AzureSigningFile }
    Invoke-Step 'Installer' { dotnet vpk --yes --skip-updates --legacyConsole @pack }
    if (-not $SkipSbom) {
        Invoke-Step 'SBOM' {
            dotnet dotnet-CycloneDX $app --recursive --framework net10.0-windows10.0.19041.0 --runtime win-x64 --disable-package-restore --output $Output `
                --filename "$PackageId-$Version.cdx.json" --output-format Json --set-name VoiceDash --set-version $Version --spec-version 1.6
        }
    }
    if ($AzureSigningFile) {
        $signature = Get-AuthenticodeSignature (Join-Path $Output "$PackageId-win-Setup.exe")
        if ($signature.Status -ne 'Valid') { throw "The installer's signature is $($signature.Status)." }
    }
    Get-ChildItem $Output -File | Where-Object { $_.Name -match '(-Setup\.exe|\.nupkg|\.cdx\.json)$|^releases\..*\.json$' } | Sort-Object Name | ForEach-Object {
        "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)"
    } | Set-Content (Join-Path $Output 'SHA256SUMS.txt') -Encoding ascii
}
finally {
    Pop-Location
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
Get-ChildItem $Output -File | ForEach-Object { '{0,8:N1} MB  {1}' -f ($_.Length / 1MB), $_.Name } | Write-Host
