param(
    [Parameter(Mandatory = $true)]
    [string]$Cs2Install,
    [string]$ViewerCli,
    [string]$AssetsRoot,
    [string]$StageBase,
    [string[]]$OnlyWeaponIds,
    [switch]$SkipCt
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$projectRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
if (-not $ViewerCli) {
    $ViewerCli = Join-Path $projectRoot '.local\Source2Viewer\Source2Viewer-CLI.exe'
}
if (-not $AssetsRoot) {
    $AssetsRoot = Join-Path $projectRoot 'UnityProject\Assets\Resources\Viewmodels'
}
if (-not $StageBase) {
    $StageBase = Join-Path $projectRoot '.local\viewmodel-exports'
}
$preparer = Join-Path $PSScriptRoot 'Prepare-CS2Viewmodels.py'
$animatedPreparer = Join-Path $PSScriptRoot 'Prepare-CS2AnimatedViewmodels.py'
$ctPreparer = Join-Path $PSScriptRoot 'Prepare-CS2CtViewmodels.py'
$python = (Get-Command python -ErrorAction Stop).Source
$gameDir = Join-Path $Cs2Install 'game\csgo'
$gameInfo = Join-Path $gameDir 'gameinfo.gi'
$vpk = Join-Path $gameDir 'pak01_dir.vpk'
foreach ($required in @($ViewerCli, $preparer, $animatedPreparer, $ctPreparer, $gameInfo, $vpk)) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) {
        throw "Required source file was not found: $required"
    }
}

