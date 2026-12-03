param(
    [string]$Source2Viewer = '.local/Source2Viewer/Source2Viewer-CLI.exe',
    [string]$Vpk = '.local/dust2-complete/game/csgo/pak01_dir.vpk',
    [string]$GameInfo = '.local/dust2-complete/game/csgo/gameinfo.gi'
)

$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
function Get-AssetPath([string]$path) {
    if ([System.IO.Path]::IsPathRooted($path)) {
        return [System.IO.Path]::GetFullPath($path)
    }
    return [System.IO.Path]::GetFullPath((Join-Path $root $path))
}
$cli = Get-AssetPath $Source2Viewer
$archive = Get-AssetPath $Vpk
$game = Get-AssetPath $GameInfo
$destination = Join-Path $root 'UnityProject/Assets/Resources/ShotEffects'
$stage = Join-Path $root '.local/shot-assets-export'

if (-not (Test-Path -LiteralPath $cli -PathType Leaf) -or
    -not (Test-Path -LiteralPath $archive -PathType Leaf) -or
    -not (Test-Path -LiteralPath $game -PathType Leaf)) {
    throw 'Source 2 Viewer CLI, CS2 VPK, or gameinfo.gi is missing.'
}

# These are the g_tColor textures referenced by CS2's impact-decal VMATs.
# Exporting VTEX to PNG retains their RGBA pixels.
$assets = [ordered]@{
    'Decals/concrete1' = 'materials/decals/concrete/bullethole_concrete_1_color_psd_5d8baebd.vtex_c'
    'Decals/concrete2' = 'materials/decals/concrete/bullethole_concrete_2_color_psd_88f01191.vtex_c'
    'Decals/concrete3' = 'materials/decals/concrete/bullethole_concrete_3_color_psd_7a183c58.vtex_c'
    'Decals/concrete4' = 'materials/decals/concrete/bullethole_concrete_4_color_psd_3f340bf4.vtex_c'
    'Decals/concrete5' = 'materials/decals/concrete/bullethole_concrete_5_color_psd_8749f561.vtex_c'
    'Decals/metal1' = 'materials/decals/metal/bullethole_metal_1_color_psd_dd6383dc.vtex_c'
    'Decals/metal2' = 'materials/decals/metal/bullethole_metal_2_color_psd_3f7a3abb.vtex_c'
    'Decals/metal3' = 'materials/decals/metal/bullethole_metal_3_color_psd_9bb60ad0.vtex_c'
    'Decals/metal4' = 'materials/decals/metal/bullethole_metal_1_color_psd_dd6383dc.vtex_c'
    'Decals/brick1' = 'materials/decals/brick/brick1_bullet_color_psd_46e371d2.vtex_c'
    'Decals/brick2' = 'materials/decals/brick/brick2_bullet_color_psd_a812f6d1.vtex_c'
    'Decals/brick3' = 'materials/decals/brick/brick3_bullet_color_psd_872132d9.vtex_c'
    'Decals/plaster1' = 'materials/decals/plaster/plaster1_bullet_color_psd_ff7647c0.vtex_c'
    'Decals/plaster2' = 'materials/decals/plaster/plaster2_bullet_color_psd_2ee36e9b.vtex_c'
    'Decals/plaster3' = 'materials/decals/plaster/plaster01_color_psd_76867935.vtex_c'
    'Decals/plaster4' = 'materials/decals/plaster/plaster02_color_psd_90ac2f6c.vtex_c'
    'Decals/dirt1' = 'materials/decals/dirt/dirt_dark1_color_psd_ec087559.vtex_c'
    'Decals/dirt2' = 'materials/decals/dirt/dirt_dark2_color_psd_ff8b5fb6.vtex_c'
    'Decals/dirt3' = 'materials/decals/dirt/dirt_dark3_color_psd_22f02039.vtex_c'
    'Decals/dirt4' = 'materials/decals/dirt/dirt_dark1_color_psd_5bc9650b.vtex_c'
    'Decals/sand1' = 'materials/decals/dirt/dirt1_color_psd_8bed1d40.vtex_c'
    'Decals/sand2' = 'materials/decals/dirt/dirt2_color_psd_e35e1262.vtex_c'
    'Decals/sand3' = 'materials/decals/dirt/dirt3_color_psd_5986cfbd.vtex_c'
    'Decals/sand4' = 'materials/decals/dirt/dirt1_color_psd_fc0601f3.vtex_c'
    'Decals/wood1' = 'materials/decals/wood/wood_1_decal_color_tga_4f3e1229.vtex_c'
    'Decals/wood2' = 'materials/decals/wood/wood_2_decal_color_tga_10e4a1c7.vtex_c'
    'Decals/wood3' = 'materials/decals/wood/wood_3_decal_color_tga_f5387e3.vtex_c'
    'Decals/wood4' = 'materials/decals/wood/wood_4_decal_color_tga_df536240.vtex_c'
    'Decals/glass1' = 'materials/decals/glass/shot1_color_psd_b0f6b784.vtex_c'
    'Decals/glass2' = 'materials/decals/glass/shot2_color_psd_b5abc562.vtex_c'
    'Decals/glass3' = 'materials/decals/glass/shot3_color_psd_8f58df15.vtex_c'
    'Decals/glass4' = 'materials/decals/glass/shot1_color_psd_98b80e3d.vtex_c'
    'Muzzle/flash1' = 'materials/effects/muzzleflash1_color_tga_b013e2bc.vtex_c'
    'Muzzle/flash3' = 'materials/effects/muzzleflash3_color_tga_98b9c972.vtex_c'
    'Tracers/bullet' = 'materials/particle/effects/bullet_tracer_tintable.vtex_c'
    'Tracers/spark' = 'materials/effects/spark.vtex_c'
    'Tracers/smg_bullet_seq' = 'materials/particle/effects/bullet_tracer_seq.vtex_c'
}

