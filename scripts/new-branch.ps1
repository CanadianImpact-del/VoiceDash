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
$ErrorActionPreference = 'Stop'

$slug = ($Name.ToLowerInvariant() -replace '[^a-z0-9]+', '-').Trim('-')
if ($slug.Length -gt 50) { $slug = $slug.Substring(0, 50).TrimEnd('-') }
if (-not $slug) { throw 'The name needs at least one letter or number.' }
$branch = "$Kind/$slug"

if (git status --porcelain) { throw 'You have uncommitted changes. Commit or stash them first.' }

$hasRemote = [bool](git remote)
git checkout main
if ($hasRemote) { git pull --ff-only origin main }

git rev-parse --verify --quiet "refs/heads/$branch" | Out-Null
if ($LASTEXITCODE -eq 0) { throw "Branch $branch already exists." }

git checkout -b $branch
if ($hasRemote -and -not $NoPush) { git push -u origin $branch }

Write-Host "On $branch. Commit your work, push, then open a pull request into main. CI runs on every push."
