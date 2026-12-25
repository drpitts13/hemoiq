<#
.SYNOPSIS
  Authenticode-signs files with signtool for the release workflow (and for Inno Setup's SignTool
  hook, which signs the installer and its uninstaller).

.DESCRIPTION
  Reads everything secret from the environment, so no password appears on a command line or in
  a log: SIGNTOOL (path to signtool.exe), SIGNING_PFX (path to the decoded .pfx) and
  SIGNING_CERT_PASSWORD. Uses SHA-256 file digests and an RFC 3161 timestamp.
#>
param(
    [Parameter(Mandatory, ValueFromRemainingArguments)] [string[]] $Path
)

$ErrorActionPreference = "Stop"
foreach ($name in "SIGNTOOL", "SIGNING_PFX", "SIGNING_CERT_PASSWORD") {
    if ([string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($name))) { throw "$name is not set." }
}
$timestamp = if ($env:SIGNING_TIMESTAMP_URL) { $env:SIGNING_TIMESTAMP_URL } else { "http://timestamp.digicert.com" }
& $env:SIGNTOOL sign /fd SHA256 /f $env:SIGNING_PFX /p $env:SIGNING_CERT_PASSWORD /tr $timestamp /td SHA256 /d HemoIQ @Path
if ($LASTEXITCODE -ne 0) { throw "signtool failed with exit code $LASTEXITCODE." }
& $env:SIGNTOOL verify /pa @Path
if ($LASTEXITCODE -ne 0) { throw "The signature did not verify." }
