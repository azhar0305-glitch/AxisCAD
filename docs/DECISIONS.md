# Architecture and dependency decisions

Each entry: context, decision, consequences. Newest last. Discrepancies against the specification pack are flagged **[Discrepancy]**.

## D-001 — Development environment bootstrap (2026-12-16)
- **Context:** The development machine had no .NET SDK (only the .NET Core 3.1 runtime) and no Git.
- **Decision:** With the user's approval, installed `Microsoft.DotNet.SDK.10` 10.0.405 and `Git.Git` 2.56.1.2 through winget (machine-wide). `git init -b main`; no commits are made unless requested.
- **Consequences:** Runtimes present: Microsoft.NETCore.App / WindowsDesktop.App 10.0.16.

## D-002 — SDK pin and test runner (2026-12-16)
- **Decision:** `global.json` pins SDK `10.0.405`, `rollForward: latestPatch` (stays inside the 10.0.4xx feature band), no prereleases. Tests use **xUnit v3 4.0.4** (Apache-2.0) on **Microsoft.Testing.Platform** (`"test": {"runner": "Microsoft.Testing.Platform"}` in global.json).
- **Why:** The .NET 10 SDK refuses the VSTest bridge for xunit.v3/MTP projects ("Testing with VSTest target is no longer supported … on .NET 10 SDK"). Verified in a spike; the opt-in makes `dotnet test AxisCAD.sln` work exactly as written in CLAUDE.md. `xunit.runner.visualstudio` and `Microsoft.NET.Test.Sdk` are therefore not needed.
- **Consequences:** Test projects are executables (`OutputType=Exe`, set centrally in Directory.Build.props for `*.Tests`). MTP pulls `Microsoft.Testing.Extensions.Telemetry` (test tooling only, never shipped); scripts and CI set `TESTINGPLATFORM_TELEMETRY_OPTOUT=1` and `DOTNET_CLI_TELEMETRY_OPTOUT=1`.

## D-003 — SkiaSharp 4.159.0 and Desktop TFM (2026-12-16)
- **Context:** The latest stable SkiaSharp is 4.159.0 (MIT, verified from the package LICENSE.txt). `SkiaSharp.Views.WPF` 4.159.0 ships **only** `net10.0-windows10.0.19041` (plus .NET Framework) assets. With the plain `net10.0-windows` TFM NuGet silently falls back to the .NET Framework 4.6.2 assets (NU1701) and drags in OpenTK 3.x — rejected.
- **Decision:** `AxisCAD.Desktop` targets **`net10.0-windows10.0.19041.0`** (Windows 10 version 2004 or later). **[Discrepancy]** CLAUDE.md/ARCHITECTURE.md say `net10.0-windows`; this is the same platform family with a higher minimum Windows build, required by the package. Pure libraries stay `net10.0`. `AxisCAD.Rendering` references only the core `SkiaSharp` package; the WPF view package is confined to Desktop.
- **API verified by reflection, not assumed:** `SKElement : FrameworkElement` with `PaintSurface` (`SKPaintSurfaceEventArgs.Surface/Info/RawInfo`), `CanvasSize`, `IgnorePixelScaling`.
- **Transitive dependencies (shipped in publish, unused by our CPU `SKElement` path):** OpenTK 4.3.0 family (MIT, nuspec license expression), OpenTK.GLWpfControl 4.2.3 (nuspec gives only an upstream LICENSE.md URL; **license text not yet verified locally — must be confirmed before release**), OpenTK.redist.glfw 3.3.0-pre20200830200122 (`glfw3.dll`, zlib licence, verified from COPYING.md; note this is a prerelease-labelled package chosen by the upstream dependency). Recorded in THIRD_PARTY_NOTICES.md.
- **Consequences:** Native `libSkiaSharp.dll` for win-x64 is copied to build and publish output; verified by an offscreen render test and by launching both the Debug build and the self-contained publish.

## D-004 — Build hygiene (2026-12-16)
- `Directory.Build.props`: nullable, implicit usings, deterministic, .NET analyzers at `AnalysisLevel=latest`, `EnforceCodeStyleInBuild`, **`TreatWarningsAsErrors=true` in all builds** (stricter than "in CI"; no blanket suppression). CI sets `ContinuousIntegrationBuild` and `RestoreLockedMode`.
- Central package management (`Directory.Packages.props`) and `packages.lock.json` per project (`RestorePackagesWithLockFile`). `dotnet restore AxisCAD.sln --locked-mode` verified.
- Culture analyzers CA1304/1305/1307/1309/1310 raised to warning (→ error) so persisted/parsed numbers must use explicit invariant culture.
- `CA1707` (underscores) disabled only under `tests/` for readable test names.

## D-005 — Solution format and project phasing (2026-12-16)
- Created `AxisCAD.sln` with `dotnet new sln --format sln` (supported by SDK 10.0.405), so CLAUDE.md commands work unchanged.
- Per ARCHITECTURE.md §1 ("scaffold in phases"), Milestone 0 creates Geometry, Model, Commands, IO.Native, Rendering, Desktop and their tests. **`AxisCAD.IO.Dxf` and `AxisCAD.Plotting` are deferred** to Milestones 4 and 5, so there are no empty projects.

## D-006 — DXF library evaluation deferred to Milestone 4 (2026-12-16)
- Candidates found on nuget.org: `netDxf` 2023.11.10 (latest listed, MIT per upstream, upstream archived) and older 3.0.1/2.x lines. No package is referenced yet, so there is no licence exposure at present.
- **Decision:** Evaluation (licence text, .NET 10 runtime, entity coverage, independent round-trip validation, alternatives including a purpose-written R2000/R2018 ASCII adapter) happens at the start of Milestone 4, behind `IDxfAdapter`. The model has no DXF dependency.

## D-007 — Publishing (2026-12-16)
- Self-contained `win-x64`, **no trimming and no single-file** (CLAUDE.md). Verified: publish output (428 files, ≈279 MB including the OpenTK/GLFW transitives and `libSkiaSharp.pdb`) launches and renders. Size reduction (for example excluding unused GL dependencies or PDBs) needs a measured, tested change later; not done blindly.

## D-008 — Windows smoke-test method (2026-12-16)
- `scripts/smoke.ps1` launches the exe, waits for a titled main window, captures it with `PrintWindow(PW_RENDERFULLCONTENT)` from a DPI-aware host, and closes only the process it started. Screenshots go to `smoke-output/` (git-ignored). This proves start-up and rendering, not interactive behaviour; interactive checks are recorded separately as manual steps in PROGRESS.md.

## D-009 — Snapshot undo over immutable drawing state (2026-12-17)
- `DrawingState` is immutable (`ImmutableDictionary`/`ImmutableList`); a committed `Transaction` produces a new state and pushes the previous one onto a bounded history (1000). Undo/redo swap snapshots; structural sharing keeps memory proportional to changes. The save point is tracked by revision, so undoing back to it clears the dirty flag.
- Chosen over command-object inverse operations because every transaction is atomic by construction (rollback = discard) and cannot desynchronise. Revisit only if profiling at the 500 000-entity limit shows unacceptable cost.

## D-010 — Exact unit conversion (2026-12-17)
- Factors are stored as integer rationals in millimetres (in = 127/5, ft = 1524/5) reduced by GCD, and applied with a single multiply or divide where possible. A real defect was found by test: `RECTANG @12',14'` in a foot drawing stored 13.999999999999998. With exact ratios it stores 14.

## D-011 — Milestone 1 shell scope (2026-12-17)
- The Desktop shell is code-behind (`MainWindow.xaml.cs`, `MainWindow.Canvas.cs`) over the UI-free command engine. MVVM extraction is planned for Milestone 3 when panels multiply. No model logic lives in the UI.
- Added early because they are cheap and needed for honest M1 workflows: ERASE, UNDO/REDO, ZOOM, SNAP, UNITS (rescale or reinterpret), F7/F8/F9 toggles. MOVE/COPY/ROTATE stay **disabled** until Milestone 2.
- Space acts as Enter only when the command line is empty or no command is active, so you can still type spaces in an input.
- `DrawingCanvas` subclasses `SKElement` only to expose a UI Automation peer (Pane "Drawing canvas"). This is needed for accessibility and for `scripts/ui-scenario.ps1`.
- Every save writes `<file>.bak` of the previous version through `AtomicFileWriter`.

## D-012 — Interactive UI scenario test (2026-12-17)
- `scripts/ui-scenario.ps1` drives the real app with UI Automation, SendKeys and synthesized mouse input. It covers drawing, selection, inspector values, undo/redo, save, new and open, then checks the saved JSON. It is ASCII-only because Windows PowerShell 5.1 reads scripts as ANSI.
- Lesson recorded: never edit UTF-8 source with `Get-Content -Raw | Set-Content` in PowerShell 5.1, because it turned the em dash into mojibake. Use the editor tooling.

## D-013 — Arc entity added within native schema 1 (2026-12-17)
- `ArcEntity` is stored as centre, radius, start angle and a counterclockwise sweep in radians (0 < sweep < 2π). Construction normalises it, and mirroring swaps the ends so the sweep stays positive. In the file it is type `"arc"` with `center`, `radius`, `startAngle`, `sweep`.
- The schema version stays 1. Nothing has been released and no files exist outside this machine, so an additive entity type needs no migration. **From the first public build on, any new entity type or field bumps the schema** and follows I-01 migration rules. A build that predates arcs rejects a file containing one as an unknown type rather than dropping it silently.
- Arcs transform under uniform scale only. Non-uniform scale would produce an ellipse, which is not built yet; the transform reports NotSupported and the command reports it.

## D-014 — Drafting settings and input precedence (2026-12-17)
- `DraftingSettings` (ortho, polar and increment, grid, grid snap, OSNAP modes, OFFSET distance, FILLET radius, CHAMFER distances, trim mode) is **per session and shared by all documents**. It is not stored in drawings or undo history, because it describes how the user drafts, not what is drawn. Ortho and polar are mutually exclusive.
- The cursor point is resolved in this order: Pick prompts take the raw point; then object snap; then polar tracking (rounded to the grid distance when grid snap is on); then ortho/grid snap; then the free cursor. **Typed coordinates are never snapped.** Relative `@` input is measured from the prompt's anchor (for example, the grip being edited) or else from the last point.
- Snap ranking: the closest candidate wins. Ties go to Endpoint, then Intersection, Midpoint, Centre, Quadrant, Node, Perpendicular. Nearest is used only when nothing else is within the aperture. Intersections are computed among at most 64 curves near the cursor, to bound the cost. Locked layers can be snapped to; hidden and frozen layers cannot.
- A new `Pick` prompt input (an object pick, not a point) is used by OFFSET/TRIM/EXTEND/FILLET/CHAMFER/BREAK. It is not snapped, and the pickbox is shown.

## D-015 — Transaction granularity of editing commands (2026-12-17)
- MOVE/ROTATE/SCALE/MIRROR, STRETCH, JOIN, BREAK, EXPLODE and ARRAY: one transaction per command. COPY stages its copies and commits all of them as one step on Enter; Esc discards them.
- OFFSET/TRIM/EXTEND/FILLET/CHAMFER: **one transaction per pick**, so each result is visible and kept even if the command is later cancelled. The in-command Undo option undoes that command's own last pick. This matches how users iterate with these tools; Esc does not roll back picks already completed.
- LAYER command and layer panel: each operation commits immediately (one undo step each). Grip edits and inspector edits: one step each. Selection stays after grip and inspector edits and is cleared after transform commands.
- Every edit keeps the original identifier where the object continues to exist: transforms, the first piece of TRIM/BREAK, the first object in JOIN, and grip edits. New pieces and copies get new identifiers.

## D-016 — Scope of modify geometry in Milestone 2 (2026-12-17)
- One parametric path abstraction (`CurvePath`) over line, arc, circle and polyline backs TRIM, EXTEND, BREAK and the rebuild of sub-ranges. Polyline arc segments keep exact bulges.
- Supported: TRIM of open and closed shapes (a closed shape needs two cuts; a circle becomes an arc); EXTEND of lines, arcs and open polylines at the nearer end; OFFSET of line, circle, arc and polyline (pieces joined at their extended intersections); FILLET/CHAMFER of line–line and adjacent straight polyline segments; STRETCH by crossing window; JOIN of collinear lines into one line, or chains into a polyline (closed when the ends meet); BREAK; EXPLODE of polylines.
- Refused with a message, never approximated: offsets that reverse or collapse; fillet of arcs or circles; fillet across different polylines; trim on an overlapping boundary; extending a closed shape; a stretch that cuts an arc (the arc is left unchanged). Recorded as limitations in PROGRESS.md.

## D-017 — Spatial index per immutable state (2026-12-17)
- `SpatialIndex` (Model, no UI types) is a sort-tile-recursive bulk-loaded R-tree (16 per node) over entity bounds. It returns hits in draw order. Because each `DrawingState` is immutable, an index can never go stale. `SpatialIndex.For(state)` caches the indexes of the 4 most recently queried states, keyed by reference, under a lock. A per-state field would be copied by record `with`, and a weak table would keep an index alive for every undo snapshot.
- Used by rendering culling, object snap, pick hit test, window/crossing selection, STRETCH candidates and `DrawingState.Extents`.
- Cost: a full rebuild on the first query after each edit, measured at about 10–20 ms at 10k and 60–100 ms at 100k including the commit. An incremental update that reuses unchanged entity bounds is deferred until profiling at larger sizes needs it.

