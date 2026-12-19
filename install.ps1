<#
  install.ps1 - RitschyMirrorZHCN offline local install on any Windows PC.
  Copies the publish output to %LOCALAPPDATA%\RitschyMirrorZHCN and creates Start Menu
  plus optional login-autostart shortcuts. This build is fully offline: it makes
  NO network connections, opens NO HTTP listener and changes NO firewall/URL-ACL.

  Usage:
    powershell -ExecutionPolicy Bypass -File install.ps1                 # with login autostart
    powershell -ExecutionPolicy Bypass -File install.ps1 -NoAutostart    # shortcuts only

  ASCII-only (Windows PowerShell 5.1 reads no-BOM .ps1 in the ANSI code page).
#>
[CmdletBinding()]
param(
    [switch]$NoAutostart
)
$ErrorActionPreference = "Stop"
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $dir "publish"
$exeSrc = Join-Path $src "RitschyMirrorZHCN.exe"
if (-not (Test-Path $exeSrc)) { throw "publish/RitschyMirrorZHCN.exe not found - run publish.ps1 first." }

$dest = Join-Path $env:LOCALAPPDATA "RitschyMirrorZHCN"
New-Item -ItemType Directory -Force -Path $dest | Out-Null

# Copy files; never overwrite existing user config on update.
$keep = @("mirror_config.json", "app_settings.json")
Get-ChildItem $src -File | ForEach-Object {
    $target = Join-Path $dest $_.Name
    if (($keep -contains $_.Name) -and (Test-Path $target)) { return }
    Copy-Item $_.FullName $target -Force
}
$exe = Join-Path $dest "RitschyMirrorZHCN.exe"
Write-Host "Installed to: $dest" -ForegroundColor Green

$wsh = New-Object -ComObject WScript.Shell
function New-Lnk($path) {
    $l = $wsh.CreateShortcut($path)
    $l.TargetPath = $exe
    $l.WorkingDirectory = $dest
    $l.Save()
}
New-Lnk (Join-Path ([Environment]::GetFolderPath("Programs")) "RitschyMirrorZHCN.lnk")

if (-not $NoAutostart) {
    New-Lnk (Join-Path ([Environment]::GetFolderPath("Startup")) "RitschyMirrorZHCN.lnk")
    Write-Host "Login autostart shortcut created." -ForegroundColor Green
}

Write-Host ""
Write-Host "Run: `"$exe`" -> tray icon -> Settings. Fully offline: no update check, no HTTP service, no listening port." -ForegroundColor Cyan
