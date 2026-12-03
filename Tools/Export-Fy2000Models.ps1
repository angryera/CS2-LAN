param(
    [Parameter(Mandatory = $true)]
    [string]$Cs2Install,
    [string]$ViewerCli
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
$gameDir = Join-Path $Cs2Install 'game\csgo'
$vpk = Join-Path $gameDir 'pak01_dir.vpk'
$gameInfo = Join-Path $gameDir 'gameinfo.gi'
if (-not (Test-Path -LiteralPath $vpk -PathType Leaf) -or
    -not (Test-Path -LiteralPath $gameInfo -PathType Leaf)) {
    throw "The CS2 shared VPK or gameinfo.gi is missing under $gameDir"
}

$stage = Join-Path $projectRoot ('.local\fy-2000-model-export\' +
    [guid]::NewGuid().ToString('N'))
$destination = Join-Path $projectRoot 'UnityProject\Assets\Maps\fy_2000\models'
New-Item -ItemType Directory -Force -Path $stage, $destination | Out-Null
$models = @(
    [pscustomobject]@{
        Name = 'dust_kasbah_tower_03'
        Resource = 'models/props/de_dust/hr_dust/dust_kasbah/dust_kasbah_tower_03.vmdl_c'
        Materials = 2
    },
    [pscustomobject]@{
        Name = 'dust_kasbah_arch002'
        Resource = 'models/props/de_dust/hr_dust/dust_trims/dust_kasbah_arch002.vmdl_c'
        Materials = 1
    }
)
$imported = [System.Collections.Generic.HashSet[string]]::new(
    [System.StringComparer]::OrdinalIgnoreCase)
foreach ($model in $models) {
    $modelStage = Join-Path $stage $model.Name
    New-Item -ItemType Directory -Force -Path $modelStage | Out-Null
    $output = Join-Path $modelStage ($model.Name + '.gltf')
    $log = Join-Path $modelStage 'export.log'
    & $ViewerCli -i $vpk -f $model.Resource `
        -o $output -d --gltf_export_format gltf --gltf_export_materials `
        --gltf_textures_adapt --game $gameInfo *> $log
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $output -PathType Leaf)) {
        throw "Dust2 $($model.Name) export failed. See $log"
    }
    if (Select-String -LiteralPath $log `
            -Pattern 'System\.[A-Za-z.]*Exception|Could not find file' -Quiet) {
        throw "Source 2 Viewer reported an export exception. See $log"
    }

    $document = Get-Content -LiteralPath $output -Raw | ConvertFrom-Json -Depth 100
    if (@($document.materials).Count -ne $model.Materials -or
        @($document.meshes).Count -ne 1) {
        throw "Dust2 $($model.Name) materials or mesh changed; inspect $output before importing."
    }
    $files = [System.Collections.Generic.HashSet[string]]::new(
        [System.StringComparer]::OrdinalIgnoreCase)
    [void]$files.Add($model.Name + '.gltf')
    foreach ($buffer in @($document.buffers)) { [void]$files.Add([string]$buffer.uri) }
    foreach ($image in @($document.images)) { [void]$files.Add([string]$image.uri) }
    foreach ($name in $files) {
        if ([System.IO.Path]::GetFileName($name) -ne $name -or
            $name -match '[\\/]') {
            throw "Unexpected exported asset path: $name"
        }
        $source = Join-Path $modelStage $name
        if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
            throw "Exported $($model.Name) dependency is missing: $source"
        }
    }
    foreach ($name in $files) {
        Copy-Item -LiteralPath (Join-Path $modelStage $name) `
            -Destination (Join-Path $destination $name) -Force
        [void]$imported.Add($name)
    }
    Write-Host "Imported $($files.Count) files for $($model.Name)"
}
Write-Host "Imported $($imported.Count) unique Dust2 model files into $destination"