## D-018 — Hairline model strokes and batched drawing (2026-12-17)
- Model geometry is drawn as anti-aliased hairlines (Skia stroke width 0 = exactly one device pixel). Selected objects use a 2-DIP dashed stroke and are drawn last, on top. Measured on 10k entities with the whole drawing visible: 1-DIP anti-aliased strokes gave a 37.5 ms median, batching alone made it worse (51 ms), and hairlines plus batching gave 7–17 ms.
- Consecutive same-colour entities in draw order go into one path (up to 2048 per path), so overlap order between colours is preserved exactly. Curved objects smaller than 1 DIP on screen draw as a dot instead of being tessellated.
- Real lineweights are part of plotting/display styles (Milestones 3 and 5) and will be added as an explicit display option, not by changing this default silently.

## D-019 — Benchmark tool and UI scenario safety (2026-12-17)
- `tools/AxisCAD.Bench` is a console project inside the solution, never shipped. It builds deterministic synthetic plan-like drawings (fixed seed; lines, rooms with bulges, arcs, circles, points on 5 layers) and reports median, p95 and max for rendering on a CPU raster surface like the desktop `SKElement`, snap, pick, window select, edit + index rebuild, and native save/read. Results are recorded as ranges over repeated runs, because variance on a shared desktop is large.
- `scripts/ui-scenario.ps1` checks before every keystroke and click that keyboard focus belongs to the AxisCAD process, and aborts otherwise. A run was observed sending input into File Explorer after another window took the foreground. A test must never type into, or click in, another application.

## D-020 — Ellipse representation and numerics (2026-12-17)
- `EllipseEntity` stores centre, major-axis vector, ratio (minor/major, 0 < ratio ≤ 1), start eccentric angle and a counterclockwise sweep (2π = full ellipse, which always starts at 0). `EllipseEntity.Create` normalises any input: a longer minor axis becomes the major axis (parameter shifted by −π/2), a negative sweep is reversed. Native type `"ellipse"` under schema 1, as for arcs in D-013.
- The parameter is the eccentric angle, so a mirror maps t to −t, and the arc from s through w becomes the arc from −(s+w) through w. Only similarity transforms are supported; non-uniform scale is refused, as for circles and arcs.
- One `CurveKind.Ellipse` in `Curve2`, so snaps, TRIM, EXTEND, BREAK and selection reuse the existing paths. Exact where a closed form exists: bounds, line intersections (affine map of the line onto the unit circle), axis points. Numeric elsewhere, with fixed effort: length by 6-point Gauss–Legendre on 32 panels per turn; closest point and perpendicular feet by roots of (P(t)−p)·P′(t) bracketed over 256 samples and bisected; circle/arc/ellipse intersections by sign changes of the other curve's implicit function, plus golden-section refinement of distance minima for tangencies.
- Rendering steps the eccentric angle with the circle chord formula for the major radius. The ellipse is that circle compressed along the minor axis, so the chord deviation bound still holds.
- OFFSET of an ellipse is refused (the result is not an ellipse). FILLET/CHAMFER/JOIN do not take ellipses.

## D-021 — Inquiry boundaries: refuse open or self-touching loops (2026-12-17)
- AREA measures a polygon of picked points or one closed object (circle, full ellipse, closed polyline). `Loop2` computes the signed area exactly per piece by Green's theorem (segments, arcs, ellipse arcs), relative to the first point so far-from-origin drawings stay accurate.
- A boundary that crosses or touches itself is refused with the location, because its "area" is ambiguous (PRE-03: never report an area that may be wrong). The self-intersection test sweeps pieces sorted by x-extent, so a 20,000-vertex outline is checked quickly. The same `Loop2` will be used for HATCH boundaries.
- ANGLE between two lines measures on the side of the picked points (rays from the intersection toward each pick), the same rule DIMANGULAR will use.

## D-022 — Built-in stroke font for text (2026-12-17)
- Text is drawn with an original single-stroke font defined in code (`StrokeFont`, named "AxisCAD Simplex"): glyph outlines are polylines and elliptical arcs on a 6-unit cap-height grid, designed for this project. No SHX or other borrowed font data, and no dependency on fonts installed on the machine.
- Reasons: the pure model must know exact text geometry for bounds, selection and window tests; plots must be vector and identical to the screen; and the output must not depend on which fonts a machine has.
- Coverage: printable ASCII, plus °, ±, ×, Ø/⌀ (diameter) and a few CAD symbols. Any other character is drawn as a substitute box, and commands report how many characters were substituted (ANN-01). Unicode shaping, right-to-left text and Dhivehi are not supported and are not claimed.
- TrueType text through Skia can be added later as a separate style font kind, with its own measurement adapter; it is not part of Milestone 3.

## D-023 — Styles and block definitions are embedded by reference (2026-12-17)
- Text styles, dimension styles and block definitions live in tables on `DrawingState`. An entity that depends on one (text, dimension, insert) holds the immutable table record itself as well as its id. So `Bounds`, hit tests and rendering need no state lookup, and undo stays a plain snapshot swap (D-009).
- `DrawingState.Validate` checks that every embedded record equals the table entry with its id. A table edit (restyle, BEDIT save) replaces the dependants in the same transaction, so the invariant cannot be broken by a partial update.
- Immutable records cannot form reference cycles, so a nested-block cycle cannot be built in memory. Cycles can only come from a file (references by id), and the reader refuses them, as well as depth over 64 and missing definitions.

## D-024 - Dimension associativity rules (2026-12-17)
- A dimension stores up to two references (`DimRef`: entity, feature, index) to the objects it measures. They are re-resolved inside every transaction commit (`Associativity.Update`, before validation), so a dimension and its sources always change in the same undo step.
- Following: a linear dimension shifts its line location with the midpoint of its points; an aligned dimension keeps its offset and its position along the measured direction; radial dimensions keep the leader angle; angular dimensions re-intersect the two lines and keep the arc on the same sector.
- Detaching: when a source is erased, or no longer has the referenced feature (e.g. a polyline lost the vertex), or two angular lines become parallel, the dimension becomes detached: references cleared, last geometry kept, measurement still matching what is drawn. It never fails the edit that caused it.
- Moving a definition-point grip clears that reference (the user chose a new point). A dimension moved alone keeps its references and re-snaps to its sources on the next re-evaluation.

## D-025 - Hatch boundaries and associativity (2026-12-17)
- Boundaries are limited to objects that are closed by definition: circles, full ellipses and closed polylines (with bulges). Open chains of lines and arcs are not traced into boundaries in this milestone; users close them with JOIN or PLINE first. This keeps the region exact and the error messages precise.
- Regions use the even-odd rule over loops that must be simple and must neither cross nor touch each other, so the filled area is unambiguous and `Area` is exact (outer minus holes plus nested islands).
- Pattern lines are clipped analytically against the loop pieces (including arcs and ellipses); there is no raster or polygon approximation. Density is capped at 20,000 lines per hatch so a mistaken spacing cannot freeze the editor.
- Associativity: the hatch stores its boundary object ids in loop order. When a boundary changes, the hatch adopts the new loops; if the boundary is erased, stops being closed, or the new loops are not a valid region, the hatch detaches and keeps its last loops rather than failing the edit. Moving or editing only the hatch so that its loops no longer match the sources detaches it. Pattern properties can be edited without detaching.
- Copies made together with their sources (COPY, ARRAY, MIRROR with copy) re-link references to the copied objects via `Entity.RemapReferences`; this applies to dimensions as well.

## D-026 - Block references and block editing (2026-12-17)
- A reference (`InsertEntity`) maps block coordinates to the model by: move the base point to the origin, optional mirror across the block X axis, uniform scale, rotation, move to the insertion point. Only similarity transforms are allowed, so arcs, ellipses, text and hatches inside stay exact; non-uniform scale is refused (BLK-01 allows rejecting it).
- What is drawn is the contents transformed into the model (cached per reference instance): layer 0 objects take the reference layer and ByBlock colours take its colour; everything else keeps its own layer and colour. EXPLODE keeps the contents' own properties.
- `BlockEdits.Relink` makes every reference, nested ones included, embed the current table record, bottom-up, after any table change (D-023). `StateRewriter.MapEntities` applies style changes to block contents too. Block contents are validated only by whole-drawing validation, because they only change through table edits.
- Block editing is done by redefinition: EXPLODE a reference, edit the objects, then BLOCK with the same name and Redefine. A separate in-place block editor (BEDIT) is not implemented in Milestone 3. The redefinition path already gives the required behaviour (editing a block updates every instance in one undo step) without a second editing mode and its extra undo and selection rules.
- Objects inside a block cannot be associative: BLOCK drops dimension and hatch references to objects outside the block.
- Unit rescale scales definitions and insertion points, not reference scale factors, so a reference keeps scale 1 after mm to m conversion.
- Native schema 3 for the `blocks` table, so an older reader refuses the file instead of losing blocks.

## D-027 - Drawing tabs as independent sessions (2026-12-17)
- Each tab is a `DocumentSession` (Desktop) holding its own `CadDocument` (state and undo), its own `CommandEngine` (active command, selection set, command context), file path, viewport, view history and console text. The window connects its event handlers to the active session only, so an inactive drawing cannot receive input or commands (UI-04).
- Switching tabs cancels the active command of the tab being left. Commands stage changes privately and commit once, so cancelling never leaves a half-applied edit; this satisfies "confirm or cancel the active transaction before switching" without a modal question on every switch.
- Shared across tabs: the command registry and `DraftingSettings` (grid, snap, ortho, polar, object snap and the remembered values of TEXT, HATCH and INSERT). These are user preferences, not drawing content.
- An untouched empty drawing is replaced by NEW or OPEN rather than kept as an extra tab; closing the last tab leaves a new empty drawing, so there is always a drawing to type commands into.
## D-028 - DXF adapter: ACadSharp behind AxisCAD.IO.Dxf, IxMilia.Dxf as independent test reader (2026-12-17)
- Evaluated on nuget.org on 2026-12-17: ACadSharp 3.8.67 (MIT, maintained, ships a net10.0 build with no extra dependencies), netDxf 2023.11.10 (MIT, upstream archived, net6.0/net48 only) and IxMilia.Dxf 0.8.4 (MIT, netstandard2.0). Licences checked in each package's nuspec.
- **Decision:** `AxisCAD.IO.Dxf` (net10.0) wraps ACadSharp; nothing outside that project sees ACadSharp types, and the model has no DXF dependency. Only `DxfReader`/`DxfWriter` are used. ACadSharp also contains a DWG reader; AxisCAD does not call or expose it, and the importer refuses DWG files with a message (DXF_AND_PRINTING: no proprietary DWG parsing).
- Independence (I-03): tests use IxMilia.Dxf, a separate implementation, both to read what AxisCAD writes and to write fixtures AxisCAD reads (units, arcs in degrees, bulges, nested blocks, hatch edges, OCS, splines, R12). Probes also confirmed that ACadSharp keeps angles in radians and reads and writes hatch pattern lines unchanged.
- Dimensions are written with an anonymous block holding AxisCAD's own drawn geometry (lines, arcs, filled arrows, stroked text; layer 0, colour ByBlock), not ACadSharp's `UpdateBlock`, so other readers show what AxisCAD shows. On import, dimensions are rebuilt from their definition points (without associativity) and reported as degraded.
- R2000 has no true colour, although ACadSharp writes group 420 anyway: the exporter writes the nearest index colour for R2000 and reports it; R2018 keeps true colour. RGB colours equal to a palette entry are written as that index in both versions.
- Import is model space only. Paper-space objects, splines, 3D objects, images, proxies, xrefs, attributes, non-uniform scale and ordinate dimensions are skipped and listed with handles. A (0,0,−1) extrusion is mirrored into the plan exactly; other extrusions are skipped. Units are never rescaled: unitless or unknown units give a unitless drawing, and the user may choose units in the report dialog, which only reinterprets the numbers.
- ACadSharp parsing cannot be interrupted: the file size (100 MB) and entity count (500,000) are checked, parsing runs on a worker, and cancellation takes effect before parsing and during conversion. Out-of-process parsing remains an option if hostile files become a concern.
- Export prepares the file in memory, reads it back to check it, shows the report, and only then replaces the target atomically. Replacing the DXF a drawing was imported from needs a second confirmation.

