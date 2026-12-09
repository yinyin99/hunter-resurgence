# Fails unless the Setup, every exe and dll of the version's full package and, with -Installed, every exe and dll of that
# install folder pass `signtool verify /pa`; with -Timestamp each must also carry a timestamp (a signature without one
# stops verifying when the certificate expires). The package is extracted to $env:RUNNER_TEMP\package: its lib\app holds
# the exes as shipped (vpk signs its own copies, the publish folder stays unsigned).
param(
    [Parameter(Mandatory)][string]$Releases,
    [Parameter(Mandatory)][string]$Version,
    [string]$Installed,
    [switch]$Timestamp
)
$ErrorActionPreference = 'Stop'
$signtool = (Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" | Sort-Object FullName | Select-Object -Last 1).FullName
$package = "$env:RUNNER_TEMP\package"
[IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path "$Releases\HunterResurgence-$Version-full.nupkg"), $package)
$folders = @($package) + @($Installed | Where-Object { $_ })
$files = @(Get-Item "$Releases\HunterResurgence-win-Setup.exe") + @(Get-ChildItem $folders -Recurse -File -Include *.exe, *.dll)
$bad = 0
foreach ($f in $files) {
    $out = & $signtool verify /pa /v $f.FullName 2>&1
    $problem = if ($LASTEXITCODE -ne 0) { "signtool verify exited with $LASTEXITCODE`n$($out -join "`n")" }
    elseif ($Timestamp -and -not (Get-AuthenticodeSignature -LiteralPath $f.FullName).TimeStamperCertificate) { "no timestamp" }
    if ($problem) { $bad++; Write-Host "::error::$($f.FullName): $problem" } else { Write-Host "signed: $($f.FullName)" }
}
if ($bad) { throw "$bad of $($files.Count) files are not validly signed" }
Write-Host "all $($files.Count) files are validly signed"
