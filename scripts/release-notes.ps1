<#
.SYNOPSIS
  Writes the release notes of one version: its part of CHANGELOG.md, and how to check the download.
#>
param([Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$Output, [switch]$Signed)
$ErrorActionPreference = 'Stop'
$text = [System.IO.File]::ReadAllText((Join-Path (Split-Path $PSScriptRoot) 'CHANGELOG.md')) -replace "`r", ''
$found = [regex]::Match($text, "(?ms)^## $([regex]::Escape($Version))( - \S+)?\n(?<notes>.*?)(?=^## |\z)")
if (-not $found.Success -or -not $found.Groups['notes'].Value.Trim()) { throw "CHANGELOG.md has nothing under a heading '## $Version'." }
$signature = if ($Signed) { 'The installer is signed.' } else {
    '**This build is unsigned.** Windows shows a warning for it, because it can''t tell who made it. Check the file before you run it, as below.'
}
$notes = @"
$($found.Groups['notes'].Value.Trim())

## Checking the download

$signature

- Its SHA-256 hash is in ``SHA256SUMS.txt``. In PowerShell: ``Get-FileHash VoiceDashApp-win-Setup.exe``
- That GitHub built it from this repository's source: ``gh attestation verify VoiceDashApp-win-Setup.exe --repo CanadianImpact-del/VoiceDash``
- What's in it: ``VoiceDashApp-$Version.cdx.json``, a CycloneDX SBOM
"@
[System.IO.File]::WriteAllText($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output), $notes, (New-Object System.Text.UTF8Encoding $false))
