<# Export verified official third-person character models and animation clips.

   ./Tools/Export-CS2BotAgents.ps1
   python Tools/Prepare-CS2BotAgents.py

   Paths come from CS2BotAnimationCatalog.json, which was checked against the
   official VPK index by Build-CS2BotAnimationCatalog.py. The live archive is
   checked again before export. Source timing and event data go to the stage.
#>
param(
    [string]$Source2Viewer = '.local/Source2Viewer/Source2Viewer-CLI.exe',
    [string]$Vpk = '.local/dust2-complete/game/csgo/pak01_dir.vpk',
    [string]$GameInfo = '.local/dust2-complete/game/csgo/gameinfo.gi',
    [string]$Catalog = 'Tools/CS2BotAnimationCatalog.json',
    [string]$Stage = '.local/bot-animation-probe',
    [string[]]$OnlyNames,
    [switch]$SkipSourceMetadata
)

$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
function Resolve-ProjectPath([string]$Value) {
    if ([System.IO.Path]::IsPathRooted($Value)) {
        return [System.IO.Path]::GetFullPath($Value)
    }
    return [System.IO.Path]::GetFullPath((Join-Path $projectRoot $Value))
}
$Source2Viewer = Resolve-ProjectPath $Source2Viewer
$Vpk = Resolve-ProjectPath $Vpk
$GameInfo = Resolve-ProjectPath $GameInfo
$Catalog = Resolve-ProjectPath $Catalog
$Stage = Resolve-ProjectPath $Stage
foreach ($required in @($Source2Viewer, $Vpk, $GameInfo, $Catalog)) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) {
        throw "Required source file was not found: $required"
    }
}

$resourceMap = Get-Content -LiteralPath $Catalog -Raw | ConvertFrom-Json
if ($resourceMap.schema -ne 1) { throw "Unsupported source catalog schema: $($resourceMap.schema)" }
$names = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
$selected = @(
    foreach ($item in $resourceMap.clips) {
        if ($item.aliasOf) { continue }
        if ($OnlyNames.Count -gt 0 -and $item.name -notin $OnlyNames) { continue }
        if (-not $names.Add($item.name)) { throw "Duplicate imported clip name: $($item.name)" }
        $item
    }
)
if ($selected.Count -eq 0) { throw 'No non-alias clips were selected.' }

$index = & $Source2Viewer -i $Vpk -l -f 'animation/' -e 'vnmclip_c,vnmgraph_c,vnmskel_c' --game $GameInfo
if ($LASTEXITCODE -ne 0) { throw 'Could not list official animation resources in the VPK.' }
$available = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
foreach ($line in $index) {
    if ($line -match '^(?<path>animation/\S+_c)\s+CRC:') {
        [void]$available.Add($Matches['path'])
    }
}
foreach ($item in $selected) {
    if (-not $available.Contains($item.source)) {
        throw "Clip is not present in official VPK: $($item.source)"
    }
}
if (-not $available.Contains($resourceMap.characterSkeleton)) {
    throw "Character skeleton is not present in official VPK: $($resourceMap.characterSkeleton)"
}

New-Item -ItemType Directory -Path $Stage -Force | Out-Null
Copy-Item -LiteralPath $Catalog -Destination (Join-Path $Stage 'source-catalog.json') -Force

function Invoke-Viewer([string[]]$Arguments, [string]$LogPath) {
    $previousErrorAction = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $Source2Viewer @Arguments *> $LogPath
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $previousErrorAction }
    if ($code -ne 0) {
        throw "Source2Viewer failed (exit code $code). See $LogPath"
    }
}

