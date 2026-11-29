# Offline Password Manager

A small Windows-only WPF password manager. The single encrypted vault is stored at `%LOCALAPPDATA%\OfflinePasswordManager\vault.opm`.

### Application is created with AI, however proper reviews are done so that we conform with the coding standards we have set up

## Security

- AES-256-GCM authenticated encryption protects confidentiality and detects tampering.
- PBKDF2-SHA256 derives the key using a random 16-byte salt and 600,000 iterations.
- Every save uses a fresh salt and nonce and atomically replaces the vault through a temporary file.
- The master password and derived key are never written to disk.
- There is no password recovery. Back up the vault file and remember the master password.

This is a sound baseline, but it has not received a professional security audit. Do not treat it as production-grade until it has.

## Projects

- `Domain`: entities
- `Application`: contracts and application exceptions
- `Services`: validation and credential use cases
- `Data`: encrypted JSON flat-file persistence
- `Wpf`: dedicated GUI and composition root
- `Tests`: dependency-free encryption and round-trip checks

## Build and run

```powershell
dotnet build OfflinePasswordManager.sln
dotnet run --project OfflinePasswordManager.Wpf
dotnet run --project OfflinePasswordManager.Tests
```

## GitHub builds

Every push to `master`, including pull request merges, runs the Windows build and vault checks.
Open the successful **Build Windows executable** run in GitHub Actions and download
**OfflinePasswordManager-win-x64** from **Artifacts**. The ZIP contains a self-contained EXE for Windows x64.

## Update checks

On startup the app checks the latest stable GitHub Release in the background. The **Download update** button saves a newer Windows executable to your Downloads folder and verifies it against GitHub's SHA-256 checksum. Close the current app and open the downloaded EXE when you're ready to switch. The vault works normally if the check is unavailable.

To ship an update, increase `Version` in `OfflinePasswordManager.Wpf.csproj` and merge into `master`. After the build and checks pass, the workflow publishes the EXE to GitHub Releases under the matching tag. Builds with a version already published, or older than a published version, still create Actions artifacts.