# Stage every export before touching Unity assets. Source2Viewer sometimes exits
# successfully after a missing shared archive prevented texture export; the
# preparer checks every referenced image and stops in that case.
$stageRoot = Join-Path ([System.IO.Path]::GetFullPath($StageBase)) ([guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $stageRoot | Out-Null

function Export-Resource {
    param([string]$Resource, [string]$Folder,
        [string]$MeshList, [string]$AnimationList)
    $destination = Join-Path $stageRoot $Folder
    New-Item -ItemType Directory -Force -Path $destination | Out-Null
    $log = Join-Path $destination 'export.log'
    $exportArgs = @('-i', $vpk, '-f', $Resource, '-o', $destination, '-d',
        '--gltf_export_format', 'gltf', '--gltf_export_materials',
        '--gltf_textures_adapt', '--gltf_export_animations')
    if ($MeshList) { $exportArgs += @('--gltf_mesh_list', $MeshList) }
    if ($AnimationList) { $exportArgs += @('--gltf_animation_list', $AnimationList) }
    $exportArgs += @('--game', $gameInfo)
    # Source2Viewer writes shader warnings to stderr after a successful export.
    $previousErrorAction = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    & $ViewerCli @exportArgs *> $log
    $exportCode = $LASTEXITCODE
    $ErrorActionPreference = $previousErrorAction
    if ($exportCode -ne 0) {
        throw "Source2Viewer failed for $Resource (exit code $exportCode). See $log"
    }
    $relative = $Resource -replace '\.(vmdl|vnmclip)_c$', '.gltf'
    $result = Join-Path $destination ($relative.Replace('/', '\'))
    if (-not (Test-Path -LiteralPath $result -PathType Leaf)) {
        throw "Source2Viewer created no glTF for $Resource. See $log"
    }
    return $result
}

$arms = Export-Resource 'weapons/models/shared/arms/weapon_arms.vmdl_c' 'source/arms'
$ctSas = $null
if (-not $SkipCt) {
    # The agent's full-body skeleton has a different hierarchy. Export only
    # its official first-person meshes, then rebind their weighted joints to
    # weapon_arms before combining weapon clips.
    $ctSas = Export-Resource 'agents/models/ctm_sas/ctm_sas.vmdl_c' 'source/ct-agent' `
        -MeshList 'firstperson_default_gloves_arms,firstperson_sleeves' -AnimationList 'none'
}
$clipIndex = & $ViewerCli -i $vpk -l -f 'animation/anims/viewmodel/' -e 'vnmclip_c'
if ($LASTEXITCODE -ne 0) {
    throw "Could not list CS2 viewmodel clips from $vpk"
}
$availableClips = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
foreach ($line in $clipIndex) {
    if ($line -match '^(?<path>animation/anims/viewmodel/\S+\.vnmclip_c)\s+CRC:') {
        [void]$availableClips.Add($Matches['path'])
    }
}

function Get-ActionResources {
    param([hashtable]$Entry)
    $clipFolder = $Entry.Clip.Substring(0, $Entry.Clip.LastIndexOf('/'))
    $idleName = $Entry.Clip.Substring($Entry.Clip.LastIndexOf('/') + 1)
    $suffix = $idleName -replace '^idle\d*_','' -replace '\.vnmclip_c$', ''
    $names = [ordered]@{ idle = $idleName }
    if ($Entry.Name -eq 'knife') {
        $names.draw = "draw_$suffix.vnmclip_c"
        $names.fire = "light_miss1_$suffix.vnmclip_c"
        $names.heavy = "heavy_miss1_$suffix.vnmclip_c"
        $names.inspect = "lookat01_$suffix.vnmclip_c"
    }
    elseif ($Entry.Name -in @('flashbang', 'smokegrenade', 'hegrenade', 'molotov', 'incgrenade', 'decoy')) {
        $names.draw = "draw_$suffix.vnmclip_c"
        $names.throw = "throw_overhand_$suffix.vnmclip_c"
        $names.pullpin = "pullpin_$suffix.vnmclip_c"
        $names.inspect = "lookat01_$suffix.vnmclip_c"
    }
    else {
        $names.draw = "draw_$suffix.vnmclip_c"
        $names.fire = if ($Entry.Name -eq 'elite') { "shoot_right1_$suffix.vnmclip_c" } else { "shoot1_$suffix.vnmclip_c" }
        $names.reload = "reload_$suffix.vnmclip_c"
        $names.inspect = "lookat01_$suffix.vnmclip_c"
        if ($Entry.Name -eq 'usp_silencer') {
            $names.draw = 'draw_silenced_pistol.vnmclip_c'
        }
    }
    $result = [ordered]@{}
    foreach ($action in $names.Keys) {
        $path = "$clipFolder/$($names[$action])"
        if ($availableClips.Contains($path)) {
            $result[$action] = $path
        }
    }
    # CS2 keeps several legitimate weapon-specific variants beside the main
    # draw/fire/reload/inspect clips. Preserve the canonical names above for
    # existing Unity playback, then include every other action in the selected
    # skeleton's folder. `ui_*` clips are menu interactions, not viewmodel play.
    foreach ($path in @($availableClips | Where-Object {
        $_.StartsWith("$clipFolder/", [System.StringComparison]::OrdinalIgnoreCase)
    } | Sort-Object)) {
        if ($path -in $result.Values) { continue }
        $sourceName = [System.IO.Path]::GetFileName($path) -replace '\.vnmclip_c$', ''
        if ($sourceName.StartsWith('ui_', [System.StringComparison]::OrdinalIgnoreCase)) {
            continue
        }
        $action = Get-VariantActionName $sourceName $suffix
        if ($result.Contains($action)) {
            throw "Duplicate action name $action for $($Entry.Name): $path"
        }
        $result[$action] = $path
    }
    return $result
}

function Get-VariantActionName {
    param([string]$SourceName, [string]$Suffix)
    # Source 2 stores derived non-additive clips with a dot and plus sign in
    # the resource basename. Unity action keys are limited to safe characters.
    $action = $SourceName -replace '\.vnmclip\+non_additive$', '_non_additive'
    if ($action.EndsWith("_${Suffix}_lgcy", [System.StringComparison]::OrdinalIgnoreCase)) {
        $action = $action.Substring(0, $action.Length - $Suffix.Length - 6) + '_lgcy'
    }
    elseif ($action.EndsWith("_$Suffix", [System.StringComparison]::OrdinalIgnoreCase)) {
        $action = $action.Substring(0, $action.Length - $Suffix.Length - 1)
    }
    if ($action -eq 'draw' -and $SourceName -eq 'draw_pistol') {
        return 'draw_unsilenced'
    }
    if ($action -match '^shoot_(left|right)1$') {
        return "fire_$($Matches[1])"
    }
    if ($action -match '^shoot1(?<tail>_.*)$') {
        return "fire$($Matches['tail'])"
    }
    if ($action.StartsWith('shoot', [System.StringComparison]::OrdinalIgnoreCase)) {
        return 'fire' + $action.Substring(5)
    }
    if ($action.StartsWith('lookat', [System.StringComparison]::OrdinalIgnoreCase)) {
        return 'inspect_' + $action.Substring(6).TrimStart('_')
    }
    if ($action -eq 'ironsight_shoot') {
        return 'fire_ironsight'
    }
    return $action
}
# Keys match buy-menu ItemIds without the weapon_ prefix. Glock uses the
# existing glock18 resource key, while m4a1 is CS2's M4A4 model directory.
# Silenced weapons share the default rifle/pistol idle animation in CS2.
$loadout = @(
    @{ Name = 'ak47'; Model = 'weapons/models/ak47/weapon_rif_ak47.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_ak/idle_ak.vnmclip_c' },
    @{ Name = 'aug'; Model = 'weapons/models/aug/weapon_rif_aug.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_aug/idle_aug.vnmclip_c' },
    @{ Name = 'awp'; Model = 'weapons/models/awp/weapon_snip_awp.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_awp/idle_awp.vnmclip_c' },
    @{ Name = 'bizon'; Model = 'weapons/models/bizon/weapon_smg_bizon.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_bizon/idle_bizon.vnmclip_c' },
    @{ Name = 'cz75a'; Model = 'weapons/models/cz75a/weapon_pist_cz75a.vmdl_c'; Clip = 'animation/anims/viewmodel/pistol/pistol_cz75a/idle_cz75a.vnmclip_c' },
    @{ Name = 'deagle'; Model = 'weapons/models/deagle/weapon_pist_deagle.vmdl_c'; Clip = 'animation/anims/viewmodel/pistol/pistol_deagle/idle_deagle.vnmclip_c' },
    @{ Name = 'decoy'; Model = 'weapons/models/grenade/decoy/weapon_decoy.vmdl_c'; Clip = 'animation/anims/viewmodel/grenade/_default_grenade/idle_grenade.vnmclip_c' },
    @{ Name = 'elite'; Model = 'weapons/models/elite/weapon_pist_elite.vmdl_c'; Clip = 'animation/anims/viewmodel/pistol/pistol_elite/idle_elite.vnmclip_c' },
    @{ Name = 'famas'; Model = 'weapons/models/famas/weapon_rif_famas.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_famas/idle_famas.vnmclip_c' },
    @{ Name = 'fiveseven'; Model = 'weapons/models/fiveseven/weapon_pist_fiveseven.vmdl_c'; Clip = 'animation/anims/viewmodel/pistol/pistol_fiveseven/idle_fiveseven.vnmclip_c' },
    @{ Name = 'flashbang'; Model = 'weapons/models/grenade/flashbang/weapon_flashbang.vmdl_c'; Clip = 'animation/anims/viewmodel/grenade/grenade_flashbang/idle_flashbang.vnmclip_c' },
    @{ Name = 'galilar'; Model = 'weapons/models/galilar/weapon_rif_galilar.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_galilar/idle_galilar.vnmclip_c' },
    @{ Name = 'g3sg1'; Model = 'weapons/models/g3sg1/weapon_snip_g3sg1.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_g3sg1/idle1_g3sg1.vnmclip_c' },
    @{ Name = 'glock18'; Model = 'weapons/models/glock18/weapon_pist_glock18.vmdl_c'; Clip = 'animation/anims/viewmodel/pistol/pistol_glock18/idle_glock.vnmclip_c' },
    @{ Name = 'hegrenade'; Model = 'weapons/models/grenade/hegrenade/weapon_hegrenade.vmdl_c'; Clip = 'animation/anims/viewmodel/grenade/grenade_hegrenade/idle_hegrenade.vnmclip_c' },
    @{ Name = 'hkp2000'; Model = 'weapons/models/hkp2000/weapon_pist_hkp2000.vmdl_c'; Clip = 'animation/anims/viewmodel/pistol/pistol_hkp2000/idle_hkp.vnmclip_c' },
    @{ Name = 'incgrenade'; Model = 'weapons/models/grenade/incendiary/weapon_incendiarygrenade.vmdl_c'; Clip = 'animation/anims/viewmodel/grenade/grenade_incendiary/idle_incendiary.vnmclip_c' },
    @{ Name = 'm4a1'; Model = 'weapons/models/m4a4/weapon_rif_m4a4.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_m4a4/idle_m4a4.vnmclip_c' },
    @{ Name = 'm4a1_silencer'; Model = 'weapons/models/m4a1_silencer/weapon_rif_m4a1_silencer.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/_default_rifle/idle_rifle.vnmclip_c' },
    @{ Name = 'm249'; Model = 'weapons/models/m249/weapon_mach_m249.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_m249/idle1_m249.vnmclip_c' },
    @{ Name = 'mac10'; Model = 'weapons/models/mac10/weapon_smg_mac10.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_mac10/idle_mac10.vnmclip_c' },
    @{ Name = 'mag7'; Model = 'weapons/models/mag7/weapon_shot_mag7.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_mag7/idle_mag7.vnmclip_c' },
    @{ Name = 'molotov'; Model = 'weapons/models/grenade/molotov/weapon_molotov.vmdl_c'; Clip = 'animation/anims/viewmodel/grenade/grenade_molotov/idle_molotov.vnmclip_c' },
    @{ Name = 'mp5sd'; Model = 'weapons/models/mp5sd/weapon_smg_mp5sd.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_mp5sd/idle_mp5sd.vnmclip_c' },
    @{ Name = 'mp7'; Model = 'weapons/models/mp7/weapon_smg_mp7.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_mp7/idle_mp7.vnmclip_c' },
    @{ Name = 'mp9'; Model = 'weapons/models/mp9/weapon_smg_mp9.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_mp9/idle_mp9.vnmclip_c' },
    @{ Name = 'negev'; Model = 'weapons/models/negev/weapon_mach_negev.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_negev/idle_negev.vnmclip_c' },
    @{ Name = 'nova'; Model = 'weapons/models/nova/weapon_shot_nova.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_nova/idle_nova.vnmclip_c' },
    @{ Name = 'p250'; Model = 'weapons/models/p250/weapon_pist_p250.vmdl_c'; Clip = 'animation/anims/viewmodel/pistol/pistol_p250/idle_p250.vnmclip_c' },
    @{ Name = 'p90'; Model = 'weapons/models/p90/weapon_smg_p90.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_p90/idle_p90.vnmclip_c' },
    @{ Name = 'revolver'; Model = 'weapons/models/revolver/weapon_pist_revolver.vmdl_c'; Clip = 'animation/anims/viewmodel/pistol/pistol_revolver/idle_revolver.vnmclip_c' },
    @{ Name = 'sawedoff'; Model = 'weapons/models/sawedoff/weapon_shot_sawedoff.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_sawedoff/idle_sawedoff.vnmclip_c' },
    @{ Name = 'scar20'; Model = 'weapons/models/scar20/weapon_snip_scar20.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_scar20/idle_scar20.vnmclip_c' },
    @{ Name = 'sg556'; Model = 'weapons/models/sg556/weapon_rif_sg556.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_sg556/idle_sg556.vnmclip_c' },
    @{ Name = 'smokegrenade'; Model = 'weapons/models/grenade/smokegrenade/weapon_smokegrenade.vmdl_c'; Clip = 'animation/anims/viewmodel/grenade/grenade_smokegrenade/idle_smoke.vnmclip_c' },
    @{ Name = 'ssg08'; Model = 'weapons/models/ssg08/weapon_snip_ssg08.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_ssg08/idle_ssg08.vnmclip_c' },
    @{ Name = 'taser'; Model = 'weapons/models/taser/weapon_pist_taser.vmdl_c'; Clip = 'animation/anims/viewmodel/pistol/pistol_taser/idle_taser.vnmclip_c' },
    @{ Name = 'tec9'; Model = 'weapons/models/tec9/weapon_pist_tec9.vmdl_c'; Clip = 'animation/anims/viewmodel/pistol/pistol_tec9/idle_tec9.vnmclip_c' },
    @{ Name = 'ump45'; Model = 'weapons/models/ump45/weapon_smg_ump45.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_ump45/idle_ump45.vnmclip_c' },
    @{ Name = 'usp_silencer'; Model = 'weapons/models/usp_silencer/weapon_pist_usp_silencer.vmdl_c'; Clip = 'animation/anims/viewmodel/pistol/_default_pistol/idle_pistol.vnmclip_c' },
    @{ Name = 'xm1014'; Model = 'weapons/models/xm1014/weapon_shot_xm1014.vmdl_c'; Clip = 'animation/anims/viewmodel/rifle/rifle_xm1014/idle_xm1014.vnmclip_c' },
    @{ Name = 'knife'; Model = 'weapons/models/knife/knife_default_t/weapon_knife_default_t.vmdl_c'; Clip = 'animation/anims/viewmodel/knife/knife_default_t/idle_default_t.vnmclip_c' }
)

if ($OnlyWeaponIds) {
    $unknown = @($OnlyWeaponIds | Where-Object { $_ -notin $loadout.Name })
    if ($unknown.Count -gt 0) {
        throw "Unknown viewmodel key(s): $($unknown -join ', ')"
    }
    $loadout = @($loadout | Where-Object { $_.Name -in $OnlyWeaponIds })
}

$sourceManifest = [ordered]@{
    format = 1
    arms = [System.IO.Path]::GetRelativePath($stageRoot, $arms).Replace('\', '/')
    weapons = [ordered]@{}
}
$failures = [System.Collections.Generic.List[string]]::new()
foreach ($entry in $loadout) {
    try {
        $model = Export-Resource $entry.Model ('source/' + $entry.Name + '/model')
        $clip = Export-Resource $entry.Clip ('source/' + $entry.Name + '/clip')
        $prepared = Join-Path $stageRoot ('prepared/' + $entry.Name)
        $prepareArgs = @('--arms', $arms, '--weapon', $model, '--clip', $clip, '--out', $prepared,
            '--action', "idle=$clip")
        $actionResources = Get-ActionResources $entry
        $actionPaths = [ordered]@{}
        foreach ($action in $actionResources.Keys) {
            if ($action -eq 'idle') { continue }
            $actionGltf = Export-Resource $actionResources[$action] ('source/' + $entry.Name + '/actions/' + $action)
            # The posed fallback only needs the original canonical clips.
            # Variants are embedded into the skinned animated model below.
            if ($action -in @('draw', 'fire', 'reload', 'inspect', 'throw', 'pullpin', 'heavy')) {
                $prepareArgs += @('--action', "$action=$actionGltf")
            }
            $actionPaths[$action] = [System.IO.Path]::GetRelativePath($stageRoot, $actionGltf).Replace('\', '/')
        }
        & $python $preparer @prepareArgs
        if ($LASTEXITCODE -ne 0) {
            throw "Preparer rejected $($entry.Name)"
        }
        $sourceManifest.weapons[$entry.Name] = [ordered]@{
            model = [System.IO.Path]::GetRelativePath($stageRoot, $model).Replace('\', '/')
            idle = [System.IO.Path]::GetRelativePath($stageRoot, $clip).Replace('\', '/')
            actions = $actionPaths
        }
    }
    catch {
        $failures.Add("$($entry.Name): $($_.Exception.Message)")
    }
}
if ($failures.Count -gt 0) {
    $failures | ForEach-Object { Write-Warning $_ }
    throw "$($failures.Count) viewmodel(s) failed. Export logs remain in $stageRoot; Unity assets were not changed."
}
($sourceManifest | ConvertTo-Json -Depth 8) | Set-Content -LiteralPath (Join-Path $stageRoot 'source-manifest.json') -Encoding utf8
$animatedRoot = Join-Path $stageRoot 'animated'
& $python $animatedPreparer --stage $stageRoot --key all --out $animatedRoot
if ($LASTEXITCODE -ne 0) {
    throw "Animated viewmodel preparation failed. Export logs remain in $stageRoot; Unity assets were not changed."
}

$assetRootFull = [System.IO.Path]::GetFullPath($AssetsRoot)
$projectPrefix = $projectRoot + [System.IO.Path]::DirectorySeparatorChar
if (-not $assetRootFull.StartsWith($projectPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Viewmodel asset destination must be inside this workspace: $assetRootFull"
}
New-Item -ItemType Directory -Force -Path $assetRootFull | Out-Null
foreach ($file in Get-ChildItem -LiteralPath (Join-Path $stageRoot 'prepared') -Recurse -File) {
    $relative = [System.IO.Path]::GetRelativePath((Join-Path $stageRoot 'prepared'), $file.FullName)
    $destination = Join-Path $assetRootFull $relative
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
    Copy-Item -LiteralPath $file.FullName -Destination $destination -Force
}
foreach ($file in Get-ChildItem -LiteralPath $animatedRoot -Recurse -File) {
    $relative = [System.IO.Path]::GetRelativePath($animatedRoot, $file.FullName)
    $destination = Join-Path $assetRootFull $relative
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
    Copy-Item -LiteralPath $file.FullName -Destination $destination -Force
}

$available = @(
    Get-ChildItem -LiteralPath $assetRootFull -Directory |
        Where-Object {
            (Test-Path -LiteralPath (Join-Path $_.FullName 'arms\arms.gltf') -PathType Leaf) -and
            (Test-Path -LiteralPath (Join-Path $_.FullName 'weapon\weapon.gltf') -PathType Leaf)
        } |
        ForEach-Object { $_.Name } |
        Sort-Object
)
[System.IO.File]::WriteAllLines((Join-Path $assetRootFull 'available.txt'),
    [string[]]$available, [System.Text.UTF8Encoding]::new($false))

if (-not $SkipCt) {
    $ctAssetRoot = Join-Path $assetRootFull 'ct'
    $ctLog = Join-Path $stageRoot 'ct-prepare.log'
    & $python $ctPreparer --stage $stageRoot --sas-gltf $ctSas `
        --out $ctAssetRoot --t-assets-root $assetRootFull --key all *> $ctLog
    if ($LASTEXITCODE -ne 0) {
        throw "CT viewmodel preparation failed. See $ctLog"
    }
    Write-Host "Prepared $($loadout.Count) SAS CT animated viewmodels in $ctAssetRoot"
}

Write-Host "Prepared $($loadout.Count) CS2 first-person viewmodels in $assetRootFull"
Write-Host "Available viewmodel keys: $($available.Count)"
Write-Host "Export logs: $stageRoot"
Write-Host 'Open Unity to import the glTF files, then build the Windows viewer.'
