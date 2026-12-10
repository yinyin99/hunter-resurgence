# Fails unless DXVK's d3d9.dll in the version's full package (and, with -Installed, in that install folder's current\dxvk) is exactly the official file:
# the SHA-256 of DxvkSha256 in src/Launcher/Resurgence.Launcher.csproj. The file is not code-signed (a signature would change it: sign-file.ps1), the launcher checks it by this hash.
param(
    [Parameter(Mandatory)][string]$Releases,
    [Parameter(Mandatory)][string]$Version,
    [string]$Installed
)
$ErrorActionPreference = 'Stop'
$want = ([xml](Get-Content src\Launcher\Resurgence.Launcher.csproj -Raw)).Project.PropertyGroup.DxvkSha256 | Where-Object { $_ } | Select-Object -First 1
if ($want -notmatch '^[0-9A-F]{64}$') { throw "DxvkSha256 is not in the launcher's project" }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path "$Releases\HunterResurgence-$Version-full.nupkg"))
try {
    $entry = $zip.GetEntry('lib/app/dxvk/d3d9.dll')
    if (-not $entry) { throw "the full package has no lib/app/dxvk/d3d9.dll" }
    $s = $entry.Open()
    try { $inPackage = [BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash($s)).Replace("-", "") } finally { $s.Dispose() }
} finally { $zip.Dispose() }
if ($inPackage -ne $want) { throw "dxvk\d3d9.dll in the package has SHA-256 $inPackage, not $want" }
Write-Host "package: dxvk\d3d9.dll is the official file ($want)"
if ($Installed) {
    $path = "$Installed\current\dxvk\d3d9.dll"
    $have = (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash
    if ($have -ne $want) { throw "$path has SHA-256 $have, not $want" }
    Write-Host "installed: $path is the official file ($want)"
}