New-Item -ItemType Directory -Force -Path $stage, $destination | Out-Null
foreach ($entry in $assets.GetEnumerator()) {
    $source = $entry.Value
    & $cli -i $archive -f $source -o $stage -d --game $game *> $null
    if ($LASTEXITCODE -ne 0) { throw "Source 2 export failed: $source" }
    $image = Join-Path $stage ($source -replace '\.vtex_c$', '.png')
    if (-not (Test-Path -LiteralPath $image -PathType Leaf)) {
        throw "Source 2 export did not produce a PNG: $source"
    }
    $target = Join-Path $destination ($entry.Key + '.png')
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
    Copy-Item -LiteralPath $image -Destination $target -Force
    Write-Host "$($entry.Key).png <- $source"
}

# Current CS2 AK-47/M4A4 rifle flashes and tracers use sprite sheets. Source 2
# Viewer writes each sequence frame as a separate PNG, so retain representative
# frames under stable names for the Unity effect renderer. The primary flash
# particle randomly chooses sequences 0-3. The original frame-18 exports remain
# available; p0/p1/p2 select frames 20/24/27 for its short manual animation.
# Rifle tracers select sequence 4 of sparks.vtex.
$sequenceAssets = @(
    @{ Target = 'Muzzle/fire_gas'; Source = 'materials/particle/fire_gas/fire_gas_batch_b_top.vtex_c'; Frame = 'materials/particle/fire_gas/fire_gas_batch_b_top_seq0_18.png' }
    @{ Target = 'Muzzle/fire_gas_1'; Source = 'materials/particle/fire_gas/fire_gas_batch_b_top.vtex_c'; Frame = 'materials/particle/fire_gas/fire_gas_batch_b_top_seq1_18.png' }
    @{ Target = 'Muzzle/fire_gas_2'; Source = 'materials/particle/fire_gas/fire_gas_batch_b_top.vtex_c'; Frame = 'materials/particle/fire_gas/fire_gas_batch_b_top_seq2_18.png' }
    @{ Target = 'Muzzle/fire_gas_3'; Source = 'materials/particle/fire_gas/fire_gas_batch_b_top.vtex_c'; Frame = 'materials/particle/fire_gas/fire_gas_batch_b_top_seq3_18.png' }
    @{ Target = 'Muzzle/fire_gas_s0_p0'; Source = 'materials/particle/fire_gas/fire_gas_batch_b_top.vtex_c'; Frame = 'materials/particle/fire_gas/fire_gas_batch_b_top_seq0_20.png' }
    @{ Target = 'Muzzle/fire_gas_s0_p1'; Source = 'materials/particle/fire_gas/fire_gas_batch_b_top.vtex_c'; Frame = 'materials/particle/fire_gas/fire_gas_batch_b_top_seq0_24.png' }
    @{ Target = 'Muzzle/fire_gas_s0_p2'; Source = 'materials/particle/fire_gas/fire_gas_batch_b_top.vtex_c'; Frame = 'materials/particle/fire_gas/fire_gas_batch_b_top_seq0_27.png' }
    @{ Target = 'Muzzle/fire_gas_s1_p0'; Source = 'materials/particle/fire_gas/fire_gas_batch_b_top.vtex_c'; Frame = 'materials/particle/fire_gas/fire_gas_batch_b_top_seq1_20.png' }
    @{ Target = 'Muzzle/fire_gas_s1_p1'; Source = 'materials/particle/fire_gas/fire_gas_batch_b_top.vtex_c'; Frame = 'materials/particle/fire_gas/fire_gas_batch_b_top_seq1_24.png' }
    @{ Target = 'Muzzle/fire_gas_s1_p2'; Source = 'materials/particle/fire_gas/fire_gas_batch_b_top.vtex_c'; Frame = 'materials/particle/fire_gas/fire_gas_batch_b_top_seq1_27.png' }
    @{ Target = 'Muzzle/fire_gas_s2_p0'; Source = 'materials/particle/fire_gas/fire_gas_batch_b_top.vtex_c'; Frame = 'materials/particle/fire_gas/fire_gas_batch_b_top_seq2_20.png' }
    @{ Target = 'Muzzle/fire_gas_s2_p1'; Source = 'materials/particle/fire_gas/fire_gas_batch_b_top.vtex_c'; Frame = 'materials/particle/fire_gas/fire_gas_batch_b_top_seq2_24.png' }
    @{ Target = 'Muzzle/fire_gas_s2_p2'; Source = 'materials/particle/fire_gas/fire_gas_batch_b_top.vtex_c'; Frame = 'materials/particle/fire_gas/fire_gas_batch_b_top_seq2_27.png' }
    @{ Target = 'Muzzle/fire_gas_s3_p0'; Source = 'materials/particle/fire_gas/fire_gas_batch_b_top.vtex_c'; Frame = 'materials/particle/fire_gas/fire_gas_batch_b_top_seq3_20.png' }
    @{ Target = 'Muzzle/fire_gas_s3_p1'; Source = 'materials/particle/fire_gas/fire_gas_batch_b_top.vtex_c'; Frame = 'materials/particle/fire_gas/fire_gas_batch_b_top_seq3_24.png' }
    @{ Target = 'Muzzle/fire_gas_s3_p2'; Source = 'materials/particle/fire_gas/fire_gas_batch_b_top.vtex_c'; Frame = 'materials/particle/fire_gas/fire_gas_batch_b_top_seq3_27.png' }
    @{ Target = 'Muzzle/wispy_flash'; Source = 'materials/particle/simulated/steam/wispy_steam_burst_b.vtex_c'; Frame = 'materials/particle/simulated/steam/wispy_steam_burst_b_seq0_3.png' }
    @{ Target = 'Muzzle/wispy_flash_1'; Source = 'materials/particle/simulated/steam/wispy_steam_burst_b.vtex_c'; Frame = 'materials/particle/simulated/steam/wispy_steam_burst_b_seq1_3.png' }
    @{ Target = 'Muzzle/wispy_flash_2'; Source = 'materials/particle/simulated/steam/wispy_steam_burst_b.vtex_c'; Frame = 'materials/particle/simulated/steam/wispy_steam_burst_b_seq2_3.png' }
    @{ Target = 'Muzzle/wispy_flash_3'; Source = 'materials/particle/simulated/steam/wispy_steam_burst_b.vtex_c'; Frame = 'materials/particle/simulated/steam/wispy_steam_burst_b_seq3_3.png' }
    @{ Target = 'Muzzle/wispy_beam'; Source = 'materials/particle/simulated/steam/wispy_steam_set.vtex_c'; Frame = 'materials/particle/simulated/steam/wispy_steam_set_seq0_3.png' }
    @{ Target = 'Muzzle/smoke'; Source = 'materials/particle/smoke/smokeburst/smokeloop_i_0_sc_hardedge.vtex_c'; Frame = 'materials/particle/smoke/smokeburst/smokeloop_i_0_sc_hardedge_seq0_3.png' }
    @{ Target = 'Tracers/sparks'; Source = 'materials/particle/sparks/sparks.vtex_c'; Frame = 'materials/particle/sparks/sparks_seq4.png' }
)

foreach ($source in ($sequenceAssets | Select-Object -ExpandProperty Source -Unique)) {
    & $cli -i $archive -f $source -o $stage -d --game $game *> $null
    if ($LASTEXITCODE -ne 0) { throw "Source 2 export failed: $source" }
}
foreach ($entry in $sequenceAssets) {
    $image = Join-Path $stage $entry.Frame
    if (-not (Test-Path -LiteralPath $image -PathType Leaf)) {
        throw "Source 2 export did not produce a frame: $($entry.Frame)"
    }
    $target = Join-Path $destination ($entry.Target + '.png')
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
    Copy-Item -LiteralPath $image -Destination $target -Force
    Write-Host "$($entry.Target).png <- $($entry.Frame)"
}