## D-029 - Autosave and recovery (2026-12-17)
- `RecoveryStore` (IO.Native) gives each running instance a session folder under %LOCALAPPDATA%\AxisCAD\Recovery, marked by a lock file held open with delete-on-close. Folders whose lock is free belong to sessions that ended abruptly and are the only ones offered, so a second running instance never recovers another's live drawings.
- Dirty drawings are written there as native files every 5 minutes by default (AUTOSAVE command; `--autosave-minutes`/`--autosave-seconds`), serialised from the immutable state on a worker. Three older copies rotate; if the newest copy is corrupt, recovery falls back to the next one.
- Copies are removed when the drawing is saved, becomes clean again, or is closed; a clean exit removes the session folder. The user's own files are never written by autosave or recovery.
- Startup recovery is explicit: a dialog lists the copies with Recover, Discard (confirmed) or Decide later. A recovered drawing opens as a new unsaved tab named "<name> (recovered)" with a new document id, so Save asks for a file name and the original file is untouched.
- `--recovery-dir` exists so scripted tests use a private folder and never touch the user's own recovery copies.
- `CadDocument.MarkModified()` was added so a recovered drawing counts as unsaved without inventing an undo step.
## D-030 - Layouts, plot plans and our own vector PDF writer (2026-12-17)
- **Spaces:** `DrawingState.DrawOrder` stays model space; each `Layout` (id, name, `PageSetup`, `PaperOrder`) owns its paper-space entities, which live in the shared entity table. `ActiveLayoutId` (persisted, optional) decides where `Transaction.Add` appends and what `OrderedEntities`, `Extents`, `SpatialIndex.For` and `ActiveUnits` (millimetres on paper) return, so every existing command works in paper space unchanged. Switching space (`CadDocument.SetActiveLayout`) is a view choice: no undo entry, not dirty; undo/redo restore the space of their state.
- **Viewports** are paper entities (`ViewportEntity`: centre, size, model view centre, scale = paper mm per drawing unit, lock). They are refused in model space and in blocks; they can be moved or uniformly scaled, never rotated or mirrored (refused with a message). Paper dimensions must measure millimetres. Changing drawing units rescales model space and viewport view/scale, never paper geometry.
- **Native format v4:** `entities` remains model space; a `layouts` array carries each page setup and its entities (new type `viewport`). v1-v3 files load with no layouts. DXF export writes model space only and lists every paper object as skipped with a warning (layouts in DXF are deferred).
- **Plot plans:** `PlotPlanner` builds an immutable `PlotPlan` (page size, printable area, ordered model views with clip and paper entities, warnings, scale text, profile). Preview, PDF and printer output all draw that same plan through `PlotRenderer` and an `IPlotTarget`. An exact scale is never shrunk: content beyond the printable area is cut off with a warning; Fit reports the denominator it used; unitless drawings cannot use an exact ratio. Extents plots clip only to the printable area (clipping to the extents would cut line widths); window/display plots clip to the window.
- **PDF:** a small original PDF 1.4 writer (`PdfPlotWriter`) instead of a library: one page per plan, page size in points (mm × 72/25.4), content in millimetres under one 12-decimal `cm` matrix, Flate streams, round caps/joins, `re W n` clips, even-odd fills, arcs/ellipses as ≤45° cubic Béziers, text as stroke-font paths; no fonts, images, dates or random ids (deterministic bytes). Saved through `AtomicFileWriter` after the save dialog's overwrite confirmation; generation runs on a worker and can be cancelled before anything is written.
- **Verification:** PdfPig 0.1.16 (Apache-2.0, test-only) reads our PDFs back independently in AxisCAD.Plotting.Tests.
- **Profiles:** AxisCAD's own JSON (`AxisCAD.PlotProfile` v1, `%APPDATA%\AxisCAD\PlotProfiles\<name>.axplot.json`): colour mode (Color/Grayscale/Monochrome), print layer lineweights or one default weight, pen rows by source colour (#RRGGBB or `foreground`). Pen table first, then colour mode; weight 0 is a hairline. Built-ins cannot be changed. No CTB/STB import or export is offered.

## D-031 - Printer output through the WPF XPS path (2026-12-17)
- `WpfPlotTarget` (Desktop) draws the same `PlotPlan` into `FixedPage`s of the physical page size (1/96 inch units, Y flipped once) as frozen vector geometry; nothing is rasterised. WPF has no device hairline, so weight 0 prints at 0.1 mm (documented in the code).
- The print ticket asks for the plan's paper (named ISO A0-A4/Letter/Legal media or a custom size, portrait media + orientation), 100 % scaling and one copy. The system print dialog lets the user change printer or options; afterwards the queue's capabilities are checked (paper size, orientation, scaling, imageable area versus margins) and any mismatch is shown with an explicit "print anyway?" question: AxisCAD never scales to fit silently.
- Submission uses `XpsDocumentWriter.WriteAsync` (Stop cancels). Success is reported as "sent to the print queue", never as printed.
- Tests: AxisCAD.Desktop.Tests (new, Windows-only) writes the document to an XPS file and measures the FixedPage size, path coordinates, stroke widths and clips. The UI scenario prints a 1:48 layout to the "Microsoft Print to PDF" queue and `DriverOutputTests` measures the driver's PDF (page 420 × 297 mm, 12 ft = 76.2 mm). On Windows 11 the system print dialog and the driver's save prompt run in other processes; the scenario operates them only through UI Automation and messages to the two specific controls, never keystrokes.
- **Not done:** no physical printer was measured with a ruler. That needs the user and real hardware (DXF_AND_PRINTING.md requires it before claiming physical print accuracy).
- **[Discrepancy]** ARCHITECTURE.md allowed Plotting to depend on Rendering for shared vector traversal. The traversal (`PlotRenderer`) lives in Plotting instead, and `AxisCAD.Rendering` references `AxisCAD.Plotting` for the preview target (`SkiaPlotTarget`). The graph stays acyclic, and Plotting (and the PDF writer) has no SkiaSharp dependency. ARCHITECTURE.md was updated.
## D-032 - Linetypes, construction lines and saved preferences (2026-12-17)
- **Linetype patterns are defined in millimetres** (`Linetypes.BuiltIn`: Continuous, Dashed, Hidden, Center, Phantom, DashDot, Dot; original values, not copied from any product). A layer stores the pattern by name; unknown names are refused by LAYER and kept-but-reported by DXF import.
- **Scaling:** model space uses `LTSCALE / mm-per-drawing-unit` model units per pattern mm (unitless counts as mm), so in a metric drawing LTSCALE is the plot scale denominator for dashes drawn at true size, and in a foot drawing a 1/4"=1'-0" plan wants LTSCALE 48. Paper space uses LTSCALE in mm. Viewports size the pattern on paper (LTSCALE / viewport scale), so dashes look the same in every viewport. **[Discrepancy]** PROJECT_REQUIREMENTS LAY-02 says "dash pattern in model units"; patterns resolve to model units through this formula rather than being stored in them, so one built-in table works for metric and imperial drawings.
- **Fallbacks:** a pattern that would be shorter than 4 DIP on screen or 0.5 mm on paper, or would need more than 20 000 (screen) / 200 000 (plot) pieces for one chain, is drawn continuous: a solid line is honest, a grey smear or a frozen UI is not. The phase continues around polyline corners and through connected parts of composite objects; dimensions are always continuous.
- **DXF:** export writes LTYPE definitions in drawing units and $LTSCALE; import maps built-in names case-insensitively and reads $LTSCALE (outside (0, 10⁶] → 1 with a warning).
- **Construction lines (XLINE/RAY)** are `ConstructionLineEntity` (base point, unit direction, ray flag). They are unbounded: no extents, not in the R-tree (tested per query instead), never in ZOOM E. `Curves()` offers a ±10⁹ segment for generic code; the screen renderer and the plotter clip it to the view or plot area in double precision before any float or paper conversion. Native schema 5 stores them (`xline`/`ray`) and the linetype scale; schemas 1-4 still load.
- **Preferences:** theme, drafting toggles, snap modes, polar increment, autosave interval and up to 10 recent drawings in %APPDATA%\AxisCAD\Preferences.json (own format "AxisCAD.Preferences" v1, atomic write). A damaged or missing file gives defaults and a status message; a newer file is used read-only and never overwritten. `--preferences=PATH` and `--no-preferences` exist for tests; the UI scenario uses a private file.

## D-033 - Release 1 scope at Milestone 6 (2026-12-17)
- The user approved "core gaps now": PAN, recent files, linetype dashes, PEDIT, MATCHPROP, draw order, XLINE/RAY, SELECTALL/QSELECT, tangent snap, polyline vertex grips and saved preferences are implemented in M6.
- **Deferred with the user's approval** (not in Release 1, not shown in the UI): SPLINE, BEDIT, object-snap tracking, one-shot snap overrides, insertion and geometric-centre snaps (added after all on the user's request, D-043), layer filter/search, configurable command aliases.
- **Also deferred with the user's approval (2026-12-18):**
  - Per-object linetype and lineweight overrides, and ByBlock linetype and lineweight (LAY-02). Everything is ByLayer; DXF import reports any overrides it drops.
  - Right-to-left text and Dhivehi (ANN-01). The built-in stroke font draws other characters as a substitute box, and commands report how many were substituted (D-022).
- Installer: Inno Setup, per-user (no admin), unsigned, plus a zip of the self-contained build. Licence: "All rights reserved; licence not yet chosen", so no licence page in the installer.
## D-034 - Packaging, versioning and reproducibility (2026-12-17)
- **Version 1.0.0-rc.1** (Directory.Build.props). It stays a release candidate until every M6 gate is met. The log records the version at start-up.
- **Packages** (`scripts/package.ps1`):
  - A clean, self-contained win-x64 publish, made after a locked restore.
  - A per-user Inno Setup 6 installer (`installer/AxisCAD.iss`) and a zip of the same files.
  - A SHA256SUMS.txt for both.
  - Everything is **unsigned**; no certificate is available.
  - Later (2026-12-20): the script refuses to run with uncommitted changes, modified or untracked files alike (`git status --porcelain`). The product version names the current commit (1.0.0-rc.2+commit), and a 2026-12-19 build from uncommitted code carried a stamp naming a commit without that code. `-AllowUncommitted` builds anyway with a warning, for trials only; such packages must not be released.
  - The publish adds the notices, licence texts (`licenses/`), changelog, user guide and the two original sample drawings.
- **Installer behaviour:**
  - Installs to %LOCALAPPDATA%\Programs\AxisCAD and needs no admin rights.
  - Optional `.axcad` association, registered under HKCU.
  - Start menu shortcut, and an optional desktop shortcut.
  - An interactive uninstall asks separately, defaulting to No, before removing %APPDATA%\AxisCAD (preferences, plot profiles) or %LOCALAPPDATA%\AxisCAD (recovery copies, logs). A silent uninstall keeps both. Drawings are never touched.
- **Lock files:** `RuntimeIdentifiers=win-x64` is declared for all projects. Without it, `dotnet publish -r win-x64` rewrote the lock files and the next `--locked-mode` restore failed with NU1004. After regenerating, resolved package versions were compared before and after: they are unchanged.
- **Reproducibility, measured by packaging twice:**
  - Assemblies (Deterministic, ContinuousIntegrationBuild) and the zip (fixed entry order and timestamps) are bit-for-bit identical.
  - The installer .exe is **not**: Inno Setup embeds build-time data. Its payload comes from the identical publish folder, and the files it installs get a fixed timestamp (TouchDate/TouchTime).
- **Notices:** licence texts were taken from the package cache, or downloaded from the upstream repositories at the version tag. Exceptions:
  - The CsWinRT licence comes from the master branch.
  - The redistribution terms of Microsoft.Windows.SDK.NET.dll were unresolved at the time; settled by D-036.

## D-035 - Accessibility palette, small screens and contrast themes (2026-12-17)
- **Palette change against REFERENCE_GUIDE.** The guide lists dark error #F16A75, and also requires adequate text contrast. #F16A75 measures 4.49:1 on raised panels, just under WCAG's 4.5:1. The contrast requirement wins: error is now #F2707B, visually the same red. In the light palette, accent (#0A7068) and selection (#1B61C3) were darkened for the same reason. `ThemeContrastTests` keeps every text colour at ≥ 4.5:1 on every background in both themes.
- **Input boundaries.** Fields, drop-downs, dialog buttons and the command line get their own InputBorder colour at ≥ 3:1 (WCAG 1.4.11). Panel dividers keep the quiet border colour, so the chrome does not get heavier.
- **Small screens.** Windows are capped to the work area instead of keeping fixed designed sizes. The main window's minimum is 800×420 DIP, which fits 1280×720 at 150 %. Below that the drawing tabs take a second row rather than being cut off, and the command history shrinks to two lines. The alternative, a separate compact layout, was not needed at the sizes checked.
- **Windows contrast themes** (Settings > Accessibility > Contrast themes) are not followed in Release 1. Doing it properly means mapping the system colours onto the canvas renderer as well as the WPF chrome, and testing it with the four Windows themes. Both AxisCAD palettes meet the contrast ratios above. This is a known limitation in the user guide and changelog, not a hidden gap.

## D-067 - DIMBREAK: fixed break points on dimensions (2026-12-20)
- **Model:** a dimension may carry `DimBreaks`, a list of points. When the dimension is drawn, each straight extension or dimension line passing through a point gets a gap one arrow size wide (the text height if arrows are size 0), centred on it. Text strokes are never cut. The points move with the dimension (Transform), are checked (finite, at most 1,000) and saved in schema 14. DXF export writes the dimension's drawn geometry, so the gaps reach DXF too.
- **Why fixed points:** a dimension's geometry is built from the dimension alone, without the rest of the drawing, so breaks cannot follow other objects on their own. A point that is no longer on a line (after the dimension or the crossing object moves) is ignored until DIMBREAK is run again. Remove clears them.
- **Command:** Auto (the default) breaks where visible objects in the active space cross the lines, not at a line's ends; text and other dimensions do not cause breaks. Arcs of angular and arc-length dimensions are not broken. One undo step.

## D-066 - Object groups (2026-12-20)
- **Model:** `DrawingState.Groups`: named groups (unique ignoring case, as layer names) listing existing objects. An object may be in several groups. Every commit prunes erased members and drops empty groups (`Grouping.Prune` in `Transaction.Commit`), so ERASE, CUTCLIP, BLOCK and the rest need no group code and undo restores groups with their objects.
- **Picking:** a pick or window in the drawing adds the other selectable members of the picked objects' groups that are in the active space. This is a desktop rule (`MainWindow.WithGroups`); the screen-reader object list still picks single objects. OPTIONS and Ctrl+Shift+A turn it off; the setting is a preference.
- **Not done:** copies of grouped objects are not grouped; the clipboard, WBLOCK and DXF do not carry groups. No GROUPEDIT or group list window; UNGROUP and GROUP again cover changes.
- **Format:** schema 14 adds `groups` (id, name, member ids). Only a drawing with groups (or dimension breaks, D-067) is written as 14, so other drawings still open in earlier releases.

