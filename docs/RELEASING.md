# Releasing HemoIQ

Releases are built by GitHub Actions (`.github/workflows/release.yml`), never on a developer's
machine. The workflow produces a **draft** release; a person reviews it and publishes it.

## What the workflow does

Push a tag `vMAJOR.MINOR.PATCH` (for example `v2.1.0`, or `v2.1.0-rc1` for a pre-release), or
run **Release** from the Actions tab with a version. On `windows-latest` it then:

1. Restores, builds in Release with warnings as errors, and runs every test except
   `Category=Network` (the UI automation and performance tests skip themselves there; CI runs them). The version comes from the tag: `Version`, `FileVersion` and
   `AssemblyVersion` are set on the command line, and the step after publishing fails if the
   built `HemoIQ.dll` reports a different version.
2. Publishes a self-contained win-x64 folder (`Win64Installer` profile). It is not single-file:
   the installer deploys a folder, and the native SQLite, PDF and chart libraries then load in
   place instead of being extracted to `%TEMP%` at every start.
3. Writes the user manual into the build (`HemoIQ.exe --write-manual`).
4. Authenticode-signs `HemoIQ.exe` and `HemoIQ.dll` with `signtool`, if the signing secrets exist.
   Then writes `installed-files.json` into the folder (`build/Write-InstalledFilesList.ps1`): the
   size and SHA-256 of every file the installer will install. The validation report
   (`HemoIQ.exe --validation-report`) compares an installation with it.
5. Builds the Inno Setup installer (`installer/HemoIQ.iss`, Inno Setup installed with
   Chocolatey): a per-machine install to Program Files, a Start Menu shortcut, an optional
   desktop shortcut and an uninstaller. When signing is configured, Inno's SignTool hook signs
   the setup program and the uninstaller inside it. Inno Setup was chosen over MSIX because
   HemoIQ is a classic desktop app that keeps its data in `%AppData%`, labs deploy it with
   ordinary per-machine installers, and MSIX would need a trusted certificate even for test
   installs.
6. Zips the published folder as a portable copy.
7. Writes `release-manifest.json` (`build/Write-ReleaseManifest.ps1`): product, version, tag,
   date, commit, release-notes link, installer name, and every released file with its size
   and SHA-256. If the manifest key exists, it signs the manifest (`release-manifest.json.sig`).
   It then checks the files against the manifest with `build/Verify-Release.ps1`.
8. Creates a draft GitHub release named `HemoIQ <version>` with the installer, the zip, the
   manifest and its signature attached. The notes give the installer's SHA-256.

A missing secret never fails the build. Its step is skipped with a warning annotation, and the
draft release notes say "NOT code-signed" or "NOT signed". Secrets are passed only through
environment variables. The decoded `.pfx` is written to the runner's temp folder and deleted at
the end of the job. Nothing prints a secret.

## Installer smoke test (every CI run)

The `installer-smoke` job in `.github/workflows/ci.yml` checks on each push and pull request that
the installer works end to end, on the CI runner only: it publishes, writes the manual and the
installed-files list, builds the installer, installs it with
`/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /DIR=<temp folder>`, runs the installed
`HemoIQ.exe --self-test` (exit code 0 = pass, 1 = fail), writes a validation report and
requires its installed-files check to pass, uninstalls with `unins000.exe /VERYSILENT`, and fails
if any program file is left. The self-test output, the validation report and the install log
are kept as the `installer-smoke` artifact.

## Secrets the owner must add

Add these under **Settings → Secrets and variables → Actions → Repository secrets**:

| Secret | What it is | How to make it |
|---|---|---|
| `SIGNING_CERT_PFX_BASE64` | Your Authenticode code-signing certificate and private key, as a `.pfx`, base64-encoded | Buy an OV or EV code-signing certificate from a CA and export it as `.pfx`. Then run `[Convert]::ToBase64String([IO.File]::ReadAllBytes("cert.pfx")) \| Set-Clipboard` and paste the result. (An EV certificate on a hardware token cannot be exported. Use the CA's cloud signing service instead and replace `build/Sign-File.ps1`.) |
| `SIGNING_CERT_PASSWORD` | The `.pfx` password | — |
| `MANIFEST_SIGNING_KEY` | The ECDSA P-256 private key (PKCS#8 PEM) that signs `release-manifest.json` | Run `pwsh ./build/New-ManifestSigningKey.ps1` once on a trusted machine. Then run `gh secret set MANIFEST_SIGNING_KEY < $HOME\hemoiq-manifest-signing-key.pem`, and delete the PEM or store it offline. |

**And one commit:** `New-ManifestSigningKey.ps1` prints the *public* key. Paste it into
`HemoIQ/Services/Updates/ReleaseSigningKey.cs` (`PublicKeySpkiBase64`) and commit it before the
first signed release. The public key is not a secret. Until it is filled in, HemoIQ's update
check says it cannot verify releases and trusts no manifest. The workflow refuses to sign with
a `MANIFEST_SIGNING_KEY` whose public half differs from the committed key. If the manifest key
is ever lost or exposed, make a new pair, commit the new public key and replace the secret.
Installations built with the old key then stop trusting new manifests until they are updated
by hand.

`GITHUB_TOKEN` (automatic) creates the draft release. The workflow asks for `contents: write`.

## Making a release

1. Update `docs/fda-510k/version-history.md` and anything else the release needs, and merge to `main`.
2. Tag the merge commit: `git tag v2.1.0 && git push origin v2.1.0`.
3. Wait for **Release** to finish. Download the draft's files, run
   `.\build\Verify-Release.ps1 -Manifest .\release-manifest.json` in that folder, and check the
   installer's signature: right-click → Properties → Digital Signatures.
4. Install it on a validation workstation, complete the laboratory's validation, then publish
   the draft. Only a published release is "latest", so HemoIQ's update check sees nothing
   until then.

## Checking downloaded files

`build/Verify-Release.ps1` runs in Windows PowerShell 5.1 or PowerShell 7. Put the downloaded
files, `release-manifest.json` and `release-manifest.json.sig` in one folder and run:

```powershell
.\Verify-Release.ps1 -Manifest .\release-manifest.json -PublicKey <ReleaseSigningKey.PublicKeySpkiBase64>
```

It checks the manifest's signature (with `-PublicKey`, or the key in a HemoIQ source tree) and
each file's size and SHA-256. It exits with 1 on any mismatch. Use `-RequireSignature` to fail
when the signature cannot be checked.

## The update check

HemoIQ's opt-in update check (Preferences → **Check for updates at startup**, and Help →
**Check for Updates…**) reads
`https://github.com/<owner>/<repo>/releases/latest/download/release-manifest.json` and its `.sig`.
It verifies the signature with the embedded public key and compares the version. If a newer
release exists, it shows the version, the release-notes link and the installer's SHA-256. It
never downloads or installs anything.
