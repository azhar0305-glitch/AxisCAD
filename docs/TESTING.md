# Test and fixture strategy

## Layers
| Project | Target | Scope |
|---|---|---|
| AxisCAD.Geometry.Tests | net10.0 (cross-platform) | Analytical geometry, tolerance policy, intersections, transforms (G-01…G-05). |
| AxisCAD.Model.Tests | net10.0 | Units, documents, layers, entity invariants, transactions/undo (M-01, C-03). |
| AxisCAD.Commands.Tests | net10.0 | Registry, coordinate parser, command state machines, cancellation (C-01, C-02, C-05). |
| AxisCAD.IO.Tests | net10.0 | Native format round-trips, migrations, atomic save, hostile input (I-01, I-02, I-04). |
| AxisCAD.Rendering.Tests | net10.0 + native Skia (Windows x64 verified) | View transform, grid, offscreen rendering (V-01). |
| AxisCAD.Plotting.Tests | net10.0 | Plot plans, scales, profiles, PDF writer read back by PdfPig (P-01…P-03). `DriverOutputTests` runs only with AXISCAD_DRIVER_PDF set (the UI scenario sets it). |
| AxisCAD.Desktop.Tests | net10.0-windows (STA threads) | WPF printer adapter written to XPS files and measured; no printer needed. |
| scripts/smoke.ps1 | Windows only | Launch/render smoke test of the real WPF executable. It runs with a temporary preferences file and recovery folder (deleted afterwards) and fails if the user's own Preferences.json or Recovery folder changes. |
| scripts/ui-scenario.ps1 | Windows, interactive desktop | End-to-end M1–M6 workflow (private recovery folder and preferences file) with real input; prints through the "Microsoft Print to PDF" driver when it is installed. Do not use the desktop while it runs. |
| scripts/a11y-audit.ps1 | Windows, interactive desktop | Accessibility, keyboard and DPI-layout audit (U-01, UI-02, UI-03): accessible names, Tab order and traps, dialog focus and Esc, layout at the DIP sizes of 100–200 % scaling. Keyboard sections are skipped, not passed, when another process has focus (for example the lock screen). |
| scripts/sandbox-test.ps1 | Windows with the Windows Sandbox feature, after scripts/package.ps1 | Clean-machine test of the release installer in a disposable sandbox with no network: hash, per-user install, association, open and plot a sample, silent uninstall (U-02, NFR-06). `-Test UninstallPrompts` instead answers the interactive uninstall questions (default, Yes/No, No/Yes). Only one sandbox can run at a time; the script stops its own sandbox at the end (`-KeepOpen` to inspect). |

DXF tests are in AxisCAD.IO.Tests (D-028).

## Rules
- Numeric expectations state units and use explicit tolerances (`Assert.Equal(expected, actual, tolerance)`), never exact float equality except for values that are exactly representable by construction.
- Tests are deterministic: no wall-clock dependence, no network, seeded randomness only (`new Random(seed)`), temp files under a per-test folder deleted on dispose.
- Culture-sensitive tests run under a non-invariant culture (for example de-DE) to prove invariant parsing and formatting.
- UI behaviour that cannot be automated reliably is listed as manual steps in PROGRESS.md and is only marked passed after it has actually been observed.

## Fixtures (`fixtures/`)
- Only original, generated drawings: two-bedroom plan (imperial), 30 m × 20 m subdivision (metric), mechanical plate, plus DXF files from an independent generator when Milestone 4 starts.
- Each fixture has a sidecar `*.expected.json` (or assertions in code) with expected areas, lengths and counts, and a manifest line in `fixtures/README.md` stating origin and licence (original work of this project).
- Native fixtures are written by code in tests where possible (generated and compared), so they never drift from the schema.
