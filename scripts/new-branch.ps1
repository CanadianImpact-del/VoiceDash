<#
.SYNOPSIS
  Starts a branch for a new feature from the latest main.
.EXAMPLE
  .\scripts\new-branch.ps1 "wake word tuning"
  .\scripts\new-branch.ps1 "tray icon crash" -Kind fix
#>
param(
    [Parameter(Mandatory = $true, Position = 0)][string]$Name,
    [ValidateSet('feature', 'fix', 'experiment')][string]$Kind = 'feature',
    [switch]$NoPush
)
# git writes normal progress to stderr; Windows PowerShell would treat that as an error under 'Stop'.
$ErrorActionPreference = 'Continue'

function Invoke-Git {
    git @args 2>&1 | ForEach-Object { "$_" } | Write-Host
    if ($LASTEXITCODE -ne 0) { throw "git $($args -join ' ') failed (exit $LASTEXITCODE)." }
}

$slug = ($Name.ToLowerInvariant() -replace '[^a-z0-9]+', '-').Trim('-')
if ($slug.Length -gt 50) { $slug = $slug.Substring(0, 50).TrimEnd('-') }
if (-not $slug) { throw 'The name needs at least one letter or number.' }
$branch = "$Kind/$slug"

if (git status --porcelain) { throw 'You have uncommitted changes. Commit or stash them first.' }

$hasRemote = [bool](git remote)
Invoke-Git checkout main
if ($hasRemote) { Invoke-Git pull --ff-only origin main }

git rev-parse --verify --quiet "refs/heads/$branch" | Out-Null
if ($LASTEXITCODE -eq 0) { throw "Branch $branch already exists." }

Invoke-Git checkout -b $branch
if ($hasRemote -and -not $NoPush) { Invoke-Git push -u origin $branch }

Write-Host "On $branch. Commit your work, push, then open a pull request into main. CI runs on every push."
