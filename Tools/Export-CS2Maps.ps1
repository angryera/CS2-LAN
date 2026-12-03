param(
    [Parameter(Mandatory = $true)]
    [string]$Cs2Install,
    [string]$ViewerCli,
    [string[]]$Maps = @('de_dust2', 'de_inferno', 'de_nuke'),
    [string]$AssetsRoot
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
$splitter = Join-Path $PSScriptRoot 'Split-GltfMap.py'
if (-not (Test-Path -LiteralPath $splitter -PathType Leaf)) {
    throw "glTF splitter was not found: $splitter"
}
$collisionPreparer = Join-Path $PSScriptRoot 'Prepare-CS2Collision.py'
if (-not (Test-Path -LiteralPath $collisionPreparer -PathType Leaf)) {
    throw "Collision preparer was not found: $collisionPreparer"
}
$dust2UvNormalizer = Join-Path $PSScriptRoot 'Normalize-Dust2LightmapUVs.py'
if (-not (Test-Path -LiteralPath $dust2UvNormalizer -PathType Leaf)) {
    throw "Dust2 lightmap UV normalizer was not found: $dust2UvNormalizer"
}
$alphaRestore = Join-Path $PSScriptRoot 'Restore-CS2Alpha.py'
if (-not (Test-Path -LiteralPath $alphaRestore -PathType Leaf)) {
    throw "CS2 alpha restoration helper was not found: $alphaRestore"
}
$python = Get-Command python -ErrorAction Stop

$gameDir = Join-Path $Cs2Install 'game\csgo'
$mapsDir = Join-Path $gameDir 'maps'
$gameInfoPath = Join-Path $gameDir 'gameinfo.gi'
if (-not (Test-Path -LiteralPath $mapsDir -PathType Container) -or
    -not (Test-Path -LiteralPath $gameInfoPath -PathType Leaf) -or
    -not (Test-Path -LiteralPath (Join-Path $gameDir 'pak01_dir.vpk') -PathType Leaf)) {
    throw "The CS2 map folder, gameinfo.gi, or shared VPK index is missing under: $gameDir"
}

$stagingRoot = Join-Path $projectRoot '.local\map-exports'
$partsRoot = Join-Path $projectRoot '.local\map-parts'
$collisionPartsRoot = Join-Path $projectRoot '.local\map-collision-parts'
if (-not $AssetsRoot) {
    $AssetsRoot = Join-Path $projectRoot 'UnityProject\Assets\Maps'
}
New-Item -ItemType Directory -Force -Path $stagingRoot, $partsRoot, $collisionPartsRoot, $assetsRoot | Out-Null

function Assert-WithinProject {
    param([string]$Path)
    $resolved = (Resolve-Path -LiteralPath $Path).Path
    if (-not $resolved.StartsWith($projectRoot + '\', [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Generated path is outside this project: $resolved"
    }
    return $resolved
}

foreach ($map in $Maps) {
    if ($map -notmatch '^[a-z0-9_]+$') { throw "Invalid map name: $map" }
    $vpkPath = Join-Path $mapsDir "$map.vpk"
    if (-not (Test-Path -LiteralPath $vpkPath -PathType Leaf)) {
        throw "Map package was not found: $vpkPath"
    }

    # A fresh export folder prevents images from a failed prior run from
    # hiding missing textures in this run.
    $stagingDir = Join-Path (Join-Path $stagingRoot $map) ([guid]::NewGuid().ToString('N'))
    $splitDir = Join-Path $partsRoot $map
    $collisionSplitDir = Join-Path $collisionPartsRoot $map
    $assetDir = Join-Path $assetsRoot (Join-Path $map 'parts')
    $collisionAssetDir = Join-Path $assetsRoot (Join-Path $map 'collision')
    New-Item -ItemType Directory -Force -Path $stagingDir, $splitDir, $collisionSplitDir, $assetDir, $collisionAssetDir | Out-Null
    $stagingDir = Assert-WithinProject $stagingDir
    $splitDir = Assert-WithinProject $splitDir
    $collisionSplitDir = Assert-WithinProject $collisionSplitDir
    $assetDir = Assert-WithinProject $assetDir
    $collisionAssetDir = Assert-WithinProject $collisionAssetDir

    $outputPath = Join-Path $stagingDir "$map.gltf"
    $alternatePath = Join-Path $stagingDir "${map}_d.gltf"
    $logPath = Join-Path $stagingDir 'export.log'
    Write-Host "Exporting $map from $vpkPath"
    Write-Host "Export log: $logPath"
    & $ViewerCli -i $vpkPath -f "maps/$map.vmap_c" -o $outputPath -d --gltf_export_format gltf --gltf_export_materials --gltf_textures_adapt --game $gameInfoPath *> $logPath
    if ($LASTEXITCODE -ne 0) {
        throw "Source 2 Viewer failed to export $map (exit code $LASTEXITCODE). See $logPath"
    }
    # Source 2 Viewer can return exit code 0 even when a texture worker fails.
    if (Select-String -LiteralPath $logPath -Pattern 'System\.[A-Za-z.]*Exception|Could not find file' -Quiet) {
        throw "Source 2 Viewer reported an export exception for $map. See $logPath"
    }
    $visualPath = if (Test-Path -LiteralPath $outputPath -PathType Leaf) { $outputPath } elseif (Test-Path -LiteralPath $alternatePath -PathType Leaf) { $alternatePath } else { $null }
    if (-not $visualPath) {
        throw "Source 2 Viewer created no visual glTF for $map. Shared game archives may be incomplete. See $logPath"
    }
    $entityPhysicsPath = Join-Path $stagingDir ([System.IO.Path]::GetFileNameWithoutExtension($visualPath) + '_physics.gltf')
    if (-not (Test-Path -LiteralPath $entityPhysicsPath -PathType Leaf)) {
        throw "Source 2 Viewer created no entity physics glTF for $map. See $logPath"
    }

    $worldPhysicsOutput = Join-Path $stagingDir "${map}_world_physics.gltf"
    $worldPhysicsPath = Join-Path $stagingDir "${map}_world_physics_physics.gltf"
    $worldPhysicsLog = Join-Path $stagingDir 'world-physics-export.log'
    & $ViewerCli -i $vpkPath -f "maps/$map/world_physics.vmdl_c" -o $worldPhysicsOutput -d --gltf_export_format gltf --game $gameInfoPath *> $worldPhysicsLog
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $worldPhysicsPath -PathType Leaf)) {
        throw "Could not export official world physics for $map. See $worldPhysicsLog"
    }
    if (Select-String -LiteralPath $worldPhysicsLog -Pattern 'System\.[A-Za-z.]*Exception|Could not find file' -Quiet) {
        throw "Source 2 Viewer reported a world physics export exception for $map. See $worldPhysicsLog"
    }

    $document = Get-Content -LiteralPath $visualPath -Raw | ConvertFrom-Json -Depth 100
    $materialCount = if ($null -eq $document.materials) { 0 } else { @($document.materials).Count }
    $imageCount = if ($null -eq $document.images) { 0 } else { @($document.images).Count }
    $missingImages = [System.Collections.Generic.List[string]]::new()
    foreach ($image in @($document.images)) {
        if ($null -eq $image -or -not $image.uri -or $image.uri.StartsWith('data:')) { continue }
        $uri = [uri]::UnescapeDataString([string]$image.uri).Replace('/', '\')
        $imagePath = [System.IO.Path]::GetFullPath((Join-Path $stagingDir $uri))
        if (-not $imagePath.StartsWith($stagingDir + '\', [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "$map has an image URI outside its export folder: $($image.uri)"
        }
        if (-not (Test-Path -LiteralPath $imagePath -PathType Leaf)) {
            $missingImages.Add($image.uri)
        }
    }
    $document = $null
    if ($materialCount -eq 0) {
        throw "$map exported without materials. Download its shared CS2 archives before replacing the viewer assets. See $logPath"
    }
    if ($imageCount -eq 0 -or $missingImages.Count -gt 0) {
        throw "$map has $imageCount image references and $($missingImages.Count) missing image files. Download its shared CS2 archives before replacing the viewer assets. See $logPath"
    }

    # Source 2 Viewer's adapted PNGs can lose the official alpha channel for
    # masked foliage and blended surfaces. Restore it before splitting.
    & $python.Source $alphaRestore --input $visualPath --viewer-cli $ViewerCli --shared-vpk (Join-Path $gameDir 'pak01_dir.vpk') --gameinfo $gameInfoPath --map-vpk $vpkPath
    if ($LASTEXITCODE -ne 0) {
        throw "Could not restore official transparent textures for $map. The previous viewer assets are unchanged."
    }

    Get-ChildItem -LiteralPath $splitDir -Recurse -File | Where-Object { $_.Extension -in @('.gltf', '.bin', '.png', '.jpg', '.jpeg', '.webp', '.json') } | ForEach-Object {
        Remove-Item -LiteralPath $_.FullName -Force
    }
    & $python.Source $splitter --input $visualPath --output-dir $splitDir --max-binary-mb 50 --max-nodes 300 --max-vertices 5000000
    if ($LASTEXITCODE -ne 0) {
        throw "Could not split $map for Unity. The previous viewer assets are unchanged."
    }
    if ($map -eq 'de_dust2') {
        & $python.Source $dust2UvNormalizer --parts-dir $splitDir
        if ($LASTEXITCODE -ne 0) {
            throw "Could not normalize Dust2 lightmap UVs. The previous viewer assets are unchanged."
        }
    }
    # Source 2 Viewer floats F_OVERLAY / mesh_overlay cards by ~0.39 m along the
    # normal. Pull them back so road lines and wall decals are not duplicated.
    $overlayPuller = Join-Path $PSScriptRoot 'Pull-CS2OverlayPositions.py'
    & $python.Source $overlayPuller --parts-dir $splitDir
    if ($LASTEXITCODE -ne 0) {
        throw "Could not pull overlay/decal positions after splitting $map."
    }
    # Copy blend weights to TEXCOORD_2 first, then whiten COLOR_0 with a *new*
    # accessor. COLOR_0 and _TEXCOORD_4 often share one accessor; in-place
    # whitening would destroy the only copy of the soft-blend weights.
    $layerBlendRestorer = Join-Path $PSScriptRoot 'Restore-CS2LayerBlendUVs.py'
    & $python.Source $layerBlendRestorer --parts-dir $splitDir
    if ($LASTEXITCODE -ne 0) {
        throw "Could not restore layer blend UVs after splitting $map."
    }
    $blendNeutralizer = Join-Path $PSScriptRoot 'Neutralize-CS2BlendVertexColors.py'
    & $python.Source $blendNeutralizer --parts-dir $splitDir
    if ($LASTEXITCODE -ne 0) {
        throw "Could not neutralize COLOR_0 after restoring layer blend UVs for $map."
    }

    Get-ChildItem -LiteralPath $collisionSplitDir -Recurse -File | Where-Object { $_.Extension -in @('.gltf', '.bin') } | ForEach-Object {
        Remove-Item -LiteralPath $_.FullName -Force
    }
    $worldSplitDir = Join-Path $collisionSplitDir 'world'
    $entitySplitDir = Join-Path $collisionSplitDir 'entities'
    New-Item -ItemType Directory -Force -Path $worldSplitDir, $entitySplitDir | Out-Null
    & $python.Source $collisionPreparer --input $worldPhysicsPath --output-dir $worldSplitDir
    if ($LASTEXITCODE -ne 0) {
        throw "Could not prepare official world collision for $map. The previous viewer assets are unchanged."
    }
    & $python.Source $collisionPreparer --input $entityPhysicsPath --output-dir $entitySplitDir --entity-physics
    if ($LASTEXITCODE -ne 0) {
        throw "Could not prepare entity collision for $map. The previous viewer assets are unchanged."
    }

    # The splitter's JSON texture-role manifest configures Unity's color,
    # normal, and linear-data texture import modes before glTFast uses them.
    $assetExtensions = @('.gltf', '.bin', '.png', '.jpg', '.jpeg', '.webp', '.json')
    $generated = @(Get-ChildItem -LiteralPath $splitDir -Recurse -File | Where-Object { $_.Extension -in $assetExtensions })
    $relativePaths = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($file in $generated) {
        $relative = [System.IO.Path]::GetRelativePath($splitDir, $file.FullName)
        if ($relative.StartsWith('..') -or [System.IO.Path]::IsPathRooted($relative)) {
            throw "Generated file escapes its output directory: $($file.FullName)"
        }
        [void]$relativePaths.Add($relative)
    }
    foreach ($file in (Get-ChildItem -LiteralPath $assetDir -Recurse -File)) {
        $relative = [System.IO.Path]::GetRelativePath($assetDir, $file.FullName)
        if ($file.Extension -in $assetExtensions -and -not $relativePaths.Contains($relative)) {
            Remove-Item -LiteralPath $file.FullName -Force
            $metaPath = $file.FullName + '.meta'
            if (Test-Path -LiteralPath $metaPath -PathType Leaf) {
                Remove-Item -LiteralPath $metaPath -Force
            }
        }
    }
    foreach ($file in $generated) {
        $relative = [System.IO.Path]::GetRelativePath($splitDir, $file.FullName)
        $destination = Join-Path $assetDir $relative
        New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $destination -Force
    }

    $collisionGenerated = @(Get-ChildItem -LiteralPath $collisionSplitDir -Recurse -File | Where-Object { $_.Extension -in @('.gltf', '.bin') })
    if (@($collisionGenerated | Where-Object { $_.Extension -eq '.gltf' }).Count -eq 0) {
        throw "$map produced no collision parts. The previous viewer assets are unchanged."
    }
    $collisionRelativePaths = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($file in $collisionGenerated) {
        $relative = [System.IO.Path]::GetRelativePath($collisionSplitDir, $file.FullName)
        if ($relative.StartsWith('..') -or [System.IO.Path]::IsPathRooted($relative)) {
            throw "Generated collision file escapes its output directory: $($file.FullName)"
        }
        [void]$collisionRelativePaths.Add($relative)
    }
    foreach ($file in (Get-ChildItem -LiteralPath $collisionAssetDir -Recurse -File)) {
        $relative = [System.IO.Path]::GetRelativePath($collisionAssetDir, $file.FullName)
        if ($file.Extension -in @('.gltf', '.bin') -and -not $collisionRelativePaths.Contains($relative)) {
            Remove-Item -LiteralPath $file.FullName -Force
            $metaPath = $file.FullName + '.meta'
            if (Test-Path -LiteralPath $metaPath -PathType Leaf) {
                Remove-Item -LiteralPath $metaPath -Force
            }
        }
    }
    foreach ($file in $collisionGenerated) {
        $relative = [System.IO.Path]::GetRelativePath($collisionSplitDir, $file.FullName)
        $destination = Join-Path $collisionAssetDir $relative
        New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $destination -Force
    }
    Write-Host "Prepared $map with $materialCount visual materials and $(@($collisionGenerated | Where-Object { $_.Extension -eq '.gltf' }).Count) collision parts"
}

Write-Host 'Open Unity and run Tools > CS2 Viewer > Refresh Map Collision (or Rebuild Map Scenes), then rebuild the Windows viewer.'
