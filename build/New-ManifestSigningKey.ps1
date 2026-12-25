<#
.SYNOPSIS
  Creates the release-manifest signing key pair (ECDSA P-256). Run once, by the repository
  owner, on a trusted machine, with PowerShell 7.

.DESCRIPTION
  Writes the PRIVATE key (PKCS#8 PEM) to -PrivateKeyPath, which must be outside the source
  tree, and prints the PUBLIC key to paste into HemoIQ/Services/Updates/ReleaseSigningKey.cs.
  Then store the private key as the GitHub Actions secret MANIFEST_SIGNING_KEY, for example:

      gh secret set MANIFEST_SIGNING_KEY < $HOME\hemoiq-manifest-signing-key.pem

  and delete or lock away the PEM file. Never commit it. See docs/RELEASING.md.
#>
[CmdletBinding()]
param(
    [string] $PrivateKeyPath = (Join-Path $HOME "hemoiq-manifest-signing-key.pem")
)

$ErrorActionPreference = "Stop"
if ($PSVersionTable.PSVersion.Major -lt 7) { throw "Run this with PowerShell 7 (pwsh)." }
$repo = (Resolve-Path (Split-Path -Parent $PSScriptRoot)).Path
$target = [System.IO.Path]::GetFullPath($PrivateKeyPath)
if ($target.StartsWith($repo, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Refusing to write the private key inside the source tree ($repo). Choose a path outside it."
}
if (Test-Path -LiteralPath $target) { throw "$target already exists. Move it away first; this script never overwrites a key." }

$ecdsa = [System.Security.Cryptography.ECDsa]::Create([System.Security.Cryptography.ECCurve+NamedCurves]::nistP256)
try {
    [System.IO.File]::WriteAllText($target, $ecdsa.ExportPkcs8PrivateKeyPem() + "`n")
    $public = [Convert]::ToBase64String($ecdsa.ExportSubjectPublicKeyInfo())
}
finally { $ecdsa.Dispose() }

Write-Host "Private key written to $target (keep it secret; store it as the MANIFEST_SIGNING_KEY secret)."
Write-Host ""
Write-Host "Public key for HemoIQ/Services/Updates/ReleaseSigningKey.cs:"
Write-Host "    public const string PublicKeySpkiBase64 = `"$public`";"
