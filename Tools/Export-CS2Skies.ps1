param(
    [Parameter(Mandatory = $true)]
    [string]$Cs2Install,
    [string]$ViewerCli,
    [string[]]$Maps = @('de_dust2', 'de_inferno', 'de_nuke'),
    [string]$OutputRoot
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$projectRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
if (-not $ViewerCli) {
    $ViewerCli = Join-Path $projectRoot '.local\Source2Viewer\Source2Viewer-CLI.exe'
}
if (-not (Test-Path -LiteralPath $ViewerCli -PathType Leaf)) {
    throw "Source 2 Viewer CLI was not found: $ViewerCli"
}
if (-not $OutputRoot) {
    $OutputRoot = Join-Path $projectRoot '.local\sky-exports'
}

# These are the g_tSkyTexture resources of the enabled env_sky entities in
# maps/<map>/entities/default_ents.vents_c, not the map's reflection cubemaps.
$skyTextures = @{
    de_dust2 = @{ Path = 'materials/skybox/sky_de_dust2_exr_908a35ba.vtex_c'; Chunk = 192 }
    de_inferno = @{ Path = 'materials/de_inferno/skybox/inferno_sky_01_exr_773ad3d7.vtex_c'; Chunk = 275 }
    de_nuke = @{ Path = 'materials/skybox/sky_de_nuke_exr_f04e84b2.vtex_c'; Chunk = 261 }
}

$gameDir = Join-Path $Cs2Install 'game\csgo'
$vpkPath = Join-Path $gameDir 'pak01_dir.vpk'
$gameInfoPath = Join-Path $gameDir 'gameinfo.gi'
if (-not (Test-Path -LiteralPath $vpkPath -PathType Leaf) -or
    -not (Test-Path -LiteralPath $gameInfoPath -PathType Leaf)) {
    throw "The CS2 shared VPK index or gameinfo.gi is missing under: $gameDir"
}

$chosenMaps = [System.Collections.Generic.List[string]]::new()
foreach ($map in $Maps) {
    if (-not $skyTextures.ContainsKey($map)) {
        throw "No official sky texture is configured for map: $map"
    }
    if (-not $chosenMaps.Contains($map)) {
        $chosenMaps.Add($map)
    }
    $chunkPath = Join-Path $gameDir ('pak01_{0:D3}.vpk' -f $skyTextures[$map].Chunk)
    if (-not (Test-Path -LiteralPath $chunkPath -PathType Leaf)) {
        throw "Sky texture archive is missing: $chunkPath"
    }
}

# Decompile and inspect every requested image before replacing any output.
$stagingRoot = Join-Path $projectRoot ('.local\sky-staging\' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $stagingRoot | Out-Null
$validated = @{}
foreach ($map in $chosenMaps) {
    $stageDir = Join-Path $stagingRoot $map
    New-Item -ItemType Directory -Force -Path $stageDir | Out-Null
    $logPath = Join-Path $stageDir 'extract.log'
    $texturePath = $skyTextures[$map].Path
    & $ViewerCli -i $vpkPath -f $texturePath -o $stageDir -d --game $gameInfoPath *> $logPath
    if ($LASTEXITCODE -ne 0 -or
        (Select-String -LiteralPath $logPath -Pattern 'System\.[A-Za-z.]*Exception|Could not find file|Failed to load' -Quiet)) {
        throw "Source 2 Viewer could not extract $map sky. See $logPath"
    }

    $images = @(Get-ChildItem -LiteralPath $stageDir -Recurse -File -Filter '*.exr')
    if ($images.Count -ne 1) {
        throw "$map sky extraction produced $($images.Count) EXR files; expected one. See $logPath"
    }
    $image = $images[0]
    if ($image.Length -lt 1024) {
        throw "$map sky EXR is unexpectedly small: $($image.FullName)"
    }
    $stream = [System.IO.File]::OpenRead($image.FullName)
    try {
        $magic = [byte[]]::new(4)
        if ($stream.Read($magic, 0, 4) -ne 4 -or
            -not ($magic[0] -eq 0x76 -and $magic[1] -eq 0x2f -and
                  $magic[2] -eq 0x31 -and $magic[3] -eq 0x01)) {
            throw "$map sky output is not an OpenEXR image: $($image.FullName)"
        }
    }
    finally {
        $stream.Dispose()
    }
    $validated[$map] = $image.FullName
    Write-Host "Validated $map sky EXR ($($image.Length) bytes)"
}

New-Item -ItemType Directory -Force -Path $OutputRoot | Out-Null
foreach ($map in $chosenMaps) {
    $destination = Join-Path $OutputRoot "$map.exr"
    Copy-Item -LiteralPath $validated[$map] -Destination $destination -Force
    Write-Host "Saved $destination"
}
Write-Host 'To use these skies in Unity, copy the EXR files into UnityProject\Assets\Skies and rebuild the map scenes.'
