param(
    [Parameter(Mandatory = $true)]
    [string]$Cs2Install,
    [string]$ViewerCli
)

# Compatibility wrapper: Dust2 irradiance is now exported with the full lightmap set.
$args = @{
    Cs2Install = $Cs2Install
    Maps = @('de_dust2')
}
if ($ViewerCli) {
    $args.ViewerCli = $ViewerCli
}
& (Join-Path $PSScriptRoot 'Export-CS2Lightmaps.ps1') @args