foreach ($agent in $resourceMap.models) {
    $folder = Join-Path $Stage $agent.side
    New-Item -ItemType Directory -Path $folder -Force | Out-Null
    $arguments = @('-i', $Vpk, '-o', $folder, '-f', $agent.source, '-d',
        '--gltf_export_format', 'gltf', '--gltf_export_materials',
        '--gltf_textures_adapt', '--gltf_export_animations',
        '--gltf_mesh_list', 'thirdperson_body,thirdperson_default_gloves',
        '--gltf_animation_list', 'none', '--game', $GameInfo)
    Invoke-Viewer $arguments (Join-Path $folder 'export.log')
    $relative = $agent.source -replace '\.vmdl_c$', '.gltf'
    $output = Join-Path $folder ($relative.Replace('/', '\'))
    if (-not (Test-Path -LiteralPath $output -PathType Leaf)) {
        throw "Model export created no glTF: $($agent.source)"
    }
    Write-Host "Agent model: $($agent.name) <- $($agent.source)"
}

$metadataPath = Join-Path $Stage 'source-metadata.json'
$metadataByName = [System.Collections.Generic.Dictionary[string, object]]::new(
    [System.StringComparer]::Ordinal)
if (Test-Path -LiteralPath $metadataPath -PathType Leaf) {
    foreach ($old in @(Get-Content -LiteralPath $metadataPath -Raw |
            ConvertFrom-Json)) {
        if ($old -and $old.name) {
            $metadataByName[$old.name] = $old
        }
    }
}
$counter = 0
foreach ($clip in $selected) {
    $counter++
    $prefix = Join-Path $Stage ('clip-' + $clip.name)
    $arguments = @('-i', $Vpk, '-o', $prefix, '-f', $clip.source, '-d',
        '--gltf_export_format', 'gltf', '--gltf_export_animations',
        '--game', $GameInfo)
    Invoke-Viewer $arguments ($prefix + '-export.log')
    if (-not (Test-Path -LiteralPath ($prefix + '.gltf') -PathType Leaf)) {
        throw "Clip export created no glTF: $($clip.source)"
    }
    $sourceInfo = [ordered]@{
        name = $clip.name
        source = $clip.source
        skeleton = $resourceMap.characterSkeleton
        frameCount = $null
        durationSeconds = $null
        isAdditive = $null
        events = @()
    }
    if ($SkipSourceMetadata) {
        if (-not $metadataByName.ContainsKey($clip.name) -or
            $metadataByName[$clip.name].source -ne $clip.source -or
            $null -eq $metadataByName[$clip.name].durationSeconds) {
            throw "No matching cached Source 2 metadata for $($clip.name)"
        }
        $sourceInfo = $metadataByName[$clip.name]
    }
    else {
        $data = & $Source2Viewer -i $Vpk -f $clip.source -b DATA --game $GameInfo
        if ($LASTEXITCODE -ne 0 -or $data -match 'UnexpectedMagicException') {
            throw "Could not read Source 2 clip metadata: $($clip.source)"
        }
        $inEvents = $false
        $eventId = $null
        $eventStart = $null
        $readStart = $false
        $events = [System.Collections.Generic.List[object]]::new()
        foreach ($line in $data) {
            if ($line -match '^\tm_nNumFrames = (?<value>\d+)') {
                $sourceInfo.frameCount = [int]$Matches['value']
            }
            elseif ($line -match '^\tm_flDuration = (?<value>[0-9.]+)') {
                $sourceInfo.durationSeconds = [double]::Parse($Matches['value'],
                    [System.Globalization.CultureInfo]::InvariantCulture)
            }
            elseif ($line -match '^\tm_bIsAdditive = (?<value>true|false)') {
                $sourceInfo.isAdditive = $Matches['value'] -eq 'true'
            }
            if ($line -match '^\tm_events =') {
                $inEvents = $true
                $eventId = $null
                $eventStart = $null
                continue
            }
            if (-not $inEvents) { continue }
            if ($line -match '^\t\t\t_class = ') {
                if ($eventId -and $null -ne $eventStart) {
                    $events.Add(@{ id = $eventId; normalizedStart = $eventStart })
                }
                $eventId = $null
                $eventStart = $null
            }
            elseif ($line -match '^\t\t\tm_ID = "(?<value>[^"]+)"') {
                $eventId = $Matches['value']
            }
            elseif ($line -match '^\t\t\tm_flStartTime =') {
                $readStart = $true
            }
            elseif ($readStart -and $line -match '^\t\t\t\tm_flValue = (?<value>[0-9.]+)') {
                $eventStart = [double]::Parse($Matches['value'],
                    [System.Globalization.CultureInfo]::InvariantCulture)
                $readStart = $false
            }
        }
        if ($eventId -and $null -ne $eventStart) {
            $events.Add(@{ id = $eventId; normalizedStart = $eventStart })
        }
        $sourceInfo.events = @($events)
        if ($null -eq $sourceInfo.frameCount -or $null -eq $sourceInfo.durationSeconds) {
            throw "Missing Source 2 frame/duration metadata: $($clip.source)"
        }
    }
    $metadataByName[$clip.name] = $sourceInfo
    Write-Host "[$counter/$($selected.Count)] $($clip.name) <- $($clip.source)"
}
$metadata = @(
    foreach ($clip in $resourceMap.clips) {
        if ($clip.aliasOf) { continue }
        if ($metadataByName.ContainsKey($clip.name)) {
            if ($metadataByName[$clip.name].source -ne $clip.source) {
                throw "Existing metadata source mismatch for $($clip.name)"
            }
            $metadataByName[$clip.name]
        }
    }
)
$metadata | ConvertTo-Json -Depth 8 |
    Set-Content -LiteralPath $metadataPath -Encoding utf8
Write-Host "Exported $($selected.Count) official world clips to $Stage"
