# ParityProof Versioning & Release Guide

This document outlines the Semantic Versioning architecture, GitHub Actions automation, Native AOT compilation matrix, and release distribution workflows for **ParityProof**.

---

## 1. Semantic Versioning Specification

ParityProof adheres to [Semantic Versioning 2.0.0](https://semver.org/):

$$\text{v}\mathbf{MAJOR}.\mathbf{MINOR}.\mathbf{PATCH}[-\mathbf{PRERELEASE}]$$

- **MAJOR**: Breaking behavioral changes, fundamental engine rewrites, or major workflow redesigns.
- **MINOR**: Backward-compatible new features (e.g., new file system providers, additional hash algorithms, export formats).
- **PATCH**: Backward-compatible bug fixes, performance optimizations, and security patches.
- **PRERELEASE**: Pre-release milestones denoted with a hyphen, such as `-alpha.1`, `-beta.2`, or `-rc.1`.

### Deterministic Versioning Architecture

1. **Local Development Default**:
   Defined in [Directory.Build.props](file:///home/jaret/Documents/GitHub/ImageVerifier/Directory.Build.props), every build defaults to `1.0.0-dev` if no version is explicitly supplied.
2. **Release Stamping**:
   During CI/CD release builds, the workflow extracts the clean version from the Git tag and stamps MSBuild properties:
   ```bash
   dotnet publish -p:Version="1.2.0-rc.1" -p:SourceRevisionId="abcdef1"
   ```
3. **Runtime Metadata (`BuildInfo`)**:
   [BuildInfo.cs](file:///home/jaret/Documents/GitHub/ImageVerifier/src/ParityProof.Core/Models/BuildInfo.cs) reads the compiled `AssemblyInformationalVersionAttribute`, providing:
   - `BuildInfo.Current.SemVer`: Clean SemVer (e.g. `1.2.0-rc.1` or `1.0.0-dev`).
   - `BuildInfo.Current.CommitSha`: 7-character Git commit SHA.
   - `BuildInfo.Current.DisplayVersion`: Formatted string (`ParityProof v1.2.0-rc.1 (abcdef1)`).
   - `BuildInfo.Current.IsDebug`: Boolean flag for debug configurations.

---

## 2. GitHub Actions Workflows

### Continuous Integration (`ci.yml`)
- **Trigger**: Every pull request, every push to `main`, before each release (called by `release.yml`), or manually via `workflow_dispatch`.
- **Jobs**:
  - `test`: Executes the unit test suite on Linux and Windows. The Linux run reports code coverage.
  - `check-format`: Validates C# code style via `dotnet format --verify-no-changes`.

### Cross-Platform Build Check (`build-check.yml`)
- **Trigger**: Every pull request, every push to `main`, or manually via `workflow_dispatch`. Releases do not call it, because they build every platform themselves.
- **Jobs**: Compiles the project across Ubuntu, Windows, and macOS runners.

### Flatpak Check (`flatpak-check.yml`)
- **Trigger**: Pull requests that change the Linux packaging, the release workflow or the app project file, or manually via `workflow_dispatch`.
- **Jobs**: Builds the Flatpak on x64 and ARM64, installs it and fails unless the app window opens.

### Release Automation (`release.yml`)
- **Trigger**: Push of any Git tag matching `v*` (e.g., `v1.0.0`, `v1.0.0-rc.1`) or manual trigger via `workflow_dispatch`. A manual run must select the `v*` tag being released, not a branch: `gh workflow run release.yml --ref v1.0.0 -f tag_name=v1.0.0`.
- **Prerelease Detection**: If the version string contains a hyphen (`-`), the GitHub Release is automatically flagged as a **Pre-release**.
- **Changelog**: Release notes are automatically compiled from merged pull requests and commit history (`generate_release_notes: true`).

---

## 3. Native AOT Build & Packaging Matrix

The release pipeline compiles standalone Native AOT binaries across **7 platform targets**:

| Platform Target | Runner OS | Architecture | Compressed Archive | Native OS Installer |
| :--- | :--- | :--- | :--- | :--- |
| `linux-x64` | `ubuntu-latest` | x64 (AMD64) | `ParityProof-v<VER>-linux-x64.tar.gz` | `parityproof_<VER>_amd64.deb`<br>`ParityProof-v<VER>-linux-x64.flatpak` |
| `linux-arm64` | `ubuntu-24.04-arm` | ARM64 | `ParityProof-v<VER>-linux-arm64.tar.gz` | `parityproof_<VER>_arm64.deb`<br>`ParityProof-v<VER>-linux-arm64.flatpak` |
| `win-x64` | `windows-latest` | x64 (64-bit) | `ParityProof-v<VER>-win-x64.zip` | `ParityProof-v<VER>-win-x64.msi` |
| `win-arm64` | `windows-latest` | ARM64 | `ParityProof-v<VER>-win-arm64.zip` | `ParityProof-v<VER>-win-arm64.msi` |
| `win-x86` | `windows-latest` | x86 (32-bit) | `ParityProof-v<VER>-win-x86.zip` | `ParityProof-v<VER>-win-x86.msi` |
| `osx-arm64` | `macos-15` | Apple Silicon | `ParityProof-v<VER>-osx-arm64.tar.gz` | `ParityProof-v<VER>-osx-arm64.dmg` |
| `osx-x64` | `macos-15-intel` | Intel Mac | `ParityProof-v<VER>-osx-x64.tar.gz` | `ParityProof-v<VER>-osx-x64.dmg` |

### Flatpak
[build-flatpak.sh](../packaging/linux/build-flatpak.sh) packages the published files as `io.github.jav76.ParityProof` on the `org.freedesktop.Platform` 26.08 runtime. Users get the runtime from Flathub.

- **Branch**: `beta` if the version contains a hyphen, otherwise `stable`. Users must not keep both installed: the file picker then cannot look up the app's permissions and returns every folder through the document portal.
- **Sandbox access**: X11, the graphics card, and read and write access to the home folder, `/media`, `/run/media` and `/mnt`. No network access.
- **Other folders**: The file picker returns them through the document portal, where a check could read a stale copy from memory. ParityProof refuses them as cards or backups. Reports can still be saved there.
- **Folders the sandbox cannot see**: The app could create them, but only in memory. ParityProof refuses them, and a copy never creates a missing backup folder. This happens when a folder was allowed, or `/run/media` appeared, after the app started.
- **Icon**: None yet, because the project has no icon of its own.
- **Runtime updates**: To move to a newer runtime, change the version in `build-flatpak.sh` and in [setup-flatpak.sh](../.github/scripts/setup-flatpak.sh).

### Cryptographic Verification
Every release job aggregates all archives and installers, computing a unified `checksums-sha256.txt` manifest attached to the GitHub Release.

### Windows Code Signing
Release builds sign `ParityProof.App.exe`, `e_sqlite3.dll` and the `.msi` with Azure Artifact Signing. The build fails unless every shipped `.exe`, `.dll` and `.msi` has a valid, timestamped signature. If a dependency adds an unsigned DLL, add it to the "Sign Windows Binaries" step.

The build jobs use the `signing` GitHub environment, which accepts only `v*` tags:

| Kind | Name | Value |
| :--- | :--- | :--- |
| Variable | `ARTIFACT_SIGNING_ENDPOINT` | The signing account's URI, which depends on its region |
| Variable | `ARTIFACT_SIGNING_ACCOUNT` | The signing account's name |
| Variable | `ARTIFACT_SIGNING_PROFILE` | The certificate profile's name |
| Secret | `AZURE_CLIENT_ID` | The Entra app's client ID |
| Secret | `AZURE_TENANT_ID` | The Entra tenant ID |
| Secret | `AZURE_SUBSCRIPTION_ID` | The Azure subscription ID |

There is no client secret. The Entra app needs the **Artifact Signing Certificate Profile Signer** role on the certificate profile, and a federated credential with these values:

- **Issuer**: `https://token.actions.githubusercontent.com`
- **Subject**: `repo:jav76@70246132/ParityProof@1362830988:environment:signing`
- **Audience**: `api://AzureADTokenExchange`

If `ARTIFACT_SIGNING_ACCOUNT` is not set, the release still goes out, unsigned, with a warning on the run.

To check a download on Windows, run this in PowerShell. `Status` should be `Valid`:
```powershell
Get-AuthenticodeSignature .\ParityProof-v1.0.0-win-x64.msi
```

### Flatpak Repository
[flatpak-repo.yml](../.github/workflows/flatpak-repo.yml) publishes a signed Flatpak repository to `https://jav76.github.io/ParityProof/`, so installed apps get new versions with `flatpak update`. It runs after each successful `release.yml` run that a tag push started. After a manual release run, start it by hand.

Every run rebuilds the whole repository from the `.flatpak` files of the published releases:

| Branch | Version |
| :--- | :--- |
| `stable` | The newest release that is not a prerelease |
| `beta` | The newest release of any kind, so beta users also get a newer stable version |

- "Newest" means the highest version number, not the latest date.
- Each bundle must match its release's `checksums-sha256.txt` and have the expected app ID, architecture and branch. If not, the run fails and the published site stays as it was.
- If a release has no bundle for one architecture, that architecture keeps its last version, with a warning.
- If no release has a bundle, nothing is published.
- If `FLATPAK_GPG_PRIVATE_KEY` is not set, nothing is published and the run shows a warning.
- If `FLATPAK_GPG_PRIVATE_KEY` holds a different key than the published site, or a changed copy of it (new subkey, expiry date or user ID), the run fails.
- If a run fails, start a new one instead of re-running it. The deploy step refuses "Re-run failed jobs", because its release selection may be outdated.
- To withdraw a bad release, publish a newer version. Deleting the release does not move users back, because Flatpak refuses older builds.

[flatpak-repo-check.yml](../.github/workflows/flatpak-repo-check.yml) tests the scripts on pull requests that change them. Run the same test locally with `./packaging/linux/test-flatpak-repo.sh`.

A copy installed from a downloaded `.flatpak` file does not get updates, and the repository cannot replace it. Users have to remove it with `flatpak uninstall io.github.jav76.ParityProof` before they install from the repository. Their settings are kept.

The same applies to switching between `stable` and `beta`. Flatpak installs them side by side, and with both installed ParityProof refuses every folder the user picks.

#### One-time setup
1. In **Settings > Pages**, set **Source** to **GitHub Actions**.
2. In **Settings > Environments**, open `github-pages`, or create it if it is missing. Under **Deployment branches and tags**, allow only `main`. This keeps other branches away from the signing key.
3. Create a signing key that is used for nothing else. It needs no passphrase, because CI cannot type one:
   ```bash
   export GNUPGHOME="$(mktemp -d)"
   gpg --batch --passphrase '' --quick-generate-key "ParityProof Flatpak Repository" rsa4096 sign never
   gpg --armor --export-secret-keys > "$GNUPGHOME/signing-key.asc"
   ```
4. Copy `signing-key.asc` to a safe place, such as a password manager. GitHub never shows a secret again.
5. Store the key, then remove the local copy:
   ```bash
   gh secret set FLATPAK_GPG_PRIVATE_KEY --env github-pages < "$GNUPGHOME/signing-key.asc"
   gpgconf --kill all && rm -rf "$GNUPGHOME" && unset GNUPGHOME
   ```
6. Publish the repository: `gh workflow run flatpak-repo.yml --ref main`.

#### If the key is lost or changed
Installed apps trust only the key they were installed with. After a key change they stop updating, and `flatpak update` may only say "Nothing to do". Restore the key from your backup if you can.

To publish with a new key anyway, run `gh workflow run flatpak-repo.yml --ref main -f allow_key_change=true`. Each user then has to install again, which keeps their settings:
```bash
flatpak uninstall --user io.github.jav76.ParityProof
flatpak remote-delete --user parityproof
flatpak install --user https://jav76.github.io/ParityProof/parityproof.flatpakref
```
Beta users install `parityproof-beta.flatpakref` instead. The second command may say that the remote was not found. That is fine: those users chose not to keep it, and it was removed with the app.

If the key leaks, change it anyway: whoever has it can sign updates that users' computers accept.

---

## 4. How to Cut a Release

### Step 1: Ensure Main Branch is Healthy
Make sure the latest `main` runs of [ci.yml](../.github/workflows/ci.yml) and [build-check.yml](../.github/workflows/build-check.yml) passed before tagging:
```bash
gh run list --branch main --limit 5
```

### Step 2: Create and Push Git Tag

For a production release:
```bash
git tag v1.0.0
git push origin v1.0.0
```

For a release candidate or pre-release:
```bash
git tag v1.0.0-rc.1
git push origin v1.0.0-rc.1
```

### Step 3: Automated Workflow Execution
The `release.yml` workflow will automatically:
1. Extract `1.0.0` or `1.0.0-rc.1`.
2. Run the unit tests and the formatting check. If either fails, nothing is built or published.
3. Compile Native AOT binaries across all 7 targets in parallel.
4. Generate `.zip`, `.tar.gz`, `.msi`, `.deb`, `.flatpak`, and `.dmg` assets. The Windows files are signed.
5. Calculate SHA-256 hashes.
6. Create the GitHub Release with attached assets and release notes.

---

## 5. Local Native AOT Publish Commands

To compile Native AOT locally on your development workstation:

```bash
# Linux x64
dotnet publish src/ParityProof.App/ParityProof.App.csproj \
  -c Release \
  -r linux-x64 \
  -p:PublishAot=true \
  -p:Version="1.0.0-custom"

# Windows x64 (from Windows host)
dotnet publish src/ParityProof.App/ParityProof.App.csproj `
  -c Release `
  -r win-x64 `
  -p:PublishAot=true `
  -p:Version="1.0.0-custom"

# macOS ARM64 (from Apple Silicon host)
dotnet publish src/ParityProof.App/ParityProof.App.csproj \
  -c Release \
  -r osx-arm64 \
  -p:PublishAot=true \
  -p:Version="1.0.0-custom"
```
