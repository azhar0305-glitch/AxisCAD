# AxisCAD repository instructions

## Mission
Build original native Windows 2D CAD software. User workflows may follow conventional CAD patterns, but do not reproduce proprietary interfaces, code, artwork, fonts, sample drawings or branding. Deliver an actually functioning application.

## Required reference files
Read PROJECT_REQUIREMENTS.md, REFERENCE_GUIDE.md and docs/ARCHITECTURE.md, docs/COMMANDS.md, docs/DXF_AND_PRINTING.md, docs/ROADMAP.md before changing relevant code. MASTER_PROMPT.md is the initial project brief. Record progress in docs/PROGRESS.md and decisions in docs/DECISIONS.md (create these once work begins). In a conflict, follow the user's latest explicit instruction and document the discrepancy.

## Stack and repository rules
- .NET 10/C#, WPF, SkiaSharp, Windows x64. SDK-style projects. Pin SDK feature band via global.json after checking installed versions; centrally pin packages and use lock files. Do not invent version numbers.
- Pure model/geometry/commands target net10.0. Desktop uses net10.0-windows and UseWPF. Keep runtime-specific packages in renderer/desktop adapters.
- Nullable enabled; analyzers and deterministic builds; treat project-owned warnings as errors in CI. Prefer clear small types and methods. No blanket warning suppression.
- Persist locally using versioned JSON/native file and safe replacement. No server, telemetry or external requests in runtime by default.
- Maintain formatting, dependency direction and public contracts. Never run destructive Git operations or change user secrets.
- Use explicit invariant culture for persisted numbers and command coordinates; display local formatting only where unambiguous.
- Every edit command is a transaction. Preview is transient. Stable IDs; no UI object in core model; no mutable global documents.
- Do calculations with double and explicit tolerances. Convert to float only at the final rendering boundary after camera-relative translation.
- Ensure disposal of Skia resources, safe UI-thread access, cancellation of expensive jobs, and honest error/status feedback.
- Keep unsupported features disabled; never label stubs as done. No unapproved paid SDKs or copied assets.

## Standard commands (after scaffolding)
Run in repo root on Windows PowerShell:
```powershell
dotnet --info
dotnet restore AxisCAD.sln
dotnet build AxisCAD.sln -c Debug --no-restore
dotnet test AxisCAD.sln -c Debug --no-build
dotnet run --project src/AxisCAD.Desktop/AxisCAD.Desktop.csproj
dotnet publish src/AxisCAD.Desktop/AxisCAD.Desktop.csproj -c Release -r win-x64 --self-contained true -o artifacts/publish/win-x64
```
For locked CI restores use `dotnet restore AxisCAD.sln --locked-mode` after committing validated lock files. Ensure paths match generated solution; use `dotnet new sln --format sln` if supported by installed SDK, otherwise explicitly document the actual solution filename and adjust scripts consistently. On non-Windows hosts test cross-platform core separately; enable Windows targeting only to cross-compile when appropriate, never interpret this as runtime UI validation. Do not enable trimming or single-file publish by default; validate native Skia assets and WPF startup first.

## Implementation cadence
1. Read current state and select next milestone/acceptance IDs.
2. Write tests or reproducible steps; implement small coherent slice.
3. Build, test, and where possible run Windows interactive smoke test.
4. Record evidence, failures, limitations and remaining tasks in docs/PROGRESS.md; record architectural tradeoffs in docs/DECISIONS.md.
5. Report actual outcome; ask before commercial licenses, major architectural changes or external publishing.

## Definition of done
A supported feature works end-to-end through UI and command engine where applicable, has useful errors and cancellation, honors units/layers/undo, is covered by regression tests, and is documented. Release claims require all roadmap gates, tested clean Windows installation and uninstall, reproducible build and third-party notices. No fake test results, screenshots or feature claims.
