#Requires -Version 5.1
[CmdletBinding()]
param(
    # The release version (the CI release workflow passes the tag's version).
    [string] $Version = "2.0.0"
)

$ErrorActionPreference = "Stop"

$installerDir = $PSScriptRoot
$repoRoot = Split-Path -Parent $installerDir
$projectPath = Join-Path $repoRoot "HemoIQ\HemoIQ.csproj"
$issPath = Join-Path $installerDir "HemoIQ.iss"
$publishDir = Join-Path $repoRoot "HemoIQ\bin\Release\net8.0-windows\win-x64\publish"
$outputDir = Join-Path $installerDir "output"

function Find-Iscc {
    $candidates = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles}\Inno Setup 6\ISCC.exe",
        "${env:LOCALAPPDATA}\Programs\Inno Setup 6\ISCC.exe"
    )
    foreach ($path in $candidates) {
        if (Test-Path $path) {
            return $path
        }
    }
    $fromPath = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($fromPath) {
        return $fromPath.Source
    }
    return $null
}

$iscc = Find-Iscc
if (-not $iscc) {
    Write-Error @"
Inno Setup 6 was not found. Install it, then re-run this script.

Download: https://jrsoftware.org/isdl.php
Expected location: C:\Program Files (x86)\Inno Setup 6\ISCC.exe
"@
}

Write-Host "Publishing HemoIQ (win-x64, self-contained)..."
if ($Version -notmatch '^(\d+)\.(\d+)\.(\d+)(-[0-9A-Za-z][0-9A-Za-z.-]*)?$') { throw "'$Version' is not a version such as 2.1.0." }
$fileVersion = "$($Matches[1]).$($Matches[2]).$($Matches[3]).0"
dotnet publish $projectPath `
    -c Release `
    -p:PublishProfile=Win64Installer `
    -p:Version=$Version `
    -p:FileVersion=$fileVersion `
    -p:AssemblyVersion=$fileVersion `
    --nologo
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

$exePath = Join-Path $publishDir "HemoIQ.exe"
if (-not (Test-Path $exePath)) {
    throw "Publish succeeded but HemoIQ.exe was not found at $publishDir."
}

$manualPath = Join-Path $publishDir "USER_MANUAL.md"
Write-Host "Writing the user manual..."
$manualProc = Start-Process -FilePath $exePath -ArgumentList @('--write-manual', $manualPath) -Wait -PassThru
if ($manualProc.ExitCode -ne 0) {
    throw "The application did not write the user manual (exit $($manualProc.ExitCode))."
}
if (-not (Test-Path $manualPath)) {
    throw "USER_MANUAL.md was not written to $publishDir."
}
Copy-Item $manualPath (Join-Path $repoRoot "docs\USER_MANUAL.md") -Force

Write-Host "Writing the installed-files list..."
& (Join-Path $repoRoot "build\Write-InstalledFilesList.ps1") -PublishDir $publishDir -Version $Version

if (-not (Test-Path $outputDir)) {
    New-Item -ItemType Directory -Path $outputDir | Out-Null
}

Write-Host "Compiling installer with Inno Setup..."
& $iscc "/DMyAppVersion=$Version" "/DMyFileVersion=$fileVersion" $issPath
if ($LASTEXITCODE -ne 0) {
    throw "Inno Setup compilation failed with exit code $LASTEXITCODE."
}

$setupExe = Join-Path $outputDir "HemoIQ-Setup-$Version.exe"
if (-not (Test-Path $setupExe)) {
    throw "Installer was not created at $setupExe."
}

Write-Host "Installer created: $setupExe"
