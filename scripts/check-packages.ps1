<#
.SYNOPSIS
  Fails when a package VoiceDash uses, directly or through another one, has a known security problem.
#>
$ErrorActionPreference = 'Stop'
$report = dotnet list (Join-Path $PSScriptRoot '..\VoiceDash.sln') package --vulnerable --include-transitive --format json
if ($LASTEXITCODE -ne 0) { $report | Write-Host; throw 'The package list could not be made.' }
$projects = ($report -join "`n" | ConvertFrom-Json).projects
if (-not $projects) { throw 'The package list is empty.' }
$found = foreach ($project in $projects) {
    foreach ($framework in $project.frameworks) {
        foreach ($package in @($framework.topLevelPackages) + @($framework.transitivePackages)) {
            foreach ($problem in $package.vulnerabilities) {
                "$(Split-Path $project.path -Leaf): $($package.id) $($package.resolvedVersion) $($problem.severity) $($problem.advisoryurl)"
            }
        }
    }
}
if ($found) { $found | Sort-Object -Unique | Write-Host; exit 1 }
Write-Host "No known problems in the packages of $($projects.Count) projects."
