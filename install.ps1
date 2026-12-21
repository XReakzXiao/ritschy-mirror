<#
  install.ps1 - optional source-tree local install of the published 1.3.4 build.
  The official release installer is installer\RitschyMirrorZHCN.iss -> Setup EXE.
  This helper is fully offline: no updates, HTTP listener, firewall or URL-ACL changes.

  Run from an elevated PowerShell (Run as administrator):
    powershell -ExecutionPolicy Bypass -File install.ps1                 # with logon autostart
    powershell -ExecutionPolicy Bypass -File install.ps1 -NoAutostart    # no logon task

  1.3.4: logon autostart is a Task Scheduler task (HighestAvailable / InteractiveToken),
  managed by the app's hidden --update-login-autostart mode. No Run registry value and no
  Startup-folder shortcut is created. ASCII-only for Windows PowerShell 5.1.
#>
[CmdletBinding()]
param(
    [switch]$NoAutostart
)
$ErrorActionPreference = "Stop"
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Run this developer helper from an elevated PowerShell. The release Setup EXE requests UAC by itself."
}
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $dir "publish"
$exeSrc = Join-Path $src "RitschyMirrorZHCN.exe"
if (-not (Test-Path $exeSrc)) { throw "publish/RitschyMirrorZHCN.exe not found - run publish.ps1 first." }

$dest = Join-Path $env:LOCALAPPDATA "Programs\RitschyMirrorZHCN"
New-Item -ItemType Directory -Force -Path $dest | Out-Null

# Copy files; never overwrite existing user configuration on update.
$keep = @("mirror_config.json", "app_settings.json")
Get-ChildItem $src -File | ForEach-Object {
    $target = Join-Path $dest $_.Name
    if (($keep -contains $_.Name) -and (Test-Path $target)) { return }
    Copy-Item $_.FullName $target -Force
}
$exe = Join-Path $dest "RitschyMirrorZHCN.exe"
Write-Host "Installed to: $exe" -ForegroundColor Green

$wsh = New-Object -ComObject WScript.Shell
function New-Lnk($path) {
    $l = $wsh.CreateShortcut($path)
    $l.TargetPath = $exe
    $l.WorkingDirectory = $dest
    $l.Save()
}
New-Lnk (Join-Path ([Environment]::GetFolderPath("Programs")) "RitschyMirrorZHCN.lnk")

$desired = if ($NoAutostart) { "0" } else { "1" }
$proc = Start-Process -FilePath $exe -ArgumentList "--update-login-autostart", $desired -WorkingDirectory $dest -PassThru -Wait
if ($proc.ExitCode -ne 0) {
    throw "Task Scheduler autostart update failed (exit code $($proc.ExitCode)); see $dest\mirror.log"
}
if ($NoAutostart) { Write-Host "Logon task disabled/removed." -ForegroundColor Green }
else { Write-Host "Logon Task Scheduler entry created (HighestAvailable). The app setting 'autostart mirror' still controls mirror start." -ForegroundColor Green }

Write-Host "Run: `"$exe`" -> UAC administrator -> tray icon -> Settings. Fully offline." -ForegroundColor Cyan
