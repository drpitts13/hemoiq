<#
.SYNOPSIS
  Checks downloaded HemoIQ release files against release-manifest.json: the manifest's
  signature (when a public key is available) and every listed file's size and SHA-256.

.DESCRIPTION
  Put the downloaded files and release-manifest.json (and release-manifest.json.sig) in one
  folder and run this script there. Works in Windows PowerShell 5.1 and PowerShell 7.

  The signature is checked with -PublicKey (base64 SubjectPublicKeyInfo, the value of
  ReleaseSigningKey.PublicKeySpkiBase64) or, when the script runs from a HemoIQ source tree,
  the key in HemoIQ/Services/Updates/ReleaseSigningKey.cs. Without a key or a .sig file the
  signature is reported as not checked; the file hashes are still checked.

  Exit code 0 when everything matches, 1 otherwise.

.EXAMPLE
  .\Verify-Release.ps1 -Manifest C:\Downloads\HemoIQ\release-manifest.json
#>
[CmdletBinding()]
param(
    [string] $Manifest = (Join-Path (Get-Location) "release-manifest.json"),
    [string] $Directory = "",
    [string] $PublicKey = "",
    [switch] $RequireSignature
)

$ErrorActionPreference = "Stop"
if (-not (Test-Path -LiteralPath $Manifest)) { Write-Error "Manifest not found: $Manifest"; exit 1 }
$Manifest = (Resolve-Path -LiteralPath $Manifest).Path
if ($Directory -eq "") { $Directory = Split-Path -Parent $Manifest }

function Get-EmbeddedKey {
    $file = Join-Path (Split-Path -Parent $PSScriptRoot) "HemoIQ/Services/Updates/ReleaseSigningKey.cs"
    if (-not (Test-Path $file)) { return "" }
    $m = [regex]::Match((Get-Content -Raw $file), 'PublicKeySpkiBase64\s*=\s*"([^"]*)"')
    if ($m.Success) { return $m.Groups[1].Value.Trim() }
    return ""
}

# Verifies an ECDSA P-256 / SHA-256 signature (IEEE P1363) with a SubjectPublicKeyInfo key.
# The P-256 SubjectPublicKeyInfo is a fixed 91-byte structure ending in the 65-byte
# uncompressed point, so it is read directly; this works on .NET Framework too.
function Test-ManifestSignature([byte[]] $Data, [string] $SignatureText, [string] $KeyBase64) {
    $spki = [Convert]::FromBase64String($KeyBase64.Trim())
    $prefix = [byte[]](0x30,0x59,0x30,0x13,0x06,0x07,0x2A,0x86,0x48,0xCE,0x3D,0x02,0x01,0x06,0x08,0x2A,0x86,0x48,0xCE,0x3D,0x03,0x01,0x07,0x03,0x42,0x00,0x04)
    if ($spki.Length -ne 91) { throw "The public key is not an ECDSA P-256 SubjectPublicKeyInfo." }
    for ($i = 0; $i -lt $prefix.Length; $i++) {
        if ($spki[$i] -ne $prefix[$i]) { throw "The public key is not an ECDSA P-256 SubjectPublicKeyInfo." }
    }
    $params = New-Object System.Security.Cryptography.ECParameters
    $params.Curve = [System.Security.Cryptography.ECCurve]::CreateFromValue("1.2.840.10045.3.1.7")
    $point = New-Object System.Security.Cryptography.ECPoint
    $point.X = [byte[]]$spki[27..58]
    $point.Y = [byte[]]$spki[59..90]
    $params.Q = $point
    $ecdsa = [System.Security.Cryptography.ECDsa]::Create($params)
    try {
        $sig = [Convert]::FromBase64String($SignatureText.Trim())
        return $ecdsa.VerifyData($Data, $sig, [System.Security.Cryptography.HashAlgorithmName]::SHA256)
    }
    finally { $ecdsa.Dispose() }
}

$ok = $true
$bytes = [System.IO.File]::ReadAllBytes($Manifest)
$data = [System.Text.Encoding]::UTF8.GetString($bytes) | ConvertFrom-Json
if ($data.schema -ne "hemoiq-release-manifest") { Write-Error "Not a HemoIQ release manifest."; exit 1 }
Write-Host "HemoIQ $($data.version) ($($data.tag)), built $($data.date)"

$sigFile = $Manifest + ".sig"
if ($PublicKey -eq "") { $PublicKey = Get-EmbeddedKey }
if ((Test-Path -LiteralPath $sigFile) -and $PublicKey -ne "") {
    if (Test-ManifestSignature $bytes (Get-Content -Raw -LiteralPath $sigFile) $PublicKey) {
        Write-Host "  OK        signature of release-manifest.json"
    }
    else {
        Write-Host "  FAILED    signature of release-manifest.json does not verify" -ForegroundColor Red
        $ok = $false
    }
}
else {
    $why = if (-not (Test-Path -LiteralPath $sigFile)) { "no release-manifest.json.sig" } else { "no public key (use -PublicKey)" }
    Write-Warning "Signature NOT checked: $why."
    if ($RequireSignature) { $ok = $false }
}

foreach ($f in $data.files) {
    $path = Join-Path $Directory $f.name
    if (-not (Test-Path -LiteralPath $path)) {
        Write-Host "  MISSING   $($f.name)" -ForegroundColor Red
        $ok = $false
        continue
    }
    $item = Get-Item -LiteralPath $path
    $hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($item.Length -ne [long]$f.size -or $hash -ne $f.sha256.ToLowerInvariant()) {
        Write-Host "  MISMATCH  $($f.name) (expected $($f.size) bytes, SHA-256 $($f.sha256); found $($item.Length) bytes, $hash)" -ForegroundColor Red
        $ok = $false
    }
    else {
        Write-Host "  OK        $($f.name)  $hash"
    }
}

if ($ok) { Write-Host "All files match the manifest."; exit 0 }
Write-Host "Verification FAILED. Do not install these files." -ForegroundColor Red
exit 1
