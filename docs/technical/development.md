# Development

## Toolchain

- .NET SDK 10 (`global.json`, roll forward to latest feature band).
- Windows 10 1809 or later (Windows 11 recommended), Visual Studio 2022 17.14 or later with the **.NET desktop development** and **WinUI application development** workloads and the latest Windows 11 SDK.
- Developer Mode on (Settings > System > For developers).
- Package versions pinned in `Directory.Packages.props` (central package management). No floating or preview versions.

## Build and run

```bash
dotnet build estoq.sln -p:Platform=x64
```

In Visual Studio: open `estoq.sln`, platform **x64**, startup project `estoq.App`, launch profile **estoq (Package)**, F5.

The app targets `net10.0-windows10.0.19041.0`, platforms x64 and ARM64, packaged as MSIX. Warnings are errors outside the App project.

Unit tests: `dotnet test estoq.Portable.slnf` builds and tests the portable projects (Core and its tests today; Application and Infrastructure join with the back end) on any OS.

## Run from the command line

```powershell
.\scripts\run-local.ps1
```

Builds Release x64, copies the output into the `AppX` layout and launches the packaged app. Windows runs the app from `bin\x64\Release\<tfm>\AppX`, which also holds `Assets` (fonts, icons, logos). `dotnet build` writes the binaries one folder up, so registering that folder gives a stale or asset-less app (missing icons and logos); the script avoids it. The `AppX` layout is first created by the F5 package launch in Visual Studio.

## Build the installer

```powershell
.\scripts\build-installer.ps1 -Version 0.1.0
```

Produces `artifacts\estoq-setup-0.1.0.exe`, the single file to hand to testers. Inno Setup 6 is downloaded and installed for the current user on the first run if it is missing. The script runs `dotnet publish` with `-r win-x64 --self-contained -p:WindowsPackageType=None`: an unpackaged app with the .NET runtime and Windows App Runtime bundled, so no MSIX, certificate or prerequisite install is involved. `installer\estoq.iss` wraps the result: per-user install (the first dialog offers all users), Start menu entry, optional desktop shortcut, English and Spanish setup, uninstaller that keeps `%ProgramData%\estoq`. `google-oauth.json` is bundled when it exists at the repository root.

Day-to-day development still uses the packaged MSIX build (F5, `run-local.ps1`); only the installer build is unpackaged. When unpackaged, `ApplicationData` is unavailable, so the app language is kept in `%LocalAppData%\estoq\language.txt` (Services/Localizer.cs). Unsigned installers show a SmartScreen prompt; signing (Azure Trusted Signing or a code-signing certificate, then `signtool` or Inno's `SignTool`) can be added later without changing the flow.

## CI

`.github/workflows/ci.yml`: a Windows job builds `src/estoq.App` in Release for x64. A Linux job runs the portable solution filter (`dotnet test estoq.Portable.slnf`). `release.yml` runs on `v*` tags: it injects Google OAuth, runs `build-installer.ps1` and attaches `estoq-setup-<version>.exe` to a GitHub Release (a tag with a suffix such as `v0.0.1-test` becomes a pre-release).

## Data during development

Back end phase: `%ProgramData%\estoq`. Delete `Data\estoq.db*` to reset.

## Way of working

Branch, commit and PR rules: `CLAUDE.md`. Update the matching doc in `docs/` in the same change.

## Troubleshooting F5 on the packaged app

1. Launch profile reads **estoq (Package)**.
2. Platform is x64 or ARM64, never Any CPU.
3. Build > Configuration Manager: Build and Deploy ticked for `estoq.App` (Debug, x64).
4. Developer Mode on.
5. Clean and rebuild; if that fails, close Visual Studio, delete `bin` and `obj`, reopen. Uninstall an old "estoq" from Settings > Apps if deployment is blocked.
6. Read View > Output (Build, Debug) for the real error.
7. Running `estoq.exe` directly fails with "Class not registered": the app needs package identity, so always launch through the package.