## D-065 - AUDIT and RECOVER share one repair (2026-12-20)
- **Repair:** `DrawingRepair.Repair` makes the smallest change that lets a drawing validate, and describes each one. It removes repeated layers and renames repeated layer names; adds layer 0 and the Standard styles when missing; points a missing current layer or style at layer 0 or Standard; thaws a frozen current layer; rebuilds draw and paper orders from the entity table (unlisted objects go to model space, viewports without a layout are removed); moves objects on missing layers to layer 0; removes objects that are still invalid and constraints on missing objects; prunes groups. Damage inside block definitions is reported, not repaired.
- **RECOVER:** reads the file with the normal reader in a lenient mode: a damaged layer, style, layout, object or setting is skipped (or given its default) and listed, and the repair runs on what was read. Files that are not valid JSON, not AxisCAD drawings, or newer than this release are still refused, because guessing there could turn the wrong data into a drawing. The result opens in a new unsaved tab after a report, so the damaged file is never overwritten by accident.
- **AUDIT:** an open drawing is valid by construction (every commit validates), so AUDIT normally reports no errors. It runs the same repair to confirm, applies any fixes as one undo step if accepted, and reports objects more than 10^8 units from the origin.

## D-064 - Everyday tools (2026-12-20)
- **Request:** the user asked "WHAT ELSE ARE MISSING" and then chose the whole list of everyday commands plus three ease-of-use changes (D-062).
- **Added:** OOPS, SELECTSIMILAR, SCALETEXT, TXT2MTXT, LAYISO/LAYUNISO, LAYOFF, LAYFRZ, LAYON, LAYTHW, LAYMRG, DIVIDE, MEASURE, ALIGN, PURGE, OVERKILL and WBLOCK, each one undo step, or none where the drawing does not change (SELECTSIMILAR, WBLOCK).
- **Choices:** OOPS keeps only the last ERASE per drawing, in memory. LAYUNISO restores only the layers the last LAYISO turned off. LAYMRG never deletes layer 0 and also moves objects inside blocks. PURGE counts what only unused blocks use as unused, and keeps layer 0, Standard, the current layer and the current styles. OVERKILL removes exact duplicates (reversed lines included) and merges overlapping collinear lines with the same properties; lines that only touch end to end are kept, because joining them would change what the user drew. DIVIDE and MEASURE are limited to 32,767 markers. WBLOCK writes through `IDrawingFileWriter` (a Save dialog in the app) and refuses to overwrite a drawing open in a tab.

## D-063 - Clipboard (2026-12-20)
- **Format:** the Windows clipboard holds an AxisCAD-only format, "AxisCAD.Objects.1": one header line with the base point (invariant culture), then the objects as a small .axcad drawing with only the layers, styles and blocks they use. Pasting reads it with the same checks as opening a file. No text or picture formats are offered, so other programs see nothing to paste.
- **Paste:** reuses the block-insert merge (`IncomingBlock`): layers, styles and blocks are matched by name and the drawing's own win; units are converted. Constraints and links to objects that were not copied are dropped. Viewports are not copied.
- **Keys:** Ctrl+C, Ctrl+X and Ctrl+V act on objects only when the command line is empty and the drawing has focus, so the keys still edit typed text.

## D-062 - Ease of use: Esc keeps segments, zoom to new objects, new-drawing setup (2026-12-20)
- **Esc in LINE and PLINE:** ARCHITECTURE.md left Esc after a segment to be defined. It now keeps the segments drawn so far as one undo step, as most people expect after drawing, with a message saying so; with only a start point nothing is made. Starting another command does the same. Before, the whole chain was discarded.
- **Zoom to new objects:** the user drew a 3600 mm line and could not see it. After a commit that adds objects not wholly visible above the command line, the view zooms out to include them, pushing the old view so ZOOM P returns. The commit event now lists the objects added (`DocumentChangedEventArgs.Added`). A preference; OPTIONS turns it off.
- **New-drawing setup:** NEW asks for units, print scale, paper and orientation (`DrawingSetup`). A scale other than 1:1 sets the annotation scale and makes the Standard styles annotative, so text and dimensions come out the right size on paper. The drawing opens zoomed to the sheet's area at that scale, which is also where Zoom Extents of an empty drawing goes. No border or title block is drawn; that would need a design of its own.

