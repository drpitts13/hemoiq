<#
.SYNOPSIS
  Writes release-manifest.json (version, date, and the size and SHA-256 of every released file)
  and, when the MANIFEST_SIGNING_KEY environment variable holds the ECDSA P-256 private key
  (PKCS#8 PEM), its detached signature release-manifest.json.sig.

.DESCRIPTION
  Used by .github/workflows/release.yml. The signature is base64 text of an ECDSA P-256 /
  SHA-256 signature (IEEE P1363, r||s) over the exact bytes of the manifest file. HemoIQ's
  update check (Services/Updates/UpdateCheckService.cs) verifies it with the public key in
  HemoIQ/Services/Updates/ReleaseSigningKey.cs, and build/Verify-Release.ps1 does the same for
  downloaded files.

  Signing needs PowerShell 7 (.NET 8 cryptography). Without a key the manifest is written
  unsigned, with a warning. When the key is present the script refuses to sign if its public
  half differs from the key built into the application, so a release can never be signed with
  a key the shipped program would reject.

  The private key is read only from the environment and is never written to disk or printed.

.EXAMPLE
  ./build/Write-ReleaseManifest.ps1 -Version 2.1.0 -Tag v2.1.0 -Installer HemoIQ-Setup-2.1.0.exe `
      -Files dist/HemoIQ-Setup-2.1.0.exe, dist/HemoIQ-2.1.0-win-x64.zip -OutFile dist/release-manifest.json
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Version,
    [string] $Tag = "",
    [string] $Commit = "",
    [string] $ReleaseNotesUrl = "",
    [Parameter(Mandatory)] [string] $Installer,
    [Parameter(Mandatory)] [string[]] $Files,
    [Parameter(Mandatory)] [string] $OutFile,
    [string] $RepoRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = "Stop"

$entries = @()
foreach ($f in $Files) {
    $item = Get-Item -LiteralPath $f
    $hash = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    $entries += [ordered]@{ name = $item.Name; size = [long]$item.Length; sha256 = $hash }
}
if (-not ($entries | Where-Object { $_.name -eq $Installer })) {
    throw "The installer $Installer is not among the files listed."
}

$manifest = [ordered]@{
    schema          = "hemoiq-release-manifest"
    schemaVersion   = 1
    product         = "HemoIQ"
    version         = $Version
    tag             = $Tag
    date            = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", [Globalization.CultureInfo]::InvariantCulture)
    commit          = $Commit
    releaseNotesUrl = $ReleaseNotesUrl
    installer       = $Installer
    files           = @($entries)
}
$json = ($manifest | ConvertTo-Json -Depth 5) -replace "`r`n", "`n"
$bytes = (New-Object System.Text.UTF8Encoding($false)).GetBytes($json + "`n")
[System.IO.File]::WriteAllBytes((Join-Path (Resolve-Path (Split-Path -Parent $OutFile)) (Split-Path -Leaf $OutFile)), $bytes)
Write-Host "Wrote $OutFile ($($entries.Count) file(s))."

$pem = $env:MANIFEST_SIGNING_KEY
if ([string]::IsNullOrWhiteSpace($pem)) {
    Write-Warning "MANIFEST_SIGNING_KEY is not set: release-manifest.json is NOT signed. HemoIQ's update check will not trust this release."
    if ($env:GITHUB_ACTIONS) { Write-Host "::warning::MANIFEST_SIGNING_KEY is not set; the release manifest is unsigned." }
    return
}
if ($PSVersionTable.PSVersion.Major -lt 7) { throw "Signing the manifest needs PowerShell 7 (pwsh)." }

$ecdsa = [System.Security.Cryptography.ECDsa]::Create()
try {
    $ecdsa.ImportFromPem($pem)
    if ($ecdsa.KeySize -ne 256) { throw "MANIFEST_SIGNING_KEY must be an ECDSA P-256 key (found $($ecdsa.KeySize)-bit)." }
    $publicKey = [Convert]::ToBase64String($ecdsa.ExportSubjectPublicKeyInfo())

    $keyFile = Join-Path $RepoRoot "HemoIQ/Services/Updates/ReleaseSigningKey.cs"
    $embedded = ""
    if (Test-Path $keyFile) {
        $m = [regex]::Match((Get-Content -Raw $keyFile), 'PublicKeySpkiBase64\s*=\s*"([^"]*)"')
        if ($m.Success) { $embedded = $m.Groups[1].Value.Trim() }
    }
    if ($embedded -eq "") {
        Write-Warning "ReleaseSigningKey.PublicKeySpkiBase64 is empty: this build cannot verify the manifest it is signing. Paste the public key into HemoIQ/Services/Updates/ReleaseSigningKey.cs (see docs/RELEASING.md)."
        if ($env:GITHUB_ACTIONS) { Write-Host "::warning::The application has no embedded release-signing public key." }
    }
    elseif ($embedded -ne $publicKey) {
        throw "MANIFEST_SIGNING_KEY does not match the public key in ReleaseSigningKey.cs. Refusing to sign."
    }

    $signature = $ecdsa.SignData($bytes, [System.Security.Cryptography.HashAlgorithmName]::SHA256)
    if (-not $ecdsa.VerifyData($bytes, $signature, [System.Security.Cryptography.HashAlgorithmName]::SHA256)) {
        throw "The new manifest signature did not verify."
    }
    $sigPath = (Join-Path (Resolve-Path (Split-Path -Parent $OutFile)) (Split-Path -Leaf $OutFile)) + ".sig"
    [System.IO.File]::WriteAllText($sigPath, [Convert]::ToBase64String($signature) + "`n", (New-Object System.Text.ASCIIEncoding))
    Write-Host "Signed: $(Split-Path -Leaf $sigPath)."
}
finally {
    $ecdsa.Dispose()
}
