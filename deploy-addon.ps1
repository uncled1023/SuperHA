<#
.SYNOPSIS
    Builds the SuperHA add-on and (optionally) copies it into Home Assistant's local add-ons folder.

.DESCRIPTION
    Publishes src/SuperHA.Server into addon/superha/app, so the add-on image only copies
    ready-made binaries (no .NET SDK or compiling on the HA machine).

    To install on HA OS: run the Samba share or Advanced SSH add-on so the "addons" share is
    reachable, then pass -Target. In HA: Settings > Add-ons > Add-on store > (⋮) Check for updates >
    "Local add-ons" > SuperHA > Install. After later deploys, use Rebuild on the add-on's page
    (or bump version in addon/superha/config.yaml).

.EXAMPLE
    ./deploy-addon.ps1                                         # build only
    ./deploy-addon.ps1 -Target \\homeassistant.local\addons    # build and copy to HA
#>
[CmdletBinding()]
param(
    [string] $Target
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$addon = Join-Path $PSScriptRoot 'addon/superha'
$app = Join-Path $addon 'app'
if (Test-Path $app) { Remove-Item $app -Recurse -Force }

dotnet publish src/SuperHA.Server -c Release -o $app -p:UseAppHost=false
if ($LASTEXITCODE) { throw 'Publish failed.' }

# Keep only the Linux native libraries the add-on can use (aarch64 / amd64).
Get-ChildItem (Join-Path $app 'runtimes') -Directory -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -notin 'linux-arm64', 'linux-x64' } |
    Remove-Item -Recurse -Force
Get-ChildItem $app -Filter '*.pdb' | Remove-Item -Force

$size = (Get-ChildItem $app -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
Write-Host ("Add-on built in {0} ({1:N1} MB)" -f $addon, $size) -ForegroundColor Green

if ($Target) {
    $dest = Join-Path $Target 'superha'
    if (-not (Test-Path $Target)) { throw "Can't reach $Target. Is the Samba share add-on running?" }
    if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
    Copy-Item $addon $dest -Recurse
    Write-Host "Copied to $dest. In HA, open the add-on store, Check for updates, then install or Rebuild SuperHA." -ForegroundColor Green
}