## D-061 - Settings dialogs; command-line versions as -NAME (2026-12-20)
- **Request:** the user found the app "not very customer friendly" and asked for commands that open pop-up windows to set styles and settings, referring to CADCraft. They chose all four groups: dimension styles; text and leader styles; units and drafting settings; and a new options window.
- **Reference, not copy:** CADCraft (whose interface follows another vendor's product) was used only to see which settings people expect to find in such windows. The layout, wording, icons and grouping are AxisCAD's own; no screens, text or artwork were copied (CLAUDE.md).
- **Commands:** DIMSTYLE (D, DST), STYLE (ST), MLEADERSTYLE (MLS), UNITS (UN), DSETTINGS (DS, plus OSNAP and OS) and OPTIONS (OP) open modal windows. The command-line versions keep working under -NAME: -DIMSTYLE (-D, -DST), -STYLE (-ST), -MLEADERSTYLE (-MLS), -UNITS (-UN), -OSNAP (-OS). This is the usual CAD convention, so scripts and typed sequences need only the minus added. The command registry now accepts one leading minus in names and aliases. The ribbon's style buttons became one-shot commands instead of tools; a View › Settings group (Units, Drafting settings, Options) was added with original icons.
- **One window type:** a style window lists the styles on the left (New copies the selected one, Set current) and shows the selected style's settings on the right. The units, drafting and options windows are the same window without the list, editing one settings record. Each setting is a `StyleField` (label, kind, how its text reads back, help text, optional column heading), defined in AxisCAD.Commands (`StyleDialogFields`, `SettingsForms`) so the parsing and validation are unit-tested without WPF.
- **Nothing changes until OK; one undo step:** edits go into a working copy (`StyleTableDraft`). On OK `StyleTableEdits.Commit*` checks the whole table first: every style valid, no duplicate ids, nothing removed, Standard keeps its name, names unique ignoring case, current style in the table. It then applies all changes in one transaction, restyling objects that use a changed style. An unchanged table adds no undo step. The units window applies units and precision in one transaction; `UnitChange.Apply(Transaction, ...)` was split out for this. A rejected value is explained under the settings (announced to screen readers) and the window stays open. Cancel or Esc changes nothing.
- **What is undoable:** styles, units, precision and snap spacing are drawing data, so they are transactions. The drafting aids and options are user preferences (Preferences.json), as before, so they take effect at once and are not in the undo history.
- **Lengths shown unrounded:** style fields show lengths with up to six decimals, or fractions down to 1/256 inch in feet and inch drawings, whatever the display precision. A 0.625 offset therefore no longer reads 0.62. An unchanged field is never re-applied, so opening and closing a window never rounds a value.
- **Not done:** styles cannot be deleted in the windows; deletion was not part of the command-line versions either. There is no live preview of the drawing behind the window, only the sample line. This supersedes D-060's "no options dialog".

## D-060 - Crosshair size and colour; the X/Y axis icon (2026-12-20)
- **Request:** "add crosshair size and colour settings", then "Show y and x axis" with a screenshot of an L-shaped axis marker labelled X and Y at the origin.
- **Crosshair size:** a whole percentage from 1 to 100. Each arm is that share of the drawing area's larger side, so the size looks the same on any window. 100 keeps the old edge-to-edge lines and is the default. In isometric drafting the tilted arms use the same length. Set with CURSORSIZE.
- **Crosshair colour:** an explicit RGB colour or the theme's colour (the default). The canvas theme is copied with that crosshair colour for each frame, so the pick box and crosshair stay one colour. The colour does not change with the theme: a user who picks a colour keeps it in both themes. Set with CURSORCOLOR, which accepts #RRGGBB or R,G,B, the same forms as the properties panel.
- **Axis icon:** an original, simple marker: two 40-DIP arms in the theme's foreground colour, stroke-font X and Y labels and an 8-DIP square at the corner. The foreground colour is used because at the origin the arms lie on the red and green axis lines, and in those colours they would not show. The icon sits on the origin when the whole icon fits in the view, otherwise in the lower-left corner, so it always shows the directions and marks 0,0 when it can. It is drawn only in model space, on top of the drawing. It is on by default, because it was asked for; AXISICON turns it off.
- **Storage:** all three are display preferences (Preferences.json: crosshairSizePercent, crosshairColor, showAxisIcon), not drawing data, so they never enter a drawing file or the undo history. Bad or missing values fall back to the defaults individually, and older preference files load unchanged.
- **Not done:** no toolbar buttons or options dialog for these; they are set by command.

## D-059 - Setup and uninstall refuse while AxisCAD runs (2026-12-20)
- **Found:** an install test's cleanup ran the uninstaller while the test's AxisCAD was still open. The silent uninstall exited without an error and removed the Apps entry, shortcut and association, but left all 78 program files, which Windows had locked. A user who uninstalled with AxisCAD open would be left with a broken folder and no way to remove it from Apps.
- **Choice:** AxisCAD holds a named mutex, `AxisCAD.Running`, from startup to exit (src/AxisCAD.Desktop/RunningMarker.cs). The installer's `AppMutex` names it, so Inno Setup's setup and uninstaller both check it at startup. Interactively they show Inno Setup's message: AxisCAD is running, close it, then OK or Cancel. Silently with /SUPPRESSMSGBOXES they exit with code 1 and change nothing (checked 2026-12-20). The mutex is per session (no `Global\` name): the install is per user, so another user's running copy is never this installation.
- **Rejected:** Inno Setup's `CloseApplications` (Restart Manager) alone. It closes or asks about programs holding files that setup replaces, but it would close AxisCAD with possibly unsaved drawings, and its behaviour in the uninstaller is less direct than a refusal.
- **Test:** RunningMarkerTests checks that the marker exists while created, and that installer/AxisCAD.iss names the same mutex (names are case-sensitive).

## D-058 - Open source under MIT; code signing through SignPath Foundation; GitHub Actions (2026-12-20)
- **Request:** the user chose the MIT License ("yes, use MIT and prepare the GitHub release") after reading SignPath Foundation's free code signing offer for open source projects (signpath.org/apply; conditions read at signpath.org/terms on 2026-12-20).
- **Licence:** MIT, "Copyright (c) 2026 AxisCAD contributors": the holder name the project's metadata already used, which keeps personal details out of the licence. Supersedes "all rights reserved; licence not yet chosen" (D-033, D-034). LICENSE and PRIVACY.md ship next to AxisCAD.exe (scripts/publish.ps1). There is no licence page in the installer: MIT asks nothing of the person installing.
- **SignPath conditions and how AxisCAD meets them:**
  - OSI-approved licence for all components, no commercial dual licensing: AxisCAD is MIT. Everything shipped is MIT, Apache-2.0 or BSD-style (THIRD_PARTY_NOTICES.md); the Windows SDK projection is not shipped (D-036). **Open point:** the setup.exe and uninstaller are generated by Inno Setup, whose own licence is permissive but not OSI-approved. The terms do not say how installer tools are treated; ask SignPath when applying. The zip contains nothing from Inno Setup.
  - Builds verifiable from source: signing will only take files built by GitHub Actions from the public repository (`.github/workflows/release.yml`), never local builds.
  - Code signing policy on the home page, with team roles and a privacy statement: README.md, CODE_SIGNING_POLICY.md and PRIVACY.md. The policy says signing has been *applied for*; the required "Free code signing provided by SignPath.io, certificate by SignPath Foundation" sentence is switched in only once signing is in place.
  - Manual approval of each release, and multi-factor authentication for GitHub and SignPath: the maintainer's tasks.
  - The certificate is issued to SignPath Foundation, which then appears as the publisher, not the maintainer.
  - The project must already be released in the form that is signed, so the first public release (rc.2) goes out unsigned.
- **CI:** the existing `.github/workflows/ci.yml` (Windows build, test and publish; core libraries tested on Linux; .NET telemetry turned off) is kept, with its actions moved to the current majors. The new `release.yml` runs on `windows-2025` (the image lists .NET SDK 10.0.405, the global.json pin, and Inno Setup 6.7.1; read 2026-12-20). It runs on a `v*` tag. It checks the tag against `<Version>`, tests, runs `scripts/package.ps1 -SkipSmoke`, uploads the files and creates a **draft** GitHub release, marked as a pre-release when the tag has a suffix such as `-rc.2`. Actions are pinned to their current majors: checkout v7, setup-dotnet v6 and upload-artifact v7. The published-app smoke test, the UI scenario, the accessibility audit and the scaling checks need an interactive desktop and stay local.
- **Not done:** no repository was created and nothing was pushed (publishing is the user's step). The workflows have not run. The SignPath signing step is not written yet: it needs the organisation and project details SignPath gives on approval.
- **Before publishing** (the user's decision): every commit's author address is the user's personal email, and docs/PROGRESS.md mentions the user's country. Publishing the existing history would make both public.

## D-057 - The drawing for screen readers (2026-12-19)
- **Problem:** problem 3 of the screen-reader walk. The canvas was one empty pane, so a screen-reader user could not learn what was drawn without running LIST.
- **Decision:** the canvas's UI Automation peer exposes the drawing.
  - **Help text:** a summary such as "Model space. 10 objects, 10 in view. Nothing selected." The name stays "Drawing canvas".
  - **Items:** one child per object in view, in draw order: objects on displayed layers whose extents meet the visible area. Each item is a ListItem (localized type "drawing object"). Its name is a description; its bounding rectangle is the object's extent clipped to the canvas, and it is offscreen when that is empty.
  - **Selection:** the canvas implements the Selection pattern and each item SelectionItem. Select, AddToSelection and RemoveFromSelection change the selection as a click would.
- **Descriptions** come from `ObjectDescriptions` (Commands) and reuse the properties-panel rows and formatting. A description is the type, the layer, and up to 8 values, leaving out "ByLayer" values: "Line, layer Walls. Start 0,0. End 100,0. Length 100. Angle 0°." A selection is read as one description, or as counts by type ("3 selected: Circle 2, Line 1.").
- **Only what is in view, at most 300 items.** This matches what a sighted user sees, so zooming and panning work the same way for everyone. It also keeps UI Automation fast on large drawings. The summary says when more objects are in view than are listed.
  - Items are rebuilt 400 ms after the drawing, view or selection last changed, not on every frame.
  - Each object keeps the same item while it stays listed.
- **Announcements:** a new selection is read out (D-055). An emptied selection is read out only when the user clears it with Esc ("Selection cleared."), so finishing a command is not followed by "nothing selected".
- **Limits:**
  - Selecting through UI Automation works only when no command is running, and not for objects on locked, hidden or frozen layers. In those cases the reason is announced and the client gets an error.
  - Items cannot be focused with the keyboard alone; they are reached with the screen reader's own navigation. There is no reading order other than draw order, and no description of where objects are relative to each other.
  - Not measured on the 100,000-object drawing.
  - Not listened to with Narrator by ear.
- **Later (second walk):**
  - Item rectangles get 3 DIPs added on every side. UI Automation reports a zero-height or zero-width rectangle (a horizontal or vertical line) as no rectangle at all.
  - The announcement queue drops a bare "N objects selected." when the same batch already describes the selection.
- **Dialogs (third walk):** dialog error and status lines use `LiveText.Mode`, an attached property: Assertive for errors, Polite for status. A dialog's own TextBlock is used rather than the main window's live region, so the announcement comes from the window the user is in.
  - The text is read once it has been unchanged for 500 ms, and only if it differs from what was last read. The plot dialog clears and re-sets its error on every keystroke, so a plain read-on-change would repeat it.
  - `LiveText.Announce` forces a read when OK is pressed again with the same error.
  - The plot dialog's warnings line is not live: it changes with every setting, and the warnings are also given on plotting.
  - `TextInputDialog` gives its hint as the help text of the list and of the editable box inside it (which is what gets focus).

## D-056 - Keyboard areas: F6 and one Tab stop per row of buttons (2026-12-19)
- **Problem:** problem 2 of the screen-reader walk. The Tab order already followed the screen from top to bottom, but every button was its own Tab stop: 91 per cycle, about 40 to reach the toolbar, and no way to jump between areas.
- **Rows of buttons are one Tab stop.** These are quick access, the toolbar tabs, each toolbar group, the status-bar toggles, the layer buttons, and the drawing and layout tabs. The arrow keys move along a row in reading order (Right/Down next, Left/Up previous, Home/End the ends), wrapping round. This is the usual Windows toolbar pattern.
  - This is `ArrowNavigation.IsGroup`, an attached property: TabNavigation Once plus its own arrow handling.
  - WPF's built-in directional navigation was tried first. It moves spatially, and in the toolbar's columns of small buttons it could not reach 17 of them with Right or Down alone.
  - Toolbar groups with lists (the current layer, colour, leader style) keep a Tab stop per control, because an arrow key changes a closed list's value.
  - WPF remembers the last button used in each row, so Tab returns there. The element to enter a row at cannot be set from code (TabOnceActiveElement is internal).
- **Layer list:** only the highlighted layer's On/Frz/Lck/Plt toggles are Tab stops. The Down key moves between layers, and Tab then reaches that layer's toggles. The toggles are now ClickToggleButtons, so UI Automation's Toggle edits the layer.
- **F6 / Shift+F6** move round the window's areas. F6 also works from a property field, so it is handled before the field's own keys. Hidden areas are skipped, and the area's name is announced through the live region (D-055).
  - The order is: quick access and toolbar tabs, toolbar, drawing tabs, drawing, command line, properties, layers, model and layout tabs, status bar.
  - Focus lands on the command line's input, the highlighted layer, the open drawing or layout tab, or otherwise the area's first Tab stop.
- **Result:** one Tab cycle is 28 stops (was 91), and the toolbar is 22 Tabs from the canvas (was about 40).
  - The accessibility audit now counts a control as reachable when Tab or the arrow keys inside its group reach it. It presses only Right and Down, from button stops only, and stops as soon as focus leaves the buttons, so no list value is changed. All 98 focusable controls are reached.
- **Not done:** the separate splitters (Resize inspector, Resize properties and layers) stay Tab stops, because they are resized with the arrow keys.
- **Later (second walk):** toolbar tabs are `RibbonTabButton`s. They are radio buttons on screen, but their automation peer reports TabItem, with position and size of set, so screen readers say "tab item, 1 of 5". The accessibility audit follows tab items with the arrow keys as well.

## D-055 - Screen-reader announcements (2026-12-19)
- **Problem:** the screen-reader walk (PROGRESS, 2026-12-19) found that nothing in the app announced changes. A screen-reader user typing in the command line never heard the next prompt, the result or an error.
- **Decision:** one hidden WPF live region (`ScreenReaderAnnouncement`, a 1×1 transparent TextBlock in the status bar, never focusable and never Collapsed, because collapsed elements leave the automation tree). Its text is set and a `LiveRegionChanged` event is raised. A live region was chosen over UIA notification events (`RaiseNotificationEvent`) because it is the long-standing pattern that Narrator and NVDA both read. Only one mechanism is used, so nothing is spoken twice.
- **What is announced:** engine Info and Error messages (Echo, the user's own input, is not), the prompt when it changes, and every status-bar message. The status-bar text is watched with a property-change listener, so the dozen places that set it directly need no change. Engine messages, SetStatus and property-edit results also announce explicitly, so the same error made twice is heard twice.
- **Batching:** `AnnouncementQueue` collects everything one input produces and is flushed once at Background dispatcher priority. This avoids "result" being cut off by "next prompt". Repeats within a batch are dropped. Any error makes the batch Assertive; otherwise it is Polite.
- **Not done:** the drawing itself is not described (problem 3 of the walk; done later in D-057), and the Tab order and F6 area jumps (problem 2) are dealt with separately (D-056). Narrator has not been listened to by ear. The managed UIA client in PowerShell 5.1 cannot read LiveSetting or receive the event, so the UI scenario checks the region's text, not the event.

## D-054 - Parametric constraints (2026-12-19)
- **[Discrepancy]** PROJECT_REQUIREMENTS.md §9 lists "parametric constraints" as out of scope for the initial release. They are built at the user's later explicit instruction: the sixth group of tools from the CADCraft comparison (D-045), approved as a major architectural change with "yes". The latest explicit instruction wins.
- **Model:** `DrawingState.Constraints` holds `Constraint` records (stable `ConstraintId`, a kind, one or two `GeometryRef`s naming an object and a part of it: the whole object, start, end, centre, polyline vertex or straight segment, or a point's location). Geometric kinds: coincident, point on object, horizontal, vertical, parallel, perpendicular, collinear, tangent, concentric, equal and fix. Dimensional kinds: distance, horizontal and vertical distance, radius, diameter and angle. A dimensional constraint has a name (d1, d2, …), a value in drawing units (radians for angles) and a label position. `Sense` records which of two equivalent shapes was chosen when it was made (which side a tangent touches, which way an angle turns, the direction of a horizontal distance), so solving never flips the drawing. Lines, circles, arcs, polylines (vertices and straight segments) and points can be constrained; references must be in one space. At most 20,000 constraints.
- **Solver:** `NonlinearSolver` (Geometry) is a weighted minimum-norm Gauss–Newton method with backtracking, a central-difference Jacobian and a rank estimate. Each connected group of constrained objects is solved on its own, with up to 600 unknowns (a line has 4, a circle 3, an arc 5, a polyline 2 per vertex, a point 2); a larger group is refused with a message.
- **Every edit keeps constraints true:** `Transaction.Commit` calls `ConstraintSolving.Enforce` before associative dimensions update, so a move, grip edit, property change or PARAMETERS change and the geometry that follows are one undo step. The values the edit changed are held exactly while everything else moves as little as possible. For a new or changed constraint, the first object it names is held too, so "the first pick stays, the second moves". If that cannot be met, the held values may move after all, weighted heavily. An edit the constraints would completely undo is refused ("The constraints hold these objects where they are…") rather than silently doing nothing. Objects on locked layers never move. Constraints that cannot be met are refused with the kind furthest off; nothing changes. Erasing an object, or removing the vertex or segment a constraint refers to, drops that constraint.
- **Over-constraining:** adding a constraint whose equations the others already decide is refused (the rank of the group's equations must rise by the constraint's equation count), with a pointer to DELCONSTRAINT.
- **Commands:** GEOMCONSTRAINT (GC) and GCCOINCIDENT, GCHORIZONTAL, GCVERTICAL, GCPARALLEL, GCPERPENDICULAR, GCCOLLINEAR, GCTANGENT, GCCONCENTRIC, GCEQUAL, GCFIX. A pick finds the nearest end, centre or vertex when a point is wanted, and the line, segment, circle or arc otherwise. DIMCONSTRAINT (DCON) and DCALIGNED (Object option: a line's length), DCHORIZONTAL, DCVERTICAL, DCRADIUS, DCDIAMETER, DCANGULAR: pick, place the label, then type a value or press Enter to keep the measured one. PARAMETERS (PAR) lists the named values, sets one with `name=value` and renames one. DELCONSTRAINT removes the constraints of selected objects (All: every one). AUTOCONSTRAIN adds the coincident ends, horizontal and vertical lines and segments, and line–circle tangencies that selected objects (up to 150) already meet, skipping ones that would over-constrain. CONSTRAINTBAR (CBAR) and the Parametric tab's Show toggle show or hide the markers. After each new constraint the command line reports the degrees of freedom left in that group.
- **Display:** markers (AxisCAD's own simple glyphs in small boxes) beside each constrained part, and "name = value" labels with dashed leaders, at screen size, in a separate theme colour. They are never plotted, published or exported. The setting is a user preference, on by default. LIST and the inspector show each object's constraints.
- **Files:** `.axcad` schema 13 stores constraints; it is written only when a drawing has any, so other drawings keep their older version. An older schema that contains constraints, an unknown kind or part, a duplicate or invalid name, or a reference to a missing object or part is refused as damaged. DXF does not carry these constraints (its parametric data is an undocumented object graph). Export writes the objects where they are now and reports the loss; import brings none.
- **Not done:** expressions between parameters (d2 = d1/2), user parameters, reference (driven) dimensional constraints, constraints inside blocks and block references, ellipse and spline constraints, symmetric and smooth constraints, converting dimensions to constraints, and inferring constraints while drawing.

## D-053 - PUBLISH: several sheets into one PDF (2026-12-19)
- **Request:** the fifth group of tools from the CADCraft comparison (D-045), approved with "all" and then "yes".
- **What it does:** PUBLISH opens a dialog listing the sheets of the open drawing: model space first (only when it has something to plot), then each layout in tab order. "Add drawings…" adds the sheets of other `.axcad` or `.dxf` files, read with their external references. Sheets can be unticked, removed and reordered. Publish asks for one PDF file and writes a page for each ticked sheet.
- **Same plans as PLOT:** each page comes from `PlotPlanner`, so a published page matches a plotted one. A layout uses its own page setup and plot profile. A model sheet prints its extents, fitted, on the model page setup of the open drawing (the PLOT dialog's model settings live with the open drawing, not in the file).
- **Background and cancellation:** pages are rendered on a worker; the dialog shows progress and its Close button becomes Cancel. The file is written in one atomic replace only after every page is done, so a cancelled or failed publish leaves no partial file.
- **Pictures:** each drawing's attached images are found relative to that drawing's own folder (one image cache per folder, disposed when the dialog closes).
- **Not done:** publishing to a printer, a sheet-set file saved for later, and per-sheet page setup overrides in the dialog.

## D-052 - External references: attached drawings (2026-12-19)
- **[Discrepancy]** PROJECT_REQUIREMENTS.md §9 lists "full external references" as out of scope for the initial release. The user's later instruction ("all" tools from the CADCraft comparison, D-045) asked for them, and the latest explicit instruction wins. What is built is a basic form (attach, reload, bind, detach), not a full one: see Limits.
- **Model:** an attached drawing is a `BlockDefinition` with `ExternalPath` set (and `ExternalProblem` when it could not be loaded). Its references are ordinary `InsertEntity` objects, so move, copy, rotate, scale, snaps, selection and plotting need no new code. BEDIT and EXPLODE refuse external blocks; the file is the place to edit them.
- **Loading:** `ExternalReferences.Load` reads each file through the desktop (`IAttachmentHost.ReadDrawing`) and merges it with the same `IncomingBlock` path as INSERTFILE (D-041). The reference's layers, text, dimension and leader styles and nested blocks come in as dependent names `name$original` (layer 0 stays layer 0, so contents on 0 follow the reference). `|` is not allowed in AxisCAD layer names, so `$` is the separator. A file that cannot be read sets `ExternalProblem` and keeps what was loaded before; BIND refuses a reference in that state.
- **Paths:** stored relative to the drawing's folder when the file is inside it, otherwise absolute. Lookup tries the path as given, then relative to the drawing's folder, then the bare file name in that folder.
- **Nesting:** references inside an attached drawing are loaded too, up to 8 levels; a file that leads back to one being read is refused with a message rather than looping.
- **File format:** the native file stores only the path (`external`), never the contents; the contents are read again whenever the drawing is opened. DXF import turns an XRef or overlay block with a path into an external reference. DXF export writes it as an ordinary block with its current contents and reports that as a loss.
- **Commands:** XATTACH (choose a file, then INSERT's prompts), XREF (List, Reload, Bind, Detach). Reload, Bind and Detach are each one undo step. Detach refuses a reference used inside another block.
- **Limits:** files are read synchronously on the UI thread when a drawing opens and on Reload; no clipping, no overlay/attach distinction, no "unload" state; editing in place is not offered.

## D-051 - Attached pictures (2026-12-19)
- **[Discrepancy]** PROJECT_REQUIREMENTS.md §9 lists "raster underlays" as out of scope for the initial release. Built at the user's later instruction ("all", D-045), as attached pictures without clipping or adjustment.
- **Model:** `ImageEntity` stores the picture's path, its lower-left corner, the bottom and left edges as vectors U and V (so it can be rotated, scaled, mirrored and skewed by any transform), the pixel size and whether the frame is shown. The picture itself is never stored in the drawing.
- **Screen and plot:** `ImageCache` (Rendering) decodes each file once with SkiaSharp, with screen copies limited to 4096 pixels a side and plot copies to 8192; files over 256 MB are refused. A missing or unreadable picture shows as a crossed box, on screen and in plots, so a gap is never mistaken for a blank area. PDF output embeds the picture as an RGB image with a soft mask for transparency; the Windows printer path draws a bitmap.
- **Commands:** IMAGEATTACH chooses a file (PNG, JPEG, BMP, GIF, WebP, TIFF), then the lower-left corner and a width or second point; Enter places it at 96 pixels per inch. IMAGE lists pictures and whether their files are found, reloads files, detaches by file name, and turns frames on or off. Grips: the corner moves it, the opposite corner resizes it keeping its proportions.
- **DXF:** IMAGE entities are imported (path, pixel size, U and V). They cannot be exported: ACadSharp 3.8.67 refuses to write IMAGE ("Invalid entity RasterImage") and writes IMAGEDEF without the file name. A picture is therefore exported as its frame, a closed polyline, and the export report says so.
- **Not done:** clipping, brightness, contrast and fade, and embedding pictures in the drawing file.

## D-050 - Gradient fills (2026-12-19)
- **Model:** a gradient is a hatch pattern kind. It blends from the hatch's own colour to a second colour, which must be a true colour. Shapes: linear, cylinder (dark-light-dark) and radial; the angle sets the direction. It uses the same boundaries, islands and associativity as other hatches.
- **Commands:** GRADIENT starts HATCH with the gradient pattern; HATCH › Pattern › GRadient asks for the shape and the second colour (#RRGGBB or R,G,B). The inspector edits shape, angle and second colour.
- **Output:** on screen a Skia shader; in PDF a type 2 (axial) or type 3 (radial) shading, with a stitched function for cylinder; on Windows printers a WPF gradient brush. Plot profiles map both colours, so a monochrome profile prints both black.
- **DXF:** written as a solid hatch with gradient data (LINEAR, CYLINDER, SPHERICAL). Read back including the inverted forms (colours swapped); other shapes become radial and are reported. ACadSharp keeps only the index colour (group 63) of gradient colours, and writes 63 as colour 1 whatever the true colour. The importer therefore reads the true colours (group 421) from the file text itself by hatch handle (`DxfGradientColors`; ASCII DXF only).

## D-049 - Regions, BOUNDARY and internal-point hatching among crossing objects (2026-12-19)
- **Geometry:** `CurveArrangement` builds the planar arrangement of lines, arcs, circles, ellipses and their pieces: every crossing and touching end becomes a node, loose ends and bridges are pruned, and faces are traced with their islands. `FaceAt(point)` gives the smallest area around a point; `Combine` performs union, subtraction and intersection on regions by classifying the faces. More than 50,000 pieces are refused with a message rather than hanging.
- **Regions:** `RegionEntity` holds closed loops (outer boundaries and holes, by even-odd nesting). REGION makes one from each closed object or end-to-end chain and erases the sources; UNION, SUBTRACT and INTERSECT combine them, keeping the first region. Each is one undo step. EXPLODE gives back lines, arcs, circles and ellipses. Regions transform only uniformly (move, rotate, scale, mirror). The inspector shows area, perimeter and number of boundaries.
- **BOUNDARY:** picks points inside areas enclosed by any visible objects, crossing or not, and draws a closed polyline (or a region, option Object type, or automatically when an edge is part of an ellipse) around each, with or without islands.
- **HATCH internal point:** now uses the arrangement. When the area found is exactly one closed object and its islands, the hatch stays associative as before. Otherwise (crossing lines, for example) it is filled with the computed boundary and is not associative. Areas bounded by part of an ellipse are refused with a message, because a hatch boundary cannot hold an elliptical arc.
- **File format:** `.axcad` schema 12 adds regions, images, gradient fills and external references, written only when a drawing uses one; older drawings keep their version. DXF writes a region as its boundary and reports the loss: REGION holds solid-modelling data AxisCAD cannot write.

## D-048 - Object snap tracking, dynamic input, isometric drafting, transparency and the annotation scale; file format 11 (2026-12-19)
- **Request:** the fourth group of tools from the CADCraft comparison (D-045), approved with "all" and then "yes". This adds object snap tracking (F11), which D-033 had deferred from Release 1.
- **Object snap tracking (OTRACK, F11, off by default):**
  - **Picking up points:** resting the pointer on an object snap point for 250 ms picks it up (as for Extension, D-043); resting on it again drops it. At most 7 are kept, oldest first. Points that depend on the previous point or lie anywhere on a curve (Nearest, Perpendicular, Tangent, Extension, Parallel) are not picked up. Needs OSNAP on.
  - **Guides:** from each point along the tracking directions: horizontal and vertical; every polar increment when polar tracking is on; the three isometric axes in isometric drafting. Where two guides cross wins over one guide. With polar tracking on, the polar guides from the previous point also count for crossings.
  - **Precedence:** object snap, then object snap tracking, then polar tracking or ORTHO, then grid snap.
  - **Typed distance:** on one guide, a typed distance is measured from the tracked point along it. This also works for the first point of a command.
  - **Clearing:** picked-up points are cleared when the previous point changes or a point is no longer asked for, so guides always relate to the point being placed.
- **Dynamic input (DYN, F12, on by default):** a box beside the pointer shows the prompt and either what is being typed or the distance and angle from the previous (or tracked) point; with no previous point, the coordinates. It is display only: typing still goes to the command line, so both always show the same input and every keyboard path is unchanged. Tab-separated length and angle fields are not done.
- **Isometric drafting (ISODRAFT, the ISO status button, F5 for the plane):**
  - **Planes:** the axes are at 30°, 90° and 150°. Left uses 90° and 150°, top 30° and 150°, right 30° and 90°. Lengths along the axes are true lengths (an isometric drawing, not a foreshortened projection).
  - **ORTHO:** follows the plane's two axes. Grid snap uses the triangular lattice of 30° and 150° steps one snap spacing long; with ORTHO, the distance along the axis is rounded instead.
  - **Display:** the grid is drawn as lines at 30°, 90° and 150°, and the crosshair follows the plane.
  - **Isocircles:** ELLIPSE offers Isocircle (I) when isometric drafting is on: centre, then a radius or a point. The isocircle is the circle drawn on the plane, so it touches the midpoints of the isometric square around it. A point picked along an axis gives that distance as the radius.
  - **Where it is kept:** these are session preferences, like ORTHO and polar, not drawing settings.
- **Transparency:** objects have a transparency of ByLayer (default) or 0–90 %; layers have 0–90 % (default 0).
  - **Drawing:** the object's own value wins over its layer's, and a locked layer fades it further. In blocks, objects on layer 0 without their own value take the reference's, as they take its layer.
  - **Editing:** set it in the properties panel (Transparency row, also for several objects at once) or with the layer panel's Transparency button. MATCHPROP copies it.
  - **Plots:** transparency is not plotted; plots stay opaque, the usual CAD default. A "plot transparency" option is not done.
  - **DXF:** object transparency uses code 440, both ways (ByBlock comes in as ByLayer). Layer transparency is the standard `AcCmTransparency` extended data on the layer, both ways.
- **Annotation scale (ANNOSCALE, the Anno status button, the inspector with nothing selected):**
  - **What it is:** one ratio per drawing, model units per paper unit (1:50 → 50). Typed as 1:50, 1/50, 50, 2:1, or an imperial equation such as 1/4"=1'-0" in drawings with physical units.
  - **Annotative styles:** text, dimension and leader styles have an Annotative option (AN in STYLE, DIMSTYLE and MLEADERSTYLE). Their sizes are paper sizes.
  - **New objects:** in model space they are drawn at paper size × the scale: text height; dimensions and leaders get a size factor on top of their style. Paper-space (layout) objects use paper size.
  - **Changing the scale:** resizes every annotative object in model space, in one undo step "Annotation scale 1:N". Text height and wrap width, attribute definition height, table sizes, and dimension and leader size factors change by new ÷ old. What is measured or pointed at (dimension points, leader tips and landings, text and table anchors) does not move. Contents of block definitions are not rescaled.
  - **Turning a style annotative or back:** puts its model-space dimensions and leaders at the current scale, or back to 1. Existing text keeps its height until the scale next changes.
  - **One representation:** each object has one size. A viewport at another scale shows annotative objects at the drawing's annotation scale. Objects with several scale representations, one per viewport scale, are not done; set the annotation scale to the scale of the viewport being plotted.
  - **Design note:** dimensions and leaders embed an exact copy of their table style (D-023), so the annotation multiplier cannot live in that copy. It is a separate `SizeFactor` on the object.
  - **DXF:** annotative styles are written as plain styles, and objects at the size they have at the current scale. The export report says so for the styles and for each dimension with a size factor. Leaders were already written as lines and text.
- **File format:** schema 11 adds:
  - `transparency` on objects and layers;
  - `annotationScale` in the settings;
  - `annotative` on text, dimension and leader styles;
  - `sizeFactor` on dimensions and leaders.

  Each is written only when it differs from the default, and files are written in schema 11 only when the drawing uses one of them.
- **Found on the way:** the table's custom equality (D-047) listed the shared object properties by hand, so it would have missed the new transparency. It now uses the base comparison like the other objects.

## D-047 - Tables, find and replace, block attributes and the block editor; file format 10 (2026-12-19)
- **Request:** the third group of tools from the CADCraft comparison (D-045), approved with "all" and then "yes". This adds BEDIT, which D-026 and D-033 had left out of Release 1.
- **Block attributes:**
  - **Definitions:** `AttributeDefinitionEntity` has the tag (stored upper case, no spaces), the question asked on insert, the default value, the invisible flag, and the text placement of a single-line text. Outside a block it shows its tag; inside one it marks where each reference shows its own value. Tags in a block must be unique.
  - **Values:** they are stored per reference in `InsertEntity.Attributes` (by tag, with value equality). A missing value shows the default. Values for tags the block no longer defines are kept but not drawn, so redefining a block keeps values by tag.
  - **Simplification:** a value is drawn where the definition places it. Moving a single attribute of one reference is not supported, and DXF import does not keep per-reference positions.
  - **Commands:** ATTDEF; INSERT asks for each value (Enter takes the default); ATTEDIT; and editable rows in the properties panel, one per tag. EXPLODE turns attributes into plain text showing the values, dropping invisible and empty ones. This keeps what the reader sees; it differs from programs that turn attributes back into tag definitions.
  - **DXF:** ATTDEF goes in the block and ATTRIB on each reference (placed and transformed per reference), both ways. Other things are reported on import: constant attributes come in as ordinary ones, multi-line attributes as one line, spaces in tags become underscores, a second attribute with the same tag is left out, and a value whose tag has no definition is not shown. IxMilia reads the definitions and values in the export.
- **Tables:** `TableEntity` has its top-left corner, rotation, column widths, least row heights, row-major cell text, text height and style, and one horizontal alignment for all cells.
  - **Layout:** a row grows to fit its tallest cell. Text wraps at the column width less a margin of 0.6 × text height, and is centred vertically.
  - **Commands:** TABLE places the table, then takes the cells one after another; each typed cell is one undo step. TABLEDIT clicks a cell. The properties panel sets the number of rows and columns (added or removed at the end), the column widths and row heights (one value, or one per column or row, separated by semicolons), the text height, style, alignment, corner and rotation.
  - **Edits and transforms:** EXPLODE gives lines and multiline text. Mirroring keeps the table readable over the mirrored area, as text does.
  - **Not done:** merged cells, per-cell formats, formulas, and inserting rows in the middle.
  - **DXF:** export writes lines and text and reports it, because ACAD_TABLE needs table styles and cell records that cannot be checked in other programs here. Import of ACAD_TABLE is unchanged: it comes in as a block reference of its graphics (ACadSharp reads tables as inserts), so the table structure is not recovered.
- **Find and replace (FIND):**
  - **Scope:** the selection, or the active space when nothing is selected.
  - **What it searches:** text, multiline text, leader notes, dimension text overrides, attribute values and table cells. It does not search the contents of block definitions.
  - **Matching:** plain text, with Match case and Whole words toggles.
  - **Results:** Enter selects the matches. A replacement (or Remove) changes all of them in one undo step. Locked layers are left alone, and so are changes that would leave a text empty or invalid; both are counted in the message.
- **Block editor (BEDIT, BCLOSE):** the block opens in its own drawing tab: the definition's objects in block coordinates (base point at the origin), with the drawing's layers, styles and blocks. Every command works there, with its own undo.
  - **Saving:** Save (Ctrl+S) puts the objects back into the drawing as one undo step "Edit block NAME", and every reference follows, nested ones included. Closing the tab, or BCLOSE, offers to save. Closing the drawing closes its block tabs first.
  - **Merge:** layers, styles and other blocks are compared with the state the editor was opened or last saved with. Ones that were added or changed are carried over (a changed style restyles the drawing). Ones deleted in the editor are kept in the drawing.
  - **Refusals:** saving is refused, with the reason, when the block would be empty, would contain itself, was edited in other units, or no longer exists.
  - **Recovery:** block tabs are not autosaved for crash recovery; their drawing is.
  - **Timing:** the tab opens after BEDIT has finished handling its input. Opening it at once cancelled BEDIT from inside its own input handling, which caused an error; the scenario found this. As a safeguard, the command engine now also tolerates a command being cancelled during its own input.
  - **Not done:** parametric or dynamic block features (parameters, actions, visibility states).
- **File format:** schema 10 adds `attdef` and `table` entities, and an `attributes` object on inserts. Files are written in schema 10 only when the drawing uses them.

## D-046 - Splines, donuts, revision clouds, wipeouts and LENGTHEN; file format 9 (2026-12-19)
- **Request:** the second group of tools from the CADCraft comparison (D-045), approved with "all" and then "yes". This adds SPLINE, which D-033 had deferred from Release 1.
- **Spline object:** `SplineEntity` is a general B-spline: degree 1–11, control points, knots, and optional weights (rational, so imported conics stay exact).
  - The curve runs over the knot domain and is evaluated by de Boor's algorithm.
  - Display, picking, cutting edges and linetypes use a cached polyline within 1/100 000 of the spline's size. Snaps offer the true ends (and fit points as nodes); the approximation is used only for Nearest and Intersection, so no false endpoints appear along the curve.
  - Move, rotate, mirror and scale are exact, because B-splines keep their shape under these transforms.
- **Drawing splines:**
  - **Fit** (default): a C2 cubic through the points with chord-length parameters, natural ends when open and periodic when closed. It is stored in Bézier form (interior knots of multiplicity 3), so every B-spline reader gets the same curve. The fit points are kept; dragging one fits the curve again.
  - **CV:** the points are control vertices. An open spline is clamped (it passes through the first and last); a closed one is periodic, and its repeated vertices share one grip.
  - The fit differs from other programs' fitting (they use tangent estimates), so a spline through the same points can bend slightly differently there.
- **Spline edits:** grips (fit points, else control points), stretch, explode (into a polyline through the approximation) and the inspector (read-only details).
  - Not supported on splines: trim, extend, break, offset, fillet and join. The commands refuse them with their usual messages.
- **Donut** is a solid hatch with two circular loops (one loop when the inside diameter is 0). No new object type was needed: donuts save, plot and export as hatches.
- **Revision cloud** is a closed polyline of 120° arcs bulging outward, so it is edited like any polyline. Each edge is split into equal chords near the arc length; the default is a twelfth of the outline's diagonal.
  - It can be made from a rectangle, from polygon points, or from a closed polyline, circle, full ellipse or closed spline, which it replaces in the same step.
  - Freehand sketching is not offered.
- **Wipeout:** `WipeoutEntity`, a straight-sided polygon with an optional frame.
  - It draws a new `MaskPart`, filled with the canvas background on screen and paper white in plots. Draw order decides what it covers.
  - WIPEOUT Frames shows or hides the frames of all existing wipeouts in one step; new wipeouts start framed.
  - DXF import of WIPEOUT is not done: its outline is stored in image pixel coordinates, whose orientation AxisCAD cannot check against another program. Export writes the outline as a closed polyline and reports that the masking is lost.
- **LENGTHEN** works on lines, arcs and open polylines (their end segment; an arc segment keeps its radius). It has the DElta, Percent, Total and DYnamic options, and DYnamic covers lines and arcs only. A pick with no option reports the length. Each change is one undo step.
  - Not done: the Angle sub-option of DElta, and lengthening splines.
- **File format:** schema 9 adds the `spline` (degree, controlPoints, knots, optional weights and fitPoints) and `wipeout` (vertices, frame) entities. Files are written in schema 9 only when the drawing contains them.
- **DXF:** SPLINE is read from control points, knots and weights. A spline given only by fit points is fitted by AxisCAD and reported. Splines are written in control-point form, without fit points: other programs would fit them their own way.
  - Checks so far: the export reads back exactly in AxisCAD, and a second library (IxMilia) reads the splines. A spline written by IxMilia imports.
  - Not checked in another CAD program.

## D-045 - Arc length and ordinate dimensions, baseline, continue, quick dimension, aligned leaders; file format 8 (2026-12-19)
- **Request:** the user compared AxisCAD with CADCraft, a CAD program installed on their computer, and asked for "all" the tools AxisCAD lacked. This entry covers the first group of that list, the dimension tools; the later groups get their own entries. AxisCAD's versions are designed for AxisCAD. Nothing is copied from CADCraft's interface, which closely follows another vendor's product.
- **Two new dimension kinds:**
  - **Arc length** measures the arc about P3 running counterclockwise from P1 to P2. A concentric dimension arc goes through the location point, with radial extension lines. The drawing shows the value with a small arc sign above it, as in common drafting practice. Messages and the inspector show the value prefixed with ⌒, a glyph newly added to the AxisCAD Simplex font. Drawn in front of the number, that glyph looked like a stray mark. A mirror swaps the two ends, so the same arc is still measured.
  - **Ordinate** shows the X or Y distance of a feature point P1 from the datum P3. `Rotation` is 0 for X and π/2 for Y, and rotates with the drawing. The datum is the drawing origin, because AxisCAD has no user coordinate systems. The leader runs square to the measured direction and jogs in its middle third when the end is offset sideways. The value is unsigned.
  - Both kinds follow their sources: arc length follows its arc (detached if the arc is erased); ordinate follows its feature point.
- **Baseline and continue (DIMBASELINE, DIMCONTINUE):** the user picks a base dimension. AxisCAD does not record which dimension was created last, so there is no "last dimension" default.
  - Linear and aligned bases make linear dimensions in the base's direction. An aligned base therefore gives rotated linear dimensions, so the chain stays straight.
  - Angular bases go on counterclockwise from the base's start ray (baseline) or end ray (continue). Each new angle must be under 180°.
  - Ordinate bases keep the leader ends level.
  - Baseline lines stack by the style's baseline spacing, text height + 2 × text gap (3.75 mm in the Standard style). It is computed, not stored, so the file format is unchanged.
  - Each new dimension is its own undo step and becomes the base for the next.
- **QDIM** dimensions the end points, vertices and centres of the selected objects, horizontally or vertically depending on where the position lies beside them. It makes a continuous chain, a baseline stack or ordinates, in one transaction, and is capped at 500 points. Points level in the measured direction are merged.
- **MLEADERALIGN** moves the landings of the selected leaders square onto a line through the reference leader's landing, in one transaction. The arrow tips stay where they point.
- **File format:** native schema 8 adds the `arcLength` and `ordinate` dimension kinds.
  - Files are written in the oldest schema that holds the drawing: 6 without leaders, 7 with leaders, 8 with the new kinds. Drawings without the new kinds still open in older AxisCAD versions.
  - A file claiming schema 6 or 7 that contains the new kinds is rejected as damaged.
- **DXF:** both kinds are written and read as DXF dimensions: ARC_DIMENSION via ACadSharp `DimensionArc`, and an X or Y ordinate DIMENSION. A rotated ordinate is written as the nearer X or Y type and reported. Checks so far:
  - The ordinate output was read back with a second, independent DXF library (IxMilia).
  - No reader other than ACadSharp has read the arc length dimension.
  - Neither kind has been checked in another CAD program.
- **Not done:** an Undo option inside DIMBASELINE and DIMCONTINUE (Ctrl+Z afterwards removes one dimension per press), polyline arc segments for DIMARC, a user-chosen datum for ordinates, and a stored baseline spacing.

## D-044 - Leaders with notes, leader styles and file format 7 (2026-12-18)
- **Request:** the user showed a CAD "Leaders" panel (multileader, style list, add and remove leader) and approved: a leader object, MLEADER, leader styles, add/remove leader lines, grips and the usual edits, and DXF. Lining up and merging leaders were left for later. Leaders are not in PROJECT_REQUIREMENTS.md; this is an addition on request.
- **Object:** `LeaderEntity` holds one or more leader lines (arrow tip first, then bends; MLEADER makes straight ones), a landing point where they meet, the note (multiline, may be empty) and its reading direction. The landing line and note go on the side away from the first leader line, so dragging the landing past the tip flips the note. The leader style and the text style are embedded like dimension and text styles (D-023); the note's height comes from the leader style and its shape (width factor, slant) from the text style.
- **Styles:** a leader style table with a fixed-id Standard style, sized for the drawing units like the dimension Standard (2.5 mm arrow and text, 5 mm landing). Arrow kinds: closed, open, dot, none. Changing a style restyles every leader as one undo step. Insert-from-file maps leader styles by name; a units change rescales them, and an untouched Standard takes the new units' defaults.
- **Edits:** move, copy, rotate, mirror (note stays readable) and uniform scale (sizes come from the style and do not scale, like dimensions); stretch moves the points inside the window; grips on the landing (moves the note) and on each tip and bend; EXPLODE gives lines, a solid hatch for a closed or dot arrow, and the note as text; MATCHPROP copies both styles; TEXTEDIT edits the note. Leader lines and the landing are offered to object snaps.
- **File format:** native schema 7 adds `leaderStyles`, `currentLeaderStyle` and the `leader` entity. A drawing with no leaders and an unchanged Standard leader style is still written as schema 6, so it stays readable by 1.0.0-rc.1; anything else is written as 7, which rc.1 refuses with its "newer format" message. A schema 6 file that contains a leader is rejected as damaged.
- **DXF:** import converts MULTILEADER (lines, landing, MText note, sizes; block or tolerance content and custom arrowheads are reported) and classic LEADER (its note is a separate MTEXT in the file and stays separate text). Export writes each leader as lines, a solid hatch arrow and text, reported as a conversion: writing MULTILEADER needs its context data written exactly, and AxisCAD has no way to check the result in other CAD programs. MULTILEADER import is tested only on a file written by ACadSharp itself, not on files from other programs.
- **Not done:** curved (spline) leader lines (drawn straight on import), aligning and collecting leaders, block content, per-leader overrides of style values, leaders that follow the objects they point to.

## D-043 - Five more object snaps and a snap checklist menu (2026-12-18)
- **Request:** the user compared AxisCAD with a common CAD object-snap checklist and asked for the missing snaps and a checklist menu. This overrides D-033, which had deferred the insertion and geometric-centre snaps from Release 1.
- **Menu:** right-click (or Shift+F10) on the OSNAP status button opens a checklist of all 14 snaps, with "Turn all on" and "Turn all off". The menu stays open while ticking. Ticking a snap also turns OSNAP on. The icons are drawn for AxisCAD. Shift+F10 no longer flips polar tracking; plain F10 still does.
- **Insertion:** text and block reference insertion points now snap as Insertion rather than Node. Insertion is on by default. A preferences file saved before this change with Node on gets Insertion added (`DraftingSettings.ParseModes`), so those points keep snapping.
- **Geometric centre:** the area centroid of a closed polyline, arc segments included (`PolylineEntity.Centroid`). Circles and ellipses already have Centre.
- **Hover acquisition:** Extension, Parallel and Apparent intersection need to know which objects the user means. A curve is picked up after the pointer rests on it for 250 ms (`SnapMemory`). At most 6 are kept. The list is cleared when the previous point changes and when switching drawings.
- **Apparent intersection:** where two lines, arcs or circles would meet if extended (curves under the pointer, plus picked-up ones). In 2D it is the extended intersection. Ellipses are not included.
- **Extension and Parallel:** points on the continuation of a picked-up line or arc, and points on a line through the previous point parallel to a picked-up line. They are shown with a dashed guide from the line's end or the previous point. They rank below every feature point and above Nearest, so a real endpoint or intersection in the aperture always wins. Arcs extend along their circle, with no straight guide.
- **Not done:** object-snap tracking (lining up with acquired points) and one-shot overrides stay deferred (D-033).

## D-042 - Vector PDF import with PdfPig (2026-12-18)
- **Request:** the user asked for PDF import and approved adding PdfPig as a new shipped dependency.
- **Library:** PdfPig 0.1.16 (Apache-2.0), already pinned and used by the tests since D-030, so no new version was introduced. It has no further package dependencies on .NET 8 or later. It ships as 7 DLLs (UglyToad.PdfPig*). Its LICENSE (including the "External components" terms for PDFBox/FontBox-derived code, Adobe AFM metrics and Adobe CMaps) and NOTICES.txt were taken from the upstream repository at tag v0.1.16 and are installed in `licenses/`. A new `ShippedAssemblyTests` case fails if any third-party DLL next to AxisCAD.exe is not named in THIRD_PARTY_NOTICES.md.
- **Placement:** a new project, AxisCAD.IO.Pdf (net10.0, Model and Geometry only), converts one page into a millimetre drawing; the desktop places it through the INSERT machinery of D-041. Results:
  - by default the page lands as separate objects;
  - with "Keep the page as one block" it lands as one block named after the file (plus " page N" for multi-page files);
  - either way it is one undo step, and its lower-left corner goes to the picked point;
  - it is converted to the drawing's units.
- **Scale:** PDFs only know paper size. The user gives the scale the drawing was printed at (real size = size on paper × N); SCALE with a reference can correct it afterwards.
- **Conversion:**
  - **Coordinates:** points × 25.4/72 × N. PdfPig already reports points as the page is shown (/Rotate applied); this was checked by a probe and by tests at 0/90/180/270°, so AxisCAD does not rotate again. On unrotated pages the crop box origin is removed.
  - **Paths:**
    - Straight runs become lines, or closed/open polylines.
    - Bézier pieces that follow a circle (within 0.02 pt on paper or 0.1 % of the radius) become arcs. These are merged across pieces, and full turns become circles.
    - Other curves become short straight segments, reported as changed. AxisCAD has no splines (D-033).
    - Closed paths that only go there and back become lines.
    - Zero-length round- or square-capped strokes print as dots (dotted linetypes, markers) and become points (their size is not kept; reported).
    - Clipping paths are ignored.
    - Dashed strokes come in continuous (reported).
    - Line widths are not kept; lineweights belong to layers.
  - **Fills:**
    - Filled shapes become solid hatches.
    - Near-white fills are left out and reported: they are page backgrounds or masks and would hide the drawing.
    - A path holding several separate shapes that touch (arrowheads meeting at a tip) becomes one hatch per shape. Only a shape that cannot be a valid hatch comes in as its outline.
  - **Colours:** black and white become ByLayer, so ink shows on both themes. Other colours are kept as RGB.
  - **Text:** PdfPig's words on one baseline (same size and direction, small gaps) are joined into one text. The text uses the Standard style at 0.7 × the font size (the cap height) and the baseline angle. The font is not kept (reported). Invisible text, such as OCR layers, is left out (noted).
  - **Layers:** "PDF geometry", "PDF fills" and "PDF text", matched by name like any incoming block.
- **Refused with a message:**
  - not a PDF, or encrypted/password-protected;
  - unreadable;
  - over 100 MB;
  - page out of range;
  - a page with nothing to import. A page with only pictures is called a probable scan. Pictures are never imported (AxisCAD shows no images) and are counted in the report.
  - At most 100,000 objects are created (the block limit); the rest is reported as left out.
- **Not done:**
  - PDF optional-content layers (everything goes onto the three layers above);
  - turning text drawn as strokes back into text;
  - splines;
  - images;
  - rotated pages whose crop box does not start at 0,0 are placed as PdfPig reports them (noted in the report).

## D-041 - Blocks from drawing files and a built-in symbol library (2026-12-18)
- **Request:** the user asked for ways to reuse blocks beyond the current drawing, and approved both a drawing-file insert and a small library of original symbols.
- **INSERTFILE** (toolbar: Annotate › Blocks › From file) reads an `.axcad` drawing. Its model-space objects become a block named after the file, with the file's origin (0,0) as the base point; INSERT then places it. Paper-space layouts are ignored. DXF files are not accepted here; open the DXF and save it as `.axcad` first.
- **SYMBOL** (toolbar: Blocks › Symbols) offers 8 plan symbols drawn for AxisCAD in millimetres: Door 800, Door 900, Double door 1500, Window 1200, North arrow, Bed 1500 x 2000, WC and Washbasin. They are simple original outlines, not taken from any product's library.
- **Merging rules** (`IncomingBlock.Merge`):
  - The source is converted to the target's units first, keeping its physical size (a 900 mm door is 0.9 in a metre drawing). With a unitless drawing on either side, numbers are kept as they are.
  - Layers, text styles and dimension styles are matched by name, case ignored; the target's own record always wins, so importing never changes existing layers or styles. Missing ones are added as copies. Layer 0 maps to layer 0.
  - Blocks nested in the source reuse a target block of the same name, or are added.
  - Associative links inside the source are dropped, as BLOCK already does.
- **Same name already in the drawing:** a file insert redefines the block (every existing reference updates, and the command line says how many). This is how an updated symbol file is brought in. A library symbol instead reuses the existing block unchanged, so a user's own block that happens to be called "WC" is never replaced.
- **One undo step:** the definition, any added layers, styles and nested blocks, and the first reference are committed in one transaction. Cancelling before the point adds nothing.
- **Refused before the point:** an empty drawing, more than 100,000 objects, an invalid name, a drawing that contains a block with its own name, or a redefinition that would make a block contain itself.
- **Not done:** a user-managed symbol folder or palette, attributes, and DXF/DWG as a source. These can follow if wanted.

## D-040 - Unused OpenGL libraries left out (2026-12-18)
- **Finding:** a signature scan of the publish folder found 21 unsigned executables and DLLs. 11 of them came from OpenTK 4.3.0, OpenTK.GLWpfControl 4.2.3 and GLFW (OpenTK.redist.glfw).
- **Why they were there:** SkiaSharp.Views.WPF depends on them for its OpenGL control, `SKGLElement`. AxisCAD draws with the CPU control `SKElement` and never uses `SKGLElement`.
- **Evidence they are unused:**
  - A metadata scan shows that only SkiaSharp.Views.WPF.dll references them, and no AxisCAD source mentions them.
  - A running AxisCAD loads 142 modules, none of them OpenTK, GLWpfControl or glfw.
  - With the files removed, the UI scenario (140 checks) and the accessibility audit (51 checks) pass.
- **Decision:**
  - The Desktop target `ExcludeUnusedOpenGlPackages` removes every asset of the OpenTK* packages after package resolution. They are then absent from the output, the publish folder and AxisCAD.deps.json. A deps.json entry without its file would stop the app from starting.
  - THIRD_PARTY_NOTICES lists them as not shipped, and their four licence files were removed from `licenses/`.
  - `ShippedAssemblyTests` fails if the files or deps entries come back, or if anything other than SkiaSharp.Views.WPF references them.
- **Effect:** 10 files are left to sign (AxisCAD's 9 and ACadSharp), plus the installer and uninstaller.
- **If SKGLElement is ever wanted** (GPU drawing), remove the target and restore the notices and licence files.

## D-039 - Tabbed toolbar layout, original to AxisCAD (2026-12-18)
- **Request:** the user asked for the main window to look like a screenshot of a commercial CAD product. CLAUDE.md forbids reproducing proprietary interfaces, artwork or branding, so the user approved an original layout built on common CAD patterns instead. Not copied: tab names and their order, the application button and logo, icon artwork, the view cube and navigation bar, colours, and the arrangement of the reference's panels.
- **Layout:**
  - **Header:** the AxisCAD wordmark, quick-access buttons (new, open, recent, save, save as, undo, redo, plot), the toolbar tabs **Draft, Annotate, Output, View**, a hide/show toolbar button and the theme button.
  - **Toolbar:** captioned groups of icon buttons below the header. Draft holds Draw, Modify, Layers (a current-layer list) and Properties (an object colour list, plus linetype and lineweight shown as ByLayer and disabled, because Release 1 is ByLayer only; D-033).
  - **Drawing tabs** have their own row. The left tool rail is gone.
  - **The command line floats** over the bottom of the drawing. It is opaque, so its text keeps the panel contrast.
  - **A label** at the top left of the drawing shows the space, view and units.
  - **Property rows** (added at the user's request, from a screenshot of another product's panel): colour, lineweight and linetype each have an AxisCAD icon. Colours show a swatch and an R,G,B value; linetype and lineweight show a line preview. Swatches and previews in lists are a common pattern; the icons and styling are AxisCAD's own. `R,G,B` became a colour input everywhere, since the list displays colours that way.
- **Inspector hidden by default:** the drawing gets the width. PROPERTIES, the Layer panel button (Draft) and the Properties panel button (View) show it, and the choice is kept in preferences (`showInspector`, as is `ribbonCollapsed`).
- **Icons:** drawn for AxisCAD as 20×20 path data (`RibbonIcons`), stroked in the theme's text colour. No third-party artwork or icon font.
- **Narrow windows (UI-02):** when a tab's groups are wider than the window, the groups with the most small buttons drop their labels first, one group at a time, until the page fits. Large buttons keep their captions. Tooltips and accessible names keep the full label. Below that size the toolbar scrolls sideways. Only width changes are acted on: reacting to the height change caused by the scroll bar made an endless layout loop during development.
- **Short windows (UI-02):** below 540 DIP of height (for example 1280×720 at 150 %, which leaves 432 DIP), the toolbar would leave almost no drawing area, so its panels hide themselves and only the tabs stay. A tab click or the show button opens them again. This acts only when the window crosses that height, so the user's own choice stands, and it does not change the saved preference.
- **Fitting the view:** zoom extents, zoom window and the first view leave out the strip covered by the floating command line (`ViewTransform.Fit` bottom inset), so fitted geometry is never under it.
- **Same engine:** each button runs the same command as typing it, so undo, prompts and cancellation are unchanged. The layer and colour lists apply through LayerEdits and PropertyEditor as one transaction each.
- **Data, not markup:** the layout lives in `RibbonLayout`. `RibbonLayoutTests` checks that every entry names a registered command or a handled action, that every entry has an icon that parses, and that each visible caption is part of its accessible name (WCAG 2.5.3).

## D-038 - Layer lineweight and plot flag editing; lineweight display (2026-12-18)
- **Gaps found:** layers stored a lineweight and a plot flag, and plotting honoured both, but neither could be changed in AxisCAD (only DXF import set them), which falls short of LAY-01 (P0). LAY-02 (P1) also asks for a configurable display lineweight; D-018 promised an explicit option.
- **Editing:** LAYER gets Lineweight (LW) and Plot/NoPlot (P/NP); the layer panel gets a Weight button and a Plt toggle. A lineweight is millimetres from 0 to 10 with a decimal point, or Default (null: the plot profile's default weight). Each change is one undoable transaction, like the other layer edits. No file format change: every native schema already stores both (`lineWeightMm`, `plot`).
- **Display (LWT):** a status-bar toggle, off by default, saved in the user's preferences rather than the drawing: it is a viewing choice and must not mark a drawing as changed. When on, each layer's weight is drawn at its physical width (mm × 96/25.4 DIPs), independent of zoom, like a printed line seen at 100 %. Weights under one device pixel and layers without a weight stay hairlines. Displayed widths are capped at 12 DIPs so a 10 mm layer cannot cover the drawing. Viewports on layouts use the same rule. Plot output is unchanged: it still follows the plot profile.
- **Performance:** hairlines stay the default because they are Skia's fast path (D-018). The benchmark has a "lineweights on every layer" case, so the cost of LWT is measured rather than assumed (PROGRESS, M6).
- **Not done:** per-object lineweight overrides and ByBlock remain outside Release 1 (D-033).

## D-037 - Display precision is a drawing setting (2026-12-18)
- **Gap found:** DOC-02 (P0) and NFR-01 ask for configurable display precision; until now it was fixed per unit (mm 2 places, others 4, imperial 1/16").
- **Decision:** precision belongs to the drawing, like units and LTSCALE, not to the user's preferences. The same drawing then shows the same values on every machine, and a change is undoable. `DrawingState.Precision` is a `DisplayPrecision` record with optional decimal places (0–8) and an optional smallest inch fraction (a power of two, 1–256). Null means the unit's default, so existing drawings look exactly as before.
- **Scope:** the setting applies to lengths in the drawing's own units: command prompts, the status bar coordinates, the inspector, the dimension-style prompts and measurement output (DIST, LIST, AREA, ID), all through `LengthFormatter`. Paper millimetres on a layout keep their default. Dimension text keeps its own dimension-style precision. Stored values, snaps and calculations are never rounded.
- **File format:** native schema 6 writes `decimalPlaces` and `fractionDenominator` in the settings only when set. Schemas 1–5 open with the default precision; out-of-range values are refused with the rule text. DXF export does not carry the setting (it is not mapped to $LUPREC in Release 1).

## D-036 - Windows SDK projection not shipped; WinRT.Runtime.dll under MIT (2026-12-17)
- **Question:** may the release redistribute Microsoft.Windows.SDK.NET.dll and WinRT.Runtime.dll? The windows10.0.19041 target framework (D-003) makes the .NET SDK copy both from Microsoft.Windows.SDK.NET.Ref 10.0.19041.57. That package has no licence file; its nuspec points to https://aka.ms/WinSDKLicenseURL and requires licence acceptance.
- **What the terms say** (read 2026-12-17):
  - The licence is "Microsoft Software License Terms, Microsoft Windows Software Development Kit (SDK) for Windows 10" (sdk_license.rtf on download.microsoft.com). Section 2.a makes the files on the REDIST.TXT list "Distributable Code".
  - Microsoft's REDIST list (learn.microsoft.com/en-us/legal/windows-sdk/redist, "UPDATED 10/21/2024") has a Microsoft.Windows.SDK.NET.Ref entry. It says the package files "may be distributed unmodified as a NuGet package, or as part of your program in order to enable your application to call WinRT Apis". The list names lib/net8.0/Microsoft.Windows.SDK.NET.dll and WinRT.Runtime.dll.
  - So distribution is allowed, but the licence's section 2.a.ii conditions would apply. They include: "Require distributors and external end users to agree to terms that protect it at least as much as this agreement", "Display your valid copyright notice on your programs", and "Indemnify, defend, and hold harmless Microsoft from any claims ... related to the distribution or use of your programs". AxisCAD has no end-user licence yet (D-033), so the first condition could not be met as things stand.
- **Decision:** do not ship Microsoft.Windows.SDK.NET.dll.
  - A metadata scan of every shipped assembly found no reference to it; AxisCAD calls no WinRT APIs. SkiaSharp.dll does reference WinRT.Runtime, so that file stays.
  - The Desktop project target `ExcludeUnusedWindowsSdkProjection` removes the projection (and Microsoft.Windows.UI.Xaml.dll) from the build output, the publish folder and AxisCAD.deps.json.
  - `ShippedAssemblyTests` fails if the DLL comes back, or if any shipped assembly starts referencing it. In that case the DLL must be shipped again, and the end-user terms and indemnity conditions above must be dealt with first; that is the user's decision.
- **WinRT.Runtime.dll:** the shipped file (2.2.0.48161) has the same SHA-256 as lib/net8.0/WinRT.Runtime.dll in Microsoft's NuGet package Microsoft.Windows.CsWinRT 2.2.0. That package is licensed MIT (its LICENSE file, which is identical to licenses/CsWinRT-LICENSE.txt). It is therefore shipped and credited under MIT. The package's NOTICE.txt lists Mono.Cecil and System.CommandLine, which are used by the CsWinRT build tools, not by WinRT.Runtime.dll.
- **Effect:** the installer went from 71.1 MB to 67.6 MB and the zip from 102.3 MB to 96.2 MB (publish: 448 files).
- **Not a legal opinion:** this is a reading of the published terms for release planning; the user may want legal advice before a commercial release.
