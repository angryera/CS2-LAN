<#
.SYNOPSIS
Build a DepotDownloader filelist for shared CS2 chunks named in Source 2 Viewer missing-resource logs.

.EXAMPLE
.\Tools\Get-NeededPak01Chunks.ps1 -LogPath .local\dust2-export.log,.local\inferno-export.log

.NOTES
The default index is .local\pak01-index.txt from Source2Viewer-CLI --vpk_dir.
The default output is .local\pak01-needed-filelist.txt.
#>
param(
    [Parameter(Mandatory = $true)]
    [string[]]$LogPath,

    [string]$IndexPath,

    [string]$OutputPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$projectRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
if (-not $IndexPath) {
    $IndexPath = Join-Path $projectRoot '.local\pak01-index.txt'
}
if (-not $OutputPath) {
    $OutputPath = Join-Path $projectRoot '.local\pak01-needed-filelist.txt'
}

function Normalize-ResourcePath {
    param([string]$Value)

    $path = $Value.Trim().Trim('"', "'", '(', ')', '[', ']', ',', ';').Replace('\', '/')
    if ($path -match '(?i)\.vpk:(?<inside>.+)$') {
        $path = $Matches['inside']
    }
    if ($path -match '(?i)(?:^|/)game/csgo/(?<inside>.+)$') {
        $path = $Matches['inside']
    }
    elseif ($path -match '(?i)^csgo/(?<inside>.+)$') {
        $path = $Matches['inside']
    }

    $path = $path.TrimStart('.', '/')
    if ($path -notmatch '(?i)^[a-z0-9_+ .@-]+(?:/[a-z0-9_+ .@-]+)*\.[a-z0-9_]+$') {
        return $null
    }
    return $path.ToLowerInvariant()
}

$indexFile = (Resolve-Path -LiteralPath $IndexPath -ErrorAction Stop).Path
$logFiles = @(
    foreach ($path in $LogPath) {
        (Resolve-Path -LiteralPath $path -ErrorAction Stop).Path
    }
)

$missingLinePattern = '(?i)failed\s+(?:to\s+load|loading|to\s+find)|could\s+not\s+(?:load|find)|unable\s+to\s+load|cannot\s+find|not\s+found|missing'
$quotedPathPattern = '["''](?<path>[^"'']+)["'']'
$barePathPattern = '(?i)(?<path>[a-z0-9_.+@-]+(?:[\\/][a-z0-9_.+@-]+)+\.[a-z0-9_]+)'
$requested = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
$directChunkNumbers = [System.Collections.Generic.HashSet[int]]::new()
$missingLines = 0

foreach ($logFile in $logFiles) {
    foreach ($line in [System.IO.File]::ReadLines($logFile)) {
        if ($line -notmatch $missingLinePattern) {
            continue
        }
        $missingLines++

        foreach ($match in [regex]::Matches($line, '(?i)pak01_(?<number>\d+)\.vpk')) {
            [void]$directChunkNumbers.Add([int]$match.Groups['number'].Value)
        }

        foreach ($match in [regex]::Matches($line, $quotedPathPattern)) {
            $path = Normalize-ResourcePath $match.Groups['path'].Value
            if ($path) {
                [void]$requested.Add($path)
            }
        }
        foreach ($match in [regex]::Matches($line, $barePathPattern)) {
            $path = Normalize-ResourcePath $match.Groups['path'].Value
            if ($path) {
                [void]$requested.Add($path)
            }
        }
    }
}

if ($requested.Count -eq 0 -and $directChunkNumbers.Count -eq 0) {
    throw "No missing resource paths were found in the supplied log(s). The previous filelist was left untouched."
}

$candidateToOriginal = [System.Collections.Generic.Dictionary[string, System.Collections.Generic.HashSet[string]]]::new([System.StringComparer]::OrdinalIgnoreCase)
foreach ($path in $requested) {
    $candidates = @($path)
    if ($path -match '(?i)\.(v[a-z0-9]+)$') {
        $candidates += "${path}_c"
    }
    foreach ($candidate in $candidates) {
        if (-not $candidateToOriginal.ContainsKey($candidate)) {
            $candidateToOriginal[$candidate] = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
        }
        [void]$candidateToOriginal[$candidate].Add($path)
    }
}

$matched = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
$embedded = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
$chunkNumbers = [System.Collections.Generic.HashSet[int]]::new()
foreach ($number in $directChunkNumbers) { [void]$chunkNumbers.Add($number) }
$indexEntryPattern = '^(?<path>\S+)\s+crc=0x[0-9a-fA-F]+\s+metadatasz=\d+\s+fnumber=(?<number>\d+)\b'

foreach ($line in [System.IO.File]::ReadLines($indexFile)) {
    if ($line -notmatch $indexEntryPattern) {
        continue
    }
    $entryPath = $Matches['path']
    if (-not $candidateToOriginal.ContainsKey($entryPath)) {
        continue
    }
    $number = [int]$Matches['number']
    foreach ($path in $candidateToOriginal[$entryPath]) {
        [void]$matched.Add($path)
        if ($number -eq 32767) {
            [void]$embedded.Add($path)
        }
    }
    if ($number -ne 32767) {
        [void]$chunkNumbers.Add($number)
    }
}

if ($matched.Count -eq 0 -and $directChunkNumbers.Count -eq 0) {
    throw "None of the $($requested.Count) missing resource paths matched $indexFile. The previous filelist was left untouched."
}

$unmatched = @($requested | Where-Object { -not $matched.Contains($_) } | Sort-Object)
$fileList = @(
    foreach ($number in @($chunkNumbers | Sort-Object)) {
        'game/csgo/pak01_{0:D3}.vpk' -f $number
    }
)

$outputFile = [System.IO.Path]::GetFullPath($OutputPath)
$outputDirectory = [System.IO.Path]::GetDirectoryName($outputFile)
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
[System.IO.File]::WriteAllLines($outputFile, [string[]]$fileList, [System.Text.UTF8Encoding]::new($false))

Write-Host "Missing-resource log lines: $missingLines"
Write-Host "Unique resource paths: $($requested.Count)"
Write-Host "Matched in pak01 index: $($matched.Count)"
Write-Host "Unmatched: $($unmatched.Count)"
Write-Host "Stored in pak01_dir.vpk itself: $($embedded.Count)"
Write-Host "Direct missing archive references: $($directChunkNumbers.Count)"
Write-Host "Numbered chunks needed: $($chunkNumbers.Count)"
Write-Host "DepotDownloader filelist: $outputFile"
if ($unmatched.Count -gt 0) {
    $examples = (@($unmatched | Select-Object -First 10) -join ', ')
    Write-Warning "Some resources were not in this pak01 index (possibly map-local, another package, or an unrecognized path). First 10: $examples"
}
