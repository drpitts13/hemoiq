<#
.SYNOPSIS
  Writes installed-files.json into a published HemoIQ folder: the version and the size and SHA-256 of
  every file the installer will put in the program folder (#45).

.DESCRIPTION
  HemoIQ's validation report (Tools > Validation Report, or HemoIQ.exe --validation-report <folder>)
  compares the installed program folder with this list for installation qualification: a missing,
  changed or extra file is reported. Run it after the publish folder is final (the user manual written
  and the executables signed) and before Inno Setup packages the folder.

  Paths are relative to the folder with forward slashes, sorted ordinally; the list does not list itself.
  The format matches HemoIQ/Validation/ValidationReport.cs (InstalledFilesList, schema
  "hemoiq-installed-files").

.EXAMPLE
  ./build/Write-InstalledFilesList.ps1 -PublishDir publish -Version 2.1.0
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $PublishDir,
    [Parameter(Mandatory)] [string] $Version
)

$ErrorActionPreference = "Stop"
$root = (Resolve-Path $PublishDir).Path.TrimEnd('\', '/')
$listName = "installed-files.json"

$files = Get-ChildItem -Path $root -Recurse -File |
    Where-Object { $_.FullName.Substring($root.Length + 1) -ne $listName } |
    ForEach-Object {
        $relative = $_.FullName.Substring($root.Length + 1).Replace('\', '/')
        [ordered]@{
            path   = $relative
            size   = $_.Length
            sha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $_.FullName).Hash.ToLowerInvariant()
        }
    }
$sorted = [System.Collections.Generic.List[object]]::new()
foreach ($f in $files) { $sorted.Add($f) }
$sorted.Sort([System.Comparison[object]] { param($a, $b) [string]::CompareOrdinal($a.path, $b.path) })

$list = [ordered]@{
    schema  = "hemoiq-installed-files"
    version = $Version
    files   = $sorted.ToArray()
}
$out = Join-Path $root $listName
[IO.File]::WriteAllText($out, ($list | ConvertTo-Json -Depth 4), [Text.UTF8Encoding]::new($false))
Write-Host "Wrote $out ($($sorted.Count) files)."
