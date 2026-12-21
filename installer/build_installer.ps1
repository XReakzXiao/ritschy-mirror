<#
  build_installer.ps1 - publishes the self-contained RitschyMirrorZHCN 1.3.4
  and compiles the administrator-elevated Chinese installer with Inno Setup 7 (or 6).

  Requirements: .NET 9 SDK + Inno Setup 7 (official installer) or Inno Setup 6.
  Output: installer\out\RitschyMirrorZHCN-Setup-1.3.4.exe
#>
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)

Write-Host "=== 1/2  Publishing RitschyMirrorZHCN (self-contained single-file) ===" -ForegroundColor Cyan
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root "publish.ps1")
if ($LASTEXITCODE -ne 0) { throw "publish.ps1 failed (exit code $LASTEXITCODE)." }
if (-not (Test-Path (Join-Path $root "publish\RitschyMirrorZHCN.exe"))) {
    throw "publish\RitschyMirrorZHCN.exe is missing - publish failed."
}

Write-Host "=== 2/2  Compiling installer with Inno Setup ===" -ForegroundColor Cyan
$iscc = @(
    "C:\Program Files\Inno Setup 7\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "ISCC.exe not found. Install Inno Setup 7 from https://jrsoftware.org/isdl.php ." }

Write-Host "Using compiler: $iscc"
& $iscc (Join-Path $root "installer\RitschyMirrorZHCN.iss")
if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed (ISCC exit code $LASTEXITCODE)." }
$setup = Join-Path $root "installer\out\RitschyMirrorZHCN-Setup-1.3.4.exe"
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root "installer\Enable-AdminManifest.ps1") -Path $setup
if ($LASTEXITCODE -ne 0) { throw "Could not enable the administrator manifest on the Setup EXE." }
Write-Host ""
Write-Host "Done -> installer\out\RitschyMirrorZHCN-Setup-1.3.4.exe" -ForegroundColor Green
