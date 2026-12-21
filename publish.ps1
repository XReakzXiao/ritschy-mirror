<#
  publish.ps1 - builds the self-contained single-file RitschyMirrorZHCN 1.3.4
  into .\publish\. Requires the .NET 9 SDK pinned by global.json.
  The app manifest requires administrator; running the produced exe prompts UAC.
#>
$ErrorActionPreference = "Stop"
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location $dir
try {
    Write-Host "=== dotnet publish 1.3.4 (self-contained, single-file, win-x64) ===" -ForegroundColor Cyan
    dotnet publish MirrorTool.csproj -c Release -r win-x64 --self-contained `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=None -p:DebugSymbols=false -o publish
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit code $LASTEXITCODE)." }
    $exe = Join-Path $dir "publish\RitschyMirrorZHCN.exe"
    if (-not (Test-Path $exe)) { throw "Publish failed: $exe not found." }
    $version = (Get-Item -LiteralPath $exe).VersionInfo.ProductVersion
    if ($version -ne "1.3.4") { throw "Unexpected product version: $version" }
    Write-Host "Done: $exe ($version)" -ForegroundColor Green
}
finally { Pop-Location }
