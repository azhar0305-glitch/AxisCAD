# Delivery roadmap and acceptance gates

Work sequentially in small vertical slices; milestones are dependency gates, not calendar estimates. Record actual statuses in docs/PROGRESS.md (initially all pending), actual evidence and a known-issues list. Don't skip a failing gate. A milestone may contain several reviewed sessions.

| Milestone | Outcome | Gate before proceeding |
|---|---|---|
| 0 — Bootstrap | SDK/package/license spike, original shell sketch, .sln and initial projects, fixture/test strategy, build scripts, dependency decisions, CI | Restore/build/test actually succeed for available environment; Windows runtime test explicitly pending if not available. No package licenses uncertain without documented decision. |
| 1 — Core geometry/canvas | Double geometry, units, view transform, crosshair/grid, zoom/pan, selection, core LINE/PLINE/CIRCLE/RECTANG/POINT, command prompts, first native save, undo/redo | Numeric and DPI tests; draw 12×14 ft room and measure endpoints; cancel/undo/redo; reopen native; original WPF shell runs on Windows. |
| 2 — Editing and precision | Layers, inspector, move/copy/rotate/scale/mirror/erase, grips, OSNAP/ORTHO/polar, advanced curves; robust trim/extend/offset/fillet/chamfer, stretch/join/array | Edge-case geometry and transaction tests, layer rules, no loss of IDs; performance baseline. Unsupported advanced cases explained. |
| 3 — Professional drafting | Dimensions, text, hatch, blocks, styles, inquiry, multi-document context | Complete residential and subdivision fixtures; associative dims/hatch tests, nested blocks and invalid references; multi-document isolation. |
| 4 — DXF and resilience | Adapter, compatibility matrix, loss reporting, import/export fixtures, native migration, autosave/recovery | Independent reader check for declared supported versions and types, round trips, malformed inputs/cancellation; unsupported entities disclosed, original untouched; recovery test. |
| 5 — Layouts and plotting | Paper-space viewports, page setup, preview, exact scale, vector PDF, Windows printer output, plot profiles | Physical and PDF 100-mm scale check, plot style/lineweight tests, viewport clipping, A4/A3/custom and driver scaling test; cancellation safe. |
| 6 — Windows v1 | Accessibility, bug fixes, performance, package, documentation and signed or explicitly unsigned installer | Clean Windows install/launch, smoke tests, offline operation, uninstall preserves drawings, all required P0/P1 criteria passed or explicitly documented and user-approved scope change. No release if critical data loss/precision/plot defect. |
| 7 — Future 3D | Separate wireframe/camera spike; evaluate renderer, solid kernel and format/licensing | User approves scope and licensing; no 2D regression; schema migration reviewed. Next stages only after successful prototype. |

## Testing matrix

| Test ID | Scenario | Pass criteria |
|---|---|---|
| G-01 | Segment intersections incl parallel/coincident/tangent | Correct classification and finite values; no divide-by-zero. |
| G-02 | Arc, ellipse, bulge bounds, length, area | Analytical values within documented tolerance; extrema handled. |
| G-03 | Large coordinates and near-collinear/degenerate data | Stable local calculations, correct errors; no invalid geometry. |
| G-04 | Move/rotate/scale/mirror composition | Expected points and orientation incl negative determinant; inverse/undo consistent. |
| G-05 | Trim/extent/offset/fillet/chamfer | Known coordinates, correct retained side and radius; unsupported cases fail atomically. |
| C-01 | Absolute/relative/polar and imperial parser | Exact syntax, invalid input rejected, no culture drift. |
| C-02 | LINE sequence, COPY repeat, cancellation | No partial commit on Esc, one history entry per finished transaction. |
| C-03 | Undo/redo/save point | Stable IDs, geometry/styles/references restored; divergent edits invalidate redo. |
| C-04 | Window/crossing/selection/grip | Correct curve hit predicates; locked/hidden layer handling. |
| C-05 | Snap candidate sorting and DPI | Same world result at multiple zoom and DPI; explicit point overrides snap. |
| M-01 | Layer 0, rename, invalid refs, ByLayer/ByBlock | No dangling references, no invalid layer mutation. |
| M-02 | Associative dimensions and hatch | Re-evaluate from changed source; invalid/detached state honest. |
| M-03 | Nested blocks and transforms | Effective styles and geometry preserved; cycles rejected. |
| M-04 | Multi-document separation | Edits/history/previews do not leak across documents. |
| I-01 | Native save/open and schema migration | Model comparisons pass; unsupported version blocked/read-only. |
| I-02 | Simulate save failure and crash | Original remains; recovery separately available. |
| I-03 | DXF fixture and independent validation | Semantic equivalence for declared coverage, all losses reported. |
| I-04 | Invalid, oversized or hostile file | Bounded handling, clear error, no execution or destructive edit. |
| V-01 | World/view inverse and wheel anchor | Expected round trip and fixed cursor anchor at scale/DPI levels. |
| V-02 | 10k/100k entities | Record median and p95 on declared machine, culling and snap benchmark. |
| P-01 | 5m at 1:50, 12ft at 1:48 | 100mm and 76.2mm on PDF; verify numerical and physical print. |
| P-02 | A-series/Letter/margins/landscape/clipping | Correct physical page, orientation, no silent fit. |
| P-03 | Vector output and pen settings | Vector curves/text or documented glyph paths, correct weights and grayscale. |
| U-01 | Keyboard workflow, high DPI and theme | All enabled tools work, focus correct, no clipping, accessible labels. |
| U-02 | Installer on clean Windows | Startup without SDK/internet, opening fixture, print/PDF and clean uninstall. |

Test cases should use documented unit-specific tolerances, original generated fixtures and deterministic seeds. Test net10.0 core on supported environments; run WPF/printing tests on real Windows. For interactive tests include reproducible steps and screenshots/logs when user has approved fixture data. Add manual checklist where UI automation is not stable, and never present manual test as completed without observing it.

## 2D release checklist
- Required P0/P1 capabilities verified (spline may be deferred as labeled; all other unresolved changes require explicit approval).
- No critical unresolved bug, no hidden data loss, no incorrect dimension or print-scale issue.
- Document command list, file compatibility/limits, installation, troubleshooting, data/recovery path, sample plans.
- Verify NuGet package licenses, lock files, known vulnerabilities, redistribution notices and original icon/font usage. Software distribution license to be chosen by user; no default open-source license applied without permission.
- Release version and changelog, reproducible publish command, installer hash, actual sign/unsigned status. No unsupported OS promises.
- Save original editable drawings and export copies. Protect sensitive user data. No telemetry by default.

## 3D follow-on phases
3D-A: camera/math, model coordinate systems, wireframe and selectable 3D entities, orthographic/isometric views. 3D-B: profiles and extrusion/revolution, solid kernel spike and rendering benchmark, no promise before decision. 3D-C: Boolean, face/body operations, robust topology, meshing and exchange tests; verify license and geometry correctness. 3D-D: release only after validation, backward-compatible native format migration, independent exchange verification, installer and ongoing 2D regression suite. Never present a mesh renderer as a true solid-modeling kernel.
