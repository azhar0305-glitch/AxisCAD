# AxisCAD

AxisCAD is an original 2D drafting application for Windows (x64), built with .NET 10, WPF and SkiaSharp. It handles architectural plans, land subdivision layouts and general line drawings, in metric and imperial units. It works fully offline and has no telemetry. "AxisCAD" is a working name: no trademark clearance has been done.

**Status:** release candidate 1.0.0-rc.5, unsigned. See [CHANGELOG.md](CHANGELOG.md) for what is included and the open release items, and [docs/PROGRESS.md](docs/PROGRESS.md) for test evidence per milestone.

**Licence:** [MIT](LICENSE). Third-party components are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md), with full texts in [licenses/](licenses/).

**Privacy:** AxisCAD makes no network connections; see [PRIVACY.md](PRIVACY.md).

**Code signing policy:** see [CODE_SIGNING_POLICY.md](CODE_SIGNING_POLICY.md). Free code signing has been applied for from SignPath.io, with a certificate by SignPath Foundation; until it is approved, releases are unsigned.

## For users
Installation, uninstallation, data locations, file compatibility and troubleshooting: [docs/USER_GUIDE.md](docs/USER_GUIDE.md). The command reference is in [docs/COMMANDS.md](docs/COMMANDS.md).

## For developers
Requirements: Windows 10 2004+ or 11 (x64) and .NET SDK 10.0.405 (pinned in global.json). The installer also needs Inno Setup 6.

```powershell
dotnet restore AxisCAD.sln --locked-mode
dotnet build AxisCAD.sln -c Debug --no-restore
dotnet test AxisCAD.sln -c Debug --no-build
dotnet run --project src/AxisCAD.Desktop/AxisCAD.Desktop.csproj
scripts/ui-scenario.ps1      # end-to-end UI test with real input (interactive desktop; do not touch it while it runs)
scripts/bench.ps1            # performance benchmark (NFR-02)
scripts/package.ps1          # clean publish + installer + zip + SHA256SUMS in artifacts/release (needs a clean git tree)
scripts/sandbox-test.ps1     # clean-machine install/PDF/uninstall test in Windows Sandbox
```

Engineering rules are in [CLAUDE.md](CLAUDE.md). The specification is in [PROJECT_REQUIREMENTS.md](PROJECT_REQUIREMENTS.md), [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), [docs/DXF_AND_PRINTING.md](docs/DXF_AND_PRINTING.md) and [docs/ROADMAP.md](docs/ROADMAP.md). Decisions are recorded in [docs/DECISIONS.md](docs/DECISIONS.md), and [MASTER_PROMPT.md](MASTER_PROMPT.md) is the original project brief.

DWG, 3D, constraints and external references are out of scope. AxisCAD makes no claim of legal survey accuracy or building-code compliance.
