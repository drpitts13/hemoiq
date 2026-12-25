<#
.SYNOPSIS
  Fails when line coverage of classes in a namespace is below a minimum.
.EXAMPLE
  ./build/Check-Coverage.ps1 -Cobertura coverage/Cobertura.xml -Namespace HemoIQ.Services -MinimumLinePercent 70
#>
param(
    [Parameter(Mandatory)] [string] $Cobertura,
    [Parameter(Mandatory)] [string] $Namespace,
    [Parameter(Mandatory)] [double] $MinimumLinePercent
)

if (-not (Test-Path $Cobertura)) { Write-Error "Coverage file not found: $Cobertura"; exit 1 }
[xml] $xml = Get-Content -Raw $Cobertura

$covered = 0; $total = 0
foreach ($class in $xml.coverage.packages.package.classes.class) {
    if (-not $class.name.StartsWith("$Namespace.")) { continue }
    foreach ($line in $class.lines.line) {
        $total++
        if ([int]$line.hits -gt 0) { $covered++ }
    }
}

if ($total -eq 0) { Write-Error "No lines found for namespace $Namespace"; exit 1 }
$percent = [math]::Round(100.0 * $covered / $total, 1)
Write-Host "$Namespace line coverage: $percent% ($covered of $total lines); minimum $MinimumLinePercent%"
if ($percent -lt $MinimumLinePercent) {
    Write-Error "$Namespace line coverage $percent% is below the minimum $MinimumLinePercent%"
    exit 1
}
