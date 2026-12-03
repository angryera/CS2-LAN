<# Download only the three CS2 VPK chunks needed by the Negev and Revolver viewmodel textures.
   The pinned depot manifest matches the pak01_dir.vpk in .local/dust2-complete.
#>
param(
    [string]$Cs2Install,
    [string]$DownloaderCli,
    [string]$ManifestPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
if (-not $Cs2Install) { $Cs2Install = Join-Path $root '.local\dust2-complete' }
if (-not $DownloaderCli) { $DownloaderCli = Join-Path $root '.local\DepotDownloader\DepotDownloader.exe' }
if (-not $ManifestPath) {
    $ManifestPath = Join-Path $root '.local\map-only\.DepotDownloader\2347770_6679288287140932208.manifest'
}
$manifestId = '6679288287140932208'
$files = [string[]]@(
    'game/csgo/pak01_027.vpk',
    'game/csgo/pak01_118.vpk',
    'game/csgo/pak01_265.vpk'
)
$fileList = Join-Path $root '.local\weapons-missing-filelist.txt'
foreach ($required in @($DownloaderCli, $ManifestPath,
        (Join-Path $Cs2Install 'game\csgo\pak01_dir.vpk'))) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) {
        throw "Required CS2 download input is missing: $required"
    }
}
[System.IO.File]::WriteAllLines($fileList, $files, [System.Text.UTF8Encoding]::new($false))
if (-not ([System.IO.File]::ReadAllLines($fileList) -join "`n" -ceq ($files -join "`n"))) {
    throw 'Three-chunk filelist verification failed'
}

# -depot and -filelist are both mandatory here. Never invoke DepotDownloader
# with -app alone: that downloads the complete CS2 depot.
& $DownloaderCli -app 730 -depot 2347770 -manifest $manifestId `
    -dir $Cs2Install -filelist $fileList -validate
if ($LASTEXITCODE -ne 0) { throw "DepotDownloader exited with code $LASTEXITCODE" }

$bin = Split-Path -Parent $DownloaderCli
[void][Reflection.Assembly]::LoadFrom((Join-Path $bin 'protobuf-net.Core.dll'))
[void][Reflection.Assembly]::LoadFrom((Join-Path $bin 'protobuf-net.dll'))
[void][Reflection.Assembly]::LoadFrom((Join-Path $bin 'SteamKit2.dll'))
$stream = [System.IO.File]::OpenRead($ManifestPath)
try { $manifest = [SteamKit2.DepotManifest]::Deserialize($stream) }
finally { $stream.Dispose() }
$entries = @{}
foreach ($entry in $manifest.Files) {
    $entries[$entry.FileName.Replace('\', '/').ToLowerInvariant()] = $entry
}
foreach ($relative in $files) {
    $entry = $entries[$relative]
    if ($null -eq $entry) { throw "File absent from pinned depot manifest: $relative" }
    $path = Join-Path $Cs2Install ($relative.Replace('/', '\'))
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Downloaded archive is missing: $path"
    }
    if ((Get-Item -LiteralPath $path).Length -ne $entry.TotalSize) {
        throw "Downloaded archive has the wrong size: $path"
    }
    $actual = (Get-FileHash -LiteralPath $path -Algorithm SHA1).Hash
    $expected = [Convert]::ToHexString($entry.FileHash)
    if ($actual -ne $expected) { throw "Downloaded archive fails SHA1: $path" }
    Write-Host "Verified $relative ($($entry.TotalSize) bytes)"
}
