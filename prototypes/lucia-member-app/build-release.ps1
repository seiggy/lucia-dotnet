<#
.SYNOPSIS
Builds a Velopack release of the Lucia member app for Windows.

.DESCRIPTION
Publishes a self-contained win-x64 build and packs it with Velopack into .\Releases: the
installer (LuciaMemberApp-win-Setup.exe), the full and delta packages, and releases.win.json.
Copy the contents of .\Releases into the server's member-app folder (MemberApp:ReleasesPath,
default <app>/member-app). The portal then offers the installer, and installed apps update
from that folder.

.PARAMETER Version
The SemVer release version. Each release must be higher than the one before.

.PARAMETER FeedUrl
Optional. Pins the update feed in the packaged update.json. Without it, the app updates from
the Lucia server it is paired with.
#>
param(
    [Parameter(Mandatory)][string]$Version,
    [string]$FeedUrl
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$publish = Join-Path $PSScriptRoot 'publish'
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }

dotnet publish LuciaMemberApp\LuciaMemberApp.csproj -c Release -f net11.0-windows -r win-x64 --self-contained -p:Version=$Version -o $publish
if ($LASTEXITCODE) { throw 'dotnet publish failed.' }

# null tells the app to update from the server it is paired with.
@{ feedUrl = if ($FeedUrl) { $FeedUrl } else { $null } } | ConvertTo-Json | Set-Content (Join-Path $publish 'update.json')

dnx vpk -y -- pack -u LuciaMemberApp -v $Version -p $publish -e LuciaMemberApp.exe -r win-x64 --packTitle 'Lucia' --noPortable -i LuciaMemberApp\Assets\lucia.ico -o (Join-Path $PSScriptRoot 'Releases')
if ($LASTEXITCODE) { throw 'vpk pack failed.' }

# Keep the newest full package; older ones only add size to the server image.
Get-ChildItem Releases -Filter '*-full.nupkg' | Sort-Object LastWriteTime -Descending | Select-Object -Skip 1 | Remove-Item
Write-Host "Release $Version is in $(Join-Path $PSScriptRoot 'Releases')"
