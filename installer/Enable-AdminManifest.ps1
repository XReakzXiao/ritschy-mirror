<#
  Enable-AdminManifest.ps1 - make the compiled Inno Setup loader request administrator
  rights itself. Inno 7's default SetupLdr template uses an asInvoker RT_MANIFEST even
  with PrivilegesRequired=admin. Replacing that attribute makes Windows Explorer show
  the UAC shield and makes a double-click elevate the actual Setup EXE process.

  The template has 12 spaces between level="asInvoker" and uiAccess. The replacement
  occupies exactly the same number of bytes, so resource offsets and PE checksums do
  not change. Only the ASCII attribute text inside RT_MANIFEST is rewritten.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Path
)
$ErrorActionPreference = "Stop"
$full = (Resolve-Path -LiteralPath $Path).Path
$bytes = [IO.File]::ReadAllBytes($full)
$latin1 = [Text.Encoding]::GetEncoding(28591)
$text = $latin1.GetString($bytes)
$pattern = [regex]'level="asInvoker"([ ]+)uiAccess'
$found = $pattern.Matches($text)
if ($found.Count -ne 1) {
    if ($found.Count -eq 0 -and $text.Contains('level="requireAdministrator"')) {
        Write-Host "Admin manifest already present: $full"
        exit 0
    }
    throw "Expected exactly one Inno Setup asInvoker manifest resource, found $($found.Count)."
}
$match = $found[0]
$spaces = $match.Groups[1].Length + 'asInvoker'.Length - 'requireAdministrator'.Length
if ($spaces -lt 1) {
    throw "Inno Setup manifest template has an unexpected layout; cannot patch in place."
}
$replacement = 'level="requireAdministrator"' + (' ' * $spaces) + 'uiAccess'
if ($replacement.Length -ne $match.Length) {
    throw "Manifest replacement would change the PE image size; refusing an unsafe edit."
}
$patched = $text.Substring(0, $match.Index) + $replacement + $text.Substring($match.Index + $match.Length)
$output = $latin1.GetBytes($patched)
if ($output.Length -ne $bytes.Length) {
    throw "Patched image length differs from the compiled Setup."
}
$temp = $full + ".manifest.tmp"
try {
    [IO.File]::WriteAllBytes($temp, $output)
    [IO.File]::Copy($temp, $full, $true)
}
finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Force }
}
$verify = $latin1.GetString([IO.File]::ReadAllBytes($full))
if (-not $verify.Contains('level="requireAdministrator"')) {
    throw "Admin manifest verification failed."
}
Write-Host "Admin manifest enabled: $full"
