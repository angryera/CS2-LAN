param(
    [Parameter(Mandatory = $true)]
    [string]$Cs2Install,
    [string]$ViewerCli,
    [string[]]$Maps = @('de_dust2', 'de_inferno', 'de_nuke')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$projectRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
if (-not $ViewerCli) {
    $ViewerCli = Join-Path $projectRoot '.local\Source2Viewer\Source2Viewer-CLI.exe'
}
$gameDir = Join-Path $Cs2Install 'game\csgo'
$gameInfo = Join-Path $gameDir 'gameinfo.gi'
foreach ($sourcePath in @($ViewerCli, $gameInfo)) {
    if (-not (Test-Path -LiteralPath $sourcePath -PathType Leaf)) {
        throw "Required source file was not found: $sourcePath"
    }
}

$targetRoot = Join-Path $projectRoot 'UnityProject\Assets\Lightmaps'
$rawRoot = Join-Path $projectRoot '.local\cs2-lightmaps'
New-Item -ItemType Directory -Force -Path $targetRoot | Out-Null
New-Item -ItemType Directory -Force -Path $rawRoot | Out-Null

function Get-MapVpk([string]$mapName) {
    $path = Join-Path $gameDir "maps\$mapName.vpk"
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Map VPK was not found: $path"
    }
    return $path
}

foreach ($mapName in $Maps) {
    $mapVpk = Get-MapVpk $mapName
    $staging = Join-Path $rawRoot ($mapName + '-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $staging | Out-Null

    Write-Host "Listing $mapName lightmaps..."
    $list = & $ViewerCli -i $mapVpk -l -f "maps/$mapName/lightmaps/" --game $gameInfo
    if ($LASTEXITCODE -ne 0) {
        throw "Source 2 Viewer failed to list $mapName lightmaps (exit code $LASTEXITCODE)."
    }
    $entries = @($list | Where-Object { $_ -match "maps/$mapName/lightmaps/" })
    if ($entries.Count -eq 0) {
        Write-Warning "No lightmap resources found for $mapName."
        continue
    }
    Write-Host "  $($entries.Count) resources"

    Write-Host "Extracting/decompiling maps/$mapName/lightmaps/ ..."
    & $ViewerCli -i $mapVpk -f "maps/$mapName/lightmaps/" -o $staging -d --game $gameInfo
    if ($LASTEXITCODE -ne 0) {
        throw "Source 2 Viewer failed to extract $mapName lightmaps (exit code $LASTEXITCODE)."
    }

    $sourceDir = Join-Path $staging "maps\$mapName\lightmaps"
    if (-not (Test-Path -LiteralPath $sourceDir -PathType Container)) {
        throw "Extracted lightmaps folder missing: $sourceDir"
    }

    $mapTarget = Join-Path $targetRoot $mapName
    if (Test-Path -LiteralPath $mapTarget) {
        Remove-Item -LiteralPath $mapTarget -Recurse -Force
    }
    New-Item -ItemType Directory -Force -Path $mapTarget | Out-Null
    Copy-Item -Path (Join-Path $sourceDir '*') -Destination $mapTarget -Recurse -Force

    # Keep Dust2's historical flat irradiance path used by MapSceneBuilder.
    if ($mapName -eq 'de_dust2') {
        $irradiance = Join-Path $mapTarget 'irradiance.exr'
        if (-not (Test-Path -LiteralPath $irradiance -PathType Leaf)) {
            throw "Dust2 irradiance.exr was not produced at $irradiance"
        }
        Copy-Item -LiteralPath $irradiance -Destination (Join-Path $targetRoot 'de_dust2_irradiance.exr') -Force
    }

    $manifest = [ordered]@{
        map = $mapName
        exportedUtc = [DateTime]::UtcNow.ToString('o')
        sourceVpk = $mapVpk
        resourceCount = $entries.Count
        files = @(Get-ChildItem -LiteralPath $mapTarget -Recurse -File | ForEach-Object {
            [ordered]@{
                path = $_.FullName.Substring($mapTarget.Length + 1).Replace('\', '/')
                bytes = $_.Length
            }
        })
    }
    $manifestPath = Join-Path $mapTarget 'export-manifest.json'
    ($manifest | ConvertTo-Json -Depth 5) | Set-Content -LiteralPath $manifestPath -Encoding UTF8
    Write-Host "Exported $mapName lightmaps to $mapTarget"
}

Write-Host "Done. Lightmaps root: $targetRoot"
