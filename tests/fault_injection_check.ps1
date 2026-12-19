<#
  Regression test for the exception path that caused the RitschyMirrorZHCN crash:
  create a desktop-duplication capture, then deliberately throw before a frame is
  presented. The cleanup in MirrorEngine.RunSession MUST release that capture;
  otherwise the next retry fails in DuplicateOutput1 with E_INVALIDARG.

  The test compiles a throw-away build with FAULT_INJECT_AFTER_CAPTURE. The normal
  release build has neither the symbol nor the throw. Run from an interactive
  desktop with two displays; no existing RitschyMirrorZHCN instance may be running.

  Usage: powershell -ExecutionPolicy Bypass -File tests\fault_injection_check.ps1
#>
[CmdletBinding()]
param(
    [switch]$NoRestore,
    [int]$TimeoutSeconds = 40
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$out = Join-Path ([IO.Path]::GetTempPath()) ("RitschyMirrorZHCN-FaultCheck-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $out | Out-Null

$existing = Get-Process -Name RitschyMirrorZHCN -ErrorAction SilentlyContinue
if ($existing) {
    Remove-Item -LiteralPath $out -Recurse -Force
    throw "Close the running RitschyMirrorZHCN instance before running the desktop-capture fault test."
}

try {
    $argsList = @("build", (Join-Path $root "MirrorTool.csproj"), "-c", "Release", "--no-restore",
                  "-v:q", "-m:1", "-p:UseSharedCompilation=false", "-nodeReuse:false",
                  "-p:DefineConstants=FAULT_INJECT_AFTER_CAPTURE", "-o", $out, "--disable-build-servers")
    if (-not $NoRestore) {
        dotnet restore (Join-Path $root "MirrorTool.csproj") -v:q
        if ($LASTEXITCODE -ne 0) { throw "NuGet restore failed." }
    }
    & dotnet @argsList
    if ($LASTEXITCODE -ne 0) { throw "Fault-injection build failed." }

    # Use the repository's safe default config as a template; keep the user's actual installation untouched.
    $cfg = Get-Content -Raw -Encoding UTF8 (Join-Path $root "installer\default_config\mirror_config.json") | ConvertFrom-Json
    $cfg.layout_mode = "fit"
    $cfg | ConvertTo-Json -Depth 8 | Set-Content -Encoding UTF8 (Join-Path $out "mirror_config.json")
    @{ agent_bind = "localhost"; agent_port = 8788; agent_enabled = $false; autostart_mirror = $true } |
        ConvertTo-Json | Set-Content -Encoding UTF8 (Join-Path $out "app_settings.json")

    $proc = Start-Process -FilePath (Join-Path $out "RitschyMirrorZHCN.exe") -WorkingDirectory $out -PassThru
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 500
        $logPath = Join-Path $out "mirror.log"
        if (Test-Path -LiteralPath $logPath) {
            $text = Get-Content -Raw -Encoding UTF8 $logPath
            # Nine sessions = the initial attempt plus eight retries; all should hit the injected throw.
            if ([regex]::Matches($text, 'InvalidOperationException').Count -ge 9) {
                Start-Sleep -Milliseconds 800
                break
            }
        }
    }
    if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue }
    if (-not (Test-Path -LiteralPath (Join-Path $out "mirror.log"))) { throw "No mirror.log was produced." }

    $log = Get-Content -LiteralPath (Join-Path $out "mirror.log") -Encoding UTF8
    $faultCount = @($log | Where-Object { $_ -match 'InvalidOperationException' }).Count
    $invalidArg = @($log | Where-Object { $_ -match 'E_INVALIDARG' }).Count
    Write-Host "fault_injections=$faultCount invalidarg=$invalidArg"
    if ($faultCount -ne 9 -or $invalidArg -ne 0) {
        Get-Content -LiteralPath (Join-Path $out "mirror.log") -Encoding UTF8 | Select-Object -Last 30
        throw "Cleanup regression: expected the injected error 9 times and no E_INVALIDARG in 9 attempts."
    }
    Write-Host "PASS: every failed attempt released its capture; no duplicate-output E_INVALIDARG cascade."
}
finally {
    if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Recurse -Force }
}
