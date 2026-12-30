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
- **Trigger**: Automatic on GitHub-hosted runners for every push to `main`, called by `release.yml` before each release, or started manually via `workflow_dispatch`. `ci-self-hosted-linux.yml` also calls it for every push to a branch of this repository, on the maintainer's self-hosted Linux runners. Pull requests from forks do not start it.
- **Jobs**:
  - `test`: Executes the unit test suite on Linux (`ubuntu-latest`) and collects code coverage.
  - `check-format`: Validates C# code style via `dotnet format --verify-no-changes`.

### Self-Hosted CI (`ci-self-hosted.yml`)
- **Trigger**: Every push to a branch of this repository, or manually via `workflow_dispatch`. It uses the maintainer's own PC, so the repository's Actions policy blocks runs started from forks.
- **Jobs**: Unit tests and the formatting check on Windows.

Releases are always built on GitHub-hosted runners, never on the self-hosted one.

### Cross-Platform Build Check (`build-check.yml`)
- **Trigger**: Automatic on every push to `main`, or started manually via `workflow_dispatch`. Releases do not call it, because they build every platform themselves.
- **Jobs**: Compiles the project across Ubuntu, Windows, and macOS runners.

### Release Automation (`release.yml`)
- **Trigger**: Push of any Git tag matching `v*` (e.g., `v1.0.0`, `v1.0.0-rc.1`) or manual trigger via `workflow_dispatch`. A manual run must select the `v*` tag being released, not a branch: `gh workflow run release.yml --ref v1.0.0 -f tag_name=v1.0.0`.
- **Prerelease Detection**: If the version string contains a hyphen (`-`), the GitHub Release is automatically flagged as a **Pre-release**.
- **Changelog**: Release notes are automatically compiled from merged pull requests and commit history (`generate_release_notes: true`).

---

## 3. Native AOT Build & Packaging Matrix

The release pipeline compiles standalone Native AOT binaries across **7 platform targets**:

| Platform Target | Runner OS | Architecture | Compressed Archive | Native OS Installer |
| :--- | :--- | :--- | :--- | :--- |
| `linux-x64` | `ubuntu-latest` | x64 (AMD64) | `ParityProof-v<VER>-linux-x64.tar.gz` | `parityproof_<VER>_amd64.deb` |
| `linux-arm64` | `ubuntu-24.04-arm` | ARM64 | `ParityProof-v<VER>-linux-arm64.tar.gz` | `parityproof_<VER>_arm64.deb` |
| `win-x64` | `windows-latest` | x64 (64-bit) | `ParityProof-v<VER>-win-x64.zip` | `ParityProof-v<VER>-win-x64.msi` |
| `win-arm64` | `windows-latest` | ARM64 | `ParityProof-v<VER>-win-arm64.zip` | `ParityProof-v<VER>-win-arm64.msi` |
| `win-x86` | `windows-latest` | x86 (32-bit) | `ParityProof-v<VER>-win-x86.zip` | `ParityProof-v<VER>-win-x86.msi` |
| `osx-arm64` | `macos-15` | Apple Silicon | `ParityProof-v<VER>-osx-arm64.tar.gz` | `ParityProof-v<VER>-osx-arm64.dmg` |
| `osx-x64` | `macos-15-intel` | Intel Mac | `ParityProof-v<VER>-osx-x64.tar.gz` | `ParityProof-v<VER>-osx-x64.dmg` |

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

---

## 4. How to Cut a Release

### Step 1: Ensure Main Branch is Healthy
Make sure the latest `main` runs of [ci.yml](../.github/workflows/ci.yml), [build-check.yml](../.github/workflows/build-check.yml) and [ci-self-hosted.yml](../.github/workflows/ci-self-hosted.yml) passed before tagging:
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
4. Generate `.zip`, `.tar.gz`, `.msi`, `.deb`, and `.dmg` assets. The Windows files are signed.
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
