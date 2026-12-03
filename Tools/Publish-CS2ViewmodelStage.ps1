<# Validate and publish a staged CS2 viewmodel export into Unity.
   A stage can be retried after correcting its source-manifest.json without
   re-exporting every model and animation resource from the VPK.
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$StageRoot,
    [string]$AssetsRoot,
    [switch]$SkipCt
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$stage = (Resolve-Path -LiteralPath $StageRoot).Path
if (-not $AssetsRoot) {
    $AssetsRoot = Join-Path $projectRoot 'UnityProject\Assets\Resources\Viewmodels'
}
$assetRoot = [System.IO.Path]::GetFullPath($AssetsRoot)
if (-not $assetRoot.StartsWith($projectRoot + [IO.Path]::DirectorySeparatorChar,
        [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Viewmodel asset destination must be inside this workspace: $assetRoot"
}
$manifestPath = Join-Path $stage 'source-manifest.json'
if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
    throw "Staged source manifest is missing: $manifestPath"
}
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
if ($manifest.format -ne 1) { throw 'Unsupported staged source manifest format' }
$keys = @($manifest.weapons.PSObject.Properties.Name)
if ($keys.Count -eq 0) { throw 'Staged source manifest contains no weapons' }

$python = (Get-Command python -ErrorAction Stop).Source
$animatedRoot = Join-Path $stage 'animated'
& $python (Join-Path $PSScriptRoot 'Prepare-CS2AnimatedViewmodels.py') `
    --stage $stage --key all --out $animatedRoot
if ($LASTEXITCODE -ne 0) {
    throw "Animated viewmodel preparation failed. Stage retained at $stage"
}
foreach ($key in $keys) {
    foreach ($relative in @(
            "prepared\$key\arms\arms.gltf"
            "prepared\$key\weapon\weapon.gltf"
            "animated\$key\animated\animated.gltf"
            "animated\$key\animated\manifest.json"
        )) {
        $file = Join-Path $stage $relative
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) {
            throw "Staged viewmodel asset is missing: $file"
        }
    }
}

New-Item -ItemType Directory -Force -Path $assetRoot | Out-Null
foreach ($folder in @('prepared', 'animated')) {
    $sourceRoot = Join-Path $stage $folder
    foreach ($file in Get-ChildItem -LiteralPath $sourceRoot -Recurse -File) {
        $relative = [System.IO.Path]::GetRelativePath($sourceRoot, $file.FullName)
        $destination = Join-Path $assetRoot $relative
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $destination -Force
    }
}
$available = @(
    Get-ChildItem -LiteralPath $assetRoot -Directory |
        Where-Object {
            (Test-Path -LiteralPath (Join-Path $_.FullName 'arms\arms.gltf') -PathType Leaf) -and
            (Test-Path -LiteralPath (Join-Path $_.FullName 'weapon\weapon.gltf') -PathType Leaf)
        } |
        ForEach-Object { $_.Name } |
        Sort-Object
)
[System.IO.File]::WriteAllLines((Join-Path $assetRoot 'available.txt'),
    [string[]]$available, [System.Text.UTF8Encoding]::new($false))

if (-not $SkipCt) {
    $ctSas = Join-Path $stage 'source\ct-agent\agents\models\ctm_sas\ctm_sas.gltf'
    if (-not (Test-Path -LiteralPath $ctSas -PathType Leaf)) {
        throw "Staged SAS CT arms are missing: $ctSas"
    }
    $ctAssetRoot = Join-Path $assetRoot 'ct'
    $ctLog = Join-Path $stage 'ct-prepare.log'
    & $python (Join-Path $PSScriptRoot 'Prepare-CS2CtViewmodels.py') `
        --stage $stage --sas-gltf $ctSas --out $ctAssetRoot `
        --t-assets-root $assetRoot --key all *> $ctLog
    if ($LASTEXITCODE -ne 0) { throw "CT viewmodel preparation failed. See $ctLog" }
    Write-Host "Prepared $($keys.Count) SAS CT animated viewmodels in $ctAssetRoot"
}
Write-Host "Prepared $($keys.Count) CS2 first-person viewmodels in $assetRoot"
Write-Host "Available viewmodel keys: $($available.Count)"
Write-Host "Export logs: $stage"
