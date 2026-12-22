# Development progress log

Statuses: **Done** (gate evidence recorded) · **In progress** · **Pending**. Only observed results are recorded here.

| Milestone | Status |
|---|---|
| 0 — Bootstrap | **Done** (2026-12-16) |
| 1 — Core geometry/canvas | **Done** (2026-12-17) |
| 2 — Editing and precision | **Done** (2026-12-17): gate met, ELLIPSE added, full UI scenario 44/44 |
| 3 — Professional drafting | **Done** (2026-12-17): gate met; 539 tests; UI scenario 75/75 |
| 4 — DXF and resilience | **Done** (2026-12-17): gate met; 572 tests; UI scenario 93/93; no commercial-reader check |
| 5 — Layouts and plotting | **Done** (2026-12-17): 658 tests (1 run only by the UI scenario); UI scenario 109/109; PDF and Windows driver output measured; physical printer not measured |
| 6 — Windows v1 | **In progress**: installer, clean-machine and uninstall tests, accessibility audit done; manual checks open |
| 7 — Future 3D | Pending |

---

## Milestone 0 — Bootstrap (2026-12-16)

### Environment (observed)
- Windows 11 Pro 10.0.26300, x64, display scaling 125 % (smoke test: 1280×800 DIP window = 1600×1000 px).
- Before: no .NET SDK, only .NET Core 3.1.10 runtime; no Git. Installed with approval: .NET SDK 10.0.405 (runtimes 10.0.16) and Git 2.56.1.2 (DECISIONS D-001).

### Delivered
- `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig`, `.gitignore`, `.gitattributes`, lock files for all 11 projects.
- `AxisCAD.sln` (classic .sln format) with src: Geometry, Model, Commands, IO.Native, Rendering, Desktop; tests: Geometry, Model, Commands, IO, Rendering.
- Small real foundations, each with tests: `Point2`/`Vector2`/`Angles`/`Tolerance` (Geometry), `LengthUnit`/`UnitConversion` with exact factors (Model), `CommandRegistry` with case-insensitive aliases, collision detection and completion (Commands), `AtomicFileWriter` temp-flush-replace with backup and failure safety (IO.Native), `GridSpacing` 1-2-5 series (Rendering).
- Original WPF shell sketch: dark token palette, top action row, document tab, left labelled tool rail, tool options strip, Skia canvas, resizable right inspector, model/layout strip, command line, status bar. Every not-yet-built function is **disabled with a tooltip naming its milestone**.
- `scripts/build.ps1` (restore/build/test, `-Locked`), `scripts/publish.ps1` (self-contained + smoke), `scripts/smoke.ps1` (launch + screenshot), `.github/workflows/ci.yml` (Windows build/test/publish; Linux core tests).
- docs: DECISIONS.md, TESTING.md (fixture/test strategy), fixtures/README.md, THIRD_PARTY_NOTICES.md (draft).

### Gate evidence (commands run on this machine)
| Check | Command | Result |
|---|---|---|
| Locked restore | `dotnet restore AxisCAD.sln --locked-mode` | Succeeded |
| Build | `dotnet build AxisCAD.sln -c Debug --no-restore` | Succeeded, **0 warnings, 0 errors** (warnings are errors) |
| Tests | `dotnet test AxisCAD.sln -c Debug --no-build` | **56 total, 56 passed, 0 failed, 0 skipped** |
| Native Skia | `Native_skia_assets_load_and_render_offscreen` | Passed (libSkiaSharp win-x64 loads, pixel readback correct) |
| Windows runtime (Debug) | `scripts/smoke.ps1` | PASS: window "AxisCAD", start-up ≈1.5 s, canvas 1039×759 px for 831×607 DIP (1.25 DPI ratio), Skia frames rendered |
| Self-contained publish | `dotnet publish … -r win-x64 --self-contained true -o artifacts/publish/win-x64` then smoke | PASS: published exe launches and renders (428 files, ≈279 MB) |
| Vulnerabilities | `dotnet list AxisCAD.sln package --vulnerable --include-transitive` | None reported |

### Not verified / limitations
- **CI workflow has not run**: the repository has no remote. The workflow YAML is untested until pushed.
- OpenTK.GLWpfControl licence text not yet verified (nuspec links to upstream only); Skia native third-party notices still to be collected. Both are release blockers, recorded in THIRD_PARTY_NOTICES.md.
- Only 125 % scaling observed; 100/150/200 % remain to be checked (UI-02).
- No commits made (user has not requested commits).

---

## Milestone 1 — Core geometry, model, canvas and basic commands (2026-12-17)

### Delivered
- **Geometry**: `Bounds2`, `Transform2` (translate/rotate/scale/mirror, inversion), `Arc2` (bulge construction, exact axis extrema, closest point), and `Intersections` (closest point on segment, Liang–Barsky clipping, stable segment–circle, curve-vs-box tests).
- **Model**: layers (layer 0 protected), colours (ByLayer/ByBlock/RGB), and Line/Point/Circle/Polyline-with-bulge entities with bounds, hit distance, window/crossing tests and transforms. Also: immutable `DrawingState`, `CadDocument` with atomic `Transaction`s (locked-layer protection, validation, rollback), snapshot undo/redo (D-009), dirty tracking, and exact unit conversion (D-010).
- **Commands**: a command engine state machine with prompts, options, preview, Esc cancel, Enter to repeat the last command, and direct distance entry. Input grammar: `x,y`, `@dx,dy`, `@d<a`, decimal and architectural lengths (`12'6-1/2"`), with clear rejection of invalid input. Formatters: decimal and architectural. Commands: LINE, PLINE (Close/Undo), CIRCLE (Diameter), RECTANG, POINT, ERASE, UNDO, REDO, ZOOM (window/factor/Extents/Previous), SNAP, UNITS (rescale or reinterpret). Ortho and grid snap. Selection by pick, window (left to right) and crossing (right to left), with Shift to remove.
- **Native file**: `.axcad` versioned JSON (schema 1) with an explicit schema, size/depth limits, refusal of newer schemas, atomic save and a `.bak` backup.
- **Rendering**: `ViewTransform` (zoom about the cursor, pan, fit, scale clamps), adaptive 1-2-5 grid, axes, culling, arc tessellation at 0.25 DIP chord tolerance, selection highlight, preview, rubber-band window/crossing, crosshair and pickbox, dark/light themes, DPI-correct scaling.
- **Desktop**: New/Open/Save/Save As with an unsaved-changes prompt and error dialogs. Working draw/modify/view rail, command line with history and suggestions, read-only inspector (properties formatted in drawing units), layer list, and status bar (coordinates, units, GRID/SNAP/ORTHO, zoom). Keyboard: Esc, Enter/Space, F7–F9, Ctrl+Z/Y/S/O/N, Delete. Mouse: wheel zoom, middle-button pan, and middle double-click to zoom extents. A crash handler writes a local log that contains no drawing content.

### Gate evidence (commands run on this machine)
| Check | Command | Result |
|---|---|---|
| Locked restore + build | `scripts/build.ps1 -Locked` | Succeeded, **0 warnings, 0 errors** |
| Tests | same | **242 total, 242 passed, 0 failed** |
| Start-up/render | `scripts/smoke.ps1` | PASS (screenshot inspected; title encoding defect found and fixed) |
| Interactive end-to-end | `scripts/ui-scenario.ps1` | **RESULT PASS, 22/22 checks.** UNITS FT; RECTANG `0,0` `@12',14'`; CIRCLE `6',7'` r `1'6"`; ZOOM E → 2 objects. Click-select room: inspector Width 12'-0", Height 14'-0", Vertex 3 12'-0", 14'-0". Delete → 1, Ctrl+Z → 2, Ctrl+Y → 1, Ctrl+Z → 2. Esc discards a staged LINE. Save As → file exists, JSON schema 1, units foot, 2 entities, corner exactly `[12,14]`. NEW → empty. OPEN → 2 objects, ft. Screenshot `02-room-selected.png` inspected. |
| Acceptance (unit test) | `AcceptanceScenarioTests` | 12×14 ft room drawn with LINE polar in an inch drawing and with RECTANG in a foot drawing; stored coordinates exact |

### Not verified / limitations
- No object snaps, polar tracking, grips, layer creation or editing, or property editing (Milestone 2). MOVE/COPY/ROTATE remain disabled.
- PLINE has no arc segments yet, though bulges are fully supported in the model, file and renderer. The inspector shows no polyline area.
- No recent-files list, autosave or persisted preferences (theme and toggles reset at start-up).
- Only 125 % display scaling observed interactively. Renderer DPI math is unit-tested at 1/1.25/1.5/2. The light theme has not been visually inspected.
- CI workflow still not run (no remote). GLWpfControl licence still unverified.

---

## Milestone 2 — Editing and precision (2026-12-17)

### Delivered
- **Layers**: create, rename, set current, on/off, freeze/thaw, lock/unlock, colour, and delete, with rules enforced in `LayerEdits`. Layer 0 cannot be renamed or deleted. The current layer cannot be frozen. A layer that holds objects cannot be deleted. Names are unique, ignoring case. Each change is one undo step. Available from the LAYER command (LA) and from the layer panel (New/Current/Rename/Colour/Delete buttons, On/Frz/Lck toggles per row, double-click to make current). Locked layers are drawn at half opacity.
- **Editable inspector** (`PropertyEditor`). Line start/end/length/angle; circle centre/radius/diameter; arc centre/radius/angles; polyline vertices and closed flag; point location; layer and colour for any selection; current layer and snap spacing when nothing is selected. Each edit is one transaction; invalid input changes nothing and reports why. Objects on locked or hidden layers are read-only.
- **Transform commands**: MOVE (M), COPY (CO/CP; repeated copies with Undo, committed as one step on Enter), ROTATE (RO; angle or reference), SCALE (SC; factor or reference), MIRROR (MI; keep or erase source). All use preselection or prompt for objects. Identifiers are kept (copies get new ones).
- **Precision input**: OSNAP (F3) with END/MID/CEN/QUA/INT/PER/NEA/NOD, a distinct marker shape per kind, and the snap name in the info strip. Also ORTHO (F8), POLAR (F10, configurable increment) with a dashed tracking ray, and grid snap (F9). Precedence: OSNAP, then polar, then ortho/grid. Typed coordinates are never snapped (D-014).
- **Grips**: shown on the selected objects (up to 100). Clicking a grip starts a grip edit with relative input from the grip (line ends/mid, circle centre/quadrants, arc ends/mid/centre, polyline vertices, point). One transaction per edit.
- **Curves**: new `ArcEntity` (3-point, or centre/start/end with CW/CCW), saved in the native file (D-013). POLYGON (POL; 3–1024 sides, inscribed/circumscribed). PLINE arc mode with tangent arcs.
- **ELLIPSE (EL)** (added after the first M2 report, at the user's request): centre → axis end → other half-axis (distance or point), or the Axis end option (both ends of one axis). New `EllipseEntity` stores full ellipses and elliptical arcs, normalised to ratio ≤ 1 and counterclockwise, as native type `"ellipse"` (D-020). Supported by: rendering (tessellated within 0.25 DIP), pick/window/crossing selection, MOVE/COPY/ROTATE/SCALE/MIRROR/ARRAY, OSNAP (centre, axis ends as quadrants, end, mid, intersection, perpendicular, nearest), TRIM and BREAK (a full ellipse becomes an elliptical arc that keeps its ID), EXTEND of elliptical arcs, STRETCH (moves when the centre is inside), grips (centre, axis ends, arc ends) and the inspector (centre, major/minor radius, rotation; length, area). OFFSET refuses ellipses with a reason.
- **Modify commands**: OFFSET (O), TRIM (TR), EXTEND (EX), FILLET (F), CHAMFER (CHA), STRETCH (S), JOIN (J), ARRAY (AR; rectangular and polar, up to 10,000 items), BREAK (BR; `@` for a split with no gap), EXPLODE (X; polylines). All are on the rail and in the command line. Scope and limits are in D-016.
- **Performance**: `SpatialIndex` (bulk-loaded R-tree per immutable state, small most-recently-used cache) feeds rendering, snaps, picking, window selection, STRETCH and extents (D-017). The renderer batches same-colour runs into one path and draws model geometry as 1-device-pixel hairlines (D-018). A deterministic benchmark is available as `tools/AxisCAD.Bench` and `scripts/bench.ps1`.

### Gate evidence (commands run on this machine)
| Check | Command | Result |
|---|---|---|
| Locked restore + build | `scripts/build.ps1 -Locked` | Succeeded, **0 warnings, 0 errors** (12 projects incl. the benchmark) |
| Tests | same | **404 total, 404 passed, 0 failed** (242 at M1 → 377 before ELLIPSE → 404). New suites: TransformCommandTests, LayerAndPropertyTests, SnapTests, GripTests, CurveCommandTests, ModifyTests, RestructureTests, CurveTests, ArcFormatTests, SpatialIndexTests, EllipseTests, EllipseCommandTests, EllipseFormatTests, plus an ellipse pixel test at 1/1.25/2 DPI |
| Ellipse geometry (G-01/G-02) | unit tests | Rotated bounds exact; length against 4πr and Ramanujan II (1e-8); line intersections exact incl. tangent; circle–ellipse and ellipse–ellipse intersections against closed-form values (1e-9); internal tangency found without a sign change; closest point against 200,000-point dense sampling (1e-6); transforms (rotate, scale, mirror) keep end and mid points on the transformed curve |
| Edge-case geometry (G-01/G-04/G-05) | unit tests | Parallel, coincident and tangent intersections. Trims that cut at ends, through the middle and on closed shapes. A refused trim on an overlap. Offsets that would reverse or collapse are refused. Fillet radius too large, parallel and collinear cases. Rotate/scale/mirror composition including mirrored arcs. Every refused case changes nothing |
| IDs and transactions | unit tests | Every command checked for one undo step; the original ID is kept by MOVE/ROTATE/SCALE/MIRROR, by TRIM (first piece), BREAK, JOIN (first object) and grip edits; Esc discards staged work; locked-layer objects cannot be modified |
| Layer rules (M-01) | unit tests | All of the rules listed under Layers above |
| Start-up | `scripts/smoke.ps1` | PASS, 848 ms, 1600×1000 px; screenshot inspected (rail with M2 tools, editable inspector, layer manager, POLAR/OSNAP toggles) |
| Interactive end-to-end | `scripts/ui-scenario.ps1` (extended for M2) | First full run: **39/40 checks PASS** (22 M1 + 18 M2; earlier reported in error as 50/51, corrected after counting the log). All M1 checks passed. M2 checks passed for: LAYER create/current → line on the new layer; click-select circle and set Radius 2' in the inspector; MOVE @1',0 → centre 7',7'; mouse OFFSET 6" outward → 13'×15'; TRIM (all boundaries) → line end 12'-6"; grip edit → start -1',7'; mouse FILLET R1' → 5 vertices; ARRAY 1×3 @3' → +2 objects, then Ctrl+Z → −2 in one step; OSNAP hover shows "Endpoint"; locked layer object not selectable, selectable after unlock; SAVE → 4 entities and layer Walls in the file. **1 FAIL**: the layer panel's automation name was not exposed, because a WPF `Grid` has no automation peer. Fixed by putting the name on an explicit `ListBoxItem`, then verified read-only through UI Automation ("Layer 0 current" found). Two later full reruns were invalid: a File Explorer window took keyboard focus mid-run (seen in a focus probe). The script now aborts instead of sending input to another application. **Final run after the fix and ELLIPSE (2026-12-17, desktop unlocked and unattended): RESULT PASS, 44/44 checks** (the 40 above plus ELLIPSE created, selected by clicking its curve, radii 3'/1' in the inspector, and one ellipse in the saved file; 5 entities saved). App exited cleanly (code 0). Screenshot `08-ellipse.png` inspected: dashed selected ellipse with 5 grips, length 13'-4 3/8", area 9.42 sq ft, fillet/offset/trim results visible. |
| Performance (V-02) | `scripts/bench.ps1` (Release; CPU raster 1600×1000 px at 1.25 DPI; 8 logical CPUs; output in `smoke-output/bench-m2.txt`) | See the table below |

V-02 results. Medians and p95s are given as the range over three runs on this machine; run-to-run variance is large, so the worst run is reported alongside the best.

| Scenario | 10,000 entities | 100,000 entities |
|---|---|---|
| Render, whole drawing visible, pan | median 6.8–17.5 ms, p95 13–28 ms | median 35–60 ms, p95 45–81 ms |
| Render 4× zoom, pan | median 1.6–4.4 ms | median 7.4–13.8 ms |
| Render 64× zoom (69 drawn), pan | median ≤1.2 ms | median ≤1.3 ms |
| Snap, all modes, 10-DIP aperture | median ≤0.04 ms, p95 ≤0.3 ms | median ≤0.16 ms, p95 ≤1.7 ms, max 16–34 ms |
| Pick hit test | <0.05 ms | <0.15 ms |
| Crossing window over ¼ of the drawing | median 1.2–2.4 ms | median 8.7–16.5 ms |
| Edit one object, then first query (index rebuild) | median 9.8–19.4 ms | median 62–102 ms |
| Native save / read (35.5 MiB at 100k) | 41–98 / 86–136 ms | 221–422 / 505–879 ms |

Before the index and batching, the M2 code measured: 10k whole-drawing render median 37.5 ms / p95 59.6 ms; 100k snap 30 ms and pick 39 ms median; 100k render at 64× zoom 45 ms (scan-bound). NFR-02 targets for 10k (median ≤33 ms, p95 ≤50 ms) and snap (≤50 ms) are met in all three runs. At 100k everything is interactive, but whole-drawing frames and each edit cost tens of milliseconds.

### Not verified / limitations
- **SPLINE (P1 stretch) is not implemented** and not registered (deferral allowed by the roadmap when labelled). PEDIT is not implemented (JOIN covers the joining case).
- ELLIPSE limits (D-020): no elliptical-arc creation option in the command (arcs come from TRIM/BREAK/EXTEND); no OFFSET, FILLET/CHAMFER or JOIN of ellipses; non-uniform scale is refused (as for circles). Ellipse–circle/ellipse intersections are numeric: a tangency deeper than about the linear tolerance can be missed.
- UI scenario: two attempts aborted at the first keystroke while the workstation was locked (focus in LockApp; the guard sent no input). After unlocking, the full scenario passed 44/44 (see gate evidence).
- FILLET/CHAMFER support line–line and two adjacent straight segments of one polyline (including the closing segment). Arcs, circles and segments of different polylines are refused with a message.
- OFFSET does not clean up self-intersections on tight polylines; it refuses offsets that reverse or collapse a piece. STRETCH leaves an arc unchanged unless it lies wholly inside the window. EXPLODE handles polylines only (blocks arrive in M3).
- PLINE's first arc segment starts tangent to +X when there is no previous segment. Direction and second-point arc options are not implemented.
- Index rebuild after each edit is a full rebuild (about 60–100 ms at 100k). Incremental update is future work. Benchmarks are offscreen CPU raster and exclude WPF's bitmap copy to screen. They are not yet measured on a declared reference machine with integrated graphics, as NFR-02 asks.
- Model geometry is now drawn 1 device pixel wide (was 1.25 px at 125 %); lineweights arrive later.
- Cosmetic: inspector ComboBoxes and the rail scrollbar (the rail now overflows at 1000 px height) use default light WPF styling in the dark theme.
- Still open: only 125 % scaling observed; light theme not visually inspected; CI not run (no remote); GLWpfControl licence unverified.
---

## Milestone 3 — Professional drafting (Done, 2026-12-17)

### Delivered so far
- **Inquiry (PRE-03):** ID, DIST (DI), AREA (AA), ANGLE, LIST (LI). None of them changes the drawing.
  - AREA measures a point polygon (Enter to finish) or, with the Object option, a circle, full ellipse or closed polyline. It refuses open objects, non-enclosing objects and boundaries that cross or touch themselves (D-021).
  - `Loop2` (Geometry) gives the exact area per piece, including arcs and ellipse arcs, and finds self-intersections with an x-sorted sweep.
  - ANGLE measures between two lines (or straight polyline segments) on the picked side, or at a vertex (Vertex option); parallel lines are reported as parallel.
  - LIST prints the inspector data of up to 25 selected objects.
- **Text (ANN-01):** an original stroke font, "AxisCAD Simplex" (D-022), with printable ASCII plus °, ±, ×, Ø/⌀, ², ³. Other characters are drawn as a box, and the commands report how many were substituted.
  - `TextLayout` handles cap-height scaling, width factor, oblique, explicit line breaks, word wrap, and 13 justifications (L/C/R baseline, M, and TL…BR).
  - `TextEntity` supports frame-based hit testing, window and crossing selection, similarity transforms (a mirror keeps text readable), validation, and a layout cache per instance.
  - Text styles: a table on `DrawingState` with Standard always present. Each text embeds its style record, and a style edit restyles every dependant in one undoable transaction, including text on locked layers (D-023).
  - Commands: TEXT (T/DT) adds lines with Enter, and all lines are one transaction. MTEXT (MT) takes a width box and justification; the desktop opens a multi-line editor, and on the command line `\P` starts a new line. TEXTEDIT (ED) changes content. STYLE (ST) offers New, Current, Rename, Height, Width, Oblique and List.
  - Text also works in the inspector (content, style, position, height, rotation, justify, width), grips (alignment point), STRETCH, the Node snap and the selection highlight.
  - Native schema 2 adds `textStyles`, `settings.currentTextStyle` and the `"text"` entity. Schema 1 files open with the default Standard style (migration test).
  - Desktop: an Annotate rail group (Text, Multiline text, Edit text), an Inquiry group (Distance, Area, List), and a multi-line paragraph dialog (Ctrl+Enter confirms). On a text prompt, Space types a space instead of acting as Enter.
- The renderer draws composite entities from `Entity.Display()` parts (strokes, curves, fills, points), resolving colour and layer per part. Dimensions and hatches use this path; inserts will too.
- **Dimensions (ANN-02):** DIMLINEAR (DLI/DL; automatic horizontal/vertical, or H/V/Rotated), DIMALIGNED (DAL), DIMANGULAR (DAN; two lines, or Enter for three points), DIMRADIUS (DRA) and DIMDIAMETER (DDI). Each takes a T(ext) override in which `<>` stands for the measured value.
  - Dimension styles (DIMSTYLE, D/DST): text height, arrow size and kind (closed/tick), extension offset and extend, text gap, length and angle precision, overall scale. Defaults per unit: metric uses closed arrows and decimals; imperial uses ticks and fractional feet-inch text.
  - Associativity: points taken on object snaps, a selected line or polyline segment, or a picked circle or arc are stored as references. Moving, stretching or editing the source updates the dimension in the same undo step. If a source is erased, or loses the referenced feature, the dimension becomes detached and keeps its last geometry. Moving a definition-point grip makes it non-associative (D-024).
  - Inspector: measurement, text override, style, associative state and line location. Grips work on the line location and definition points, and STRETCH moves the definition points inside the window.
  - Native: `dimStyles`, `settings.currentDimStyle` and the `"dimension"` entity with optional `ref1`/`ref2`. A missing referenced entity or style is rejected on load.
- **Hatch (ANN-03):** HATCH (H) fills a region bounded by circles, full ellipses or closed polylines (bulges included). Inner boundaries are holes, and an island inside a hole is filled again (even-odd).
  - Boundaries can be chosen by selecting objects, or with Internal point: the smallest closed object around each picked point becomes the outer boundary, and every closed object inside it becomes an island.
  - Patterns: Solid, Lines and Cross, with angle, spacing, scale and origin. The last pattern used is remembered for the session. Default spacing per unit: mm 2.5, cm/m 0.25, in 6, ft 0.5.
  - Validation refuses boundaries that cross themselves, enclose no area, or cross or touch another boundary, and refuses patterns over 20,000 lines. Pattern lines are clipped exactly to the region, including arcs and ellipses; a line that only grazes a vertex is decided by testing the midpoint of each interval.
  - Associativity: the hatch follows its boundary objects in the same undo step. It detaches, keeping its last loops, when a boundary is erased, stops being closed, or the region becomes invalid; moving the hatch alone also detaches it (D-025). COPY of a hatch together with its boundaries (and of a dimension together with its sources) re-links the copy to the copied objects.
  - Inspector: pattern, angle, spacing, scale, origin, area, boundary count and associative state. Native `"hatch"` entity: pattern, loops (vertices or ellipse), boundaries and detached flag.
- **Blocks (BLK-01):** BLOCK (B) takes a name, a base point and objects. The objects become a definition (stored relative to the base point, associative references dropped) and are replaced by one reference, in one undo step.
  - Giving an existing name asks whether to redefine it; every reference, including nested ones, then shows the new contents in the same transaction. A redefinition that would make a block contain itself is refused.
  - INSERT (I): block name (`?` lists the blocks, Enter repeats the last one), insertion point with Scale and Rotation options, and a live preview.
  - References: uniform scale, rotation and mirror (MOVE, COPY, ROTATE, SCALE, MIRROR, ARRAY, grips on the insertion point, STRETCH when the insertion point is inside the window). Non-uniform transforms are refused, so every curve stays exact.
  - Layer 0 contents take the reference's layer, and ByBlock colours take its colour; other contents keep their own layer (hiding that layer hides them). EXPLODE (X) turns one level of a reference into independent objects with their own layer and colour.
  - Editing a block: EXPLODE one reference, change the objects, then BLOCK with the same name and Redefine (D-026).
  - Nesting up to 64 levels. Text and dimension style changes reach text and dimensions inside blocks. Deleting a layer used inside a block is refused. A unit rescale scales the definitions and the insertion points, and leaves the reference scale factors unchanged.
  - Inspector: block (switch to another block by name), position, scale, rotation, mirrored and object count. Object snaps reach geometry inside references, and the insertion point is offered as a Node snap.
  - Native schema 3 adds the `blocks` table and the `"insert"` entity. Definitions may appear in any order. Cycles, nesting deeper than 64 and missing definitions are rejected with a message naming the block. Schema 1 and 2 files open with an empty block table.

- **Drawing tabs (DOC-01 P1, UI-04):** each open drawing is a session with its own document and undo history, command engine (active command, selection, command context), file path, viewport, view history and console text. Only the active tab receives input. Drafting aids and the command registry are shared.
  - NEW and OPEN open new tabs; an untouched empty drawing in the active tab is replaced instead of kept. OPEN of a file that is already open switches to its tab. SAVE AS refuses a path that is open in another tab.
  - Ctrl+Tab / Ctrl+Shift+Tab switch tabs; Ctrl+W or Ctrl+F4 (CLOSE) closes one, offering to save it if changed. Closing the last tab leaves a new empty drawing. Closing the window asks about each changed drawing in turn; Cancel keeps the window open.
  - Switching tabs cancels the running command first (it commits nothing) and records that in the console; the tab strip shows the dirty marker per drawing, follows the theme, and exposes names to UI Automation.
  - Drawings given on the command line (for example opening an `.axcad` file from Explorer) open in tabs at start-up.
- **Unit change and dimension styles:** a dimension style still equal to the default for the old units takes the defaults for the new units (both reinterpret and rescale), so switching a new mm drawing to feet gives 6" tick-style dimensions rather than 2.5 ft arrows. Modified styles follow the existing rule. Found by looking at the UI-scenario screenshot (the automated checks had passed).
- **Fixtures (M3 gate):** `fixtures/two-bedroom-plan.axcad` (imperial) and `fixtures/subdivision-30x20m.axcad` (metric, ten 6 m × 10 m plots of 60 m² = 600 m²), generated through the command engine by `FixtureTests` and listed with their expected values in `fixtures/README.md`. Tests build both drawings, check hand-computed areas, counts, dimension texts, block nesting and associativity, round-trip them, and load the committed files and check the same values.

### Gate (ROADMAP: complete residential and subdivision fixtures; associative dims/hatch tests, nested blocks and invalid references; multi-document isolation)
| Gate item | Evidence |
|---|---|
| Residential and subdivision fixtures | `FixtureTests` (3 tests): both drawings built by commands meet their expected values, round-trip exactly, and the committed files load and meet the same values. Both were opened in the real app (`scripts/smoke.ps1 -Arguments <fixture>`); the screenshots were inspected and show the plan and the subdivision as specified. |
| Associative dimensions and hatch | DimensionTests and DimensionCommandTests (follow, detach, undo); HatchTests and HatchCommandTests (follow, stretch, detach on erase/invalid region, move alone vs together, copy re-link). UI scenario: a dimension follows MOVE of the room and one Ctrl+Z restores both; a hatch made by internal point reports 12.57 sq ft and is associative. |
| Nested blocks and invalid references | BlockTests (redefinition through nesting, stale/duplicate/associative/deep definitions), BlockFormatTests (self-containing block, missing block, 70-level nesting, out-of-order definitions), DimensionFormatTests and HatchFormatTests (missing referenced entities rejected). |
| Multi-document isolation | MultiDocumentTests (separate commands, selection and undo). UI scenario: a second tab gets its own line while the first keeps its 9 objects across Ctrl+Tab; Ctrl+W on the changed tab asks to save, No discards it, and the first drawing is active again. |

### Evidence
- `dotnet build` 0 warnings, 0 errors; `dotnet test` 510 passed, 0 failed (2026-12-17, after the hatch slice), including:
  - Loop2Tests (9);
  - InquiryCommandTests (13), among them the 30 m × 20 m = 600 m² property and a 6 m × 10 m = 60 m² plot;
  - TextTests (13), TextFormatTests (6) and TextCommandTests (10);
  - a text pixel test at 1.0 and 1.5 DPI;
  - DimensionTests (14), DimensionFormatTests (6) and DimensionCommandTests (8);
  - HatchTests (9: area with nested islands, bulge and ellipse areas, invalid boundaries, exact clipping around an island and through diamond vertices, cross pattern, follow/detach/undo, move alone vs together, transforms), HatchFormatTests (5) and HatchCommandTests (9: selection with options, internal point with islands, stretch follows, copy re-links, inspector, default spacing per unit);
  - a solid hatch pixel test (filled region, empty hole) at 1.0 and 1.5 DPI;
  - BlockTests (9: insert transform order, transform equivalence for rotate/scale/mirror, layer 0 and ByBlock vs EXPLODE, redefinition through nesting with undo, validation of stale/associative/duplicate/deep definitions, style cascade and layer deletion, points/hatches inside blocks), BlockFormatTests (5: nested round trip with out-of-order definitions, self-containing block, missing block, 70-level nesting, schema 2 migration) and BlockCommandTests (9).
- After the block slice: `dotnet test` 533 passed, 0 failed (2026-12-17).
- Final M3 run: `dotnet restore --locked-mode` succeeded; `dotnet build` 0 warnings, 0 errors; `dotnet test` **539 passed, 0 failed** (adds MultiDocumentTests, FixtureTests (3) and a unit-change dimension-style theory).
- `scripts/ui-scenario.ps1` (M1 + M2 + M3, real keyboard and mouse through UI Automation): **75/75 PASS**, app exited cleanly (log `smoke-output/ui-scenario/ui-scenario.log`, screenshots 01–14). The first M3 run also passed 75/75, but its screenshot showed 2.5 ft dimension arrows (see the unit-change fix above); after the fix the run passed 75/75 again and screenshot 12 shows correctly sized dimensions. The scenario's Save As check now expects schema 3, and the reopen step closes the saved tab first, so OPEN really reads the file back from disk.
### Known limitations after Milestone 3
- No in-place block editor (BEDIT): blocks are edited by EXPLODE then BLOCK with Redefine (D-026). No block attributes (BLK-01 P2).
- Hatch boundaries must be circles, full ellipses or closed polylines; open chains of lines and arcs are not traced (D-025). Patterns: solid, lines and cross only.
- Dimension types: linear, aligned, angular, radius and diameter; no ordinate, baseline or continue dimensions. Text uses the built-in stroke font only (D-022).
- The drafting aids and the per-command memory (last text height, hatch pattern, block name) are shared by all tabs.
- Carried over: SPLINE and PEDIT not implemented; UnitChange fails when objects are on locked layers; some ComboBox and scrollbar styling is light-themed; CI not yet run on a hosted runner; the GLWpfControl licence still needs verifying before release.
## Milestone 4 — DXF and resilience (Done, 2026-12-17)

### Delivered
- `src/AxisCAD.IO.Dxf` (net10.0): DXF import and export through ACadSharp 3.8.67 (MIT), isolated behind the adapter (D-028). `DxfReport` records the file version, interpreted units, totals and every degraded or skipped record with its reason and DXF handle.
- Import (IMPORT/DXFIN, or OPEN with a .dxf file, or a .dxf on the command line): preflight (empty, DWG, not-DXF, 100 MB), parse on a worker, convert into a validated new drawing, then a report dialog (lossy files and unitless files) before a new tab opens. Esc cancels. The source file is only read.
- Export (EXPORT/DXFOUT): R2018 or R2000; the file is converted in memory and read back, and its report is shown before writing (losses need "Write DXF"). The target is replaced atomically. Replacing the DXF the drawing came from needs a second confirmation.
- Autosave and recovery (NFR-03): `RecoveryStore` session folders under %LOCALAPPDATA%\AxisCAD\Recovery with a lock, 3 rotating backups and fallback to a backup when the newest copy is corrupt. AUTOSAVE command and command-line interval (default 5 min). A startup dialog offers Recover, Discard or Decide later. A recovered drawing opens as an unsaved "(recovered)" tab; original files are never written (D-029).
- Native migration: schema 1 and 2 files still load into schema 3 (existing tests); no schema change in this milestone.
- Report and recovery dialogs; Import DXF and Export DXF toolbar buttons; `CadDocument.MarkModified`; ACadSharp added to THIRD_PARTY_NOTICES.md.

### DXF compatibility matrix (this build)
| Item | Import | Export |
|---|---|---|
| Versions | ASCII or binary, read by ACadSharp. Tested: R12 (AC1009), R14, R2000, R2004, R2010, R2018 from IxMilia; R2000 and R2018 from AxisCAD | ASCII R2000 (AC1015), R2018 (AC1032) |
| Units | $INSUNITS mm/cm/m/in/ft; others or none → unitless (reported), user may choose units, never rescaled | $INSUNITS and $MEASUREMENT from the drawing units |
| LINE, POINT, CIRCLE, ARC, ELLIPSE | Yes; elevation/thickness dropped and reported; (0,0,−1) extrusion mirrored exactly; tilted skipped | Yes |
| LWPOLYLINE, POLYLINE (2D) | Bulges, closed flag; repeated vertices removed (reported); widths and curve fit reported; 3D polylines/meshes skipped | LWPOLYLINE |
| TEXT, MTEXT | Content (%%d/%%p/%%c/%%nnn, \U+XXXX), height, rotation, alignment, wrap width; MTEXT formatting removed (reported); fonts replaced by the built-in stroke font (noted) | TEXT (single line) / MTEXT (multi-line); font name "txt" (noted) |
| HATCH | Solid; one or two crossing line families (more families approximated, dashes continuous, gradients solid, all reported); polyline, line/arc (CW and CCW) and full circle/ellipse boundaries; elliptic-arc and spline edges skipped | Solid / user-defined lines or cross; associativity lost (reported) |
| DIMENSION | Linear, aligned, angular (3-point and 2-line), radius, diameter: rebuilt from definition points, no associativity (reported); ordinate/arc length skipped | Same kinds, with an anonymous block holding AxisCAD's own graphics; associativity lost (reported) |
| BLOCK, INSERT | Nested definitions, mirroring via negative scales, arrays expanded; cycles cut and reported; non-uniform scale, xrefs and attributes reported | Nested definitions; mirror as negative X scale |
| LAYER | Name (renamed if invalid, reported), ACI/true colour, on/frozen/locked/plot, lineweight; linetypes kept by name but drawn continuous (noted) | Same; R2000 true colour → nearest index (reported) |
| Entity linetype/lineweight overrides | Ignored, reported | Not represented in AxisCAD |
| Paper space, SPLINE, 3D solids/surfaces, images, proxies, xrefs | Skipped and listed with handles | — |

### Gate (ROADMAP: independent reader check for declared versions and types, round trips, malformed inputs/cancellation; unsupported entities disclosed, original untouched; recovery test)
| Gate item | Evidence |
|---|---|
| Independent reader check | `DxfTests.Independent_reader_reads_exported_file` (R2000 and R2018): IxMilia.Dxf reads AxisCAD's files with the expected version, units, entity counts by type, coordinates, arc angles in degrees, bulges, layer lineweight and visibility, nested mirrored block reference and insert scale and rotation |
| Independently generated input | IxMilia-written fixtures: entities in inches with nested blocks; clockwise arc hatch edge with pattern lines; downward extrusion and tilted object; spline; unitless; R12; cyclic blocks |
| Round trips | `Native_to_dxf_to_native…` (R2018 mm, R2018 ft, R2000 mm, R2000 in): every supported type, layer properties and two nested block instances compared semantically within 1e-9 relative; colours exact in R2018, nearest index in R2000 (reported) |
| Malformed input, limits, cancellation | Empty, whitespace, non-DXF, DWG header, bad number, truncated file, entity limit, size limit, missing file, cancelled token |
| Unsupported entities disclosed | Skipped records listed by type, reason and handle (spline, tilted circle, cyclic insert, paper space) |
| Original untouched | Hash and timestamp of the source unchanged after import, and no stray files (`Import_leaves_the_source_file_untouched…`); UI scenario checks the hashes of the .axcad and .dxf after a crash and recovery |
| Recovery | `RecoveryStoreTests` (live sessions are not offered, clean close leaves nothing, abrupt end offers the latest copy, corrupt copy falls back to a backup, discard after save). UI scenario F: edit, autosave, Stop-Process -Force, restart, recover the 10 objects into a "(recovered)" unsaved tab, close, clean exit leaves no files |

### Evidence (commands run on this machine, 2026-12-17)
- `dotnet restore AxisCAD.sln --locked-mode`: success (lock files updated for the new project and packages).
- `dotnet build AxisCAD.sln -c Debug --no-restore`: 0 warnings, 0 errors.
- `dotnet test AxisCAD.sln -c Debug --no-build`: 572 passed, 0 failed (33 new: 29 DXF, 4 recovery).
- `scripts/ui-scenario.ps1`: RESULT PASS, 93/93 checks, including M4 export (report shown before writing, AC1032, $INSUNITS 2), import (nothing skipped, 9 objects, ft, own tab), autosave, forced stop, recovery and a clean exit. The first run failed 4 checks because the script brought the main window to the front over the modal recovery dialog, so its Enter never reached the dialog. Fixed in the script (it now invokes the dialog's Recover button) and in the dialog (it activates itself). The rerun passed. Screenshots 17-imported and 19-recovered inspected: the content matches the M3 drawing, and the recovered tab includes the unsaved line.

### Not verified / limitations
- No commercial CAD application was used to open the exported files; the independent check is IxMilia.Dxf only. Binary DXF export is not offered.
- ACadSharp's parse cannot be interrupted: Esc takes effect only after parsing. The file size and entity limits bound the work, but a hostile file is parsed in-process (D-028).
- Dimensions and hatches lose associativity across DXF. Imported dimensions use AxisCAD's graphics, not the file's block. Text uses the built-in stroke font.
- Not converted: layouts and paper space (Milestone 5), splines, attributes, xrefs, non-uniform block scale, dash patterns (stored by name only), per-object linetype and lineweight.
- The autosave interval is per session and not persisted between runs (no settings file yet). Recovery copies of drawings opened in a second instance are kept separate per instance.
- Carried over: BEDIT, SPLINE and PEDIT not implemented; UnitChange fails when objects are on locked layers; light-themed ComboBox and scrollbars; CI not run on a hosted runner; GLWpfControl licence still unverified; ACadSharp LICENSE text to be bundled at release.
## Milestone 5 — Layouts and plotting (Done, 2026-12-17; physical print not measured)

### Delivered
- **Layouts (PRT-02):** `Layout` with its own page setup and paper-space entities; `ActiveLayoutId` routes new objects and queries to the active space (D-030). LAYOUT (New/Set/Rename/Delete/Model/List). Model and layout tabs under the canvas, with "+" and a right-click menu (Page setup, Plot, Rename, Move, Delete). Each space keeps its own view; a layout first opens fitted to its sheet. Paper coordinates and dimensions are millimetres; the status bar shows paper units.
- **Viewports:** MVIEW (corners or Fit), VPSCALE (1:n, n, 2:1, imperial 1/4"=1'-0", Fit), VPLOCK, VPPAN; the inspector edits centre, size, scale, view centre and lock. The screen shows the sheet, its dashed printable area and each viewport clipped to its frame.
- **Native format v4** with a `layouts` array and the `viewport` type; v1–v3 files still load. DXF export writes model space and reports every paper object as skipped.
- **Plotting (PRT-01/03):** `AxisCAD.Plotting` builds immutable plot plans (exact scale never shrunk, Fit reports its ratio, centred or offset, extents/display/window/layout) and renders them as vectors to our own deterministic PDF 1.4 writer, to the WPF/XPS printer adapter and to the Skia preview (D-030, D-031).
- **PLOT (Ctrl+P, toolbar) and PAGESETUP dialogs:** output (PDF or any installed printer), A4–A0/Letter/Legal/custom paper, orientation, margins, area and window corners, scale, centre/offset, plot profile; a live preview with paper, scale, printable area, profile, output and every warning. PDF: overwrite confirmation, worker with Stop, atomic write. Printer: print ticket with exact paper and 100 %, system print dialog, capability check with explicit confirmation of any mismatch, asynchronous submission with Stop, reported as queued.
- **Plot profiles:** own JSON in %APPDATA%\AxisCAD\PlotProfiles; built-in Color, Grayscale and Monochrome; editor for colour mode, layer lineweights or one default weight, and a pen table (colour → ink and/or weight).

### Gate (ROADMAP: physical and PDF 100-mm scale check, plot style/lineweight tests, viewport clipping, A4/A3/custom and driver scaling test; cancellation safe)
| Gate item | Evidence |
|---|---|
| P-01 PDF: 5 m at 1:50 = 100 mm; 12 ft at 1:48 = 76.2 mm | Plotting.Tests read our PDFs back with PdfPig (independent reader): page size in points and stroke lengths to 1 µm. LayoutCommandTests: the same through MVIEW/VPSCALE. |
| P-01 printer path | Desktop.Tests: the WPF document written as XPS has FixedPage 297 × 210 mm and a 100.00 mm (1:50) and 76.20 mm (1:48) line at the expected position (±0.01 mm). |
| Driver scaling test | UI scenario: a 1:48 A3 layout printed through the real "Microsoft Print to PDF" driver (system print dialog → driver save prompt). `DriverOutputTests` measured the driver's PDF: page 420 × 297 mm, 12 ft wall 76.2 mm and 13 ft wall 82.55 mm (±0.1 mm), so neither the driver nor AxisCAD scaled the plot. |
| **Physical** 100-mm check | **Not done.** No ruler measurement on a physical printer; it needs the user and hardware. Print accuracy on paper is therefore not claimed. |
| P-02 A-series/Letter/custom/margins/landscape, no silent fit | Plotting.Tests: A4 portrait and landscape, A3, A2, A1, A0, Letter and Legal (both orientations covered), custom sizes, margins/printable area, offset, a plot larger than the page is cut off with a warning (not shrunk), and invalid pages/scales are refused. The printer check warns on paper, orientation, scaling or margin mismatch before sending. |
| Viewport clipping | Plotting.Tests (clip rectangle per viewport, frozen-layer viewports, content outside the printable area), Desktop.Tests (XPS clip geometry 98.5–198.5 × 75–135 mm), Rendering pixel test of the on-screen clip. |
| P-03 vector output, pen settings, weights, grayscale | PDF and XPS contain paths only (no images/fonts; UI scenario also checks the saved PDF). Tests cover layer lineweights, default weight, hairline, pen rows by colour and foreground, Grayscale luminance and Monochrome, non-plotting/hidden/frozen layers left out, and the profile store (validation, BOM, damaged files, built-ins protected). |
| Cancellation safe | A cancelled token stops the PDF writer and the WPF document builder (tests); the dialog writes the PDF only after generation completes, so Stop leaves no file; printer submission is cancellable, and the message says pages already handed to Windows may still print. |

### Evidence (commands run on this machine, 2026-12-17)
- `dotnet restore AxisCAD.sln --locked-mode`: success (lock files were refreshed first for the new projects and PdfPig).
- `dotnet build AxisCAD.sln -c Debug --no-restore`: 0 warnings, 0 errors.
- `dotnet test AxisCAD.sln -c Debug --no-build`: 658 total, 657 passed, 0 failed, 1 skipped (`DriverOutputTests`, which runs only with AXISCAD_DRIVER_PDF set; the UI scenario sets it and it passed there). New since M4 (572): 86, in Plotting (new), Desktop (new), Rendering, Model, IO and Commands.
- `scripts/ui-scenario.ps1`: RESULT PASS, 109/109. M5 part: new layout from "+", MVIEW, VPSCALE 1/4"=1'-0" reported as 1:48, PLOT to PDF (A3 420 × 297 mm MediaBox, vector only, status message), PLOT to Microsoft Print to PDF with the driver measurement above, back to the Model tab with its 10 objects. Screenshots 20-layout, 21-plot-dialog and 22-model-again were inspected: the sheet, printable area, clipped 1:48 viewport and the preview match.
- Runs needed while building the scenario: one unrelated grip-edit click failed once and passed on every rerun (timing). The Windows 11 print dialog and the driver's save prompt run in other processes, so the script operates them through UI Automation and messages to the two specific controls (no keystrokes). A diagnostic in one run wrote other windows' titles into the local log; those lines were deleted and the diagnostic removed.

### Not verified / limitations
- No physical printer measured (see gate). Real printer drivers may impose their own margins; AxisCAD warns from the reported printable area but cannot verify the sheet.
- WPF cannot draw a device hairline: weight 0 prints at 0.1 mm on printers (exact hairline in PDF).
- Model-space page settings last only while the drawing is open (layouts store theirs in the file). Plot settings are not stored as named page setups. No multi-sheet batch plot; one page per plot.
- Viewports are rectangular, unrotated, and can show only the whole model (no per-viewport layer freeze). No paper-space linetype scaling (linetypes are still drawn continuous everywhere).
- Layouts are not exported to or imported from DXF.
- Preview and print documents are built on the UI thread (the PDF is built on a worker); very large drawings can pause the dialog briefly.
- Carried over from M4: BEDIT, SPLINE and PEDIT not implemented; light-themed ComboBox and scrollbars; CI not run on a hosted runner; GLWpfControl licence unverified; ACadSharp LICENSE text to be bundled at release.
## Milestone 6 — Windows v1 (in progress, 2026-12-17)

### Scope decisions (user, 2026-12-17; D-033)
- "Core gaps now": the P1 items below are implemented; SPLINE, BEDIT, object-snap tracking, one-shot snap overrides, insertion/geometric-centre snaps, layer filter/search and configurable aliases are deferred with approval. Per-object linetype/lineweight overrides are also not in Release 1 (needs approval as part of the release scope).
- Installer: Inno Setup, per-user, unsigned, plus a zip. Clean-machine test in Windows Sandbox once the user enables it. Licence not yet chosen.

### Delivered so far
- **Linetypes (LAY-02, D-032):** seven built-in mm patterns; LAYER option LT and a "Linetype" button in the layer panel (rows show "· Dashed"); LTSCALE command and inspector row; dashes on screen, in the plot preview, PDF and printer output, sized on paper in viewports; continuous fallback when a pattern is too fine or too long; DXF LTYPE/$LTSCALE export and import. Native schema 5.
- **XLINE / RAY:** unbounded construction lines, kept out of extents and the spatial index, clipped in double precision on screen and in plots; OFFSET, transforms, grip, inspector, DXF XLINE/RAY in both directions.
- **PAN** command (P); **SELECTALL** (Ctrl+A) and **QSELECT**; **MATCHPROP**; **DRAWORDER** Front/Back (`Transaction.Reorder`, locked layers refused).
- **PEDIT** (close/open, insert/delete vertex, straighten) and polyline grips: segment midpoints insert a vertex or bend an arc; RV removes a vertex.
- **Tangent object snap** (OSNAP TAN) to circles, arcs and ellipses.
- **Saved preferences and recent drawings** (D-032): theme, drafting toggles, snap modes, autosave interval and a Recent menu; damaged/newer files never overwritten.
- Rail buttons for Construction line, Edit polyline, Match properties, Draw order and Pan.

### Bug fixes
- **UNITS rescale with locked layers** failed (`Transaction.Replace` refuses locked layers). A rescale only changes how the drawing is stored, not what it is, so it now rewrites model entities and viewports at state level, locked layers included; the lock itself is kept. Regression test `Rescale_includes_objects_on_locked_layers_because_their_physical_size_is_kept`.
- **Light system look in the dark theme:** implicit, theme-following styles for ComboBox (editable and not), ComboBoxItem, ScrollBar, ContextMenu, dialog TextBox and dialog Button (Themes/Controls.xaml); the plot dialog's local styles now build on them (`BasedOn`). Keyboard focus shows as an accent border. Checked in the UI scenario screenshots (main window, plot dialog).
- **Theme switch left the inspector in the old colours** (read-only values white on white in the light theme): the inspector and status message are rebuilt on a theme change. Checked with a UI Automation probe that switches to the light theme (no keystrokes) and a window capture.
- Investigated and **not an app defect:** after the recovery restart, the PrintWindow screenshots showed a stale status bar (mm, old zoom). UI Automation read the correct values (Feet, 32.02 DIP/ft) and a direct screen copy of the window showed them too; it is a capture artefact of the hardware-rendered window. The scenario now checks the status bar values through UI Automation. (That one-off screen copy caught a few pixels of a neighbouring window at the edge; the file was deleted and the step removed.)

### Evidence (commands run on this machine, 2026-12-17)
- `dotnet build AxisCAD.sln -c Debug --no-restore`: 0 warnings, 0 errors.
- `dotnet test AxisCAD.sln -c Debug --no-build`: 712 total, 711 passed, 0 failed, 1 skipped (`DriverOutputTests`, run by the UI scenario). New since M5 (658): 54, among them linetype dashing and clipping, plot dash sizes on paper, construction lines (model, commands, plot, renderer far from origin), DXF linetypes and XLINE/RAY, schema 4 → 5 migration, preferences store, PEDIT/grips, MATCHPROP/DRAWORDER/SELECTALL/QSELECT, tangent snap and PAN.
- `scripts/ui-scenario.ps1` (now with a private preferences file and schema 5): **RESULT PASS** on the first full run including the new M6 steps — the Recent list written before the forced stop survives the restart (saved drawing and imported DXF listed), LAYER LT Walls Dashed shown in the layer panel, LTSCALE, XLINE H (11 objects), Ctrl+A selects 11 objects, PEDIT finds the 5-vertex room and inserts a sixth vertex, PAN leaves the drawing unchanged.
- Screenshot check of that run: at the LTSCALE 0.5 the step then used, the Walls line drew **continuous** (a 12 mm dash × 0.5 in a foot drawing is under 1 px, so the D-032 fallback applied). Every check passed, but it showed no dashes on screen. The step now uses LTSCALE 48 (1/4"=1'-0"). Two reruns were stopped by the focus guard before any input was sent: the Windows shell (ShellExperienceHost) held keyboard focus, probably a notification after the print-driver step. The next rerun: **RESULT PASS**, every check. Screenshot 24-dashed-walls was inspected: the Walls line and the two Table ellipses (block content on Walls) and the diagonal line are dashed; the room on layer 0 and the dimension stay continuous; the inspector shows Linetype scale 48.

### Performance (NFR-02), `scripts/bench.ps1`, 2026-12-17
Machine: Intel Core i7-1185G7 (4 cores / 8 threads), 32 GB RAM, Intel Iris Xe (integrated), Windows 11; Release build, .NET 10.0.16. Renderer: the same `SceneRenderer` the canvas uses, on a 1600 × 1000 px CPU raster surface at DPI 1.25 (offscreen; WPF composition time is not included). Synthetic plan content with a fixed seed (lines, closed polylines with arcs, arcs, circles, points on 5 layers). New in M6: a pass with two layers Dashed at LTSCALE 10.

| Scenario | 10,000 entities: median / p95 | 100,000 entities: median / p95 |
|---|---|---|
| Pan at extents (everything visible) | 6.9 / 15.3 ms | 37.6 / 53.4 ms |
| same, two layers dashed | 10.5 / 15.3 ms | 39.2 / 51.2 ms (dashes fall back to continuous at this zoom) |
| Pan at 4× zoom (dashed) | 1.7 / 2.8 ms (1.8 / 2.5) | 7.5 / 8.3 ms (9.6 / 10.2) |
| Zoom in/out steps | 1.2 / 6.0 ms | 3.9 / 36.1 ms |
| Snap, all modes (extents) | 0.02 / 0.10 ms | 0.18 / 0.94 ms |
| Pick hit test | < 0.01 ms | 0.03 / 0.05 ms |
| Crossing window, 1/4 of drawing | 0.9 / 1.2 ms | 8.8 / 9.1 ms |
| One edit + spatial index rebuild | 16.9 / 17.8 ms | 86 / 115 ms |
| Native save serialise / read | 36 / 68 ms (3.6 MiB) | 227 / 476 ms (35.5 MiB) |

- 10k: meets the target (median ≤ 33 ms, p95 ≤ 50 ms) with margin, dashed layers included. 100k: usable; with everything visible a frame takes about 38 ms (p95 just over 50 ms); zoomed in it is well under 10 ms. Each edit costs about 0.1 s at 100k for the index rebuild. Snap feedback is far below the 50 ms target.
- Limitation: these are renderer timings, not end-to-end on-screen frame times; WPF composition and the screen refresh come on top. The interactive canvas was used with the scenario drawings only (small), so 100k-entity interaction on screen is not separately measured.

### Packaging and release documents (2026-12-17)
- **Version:** 1.0.0-rc.1.
- **New documents:** CHANGELOG.md, a rewritten README.md, docs/USER_GUIDE.md (installation, uninstallation, data paths, compatibility and limits, troubleshooting) and a completed THIRD_PARTY_NOTICES.md with licence texts in `licenses/` (D-034).
- **`scripts/package.ps1`:** produced artifacts/release/AxisCAD-1.0.0-rc.1-win-x64-setup.exe (71 MB), AxisCAD-1.0.0-rc.1-win-x64.zip (102 MB, 449 files) and SHA256SUMS.txt.
  - The published exe passed `scripts/smoke.ps1`: start-up 0.9 s.
  - **Signing status: unsigned.**
- **Reproducibility:** two consecutive packaging runs gave the identical AxisCAD.dll and the identical zip (sha256 d15419f1…). The installer hash differed (Inno Setup build-time data, D-034).
- **Locked restore:** a defect was found and fixed. The first publish rewrote the lock files and broke `--locked-mode` (NU1004). After the fix, the locked restore passes, build has 0 warnings, and `dotnet test`: 713 total, 712 passed, 1 skipped.
- **Clean-machine test kit is ready but not run:** `scripts/sandbox-test.ps1` plus installer/sandbox/clean-test.ps1. In a sandbox with no network and no .NET it:
  - checks the installer hash, then installs silently per-user;
  - checks the files, shortcut, HKCU association and the absence of machine-wide entries;
  - opens a sample by double-click and checks 19 objects;
  - plots it to PDF;
  - closes, then uninstalls silently and checks that the drawing, PDF and preferences remain and that the program, shortcut and association are gone.
  
  **Windows Sandbox is not enabled on this machine yet**, so U-02/NFR-06 are not verified. The interactive uninstall questions also still need one manual run.

### Clean-machine test (U-02, NFR-06), Windows Sandbox, 2026-12-17
`scripts/sandbox-test.ps1`: **RESULT PASS, 28 checks, 0 failures**. The run lasted 51 s (21:25:03–21:25:54) in a fresh Windows 11 sandbox (build 26100) with networking, vGPU and clipboard disabled.
- **Clean environment:** no .NET on the machine and no internet access, both checked.
- **Installer:** its hash matched SHA256SUMS.txt.
- **Silent per-user install:** exit code 0, no admin rights.
  - Installed to %LOCALAPPDATA%\Programs\AxisCAD, with the licence texts and samples.
  - Start menu shortcut created; the `.axcad` open command registered under HKCU.
  - Listed in Apps for the current user, with nothing registered machine-wide.
- **Open and plot:** opening `plan.axcad` by double-click started AxisCAD (window "plan — AxisCAD", 19 objects, units in). PLOT wrote a valid, vector-only PDF.
- **Close:** a normal close left the drawing file byte-identical and wrote the preferences.
- **Silent uninstall:** exit code 0. Program files, shortcut, association and Apps entry were removed; the drawing (unchanged), the PDF and the preferences were kept.
- **Two earlier runs failed, both in the test harness, not in AxisCAD:**
  - **First run:** no result after 20 minutes. The log was written only at the end, so where it stopped is unknown.
  - **Second run:** stopped after opening the sample with "file in use". The host's progress watcher was reading the shared log while the script wrote to it.
  - **Fix:** the script now logs every line as it goes, retries the shared write and keeps a local copy. The logon command writes a start marker and captures console output.
- **Not covered by this run:** the interactive uninstall questions (the preference and recovery-data prompts), which a silent uninstall skips.

### Accessibility, keyboard and DPI audit (U-01, UI-02, UI-03), 2026-12-17
New `scripts/a11y-audit.ps1` drives the Debug build through UI Automation. It uses a private preferences file and recovery folder, and sends keys only to AxisCAD; if another process has focus (the lock screen did during the first runs), it sends nothing and marks the keyboard sections SKIP. Final run: **RESULT PASS, 44 checks**. The UI scenario was rerun afterwards: **RESULT PASS**. Tests: 722, 721 passed, 1 skipped (the driver test that runs inside the UI scenario).

**What the audit checks**
- **Accessible names:** every visible button, toggle, field, drop-down, list item and tab in the main window and in four dialogs (Plot, Page setup, New drawing, Rename layer).
- **Keyboard:** Tab runs from the command line round the whole window and back: 84 stops, no trap, and every one of the 89 focusable controls is reached. Two kinds of control are not Tab stops by design, and the audit checks them separately:
  - read-only value fields (inspector values, command history), which screen readers read through UI Automation;
  - list rows other than the current one: Down moves to the next layer, then Tab reaches that row's On/Frz/Lck buttons.
- **Canvas and dialogs:** Ctrl+Z works from the canvas. Each dialog opens with focus on a control and closes with Esc.
- **Layout:** the window is resized to the space that display scaling leaves (work area minus a 48 DIP taskbar). Sizes checked: 1366×768 at 100/125/150 %, 1280×720 at 150 %, 1920×1080 at 150/200 %. At each size it checks that the window fits, the essential controls are inside it, nothing lies under the theme button, and the layer list is at least 40 DIP high. WPF lays out in DIPs, so a window of N DIPs has the same layout at any scale factor.

**Defects found and fixed**
- **Window sizes:** MainWindow's minimum height (560) and the Plot dialog's height (700, minimum 560) were larger than the space at 150 % on 1366×768 (464 DIP) and at 200 % on 1080p (492 DIP).
  - New `WindowFit` caps every window's size and minimum size to the work area before it is shown (unit-tested).
  - Main window minimum is now 800×420; Plot dialog minimum is 780×420 (its settings column scrolls).
- **Top bar at 960 DIP:** the action buttons squeezed the drawing tabs to a cut-off "Draw" fragment, hiding the close button and the + button. The tabs now move to their own row when they do not fit beside the actions (`MainWindow.Responsive.cs`).
- **Layer list at 492 DIP:** it shrank to nothing. The properties/layers split now has a minimum height for layers and a keyboard-operable splitter ("Resize properties and layers"). On windows under 600 DIP high the command history shows two lines instead of four.
- **Initial focus:** only New drawing focused a control on opening. Text input, Rename, Paragraph, Recovery, Report, Plot profiles, Plot and Page setup opened with nothing focused, so typing went nowhere until Tab was pressed. Each now focuses its first field; Plot and Page setup focus the first visible setting.
- **Esc in Plot and Page setup:** Esc did nothing. Cancel is now the dialog's cancel button and closes through the existing closing handler: a running plot is stopped first and the dialog stays open showing the outcome.
- **Unnamed elements:** the scroll bar page areas and the text box inside editable drop-downs had no accessible names. They now say "Page up/down/left/right", and the inner box takes its drop-down's name (for example "Plot scale").
- **Contrast** (WCAG 2.x; new `ThemeContrastTests` check every text colour against all four backgrounds in both themes):
  - Light accent was 4.05:1 on raised panels; #0B7A71 → #0A7068 (now ≥ 4.63).
  - Light selection was 3.71:1; #1F6FE0 → #1B61C3 (now ≥ 4.62).
  - Dark error was 4.49:1; #F16A75 → #F2707B (now ≥ 4.69).
  - Input boundaries (fields, drop-downs, dialog buttons, command line) were 1.3–1.7:1 against the panels. A new InputBorder colour gives ≥ 3:1: light #6B8297, dark #617C92.
  - Panel separators keep the quieter BorderColor; they are not control boundaries.

**Not verified / limitations**
- **Real scaling:** not tried. The machine stays at 125 %, and changing Windows scaling needs the user. The audit sets the DIP sizes those scales produce, and the canvas reads its pixel scale from WPF, but real 100/150/200 % sessions remain to be checked by hand.
- **Screen readers:** not tested with Narrator or any other.
- **Windows contrast themes** (High Contrast) are not followed: AxisCAD keeps its own dark or light palette, both meeting the ratios above. Recorded in D-035.
- **Multiple monitors:** `WindowFit` uses the primary monitor's work area; on a second monitor of a different size, a dialog can still be larger than that screen.
- **Dialogs not exercised by the audit:** Recovery, DXF report, Paragraph and Plot profiles. Their initial focus was set the same way but not checked by a run.

### Application icon, 2026-12-17
- **Design:** an original mark in AxisCAD's own palette: a dark rounded tile, two light drawing axes from an origin, and a teal construction line ending in an open square snap marker. It is not derived from any existing product's artwork.
- **Generation:** `scripts/make-icon.ps1` draws each size (16, 20, 24, 32, 40, 48, 64, 96, 128 and 256 px) separately, with strokes snapped to whole pixels. It writes `src/AxisCAD.Desktop/Assets/AxisCAD.ico` (PNG frames) and review sheets (`smoke-output/icon/`). The 16–32 px sizes were checked enlarged on light and dark backgrounds.
- **Where it is used:**
  - The executable (`ApplicationIcon`), and so every window's title bar and the taskbar.
  - The installer (`SetupIconFile`), the Apps entry (`UninstallDisplayIcon`) and `.axcad` files (`DefaultIcon` = `AxisCAD.exe,0`).
- **Evidence:**
  - The icon extracted from the Debug exe, the published exe and the setup exe matches the tile colour.
  - The running window's title bar shows it.
  - `scripts/package.ps1` was rerun: new installer SHA-256 d1773fbb…65b5, zip 7b9d47d6…c4e9.
  - The Windows Sandbox clean test was rerun on the new installer: **RESULT PASS, 28 checks, 0 failures**.

### Windows SDK projection redistribution (D-036), 2026-12-17
- **Finding:** the Windows SDK licence (section 2.a) together with Microsoft's REDIST list allow Microsoft.Windows.SDK.NET.dll to be shipped. That brings conditions AxisCAD cannot meet yet, notably end-user terms that protect the file, since AxisCAD has no licence.
- **Change:** no shipped assembly references the DLL (metadata scan), so the build no longer ships it.
  - The new MSBuild target `ExcludeUnusedWindowsSdkProjection` removes it from the output, the publish folder and AxisCAD.deps.json.
  - The new `ShippedAssemblyTests` (2 tests) guard both the absence and the references.
- **WinRT.Runtime.dll stays** (SkiaSharp references it). It is byte-identical to the file in Microsoft's MIT-licensed Microsoft.Windows.CsWinRT 2.2.0 package, which was downloaded from nuget.org to compare.
- **Evidence:**
  - Tests: 724, 723 passed, 1 skipped.
  - `scripts/package.ps1`: published-app smoke test PASS. Installer 67.6 MB (SHA-256 f629a74d…60ee), zip 96.2 MB (a1be33cd…3e3f), 448 files. These are the packages rebuilt after the notices update, which the Sandbox test also ran on.
  - Windows Sandbox clean test on the new installer: RESULT PASS, 28 checks, 0 failures.
  - UI scenario: RESULT PASS, including printing through Microsoft Print to PDF.
  - Accessibility audit: RESULT PASS.
- **Test harness fixes found on the way:**
  - The Sandbox test left its sandbox open, which locked artifacts\release and broke the next packaging run. It now closes the sandbox processes it started; `-KeepOpen` keeps them.
  - With Caps Lock on, simulated typing arrived with inverted case ("wALLS"), and the UI scenario failed two checks. Both UI scripts now invert letter case to compensate while Caps Lock is on, and never change the Caps Lock state.

### Interactive uninstall questions, Windows Sandbox, 2026-12-18
New `installer/sandbox/uninstall-prompts-test.ps1` (run with `scripts/sandbox-test.ps1 -Test UninstallPrompts`) answers the uninstaller's real dialogs through UI Automation inside the sandbox. Result on the current installer: **RESULT PASS, 42 checks, 0 failures** (00:11:26–00:13:06).
- **Each run:** silent install, then start and close AxisCAD so that %APPDATA%\AxisCAD and %LOCALAPPDATA%\AxisCAD exist, then an uninstall with no silent switches.
- **What is checked:**
  - The confirmation dialog appears.
  - Each question names its folder and says drawings are not affected.
  - "AxisCAD was successfully removed" is shown.
  - Program files and the Apps entry are removed.
  - A drawing in Documents is unchanged after every run.
- **Run A**, Enter at both questions: No had keyboard focus on both, and both folders were kept.
- **Run B**, Yes to preferences, No to recovery: only %APPDATA%\AxisCAD was removed.
- **Run C**, No to preferences, Yes to recovery: only %LOCALAPPDATA%\AxisCAD was removed.
- **Harness fixes along the way:**
  - Inno Setup's buttons appear to UI Automation as panes without a click action, so the test sends BM_CLICK to the button's own window.
  - A `tail` left running by my progress watcher on the host blocked the shared log; it was stopped, and the test is now watched only through its completion.
  - Closing only the Sandbox window left the VM shutting down, and the next launch attached to it ("The remote environment is logging off"). `scripts/sandbox-test.ps1` now refuses to start while a sandbox is running, stops its own sandbox with `wsb stop`, and empties the output folder instead of deleting it.

### Requirements gap scan and fixes, 2026-12-18
I checked every P0 and P1 requirement against the code and tests; the result is in `docs/REQUIREMENTS_STATUS.md`. Three gaps were found and fixed:
- **Display precision (DOC-02 P0, NFR-01; D-037).**
  - New PRECISION (PREC) command and a "Precision" row in the inspector when nothing is selected: decimal places 0–8 for metric and unitless drawings, smallest inch fraction 1/1–1/256 for feet and inches.
  - Saved in the drawing (native schema 6; schemas 1–5 open with the default). Display only: geometry is never rounded.
  - Tests: PrecisionTests; NativeFormatTests (round trip, schema 5 default, bad values refused).
- **Layer lineweight and plot flag could not be edited (LAY-01 P0; D-038).** Both were stored and plotted, but only DXF import set them. Now:
  - LAYER options LW, P and NP;
  - a Weight button and a Plt toggle in the layer panel;
  - the layer row shows the weight, and its accessible name includes "lineweight … mm" and "not plotted".
  - Tests: LayerAndPropertyTests.
- **Display lineweight (LAY-02 P1; D-038).**
  - LWT status-bar toggle, off by default and kept in Preferences.json. Weights are drawn at physical width, independent of zoom, capped at 12 DIPs.
  - Tests: SceneRendererTests (pixel widths at 100/125/200 %, sub-pixel weights stay hairlines, cap); PreferencesStoreTests.
- **Fixed on the way:**
  - The layer list no longer scrolls sideways: long names trim with an ellipsis (full text in a tooltip), so the row toggles stay visible.
  - Two test expectations were wrong and were corrected. A 5/32" value is a tie at 1/16" and rounds up to 3/16". The schema-3 layout test now expects the default precision.

**Evidence (this machine, 2026-12-18):**
- `dotnet test`: 754 tests, 753 passed, 1 skipped (the same UI-only test as before).
- `scripts/ui-scenario.ps1`: **RESULT PASS**, 128 checks. New checks:
  - PRECISION 32 shows "1/32 inch" in the inspector, and D restores "1/16 inch".
  - LAYER LW Walls 2 / NP: the layer row reads "lineweight 2 mm not plotted".
  - LWT is off by default and toggles from the keyboard (Space).
  - Canvas ink: 30,026 pixels with LWT off, 48,970 on, and 30,026 again after switching it off. Screenshot `24b-lineweights.png` shows the dashed walls and the room text drawn at 2 mm.
- `scripts/a11y-audit.ps1`: **RESULT PASS**, 44 checks. The first run failed one check: Tab did not reach the Plt toggle of a non-current layer row. That is the same by-design rule as the row's other toggles (arrow to the row, then Tab), so "plotted" was added to the audit's rule.
- `scripts/bench.ps1` with a new case: every layer weighted 0.25–1 mm, LWT on, 1600×1000 px at 125 %. Figures are from clean reruns; the first run was disturbed by other load (its hairline baseline was twice the usual).

| Scenario | 10,000: median / p95 | 100,000: median / p95 |
|---|---|---|
| Pan at extents, hairlines (LWT off) | 6.4 / 11.9 ms | 35.6 / 70.9 ms |
| Pan at extents, LWT on | 27.0 / 30.0 ms | 188.5 / 197.3 ms |
| Pan at 4× zoom, LWT on | — | 36.8 / 38.5 ms |
| Pan at 64× zoom, LWT on | — | 1.0 / 1.2 ms |

- With LWT on, 10k objects stay within the NFR-02 target (median ≤ 33 ms, p95 ≤ 50 ms).
- At 100k with everything visible, wide strokes cost about 190 ms a frame; zoomed in, the cost falls away. LWT is off by default, and this cost is listed as a known limitation.
- The 100k hairline p95 (70.9 ms) was higher than in the earlier M6 run (53.4 ms) and varies between runs on this machine.

**Packages rebuilt with these changes (2026-12-18):**
- `scripts/package.ps1`: published-app smoke test PASS.
- Installer 67.7 MB (SHA-256 aa4f96b1…87d9); zip 96.2 MB (54e33747…74e3). Unsigned.
- `scripts/sandbox-test.ps1 -Test Clean`: **RESULT PASS**, 28 checks:
  - no .NET and no internet in the sandbox;
  - per-user install with nothing registered machine-wide;
  - the fixture opens with 19 objects;
  - a vector PDF is written;
  - uninstall removes the program, shortcut, association and Apps entry, and keeps the drawing, the PDF and the preferences.
- `wsb list` was empty afterwards.

### Real display scaling (UI-02), 2026-12-18
The user allowed the display scale to be changed for this check. `scripts/display-scale-check.ps1`:
- changes the scale of the single display through the display-configuration API that Settings uses;
- confirms the new DPI from a fresh process;
- runs the accessibility audit and the UI scenario;
- always restores the original scale.

After every run a new process saw 125 % again. This display (1920×1080) is offered 100, 125, 150 and 175 % only, so **200 % cannot be tested here**; 175 % was used as the highest scale.

| Scale | UI scenario | Accessibility audit |
|---|---|---|
| 100 % | PASS, 130 checks | PASS, 45 checks |
| 125 % | PASS, 130 checks | Layout and names pass; keyboard sections skipped (VS Code held keyboard focus) |
| 150 % | PASS, 130 checks | as at 125 % |
| 175 % | FAIL at the layer Lck toggle (below), then aborted when focus left AxisCAD | as at 125 % |

**Bugs found and fixed:**
- **The main window opened partly off-screen at high scales.** At 175 % it was 44,44–1964,1040 on a 1920×1080 screen: WindowFit had made it as big as the work area but kept the default cascade position. It now opens centred (`WindowStartupLocation="CenterScreen"`). Verified: at 150 % and 175 % the window equals the work area, and at 100 % and 125 % it is centred. The audit now checks this on every start.
- **A click on a toggle in a partly visible layer row was lost.** Pressing the mouse scrolled the row into view, so the button was released over another control. This is reproducible at 175 % in two runs: Lck stayed off after the click, and the scenario then found every later object locked. Each layer row now ignores bring-into-view requests while a mouse button is down; keyboard navigation still scrolls. A first attempt on the ListBox had no effect, because the list's own ScrollViewer handles the request first. **The row-level fix is not yet verified in the app**: the diagnostic run could not get keyboard focus (see below).

**Test-harness changes:**
- The UI scenario now checks the Lck toggle's state after each click.
- The audit retries focus for about 5 s and logs which process held it (process name only). As a last resort it clicks AxisCAD's own title bar, and only if Windows reports that point as AxisCAD's window.
- The driver waits 10 s after each scale change.

**Why keyboard checks were skipped at first:** after a scale change, and later also at 125 %, VS Code stayed in the foreground and Windows refused to give it to AxisCAD. The scripts never send input to another application, so they skipped or stopped.

**Final run**, with VS Code minimised by the user. Every check passed; no check failed or was skipped, and 125 % was restored afterwards:

| Scale | UI scenario | Accessibility audit |
|---|---|---|
| 175 % | **PASS**, 130 checks | **PASS**, 45 checks |
| 150 % | **PASS**, 130 checks | **PASS**, 45 checks |
| 125 % | **PASS**, 130 checks | **PASS**, 45 checks |
| 100 % (earlier run) | **PASS**, 130 checks | **PASS**, 45 checks |

- The layer-row fix is verified at 175 %, where it failed before: the Lck toggle of Walls turns on, the locked line cannot be selected, and the toggle turns off again.
- At 150 % and 175 % the window opens exactly in the work area.
- 200 % is not offered on this display, so it remains checked only by the audit's layout pass at the window size 200 % gives (960×492 DIP).

**Packages rebuilt with the scaling fixes (2026-12-18, commit d874ce4):**
- `scripts/package.ps1`: published-app smoke test PASS.
- Installer SHA-256 a75b803c…7467; zip 07c9b5e2…3489. Unsigned.
- `scripts/sandbox-test.ps1 -Test Clean`: **RESULT PASS**, 28 checks; `wsb list` was empty afterwards.

### Original toolbar layout (2026-12-18, D-039)
The user asked for the window to look like a commercial CAD product's. Copying it is not allowed (CLAUDE.md), so the user approved an original tabbed toolbar built on common CAD patterns.

**What changed:**
- Header with quick-access buttons and the tabs Draft, Annotate, Output and View. The toolbar groups and icons are drawn for AxisCAD (`RibbonLayout`, `RibbonIcons`, `MainWindow.Ribbon.cs`).
- Current-layer and object-colour lists on the Draft tab. Linetype and lineweight are shown as ByLayer and disabled (D-033).
- The left tool rail is removed; drawing tabs have their own row.
- The command line floats over the drawing. `ViewTransform.Fit` keeps fitted views above it.
- The inspector is hidden by default. New preferences `showInspector` and `ribbonCollapsed` are written by `SavePreferences`.
- Narrow windows: groups drop their small-button labels until the page fits. Short windows (below 540 DIP high): the panels hide until a tab is clicked.

**Problems found and fixed while testing:**
- An endless layout loop (the app hung at full CPU). The scroll bar's height change re-triggered the label compaction; it now reacts to width changes only.
- Labels compacted when not needed: measuring the page directly returned cached sizes. The path from each label up is now invalidated before measuring.
- Fitted geometry sat under the floating command line, so the scenario's picks on the room's bottom wall hit the panel. Fixed in the view fit (above), with a new ViewTransformTests case.
- The inspector shown/hidden choice was not being saved. Now written by `SavePreferences`.
- `RibbonLayoutTests` caught two captions that were not part of their accessible names ("Edit pline", "Dim style"). Renamed.

**Test-harness changes:**
- Both scripts seed their private preferences with the inspector shown.
- The UI scenario predicts the fitted view above the command line, and counts ink only above it.
- Its `Find-Window` no longer scans the whole desktop. One such scan took 8.5 s with other large applications open, longer than the 8 s timeout, which made the plot step fail twice. It now searches top-level windows and AxisCAD's own windows.
- New scenario step: the Line button (pressed state while LINE runs), the Annotate tab, the Layer panel toggle, and hide/show toolbar.
- The audit looks the layer list up by automation id (the toolbar's "Layers" caption has the same name). Its essential controls now include the toolbar tabs, Line and the current-layer list, and it checks that the panels hide on short windows.

**Evidence (125 %, this machine):**
- Unit tests: 760 total, 759 passed, 1 skipped.
- UI scenario: **PASS**, 137 checks.
- Accessibility audit: **PASS**, 51 checks. Tab reaches all 81 focusable controls; essential controls are visible at all six small-screen sizes.
- Screenshots of both themes looked right.

**Not yet redone:** the 100/150/175 % scaled sessions.

**Packages rebuilt with the toolbar layout (2026-12-18, commit bdb4f1f):**
- `scripts/package.ps1`: published-app smoke test **PASS** (startup 3.0 s).
- Installer SHA-256 8f14a29a…169c; zip 7a5ec514…23d8. Unsigned.
- `scripts/sandbox-test.ps1 -Test Clean`: **FAIL**, three runs, at the install step: "An Application Control policy has blocked this file". The same test passed earlier today with the packages recorded under commit c5ca9e5.
- A diagnostic added to `installer/sandbox/clean-test.ps1` shows **Smart App Control is on inside the sandbox** (state 1), while it is off on the host (state 0, no host Code Integrity blocks). Smart App Control blocks unsigned files without cloud reputation, and the sandbox has no network.
- Why it passed earlier is not known; the sandbox image may have changed.
- **Consequence for release:** on PCs with Smart App Control on, the unsigned installer and AxisCAD.exe will be blocked. Code signing (a paid certificate; the user's decision) is the real fix. The clean-machine gate cannot pass in this sandbox until then.

### Toolbar property rows (2026-12-18)
- **Request:** the user's example showed colour, lineweight and linetype rows.
- **What changed:**
  - Each row has its own icon. The colour list shows a swatch and an R,G,B value; ByLayer's swatch shows the layer's colour.
  - "More colours…" opens a colour entry, and a colour not in the list appears as its own entry.
  - Linetype and lineweight show a line preview and stay ByLayer-only (D-033).
  - `PropertyEditor.TryParseColor` now accepts `R,G,B`. The LAYER and QSELECT prompts and the layer colour dialog mention it.
- **Evidence:**
  - Unit tests: 770 total, 769 passed, 1 skipped (10 new colour tests).
  - UI scenario: **PASS**, 140 checks. The new step picks 93,187,99 for a selection from the toolbar, sees #5DBB63 in the inspector, and undoes it with one Ctrl+Z.
  - Accessibility audit: **PASS**, 51 checks.
- **Packages:** not rebuilt for this change.

### Code signing preparation; unused OpenGL libraries removed (2026-12-18, D-040)
- **Signature scan:** of the 421 shipped executables and DLLs, 400 were validly signed (Microsoft .NET, WPF, SkiaSharp) and 21 were not: AxisCAD's 9, ACadSharp, and 11 OpenTK, GLWpfControl and glfw files. The installer is also unsigned.
- **Signing choice:** the user is an individual outside the USA and Canada. Microsoft Artifact Signing is open to individuals only in those two countries, so the option is an individual OV certificate with cloud signing, about US$100–250 a year. No decision or purchase yet.
- **Removal:** the 11 OpenGL files are unused and were removed from the build (D-040).
- **Evidence:**
  - Unit tests: 772 total, 771 passed, 1 skipped (2 new guards).
  - UI scenario: **PASS**, 140 checks. Accessibility audit: **PASS**, 51 checks. Both on the trimmed Debug build.
- **Packages:** rebuilding was first blocked by AxisCAD windows the user had opened from the publish folder. The user said it was only a test; the last window, with an unchanged drawing, was closed normally.
- **Rebuilt packages (commit d22c1a1):**
  - Published-app smoke test **PASS** (startup 2.8 s); publish folder 433 files.
  - No OpenTK, GLWpfControl or glfw files, and no OpenTK entry in AxisCAD.deps.json.
  - Unsigned executables/DLLs: 10 (AxisCAD's 9 and ACadSharp).
  - Installer SHA-256 84943b88…fd77 (67.0 MB); zip 96b03b82…4384 (95.0 MB). Both unsigned.

### Blocks from drawing files and built-in symbols (2026-12-18, D-041)
- **Request:** the user asked whether blocks can be added, then approved inserting a drawing file as a block and a small library of original symbols.
- **What changed:**
  - `IncomingBlock` (AxisCAD.Commands) merges another drawing's model objects into the current drawing as a block: units converted, layers and styles matched by name (the drawing's own records win), nested blocks reused or added, the source origin as base point.
  - `InsertCommand` accepts an incoming block: the definition, anything it needs, and the first reference are one transaction, and cancelling adds nothing.
  - `SymbolLibrary`: 8 original millimetre symbols (Door 800, Door 900, Double door 1500, Window 1200, North arrow, Bed 1500 x 2000, WC, Washbasin). New command SYMBOL (SYM).
  - New window command INSERTFILE (.axcad only), and Annotate › Blocks buttons **From file** and **Symbols** (a menu), with their own icons.
- **Evidence:**
  - Unit tests: 785 total, 784 passed, 1 skipped (13 new in IncomingBlockTests). Every symbol is checked as a valid drawing and inserted into mm, m, ft and unitless drawings.
  - UI scenario: **PASS**, 148 checks. New steps: the Symbols menu places the North arrow at 3',3' in the feet drawing and Ctrl+Z removes it; INSERTFILE places the saved room drawing as one block and Ctrl+Z removes it. Screenshots 25d-symbol and 25e-insert-file were inspected: the arrow is drawn at its real size, and the whole room appears as one copy.
  - Accessibility audit: **PASS**, 51 checks.
- **Limits:** DXF and DWG files cannot be inserted as blocks (open and save as `.axcad` first); no symbol folder or palette; no attributes.
- **Packages:** not rebuilt for this change.

### Vector PDF import (2026-12-18, D-042)
- **Request:** the user asked for PDF import and approved shipping PdfPig (Apache-2.0) for it.
- **What changed:**
  - New project AxisCAD.IO.Pdf: `PdfImporter` (page count, import with page, scale, size and object limits, cancellation) and `PdfPageConverter`. The converter turns paths into lines, polylines, arcs, circles and solid hatches, and words on one baseline into text. A `PdfImportReport` lists what was changed or left out.
  - `IncomingBlock.KeepAsBlock`: incoming content can be placed as separate objects; INSERT does that as one undo step.
  - Desktop: PDFIMPORT (PDFIN), an **Import PDF** button on the Output tab, a dialog for the page, scale and "keep as one block", the import on a worker (Esc cancels), the report before placing, then the insertion point.
  - Licensing: `licenses/PdfPig-0.1.16-LICENSE.txt` and `-NOTICES.txt` from the upstream tag v0.1.16, a THIRD_PARTY_NOTICES row, and a new test that every third-party DLL in the app output is named in the notices.
- **Finding:** PdfPig already applies a page's /Rotate to the coordinates it returns. The first version rotated a second time and the rotated-page test caught it. A probe confirmed PdfPig's behaviour for 0/90/180/270°, and the converter now uses its coordinates as they are.
- **Evidence:**
  - Unit tests: 799 total, 798 passed, 1 skipped (17 new):
    - 12 PdfImportTests, including all four page rotations, and a round trip in which a drawing plotted at 1:50 by AxisCAD's own PDF writer is imported at 1:50 with its line, circle and arc back at real size;
    - 1 loose-placement command test;
    - 1 notices test.
  - Lock files changed only to add PdfPig 0.1.16 and the project references.
  - UI scenario: **PASS**, 152 checks. The new step imports the layout PDF plotted earlier in the run through the real file dialog and import dialog. It placed 40 objects on the layers PDF geometry, PDF fills and PDF text, and one Ctrl+Z removed them. The first attempt aborted before sending any input because Windows was locked (the lock screen had focus); the rerun after unlocking passed. Screenshots 25f-pdf-dialog and 25g-pdf-import were inspected.
  - Accessibility audit: **PASS**, 51 checks.
- **Not checked:** PDFs from other programs (no sample files in the repository). The tests use PdfPig's writer and AxisCAD's plotter. Real CAD PDFs with optional-content layers, stroked fonts or unusual page boxes may convert less cleanly; the report shows what happened.
- **Packages:** not rebuilt for this change; the next package build ships 7 more DLLs (UglyToad.PdfPig*), all unsigned third-party files.

### PDF import checked on the user's own PDFs (2026-12-18, D-042)
- The user pointed to two PDFs on their desktop. They were read only; the converted copy and screenshot are in the session scratch folder, not in the repository.
- **Drawing1-Model.pdf:** 16 lines, nothing changed or left out.
- **test 1.pdf**, a ground-floor plan exported from another CAD program:
  - The first run created 4,489 objects. Left out were 561 zero-length paths and 31 closed paths with two vertices. 99 fills came in as outlines.
  - A probe of the 561 showed round-capped zero-length strokes: dots.
  - The failing fills were several triangles in one path touching at their tips (arrowheads), which one hatch cannot hold.
- **Fixes:**
  - Dots become points.
  - A path that goes there and back becomes a line.
  - A fill that fails as one hatch is tried as one hatch per shape.
  - Regression test: `Touching_fills_lines_drawn_there_and_back_and_dots_all_come_in`, built on a hand-written PDF page.
- **After the fixes:** 5,285 objects in about 0.3 s (2,731 lines, 803 polylines, 682 arcs, 62 circles, 561 points, 231 texts, 215 solid fills), nothing left out. Changed: dots, text style and 3 free-form curves.
- **Screenshot inspected** (the converted page opened in AxisCAD): walls, rooms, furniture, grid bubbles, dimensions and the title block text are all in place and readable.
- **Unit tests:** 800 total, 799 passed, 1 skipped.

### Five more object snaps and the OSNAP checklist menu (2026-12-18, D-043)
- **Request:** the user compared AxisCAD's snaps with a common CAD checklist and asked for all the missing ones and the menu. Nine of 14 were present before.
- **Added:** Insertion, Geometric centre, Apparent intersection, Extension and Parallel, with their own markers. A checklist menu on the OSNAP status button (right-click or Shift+F10). OSNAP options INS, GCE, APP, EXT, PAR.
- **Fix found by the UI scenario:** Shift+F10 was taken by the F10 polar toggle, so the menu could not open from the keyboard. Now only plain F10 flips polar.
- **Evidence:**
  - Build: 0 warnings, 0 errors.
  - Unit tests: 807 total, 806 passed, 1 skipped (7 new in MoreSnapTests).
  - UI scenario: **PASS**, 158 checks. The new step opens the menu with Shift+F10, finds 14 snaps (Insertion on, Extension off), and ticks Extension on and off with the status line following. The first run also failed the VPSCALE step because keystrokes were dropped ("VPS" arrived instead of "VPSCALE"), with the driver PDF check failing as a result. The rerun passed it unchanged.
  - Accessibility audit: **PASS**, 51 checks.
- **Not checked by hand:** Extension, Parallel and Apparent intersection with a real mouse in the running app. They are covered by unit tests of the snap engine, and the marker drawing code is not exercised by an automated test.

### Leaders (2026-12-18, D-044)
- **Request:** the user showed a CAD Leaders panel and approved leaders with notes, leader styles, add/remove leader lines, edits and DXF; lining up and merging leaders were left for later.
- **Added:** `LeaderEntity` and `LeaderStyle` (model), MLEADER, MLEADERADD, MLEADERREMOVE, MLEADERSTYLE, TEXTEDIT for notes, grips, stretch, explode, match properties, inspector rows, insert-from-file and units-change handling, native schema 7 (written only when leaders are used), DXF import of MULTILEADER and LEADER, and DXF export as lines, a filled arrow and text (reported). Toolbar: an Annotate › Leaders group with Leader, a current leader style list, Style, Add leader and Remove leader.
- **Evidence:**
  - Build: 0 warnings, 0 errors.
  - Unit tests: 828 total, 827 passed, 1 skipped (21 new: LeaderTests 7, LeaderCommandTests 9, LeaderFormatTests 5).
  - UI scenario: **PASS, 164 checks**, including the new step: Annotate tab, Leader button, two points typed, a two-line note entered in the editor, the leader selected by clicking its landing, contents checked, one Ctrl+Z removes it. The screenshot shows the arrow at the room corner and the note to the left of the landing.
  - The Save As step now waits up to 10 s for the file instead of 1 s: two runs failed there although the file was saved (a diagnostic run showed "Saved" in the status bar just after the old pause).
  - After the last change (Style button moved beside the style list, which was renamed "Current leader style" so it no longer shares the button's accessible name), the scenario was run again: **PASS, 164 checks**, including that Add leader, Remove leader and Leader style are shown. Two earlier reruns had stopped for reasons outside the change (lost keystrokes at the first command, then another application in the foreground).
  - Accessibility audit: **PASS**, 51 checks.
- **Not checked:** MULTILEADER files from other CAD programs (the import test uses a file written by ACadSharp); how other programs show AxisCAD's exported leader pieces.

### Comparison with CADCraft and group 1: dimensions (2026-12-19, D-045)
- **Request:** "check the cad craft opened. Is all the function are available as of cadcarft", then "all". CADCraft's tool list was read from its open window through UI Automation (no input sent to it). Missing in AxisCAD, by group:
  1. Dimensions: arc length, ordinate, baseline, continue, quick dimension, align leaders. **Done (this entry).**
  2. Drawing basics: spline, revision cloud, donut, wipeout, lengthen. Pending.
  3. Text and blocks: table, find and replace, block attributes, block editor. Done (see below).
  4. Drafting aids: object snap tracking, dynamic input, isometric drafting, transparency, annotation scale. Pending.
  5. Region, boundary, gradient fill, batch publish, attaching drawings and images. Pending.
  6. Parametric constraints. Pending; a large separate piece of work.
  - Left out: 3D modelling and Orbit (AxisCAD is 2D). Share is also left out: it is a cloud service, and AxisCAD makes no network requests (CLAUDE.md).
- **Added:** arc length and ordinate dimension kinds (drawing, transforms, associativity, grips, stretch, native schema 8, DXF read and write), DIMARC, DIMORDINATE, DIMBASELINE, DIMCONTINUE, QDIM, MLEADERALIGN, and the ⌒ glyph. Toolbar: Quick dim (large), Arc length, Ordinate, Baseline and Continue in Annotate › Dimensions; Align in Annotate › Leaders.
- **Evidence:**
  - Build: 0 warnings, 0 errors.
  - Unit tests: 841 total, 840 passed, 1 skipped. 13 are new: MoreDimensionTests 4, MoreDimensionCommandTests 7, MoreDimensionFormatTests 2. The DXF test also reads the exported ordinates with IxMilia.
  - UI scenario: **PASS, 169 checks**. The new step checks that the six new buttons are shown, draws an ordinate from the Ordinate button (history "Ordinate dimension: 16'-0""), continues it with the Continue button, and removes both with two Ctrl+Z. The first run stopped at the second step: the RECTANG keystrokes were lost, so the room was never drawn and the later checks failed as a result. The rerun passed unchanged.
  - Accessibility audit: **PASS**.
  - Drawing checked by eye: a throwaway test (deleted afterwards) rendered an arc length dimension, X ordinates with straight and jogged leaders, and a baseline stack through the real renderer to a PNG. The ⌒ glyph in front of the value read as a stray mark, so the arc sign is now drawn above the value. The rest drew as intended.
- **Not checked:** arc length and ordinate DXF output in another CAD program. In the app itself, the new dimensions were only partly in view in the scenario screenshot.

### Group 2: spline, donut, revision cloud, wipeout and lengthen (2026-12-19, D-046)
- Added SPLINE (fit and control-vertex methods, open or closed), DONUT, REVCLOUD (rectangle, polygon, object), WIPEOUT (points, polyline, frames on/off) and LENGTHEN (delta, percent, total, dynamic). All five are on the Draft tab.
- New objects: `SplineEntity` (B-spline/NURBS) and `WipeoutEntity`; a new `MaskPart` display part, painted in the background colour on screen and white in plots. The `.axcad` file format moves to schema 9, used only for drawings that contain these objects.
- DXF: SPLINE import and export. A wipeout is not imported (reported); it is exported as its outline (reported).
- Tests added: 6 model, 7 command, 2 file-format (one read by IxMilia), 1 rendering pixel check, 1 plot check, and 1 DXF import of a spline written by IxMilia. The DXF test for unsupported objects now uses 3DFACE.
- UI scenario: PASS, 174 checks, including drawing a spline through four points and checking its inspector rows. Accessibility audit: PASS.
- Checked by eye in an offscreen render (the test was deleted afterwards): the cloud bulges outward, the donut is a ring (or a disc with inside 0), the wipeout hides the lines behind it, and the splines are smooth.
- Not done: freehand clouds; trim, extend, offset, break and join on splines; the Angle option of LENGTHEN; wipeout DXF import. Spline output has not been opened in another CAD program.

### Group 3: tables, find and replace, block attributes, block editor (2026-12-19, D-047)
- Added TABLE and TABLEDIT, FIND, ATTDEF and ATTEDIT (INSERT now asks for attribute values), BEDIT and BCLOSE. All are on the Annotate tab.
- New objects: `TableEntity` and `AttributeDefinitionEntity`; block references store attribute values. The `.axcad` file format moves to schema 10, used only when a drawing has attributes or tables. DXF: ATTDEF and ATTRIB both ways; tables are exported as lines and text (reported).
- The block editor opens a block in its own tab; Save merges it back as one undo step, carrying over layers and styles that were added or changed.
- Bug found by the UI scenario and fixed: BEDIT switched tabs while the command was still handling its input. The tab switch cancelled the command, and the engine then hit a null reference (an unhandled-error dialog that also blocked exit). The editor now opens after the input is handled, and the engine tolerates a command cancelled during its own input. A regression test covers the engine side.
- Tests added: AttributeCommandTests (6), TableFindCommandTests (6), BlockEditorTests (4), AttributeFormatTests (2, read back by IxMilia). The ribbon test now knows BCLOSE.
- Full suite: 877 tests, 876 passed, 0 failed, 1 skipped (the same skip as before). UI scenario: PASS, 191 checks (table with cells, FIND, ATTDEF, BLOCK, INSERT with a value, BEDIT, Ctrl+S, BCLOSE, undo; clean exit). Accessibility audit: PASS.
- Not done: merged table cells, formulas and inserting rows mid-table; per-reference attribute positions; dynamic blocks; recovering the table structure from DXF ACAD_TABLE (it imports as a block of lines and text). Attribute and table output has not been opened in another CAD program.

### Group 4: object snap tracking, dynamic input, isometric drafting, transparency, annotation scale (2026-12-19, D-048)
- Status bar: OTRACK (F11, off by default), DYN (F12, on by default), ISO (F5 moves to the next plane) and an Anno button showing the annotation scale. All are kept in the preferences, except the annotation scale, which belongs to the drawing.
- Object snap tracking picks up snap points by resting on them and follows horizontal/vertical, polar or isometric guides, preferring crossings. A typed distance on a guide is measured from the tracked point.
- Dynamic input shows the prompt and the typed input, or the distance and angle, in a box beside the pointer. It is display only.
- ISODRAFT: ORTHO along the plane's axes, isometric grid snap and grid, a crosshair that follows the plane, and ELLIPSE › Isocircle.
- Transparency on objects (inspector) and layers (layer panel button), drawn on screen and not plotted. DXF code 440 and the layer `AcCmTransparency` extended data, both ways.
- ANNOSCALE and annotative text, dimension and leader styles (option AN). Dimensions and leaders carry a size factor; changing the scale resizes annotative model-space objects in one undo step.
- `.axcad` schema 11, used only when a drawing uses one of these.
- Tests added: TrackingIsometricTests (5), TransparencyCommandTests (2), TransparencyFormatTests (3, read back by IxMilia), TransparencyRenderingTests (2), AnnotationScaleTests (4), AnnotationFormatTests (2).
- Full suite: 895 tests, 894 passed, 0 failed, 1 skipped (the same skip as before). UI scenario: PASS, 205 checks (F11, F12 with the box beside the pointer read back, ISO and F5, an isocircle, 50 % transparency from the inspector, the Anno button setting 1:50; clean exit). Screenshots 26a (dynamic input) and 26b (isometric grid and isocircle) checked by eye. Accessibility audit: PASS.
- Not done:
  - Several scale representations per annotative object, one per viewport scale.
  - Plotting transparency.
  - Tab-separated length and angle fields in dynamic input.
  - Writing the annotative flag to DXF.
- Object snap tracking with the mouse is covered by unit tests. The UI scenario only toggles it, because its pointer positions come from an older view and are not exact enough for tracking.

### Group 5: regions, boundary, gradient fills, attached drawings and pictures, publish (2026-12-19, D-049–D-053)
- REGION, UNION, SUBTRACT, INTERSECT and BOUNDARY on a new planar arrangement of curves (`CurveArrangement`). HATCH by internal point now uses it too, so it fills areas enclosed by crossing objects (not associative); a single closed object with islands stays associative.
- GRADIENT and the gradient hatch pattern: linear, cylinder and radial, on screen, in PDF (shadings) and on Windows printers.
- Attached drawings (XATTACH, XREF list, reload, bind, detach) as external blocks loaded from their files, with dependent `name$` layers and styles, nested up to 8 levels.
- Attached pictures (IMAGEATTACH, IMAGE list, reload, detach, frames), drawn from their files and embedded in PDF output. A missing picture shows as a crossed box on screen and on paper.
- PUBLISH: a dialog that writes the sheets of one or more drawings as pages of one PDF, in the background with Cancel and no partial file.
- `.axcad` schema 12, used only when a drawing has one of these.
- DXF:
  - Gradient hatches go both ways. ACadSharp drops gradient true colours on reading, so `DxfGradientColors` reads them from the file text.
  - IMAGE is imported. On export a picture is written as its frame and reported, because ACadSharp 3.8.67 rejects IMAGE ("Invalid entity RasterImage") and writes IMAGEDEF without the file name.
  - A region is written as its boundary and an external reference as an ordinary block; both are reported.
  - A DXF REGION is refused on import with its own message.
- Problems found and fixed while testing:
  - `HatchPattern.Solid` was created before its default gradient colour was set, which broke the hatch round trip.
  - BIND accepted a reference whose reload had failed.
  - A missing picture was silently left out of plots.
  - The publish dialog's list was not themed.
- Behaviour change: the UI scenario's internal-point hatch at 7',8' used to fill the whole circle and ignore the wall line through its centre. It now fills the half above the line (6.28 sq ft, not associative), as boundary detection in CAD normally works. The scenario was updated to match.
- Tests added:
  - CurveArrangementTests (8)
  - RegionCommandTests (9)
  - AttachmentCommandTests (8, with a fake file host)
  - AttachFormatTests (5; the DXF image import fixture adds a hand-written IMAGE to a file ACadSharp wrote)
  - AttachPlotTests (8 cases, PDF read back by PdfPig)
  - AttachRenderingTests (5)
- Results:
  - Full suite: 938 tests, 937 passed, 0 failed, 1 skipped (the same skip as before).
  - UI scenario: PASS, 217 checks. It covers the new toolbar groups, BOUNDARY as a polyline, its refusal of an open area and BOUNDARY as a region, GRADIENT by internal point, and PUBLISH writing a PDF with a shading.
  - Screenshots 11, 27a, 27b and 27c were checked by eye.
  - Accessibility audit: PASS, 51 checks. It does not open the publish dialog.
- One scenario check was made robust: the 5-minute autosave message once replaced the F11 status text at the moment it was read.
- Not done or limited:
  - Hatch areas bounded by part of an ellipse are refused.
  - Regions transform only uniformly.
  - Attached files are read on the UI thread.
  - No clipping, fade or brightness for pictures, no xref clipping, overlay or in-place editing, and no sheet-set files.
  - IMAGEATTACH and XATTACH need a file dialog, so the UI scenario covers them only through command tests with a fake host, not end to end.
- [Discrepancy] PROJECT_REQUIREMENTS.md §9 puts raster underlays and full external references out of scope for the initial release. They were built at the user's later instruction (D-051, D-052).

### Group 6: parametric constraints (2026-12-19, D-054)
- Approved by the user as a major architectural change outside the first-release scope ("yes"). [Discrepancy] PROJECT_REQUIREMENTS.md §9 lists parametric constraints as out of scope; recorded in D-054.
- Model: `DrawingState.Constraints` (geometric and named dimensional constraints on parts of lines, circles, arcs, polylines and points). A weighted minimum-norm Gauss–Newton solver (`NonlinearSolver`) solves each connected group. `Transaction.Commit` enforces the constraints on every edit before associative dimensions update, so the edit and what follows it are one undo step. Conflicting, over-constraining and fully blocked edits are refused with a message and change nothing. `ConstraintMaking` adds a constraint oriented to the current geometry and measures dimensional values.
- Commands: GEOMCONSTRAINT (GC) and ten GC commands, DIMCONSTRAINT (DCON) and six DC commands, PARAMETERS (PAR), DELCONSTRAINT, AUTOCONSTRAIN, CONSTRAINTBAR (CBAR). Each new constraint reports the degrees of freedom left.
- Display: screen-size markers and "name = value" labels in their own theme colour, never plotted; a Show toggle on the new Parametric tab and a saved preference. The properties panel (and therefore LIST) shows each object's constraints.
- Files: `.axcad` schema 13 only when a drawing has constraints. DXF export reports them as not written.
- Problems found and fixed while testing:
  - Objects on locked layers were treated as "held", which would have refused ordinary edits; they now simply never move.
  - The first object a new constraint names drifted under a heavy weight; a stricter first phase now holds it exactly.
  - DCANGULAR and PARAMETERS converted degrees to radians twice (the parser already returns radians), so a typed 90 became 0.03°.
  - The Show toggle reacted only to Click, which UI Automation's Toggle (screen readers, voice control) does not raise; it now follows Checked/Unchecked.
  - Marker boxes were drawn on whole-pixel coordinates and blurred; they are now drawn on pixel centres.
  - The large Parameters button wrapped its caption; it is now a small button.
- Tests added: NonlinearSolverTests (5), ConstraintSolvingTests (10), ConstraintCommandTests (8), ConstraintFormatTests (8: schema 13 round trip, older schema refused, damaged kind, part and names, missing object, DXF report), ConstraintRenderingTests (3).
- Results:
  - Full suite: 972 tests, 971 passed, 0 failed, 1 skipped (the same skip as before).
  - UI scenario: PASS, 227 checks. The new Parametric step draws two lines, then runs GCHORIZONTAL, GCCOINCIDENT, DCALIGNED 12' and PARAMETERS d1=15'. It hides and shows the markers, which takes canvas ink from 4630 to 3187 pixels and back, and ends with DELCONSTRAINT All.
  - Screenshot 28a was checked by eye: the markers and the d1 = 15'-0" label are drawn beside the constrained lines.
  - Accessibility audit: PASS, 51 checks.
- Not done or limited: expressions between parameters, user parameters, reference (driven) constraints, constraints inside blocks, ellipse and spline constraints, symmetric and smooth constraints, converting dimensions into constraints, inferring constraints while drawing, and DXF parametric data. A connected group is limited to 600 unknowns, and AUTOCONSTRAIN to 150 objects.
- Seen but not changed: the layer panel toggle on the toolbar also reacts only to Click, so UI Automation's Toggle does not open the panel. This predates group 6.

### Installers rebuilt as 1.0.0-rc.2 (2026-12-19)
- The version went from 1.0.0-rc.1 to 1.0.0-rc.2, because the rc.1 packages already existed under that name and the new ones contain groups 1–6 and the other additions after rc.1. The numeric file version stays 1.0.0.0, so rc.2 installs over rc.1.
- `scripts/package.ps1`: clean self-contained publish of commit d6d7265 (444 files). The published-app smoke test passed, with a startup time of 4.6 s. The exe reports product version 1.0.0-rc.2. The screenshot was checked by eye and shows the Parametric tab.
- Packages in `artifacts/release` (unsigned):
  - AxisCAD-1.0.0-rc.2-win-x64-setup.exe, 68.3 MB, SHA-256 de60ced9c5dee2bfac6303f81a40d8bcda854b2147804359dd61fab860f02fe7
  - AxisCAD-1.0.0-rc.2-win-x64.zip, 97.2 MB, SHA-256 f3699d86c5c5c4450c1440c1f56da132d14cd516c431d9d868df71b6a19359f8
- `scripts/sandbox-test.ps1 -Test Clean` on the rc.2 installer (08:21, Sandbox on Windows 10.0.26100): **FAIL** at the install step, as on 2026-12-18. The earlier steps passed: no .NET, no network, and the installer hash matches SHA256SUMS.txt. Then "An Application Control policy has blocked this file". Smart App Control is on inside the Sandbox (state 1), and Code Integrity event 3033 says the installer "did not meet the Enterprise signing level requirements". The Sandbox closed itself afterwards. Only code signing will fix this. The uninstall-prompts test was not run, because it needs the install to succeed first.
- Install test on the user's own PC instead (08:27, Windows 10.0.26300, Smart App Control off), with the user's approval. The script is an adaptation of `installer/sandbox/clean-test.ps1` without the no-.NET and no-network checks. It sends keys only while AxisCAD is in front, and backs up and restores the user's Preferences.json. **RESULT PASS, 29 checks:**
  - The installer hash matches.
  - Silent per-user install: version 1.0.0-rc.2, licences, samples, Start menu shortcut, and the `.axcad` association for the current user only. Nothing is registered machine-wide.
  - The sample opens by association in the installed copy (window up in 1.7 s), with 19 objects in inches and the Parametric tab present.
  - PLOT writes a vector PDF.
  - The drawing is unchanged after closing.
  - Silent uninstall removes the program, shortcut, association and Apps entry, and keeps the drawing, the PDF, preferences and the recovery folder.
  - Afterwards nothing of the test was left installed, and Preferences.json matched the backup.
- This is not a clean-machine result, because this PC has .NET installed; the self-contained claim rests on the rc.1 Sandbox runs.
- The first run failed 2 checks: the object count and units were read from the properties panel, which is hidden by default since the toolbar change. The test now opens it with PROPERTIES first. `installer/sandbox/clean-test.ps1` had the same weakness (not reached in the Sandbox since then) and got the same fix.

### Layer panel toggle works with screen readers (2026-12-19)
- The toolbar's Layer panel and Properties panel toggles reacted only to Click. UI Automation's Toggle, which Narrator and voice control use, flips the button without raising Click, so the button changed state but the panel did not. The toggles now follow Checked/Unchecked. A guard keeps the sync of both buttons from looping.
- UI scenario: 2 new checks toggle the panel through the UI Automation Toggle pattern, alongside the existing keyboard (Space) checks. **PASS, 229 checks.** Accessibility audit **PASS, 51 checks.** Unit tests: 972, 971 passed, 1 skipped.
- Still Click-only at the time: the nine status-bar toggles and the toolbar's tool buttons (fixed next, below).

### Status-bar toggles and tool buttons work with screen readers (2026-12-19)
- The nine status-bar toggles (GRID, SNAP, ORTHO, POLAR, OSNAP, OTRACK, DYN, ISO, LWT) and every toolbar tool button (Line, Circle, …) are now a `ClickToggleButton`. Its UI Automation Toggle takes the same path as a mouse click or Space: the button flips and raises Click. Before, Narrator or voice control flipped the button without anything happening.
- Their handlers flip a setting or start/cancel a command, then resync every button from the settings. Checked/Unchecked would have fired again on that resync, so the click path is used instead of changing the handlers. Appearance is unchanged: the button keeps ToggleButton's default style and its explicit styles.
- UI scenario, 6 new checks through the UI Automation Toggle pattern:
  - LWT on widens the walls (ink pixels).
  - GRID off and on, confirmed by the status bar's "Grid off" and "Grid on".
  - The Line button starts LINE, and a second Toggle cancels it.
- Results: UI scenario **PASS, 235 checks**. Accessibility audit **PASS, 51 checks**. Unit tests: 972, 971 passed, 1 skipped.

### Installers rebuilt again as 1.0.0-rc.2 with the screen-reader fixes (2026-12-19)
- Rebuilt from commit cfcfdbe, which adds the layer-panel, status-bar and tool-button screen-reader fixes. The version stays 1.0.0-rc.2, because the earlier rc.2 packages were never shared. They are replaced, and the checksums recorded for them above (de60ced9…, f3699d86…) no longer match the files in `artifacts/release`.
- `scripts/package.ps1`: clean self-contained publish (444 files). The published-app smoke test passed, with a startup time of 4.3 s. Product version 1.0.0-rc.2+cfcfdbe. The screenshot was checked by eye: the status bar and toolbar look as before.
- Packages (unsigned):
  - AxisCAD-1.0.0-rc.2-win-x64-setup.exe, 68.3 MB, SHA-256 eac2a8fee59a7e5a07db684adf80e10337c79a36559e5cef2faf4f293a4c7fb5
  - AxisCAD-1.0.0-rc.2-win-x64.zip, 97.2 MB, SHA-256 23fe3d38f93fc7eb6764afafe489c2061deae6f582ebb993381af020c57e01c6
- Sandbox test not rerun: Smart App Control blocks the unsigned files until they are signed.
- Install test on the user's PC (same script as before), with the user's approval:
  - **First run (14:36): FAIL.** The install checks passed. Then a second AxisCAD, the build in `artifacts\publish\win-x64`, which the test did not start, opened a window one second before the sample's double-click. The test took that window for the installed copy and sent PLOT and PROPERTIES to it. The installed copy, still running, kept the uninstaller from removing its program files.
  - **Cleanup:** the installed copy the test opened was closed, and its 74 leftover program files were removed. The publish-folder window had already closed when checked. The only preferences change (showInspector, from the PROPERTIES sent by the test) was put back from the backup.
  - **Script fix:** it now uses only a window started from the installed folder after the double-click, and stops before any input if another AxisCAD is running.
  - **Rerun (14:39): RESULT PASS, 29 checks.** The installed copy (rc.2+cfcfdbe) opened the sample by association in 1.8 s, with 19 objects in inches and the Parametric tab. PLOT wrote a vector PDF. The silent uninstall removed everything and kept drawings, the PDF, preferences and the recovery folder. Afterwards nothing was installed, no AxisCAD was running, and Preferences.json matched the backup.

### Screen-reader walk (2026-12-19)
- Requested: "check the app with Narrator". Narrator's speech cannot be captured as text, so this is not a Narrator check by ear. A script walked the Debug build with the keyboard and recorded, for each stop, what Narrator reads from UI Automation (name, role, state, value, help text). It used private preferences and sent keys only to AxisCAD.
- Good:
  - Every one of the 91 Tab stops in the main window has a name and role.
  - Toggles report on and off; selected layers and tabs report "selected".
  - Fields report their values, and buttons have help text with the command and its shortcut ("Undo Rectangle (Ctrl+Z)").
  - The PLOT dialog starts on its first field and cycles through 15 named stops.
- Problems found:
  1. **Command prompts, results and errors are not announced.** Nothing in the app is a live region (no `LiveSetting`, no live-region or notification events). After typing LINE, focus stays in the command line and "Specify first point:" appears only as separate text. A wrong entry's message ("'abc' is not a point…") is also not read. In a command-line program this is the main barrier for a screen-reader user.
  2. **Tab order runs from the command line to the properties panel, the layers, the status bar, the quick-access buttons, the toolbar and the drawing tabs, then the canvas** (91 stops per cycle). Reaching the toolbar takes about 40 Tabs, and there is no F6-style jump between areas.
  3. **The drawing itself is not exposed:** the canvas is one pane with no child elements. LIST, the properties panel and the measuring commands are the only ways to learn what is drawn. This is expected for a CAD canvas, but it is not described anywhere.
  4. Smaller issues:
     - The properties-panel help text "Points accept x,y or @dx,dy…" is also given for non-point fields (Snap spacing, Linetype scale, Precision, Annotation scale).
     - Toolbar tabs are radio buttons ("Draft tab, radio button, selected") rather than tab items.
- Not done: listening to Narrator itself (needs the user), and Narrator with dialogs other than PLOT.

### Screen-reader announcements (2026-12-19, D-055)
- Fixes problem 1 of the walk above. Prompts, results, errors and status-bar messages are read out through one hidden live region. Messages from one input are combined; errors are assertive.
- New `AnnouncementQueue` (Desktop) with 3 unit tests: combining, assertive on error, and dropping repeats and blanks.
- UI scenario step "Screen-reader live region" adds 5 checks. They read the region's text:
  - the grid toggle gives "Grid on.";
  - LINE gives "Specify first point:", without the typed command;
  - "abc" gives the error;
  - "0,0" gives the next prompt;
  - Esc gives "*Cancel*. Select objects or type a command.".
- Results: build clean; tests 975 (974 passed, 1 skipped, the same skip as before); UI scenario PASS with 241 checks; accessibility audit PASS.
  - The first scenario run failed at the new step's final Esc (an out-of-date canvas reference in the script, not the app). The script now looks the canvas up again.
- Limits:
  - After an error, the unchanged prompt is not repeated; the error text says what to type.
  - The event itself, and LiveSetting, cannot be observed from PowerShell 5.1's UI Automation client.
  - Not listened to with Narrator by ear.
  - The rc.2 installers predate this change.

### Keyboard areas: F6 and grouped Tab stops (2026-12-19, D-056)
- Fixes problem 2 of the walk.
  - Rows of buttons are one Tab stop each, with the arrow keys moving along them (new `ArrowNavigation`).
  - In the layer list, only the highlighted layer's toggles are Tab stops.
  - F6 and Shift+F6 move round 9 areas and announce each one.
  - The layer list's toggles now respond to UI Automation's Toggle; before this, only the button flipped.
- Tests: `ArrowNavigationTests` adds 10 cases. The full suite has 985 tests: 984 passed, 1 skipped (the same skip as before).
- UI scenario: a new step "Keyboard" adds 10 checks; PASS with 251 checks. The step checks that:
  - one Tab cycle is 28 stops (91 before);
  - Line is 22 Tabs from the canvas;
  - one layer's toggles are in the cycle;
  - grouped buttons are not separate stops;
  - F6 goes to the command line and announces "Command line.";
  - the F6 cycle comes back to the drawing in 9 presses and lands on the active tabs and the highlighted layer;
  - Shift+F6 goes to the drawing tabs;
  - Right moves inside quick access and Tab leaves it;
  - UIA Toggle on "Layer 0 plotted" edits the layer, shown by Undo naming "Do not plot layer 0", and Toggle again restores it.
- Accessibility audit: PASS. Arrow keys reach 66 more controls from 10 Tab stops; 0 of 98 focusable controls are missed.
- Failures along the way:
  1. WPF's spatial arrow navigation missed 17 toolbar buttons, so the audit failed. It was replaced with arrow keys that follow reading order.
  2. One scenario check used the wrong layer name.
  3. In one run, an autosave message replaced the status text before it was read. The check now reads the Undo button's help text.
- Limits: not listened to with Narrator by ear; the rc.2 installers predate this change.

### Installers rebuilt again as 1.0.0-rc.2 with announcements and keyboard areas (2026-12-19)
- Rebuilt from commit 96d30f1, which adds the live-region announcements (D-055), F6 and the grouped Tab stops (D-056). The version stays 1.0.0-rc.2 because no rc.2 package has been shared. The packages are replaced, and the checksums recorded above for the cfcfdbe build (eac2a8fe…, 23fe3d38…) no longer match.
- `scripts/package.ps1`: clean self-contained publish (444 files). The published-app smoke test passed, with a startup time of 6.3 s (4.3 s last time; the machine was busier). Product version 1.0.0-rc.2+96d30f1. The screenshot was checked by eye: the window draws normally.
  - The first attempt never reached the installer step. It was launched from Bash with PowerShell's `*>` redirect, so Bash expanded `*` into file names and the script took one as its Inno Setup path. Nothing was packaged. The publish and smoke test of that attempt passed.
- The smoke test starts the app with the user's own preferences (%APPDATA%\AxisCAD\Preferences.json), and the app rewrites the file when it closes. The status bar in the screenshot therefore shows the user's saved settings (SNAP and ORTHO on, OSNAP off). The smoke test sends no input, so it should not change a setting. No copy of the file was taken beforehand, though, so that it is unchanged is not proven. Afterwards it still holds the recent list and ordinary settings.
- Packages (unsigned):
  - AxisCAD-1.0.0-rc.2-win-x64-setup.exe, 68.3 MB, SHA-256 1128445c0a6f6cb3a883d264640c93da07682faa6917b05002557152fa208d27
  - AxisCAD-1.0.0-rc.2-win-x64.zip, 97.2 MB, SHA-256 29ffba267daad602fa6fbd4ac907ecd55abb84ff951836ea99419466a05deb37
- Install test on the user's PC (requested: "install rc.2 on my PC and test it"), with the same script as before: **PASS, 29 checks**.
  - The installer hash matches; a silent per-user install with the .axcad association; version 1.0.0-rc.2+96d30f1.
  - Double-clicking the sample started the installed copy in 3.0 s and showed 19 objects in inches. The Parametric tab is there.
  - PLOT wrote a valid vector PDF; the app closed normally with the drawing unchanged.
  - Silent uninstall removed the program, shortcut, association and Apps entry, and kept the drawing, PDF, preferences and recovery folder.
  - Afterwards: nothing installed, no AxisCAD running. Preferences.json is byte-identical to the backup taken at the start.
- Not rerun on these packages: the Sandbox test (blocked by Smart App Control until the files are signed).

### The drawing for screen readers (2026-12-19, D-057)
- Fixes problem 3 of the walk: the canvas now lists the objects in view as UI Automation items with descriptions. It gives a summary as help text and supports selecting through UI Automation; selection changes are announced.
- New `ObjectDescriptions` (Commands) with 4 unit tests: line and circle descriptions, the summary, and the selection text.
- Full suite: 989 tests; 988 passed, 1 skipped (the same skip as before).
- UI scenario: a new step "Drawing for screen readers" adds 6 checks; PASS. The step checks that:
  - the summary reads "Model space. 10 objects, 10 in view. Nothing selected. …", and there are 10 items;
  - the first item is a ListItem named "Polyline, layer 0. Vertices 5. Closed Yes. Length 51'-6 7/8". Area 167.79 sq ft. …", and its rectangle lies on the canvas;
  - SelectionItem.Select selects it: the item reports it is selected, the canvas's selection has 1 item, and "Selected: Polyline…" is announced;
  - Esc announces "Selection cleared.";
  - a new line adds an item (10 → 11), and undo removes it (10).
- Accessibility audit: PASS. The new items are not keyboard stops, so the Tab and arrow-key check is unchanged (0 of 98 missed).
- Limits: not listened to with Narrator by ear; not measured on the 100,000-object drawing; the rc.2 installers predate this change.

### Installers rebuilt again as 1.0.0-rc.2 with the drawing for screen readers (2026-12-19)
- Rebuilt from commit 40940a6, which adds D-057 on top of D-055 and D-056. The version stays 1.0.0-rc.2 because no rc.2 package has been shared. The packages are replaced, and the checksums recorded above for the 96d30f1 build (1128445c…, 29ffba26…) no longer match.
- `scripts/package.ps1`: clean self-contained publish (444 files). The published-app smoke test passed, with a startup time of 4.0 s. Product version 1.0.0-rc.2+40940a6. The screenshot was checked by eye: the window draws normally.
- Packages (unsigned):
  - AxisCAD-1.0.0-rc.2-win-x64-setup.exe, 68.3 MB, SHA-256 dd8f668216d887decc445d830326c1fa54ad54e2a1f4bfacd9fc6da8ddfbc904
  - AxisCAD-1.0.0-rc.2-win-x64.zip, 97.2 MB, SHA-256 911fc508b27f88aeeac3a4008d5b0a15258d9991f64388b239017424033455d4
- Install test on the user's PC (requested: "install rc.2 on my PC and test it"), with the same script as before: **PASS, 29 checks**.
  - Hash, silent per-user install with the association, version 1.0.0-rc.2+40940a6.
  - Double-clicking the sample started the installed copy in 1.2 s and showed 19 objects in inches; the Parametric tab is there.
  - PLOT gave a vector PDF; the app closed with the drawing unchanged.
  - Silent uninstall removed the program, shortcut, association and Apps entry, and kept the user's files.
  - Afterwards: nothing installed, no AxisCAD running. Preferences.json is byte-identical to the backup.
- Not rerun on these packages: the Sandbox test (blocked by Smart App Control until the files are signed).

### Smoke test with private preferences (2026-12-19)
- Requested: "make the smoke test use private preferences".
  - Before, `scripts/smoke.ps1` started AxisCAD with the user's own %APPDATA%\AxisCAD\Preferences.json and recovery folder. Its screenshots therefore showed the user's settings, and the app rewrote the file when it closed (noted with the 96d30f1 rebuild).
- Now:
  - The app gets `--preferences` and `--recovery-dir` in a new temporary folder, which is deleted afterwards.
  - Extra `-Arguments` follow these.
  - The script records a hash of the user's Preferences.json and a listing of the user's Recovery folder before and after. It reports `UserFilesUntouched` and fails if they changed.
- Run on the published rc.2 build (40940a6): PASS, startup 1.1 s, `UserFilesUntouched : True`. No temporary folder was left behind.
  - The screenshot shows the default settings (GRID, OSNAP and DYN on; SNAP and ORTHO off), not the user's.
- Not covered: the app's error log (%LOCALAPPDATA%\AxisCAD\logs) has no switch, so a crash during the smoke test would still be logged there. The change-detection has not been tried with a deliberate change to the user's files, so as not to touch them.

### Second screen-reader walk (2026-12-19)
- Requested: "check the app with Narrator". As before, this is not a check by ear: Narrator's speech cannot be captured. A script drove the Debug build (40940a6 code) with the keyboard and recorded what UI Automation gives Narrator: names, roles, states and help text, the live region's text after each input, the F6 cycle, the arrow keys, the drawing's items, and two dialogs. It used private preferences and sent keys only to AxisCAD.
- Fixed since the first walk:
  - **Announcements** (D-055). The live region read, in order:
    - LINE → "Specify first point:"
    - abc → "'abc' is not a point. Use x,y or @dx,dy or @distance<angle."
    - 0,0 → "Specify next point [Undo]:"
    - Enter → "Select objects or type a command."
    - ERASE then Enter with nothing selected → "Nothing selected. Select objects or type a command."
    - Esc → "*Cancel*. …"
    - F7 → "Grid off." / "Grid on."
    - Ctrl+Z → "Undo: Line."; Ctrl+Y → "Redo: Line."
  - **Tab and F6** (D-056):
    - One Tab cycle is 28 stops (91 before), and the canvas's help text is read on arrival.
    - F6 visits all 9 areas and announces each one.
    - Right moves through quick access, the Draw group (13 buttons, wrapping round) and the toolbar tabs.
  - **The drawing** (D-057):
    - The canvas's help text reads "Model space. 4 objects, 4 in view. Nothing selected. …", and there are 4 items with descriptions.
    - Select and AddToSelection work and are read out ("Selected: Polyline…", "2 selected: Line 1, Polyline 1.").
    - Esc reads "Selection cleared."
    - Selecting during LINE is refused, and the reason is read out.
  - **Dialogs:** PLOT has 15 named stops, starts on its first field and closes with Esc. NEW has 3 named stops and also closes with Esc. LAYER Rename asks in the command line, and the question is read out.
- Problems found:
  1. **Horizontal and vertical lines have no rectangle.** Their extent has zero height or width, and UI Automation treats that as empty. Narrator cannot outline them or move the pointer to them. Their items are still listed and named.
  2. **Ctrl+A says the count twice:** "4 selected: Line 2, Circle 1, Polyline 1. 4 objects selected." (the selection announcement plus the engine's own message).
  3. Still open from the first walk:
     - The properties-panel help text "Points accept x,y…" is also given for fields that are not points (Snap spacing, Linetype scale, Precision, Annotation scale).
     - The toolbar tabs are radio buttons for UI Automation.
  4. LiveSetting still cannot be read from PowerShell 5.1 ("Unsupported Property"), so the assertive/polite setting is checked only in code.
- Not done: listening with Narrator by ear (needs the user).

### Fixes from the second walk (2026-12-19)
- Problem 1: drawing items get 3 DIPs added round their extent, so flat lines have a rectangle (the walk now shows "rectangle 471,721 76x7" for the 100-long horizontal line).
- Problem 2: `AnnouncementQueue` drops "N objects selected." when the batch already says what was selected. Ctrl+A now reads "4 selected: Line 2, Circle 1, Polyline 1." once.
- Problem 3:
  - `PropertyEditor.IsPoint` decides the help text: point fields say "Type x,y, or @dx,dy relative to the current point"; the others say only "Edit and press Enter".
  - Toolbar tabs are `RibbonTabButton`s. Their peer reports TabItem with position and size of set, so the walk reads "Draft tab, tab item, selected".
- Tests:
  - 8 new cases: 1 queue fact and 7 `IsPoint` cases.
  - Full suite: 997 tests; 996 passed, 1 skipped (the same skip as before).
  - UI scenario: 3 new checks (every item has a rectangle; Ctrl+A says the selection once; tabs are tab items); PASS.
  - Accessibility audit:
    - First run: FAIL. Its arrow-key explorer followed only buttons and radio buttons, so it missed the 4 tabs once they became tab items.
    - The audit now follows tab items too; rerun PASS with 0 of 98 missed.
  - The screen-reader walk, rerun, confirms all three fixes.
- Limits: not listened to with Narrator by ear; the rc.2 installers predate these fixes.

### Installers rebuilt again as 1.0.0-rc.2 with the second-walk fixes (2026-12-19)
- Rebuilt from commit 55d0b1f. The version stays 1.0.0-rc.2 because no rc.2 package has been shared. The packages are replaced, and the checksums recorded above for the 40940a6 build (dd8f6682…, 911fc508…) no longer match.
- `scripts/package.ps1`: clean self-contained publish (444 files). The published-app smoke test passed with private preferences (`UserFilesUntouched : True`) and a startup time of 3.3 s. Product version 1.0.0-rc.2+55d0b1f. The screenshot was checked by eye: the window draws normally with default settings.
- Packages (unsigned):
  - AxisCAD-1.0.0-rc.2-win-x64-setup.exe, 68.3 MB, SHA-256 eb020f9a4a86edd24724f375f806d618bcca94f8169b46da198ad1ad62c72cd0
  - AxisCAD-1.0.0-rc.2-win-x64.zip, 97.2 MB, SHA-256 18d041596572c45f4510d1f670b3f6e9bc6fcd623c5f6a11e6975f42322038e0
- Install test on the user's PC (requested: "install rc.2 on my PC and test it"), with the same script as before: **PASS, 29 checks**.
  - Hash, silent per-user install with the association, version 1.0.0-rc.2+55d0b1f.
  - Double-clicking the sample started the installed copy in 1.1 s and showed 19 objects in inches; the Parametric tab is there.
  - PLOT gave a vector PDF; the app closed with the drawing unchanged.
  - Silent uninstall removed the program, shortcut, association and Apps entry, and kept the user's files.
  - Afterwards: nothing installed, no AxisCAD running. Preferences.json is byte-identical to the backup.
- Not rerun on these packages: the Sandbox test (blocked by Smart App Control until the files are signed).

### Third screen-reader walk (2026-12-19)
- Requested: "check the app with Narrator". Again not a check by ear. The same walk as before was run on the final rc.2 code (55d0b1f, Debug build), adding PAGESETUP and the Rename layer and Layer colour buttons. A second probe listed the app's windows around those dialogs.
- Same as after the fixes: every announcement, the 28-stop Tab cycle, F6 round the 9 areas, the arrow keys in rows, tabs read as tab items, point-only help text, drawing items with rectangles (flat lines included), selecting and Ctrl+A said once, and PLOT and NEW.
- New in this walk:
  - PAGESETUP: "Page setup — Model". It starts on Paper size, has 11 named stops and closes with Esc.
  - Rename layer with layer 0 highlighted is refused, and "Layer 0 cannot be renamed." is read out.
  - Layer colour opens a window named "Layer colour" (owned by the main window, so UI Automation lists it inside it). Focus starts on "Colour for '0', edit, Foreground", and Esc closes it.
- Problems found:
  1. **The format hint in single-field dialogs is not tied to the field.** In Layer colour, the hint "Foreground (light on dark, dark on light), #RRGGBB or R,G,B…" is separate text in the dialog; the field has no help text. Narrator reads it only when the user reads the whole window. This affects the dialogs built on `TextInputDialog`.
  2. The walk script's dialog finder reported an unnamed window for the two layer buttons. The probe showed this came from the script, not the app: AxisCAD had only its main window, and the dialog has its title.
  3. Selecting a layer through UI Automation's focus does not highlight it (the Layer buttons act on the highlighted layer). Keyboard users move the highlight with the arrow keys, so this matters only to scripts.
- Not done: listening with Narrator by ear (needs the user).

### Dialog hints and errors for screen readers (2026-12-19)
- Fixes problem 1 of the third walk, plus a gap found while fixing it: a dialog's error line (for example a rejected colour after OK) appeared on screen but was not read out.
- New `LiveText`, used on the error lines (Assertive) of the single-field dialogs, paragraph text, PDF import, Plot/Page setup and Plot profiles, and on the status lines (Polite) of Plot, Plot profiles and Publish.
  - Text is read once it has settled for 500 ms and only when new. OK forces a read of a repeated error.
  - `TextInputDialog` puts its hint on the field as help text.
- Tests:
  - `LiveTextTests`: 5 cases for when settled text is read.
  - Full suite: 1002 tests; 1001 passed, 1 skipped (the same skip as before).
  - UI scenario: 3 new checks, PASS with 263 checks:
    - the Layer colour field's help text holds the "#RRGGBB" hint;
    - "zzz" + Enter shows "Enter Foreground or a colour…" in the dialog;
    - Esc closes it.
    - The first run failed the Esc check: it searched by name and found the Layer colour *button*. The check now looks only for windows.
  - Accessibility audit: PASS.
- Limits:
  - That the live event is raised and read is not observable from PowerShell 5.1. The checks prove the hint and the visible error, not the speech.
  - Not listened to with Narrator by ear.
  - The rc.2 installers predate this change.

### Installers rebuilt again as 1.0.0-rc.2 with the dialog fixes (2026-12-19)
- Rebuilt from commit 6af9eb8. The version stays 1.0.0-rc.2 because no rc.2 package has been shared. The packages are replaced, and the checksums recorded above for the 55d0b1f build (eb020f9a…, 18d04159…) no longer match.
- `scripts/package.ps1`: clean self-contained publish (444 files). The published-app smoke test passed with private preferences (`UserFilesUntouched : True`) and a startup time of 3.3 s. Product version 1.0.0-rc.2+6af9eb8. The screenshot was checked by eye: the window draws normally with default settings.
- Packages (unsigned):
  - AxisCAD-1.0.0-rc.2-win-x64-setup.exe, 68.3 MB, SHA-256 757c2bb756ac3929eab82b32237a1f0f2fd4786cb4ba9a04bf5bf29b712589df
  - AxisCAD-1.0.0-rc.2-win-x64.zip, 97.2 MB, SHA-256 d082e83c15aea08ebd3a84965b698462c2d1f59c1ad21fb94b4f9f66c3bff4fb
- Install test on the user's PC (requested: "install rc.2 on my PC and test it"), with the same script as before: **PASS, 29 checks**.
  - Hash, silent per-user install with the association, version 1.0.0-rc.2+6af9eb8.
  - Double-clicking the sample started the installed copy in 1.2 s and showed 19 objects in inches; the Parametric tab is there.
  - PLOT gave a vector PDF; the app closed with the drawing unchanged.
  - Silent uninstall removed the program, shortcut, association and Apps entry, and kept the user's files.
  - Afterwards: nothing installed, no AxisCAD running. Preferences.json is byte-identical to the backup.
- Not rerun on these packages: the Sandbox test (blocked by Smart App Control until the files are signed).

### Fourth screen-reader walk (2026-12-19)
- Requested: "check the app with Narrator". Again not a check by ear. The third walk's script was rerun on the final code (6af9eb8, Debug build).
- The transcript is identical to the third walk except in the Layer colour dialog: its field now reads "Colour for '0', edit, value 'Foreground', help: Foreground (light on dark, dark on light), #RRGGBB or R,G,B such as 94,103,175." No new problems were found.
- Still open: listening with Narrator by ear (needs the user).

### Narrator check by ear (2026-12-19)
- Requested: "check the app with Narrator"; the user agreed to listen while a script drove the app ("I drive, you listen").
- `narrator-live.ps1` (scratchpad) started AxisCAD (Debug build, 6af9eb8 code, private preferences) and Narrator. It then went through these steps with pauses, 17:48–17:51:
  1. LINE, abc, 0,0, 100,0, Enter.
  2. F7 twice.
  3. A circle, Ctrl+A, Esc.
  4. F6 nine times.
  5. Each of the 2 objects selected through UI Automation.
  6. Layer colour, then zzz + Enter, then Esc.
- The user's report: **"everything was read out correctly"**.
- Not covered by this session:
  - Narrator's own item navigation (Caps Lock+arrows) over the drawing's items; the objects were selected by the script.
  - The other dialogs (Plot, Page setup, Publish, PDF import) by ear.
- Clean-up:
  - AxisCAD was closed.
  - Narrator, which the script started (process 26556), could not be stopped from the script: "Access is denied", because Narrator runs protected. The script's own check of it also failed, so its log has no Narrator line. A simulated Ctrl+Win+Enter was not sent, in case it reached another window; the user was asked to turn Narrator off with Ctrl+Win+Enter.

### Installers rebuilt again as 1.0.0-rc.2 after the Narrator check (2026-12-19)
- Rebuilt from commit 38c1a13. Since 6af9eb8 only documents changed, and the app's code is the same. The shipped CHANGELOG.md now has the Narrator by-ear note: the publish folder copy contains "Checked by ear". The version stays 1.0.0-rc.2. The packages are replaced, and the checksums recorded above for the 6af9eb8 build (757c2bb7…, d082e83c…) no longer match.
- `scripts/package.ps1`: clean self-contained publish (444 files). The published-app smoke test passed with private preferences (`UserFilesUntouched : True`) and a startup time of 2.8 s. Product version 1.0.0-rc.2+38c1a13. The screenshot was checked by eye: the window draws normally with default settings.
- Packages (unsigned):
  - AxisCAD-1.0.0-rc.2-win-x64-setup.exe, 68.3 MB, SHA-256 557d70a2f973513358d65833a9372ebb632ea38e6762c5de7540fb114c2f570d
  - AxisCAD-1.0.0-rc.2-win-x64.zip, 97.2 MB, SHA-256 7596ec7896cce48e6fd57e4d4e061a5b152994c9a60ea8c9f86513988e634ef1
- Install test on the user's PC (requested: "install rc.2 on my PC and test it"), with the same script as before: **PASS, 29 checks**.
  - Hash, silent per-user install with the association, version 1.0.0-rc.2+38c1a13.
  - Double-clicking the sample started the installed copy in 1.2 s and showed 19 objects in inches; the Parametric tab is there.
  - PLOT gave a vector PDF; the app closed with the drawing unchanged.
  - Silent uninstall removed the program, shortcut, association and Apps entry, and kept the user's files.
  - Afterwards: nothing installed, no AxisCAD running. Preferences.json is byte-identical to the backup.
- Not rerun on these packages: the Sandbox test (blocked by Smart App Control until the files are signed).

### Display scaling checks rerun (2026-12-19)
- Requested: "run the display scaling checks". `scripts/display-scale-check.ps1` on the single 1920x1080 display, which was at 125 %. Windows offers 100, 125, 150 and 175 %; 200 % is not offered. Each run ends by restoring 125 %, and every run's summary confirmed "a new process sees 125 %".
- First run (100, 150 and 175 %, on the 38c1a13 code): three different failures.
  - 100 %, UI scenario: "The print dialog did not appear" (the Windows print dialog, a separate system process, did not open within 60 s). The same step passed at 150 and 175 %, and at 100 % in the next run, so this was timing.
  - 175 %, UI scenario, 3 failed checks, repeated in a second run, so **real faults**. At 175 % the window is only about 1097 x 570 DIPs:
    - Layer lock: the layers panel had room for half of one row. The Walls row was scrolled out of view, and the click meant for its Lck toggle landed elsewhere.
    - Annotation scale: the status-bar toggles ran off the right edge after "ISO", so the annotation scale button could not be seen or clicked.
    - Both areas have grown since the 2026-12-18 run passed at 175 %: the tabbed toolbar, then the OTRACK, DYN, ISO, LWT and Anno buttons.
  - 150 and 175 %, a11y audit: PARTIAL, because another process held keyboard focus, so the keyboard sections were skipped (no failures).
- Fixes in the app:
  - Status bar: the toggles are in a WrapPanel and the bar has a minimum height instead of a fixed one, so on a narrow window they take a second line. The zoom readout is docked before them, so it keeps its width.
  - Layers panel: its minimum height now follows its own layout (`LayerPanelFit`, `MainWindow.PanelFit.cs`): header, wrapped buttons and hint as laid out, plus three list rows. It never takes more than the inspector can give while the properties panel keeps its 60-DIP minimum. On the 175 % window the properties panel is therefore short and scrolls; the splitter still moves it.
  - Tests: `LayerPanelFitTests` (5).
- Fixes in `scripts/ui-scenario.ps1` (the faults above were real; these are the script's own timing and view assumptions):
  - `Click-Element` scrolls an off-screen list row into view (ScrollItemPattern) before clicking, as a person would.
  - After OPEN, the object count is polled for up to 5 s (a 125 % run read it while the file was still loading: "FAIL reopened drawing has 2 objects (got '2')").
  - New `Reset-ClickView` before the leader pick: re-reads the canvas and zooms to the window that ZOOM E gave at the start (corners in invariant culture). After the restart and layout steps the old mapping was stale; one 150 % run clicked at X -15'-9" instead of 8 1/2'.
- Final run with all fixes, all four scales:
  - UI scenario **PASS at 100, 125, 150 and 175 %, 263 checks each**.
  - a11y audit: PASS at 100 % (51 checks). At 125, 150 and 175 % PARTIAL: no failures, 32 checks, and the keyboard and dialog sections skipped because the Windows shell process ShellHost held keyboard focus after the scale change. The script sends no input in that case. The keyboard sections ran fully at 100 % in this run and at 150 % in the run before.
  - Window DPI scale reported by the app: 1, 1.25, 1.5 and 1.75.
- After the zoom readout change, the 175 % UI scenario was rerun: **PASS, 263 checks**. Its screenshot shows the toggles on two lines and the zoom readout in full ("22.73 DIP/ft"); before, it was cut to "2:".
- Full suite: 1,007 tests, 1,006 passed, 1 skipped (the existing skip).
- Not rebuilt: the installers are still the 38c1a13 build, without these fixes.

### Installers rebuilt as 1.0.0-rc.2 with the display scaling fixes (2026-12-19)
- Rebuilt from commit 6d432c9, which adds the status-bar wrapping and the layers-panel minimum height. The version stays 1.0.0-rc.2. The packages are replaced, and the checksums recorded above for the 38c1a13 build (557d70a2…, 7596ec78…) no longer match. The shipped CHANGELOG.md has the "Display scaling" note.
- `scripts/package.ps1`: clean self-contained publish (444 files). The published-app smoke test passed with private preferences (`UserFilesUntouched : True`) and a startup time of 3.9 s. Product version 1.0.0-rc.2+6d432c9. The screenshot was checked by eye: the window draws normally with default settings, and the status bar fits on one line at 1600 x 1000.
- Packages (unsigned):
  - AxisCAD-1.0.0-rc.2-win-x64-setup.exe, 68.3 MB, SHA-256 fb73422437a22ed906ad72874bc5cf5a99fbed28d00f54e8d83dc98c18c12c92
  - AxisCAD-1.0.0-rc.2-win-x64.zip, 97.2 MB, SHA-256 e3b4bdfcb9f862d482d94cc1daa8ec58ded253f54425818f2d584b26692036af
- Install test on the user's PC (requested: "install rc.2 on my PC and test it"), with the same script as before: **PASS, 29 checks**.
  - Hash, silent per-user install with the association, version 1.0.0-rc.2+6d432c9.
  - Double-clicking the sample started the installed copy in 1.7 s and showed 19 objects in inches; the Parametric tab is there.
  - PLOT gave a vector PDF; the app closed with the drawing unchanged.
  - Silent uninstall removed the program, shortcut, association and Apps entry, and kept the user's files.
  - Afterwards: nothing installed, no AxisCAD running. Preferences.json is byte-identical to the backup.
- Not rerun on these packages: the Sandbox test (blocked by Smart App Control until the files are signed).

### Screen-reader walk after the display scaling fixes (2026-12-19)
- Requested: "check the app with Narrator". The same UI Automation walk as the fourth walk (the source Narrator reads from; it is not Narrator's speech), run on the 6d432c9 Debug build with private preferences. Keys went only to AxisCAD.
- The transcript (174 lines) was compared line by line with the previous walk, ignoring times and generated file names. It is the same apart from:
  - the drawing items' rectangles, which moved by 2 to 3 pixels;
  - the Layer colour dialog, now found by its name ("Layer colour") where the earlier script reported an unnamed window.
- The status bar (GRID F7 as one Tab stop, F6 "Status bar."), the layer list and toggles, the annotation scale field and the F6 areas are read exactly as before. The wrapping status bar and the layers panel's minimum height did not change what is announced.
- Expected lines, unchanged: Windows PowerShell 5.1 cannot read the live-setting property, and selecting a drawing item during LINE is refused with a message that is read out.
- Not repeated: listening by ear (last done 2026-12-19, on 38c1a13), as nothing that is spoken has changed.

### Display scaling checks run again: the status bar re-wrapped as its text changed (2026-12-19)
- Requested: "run the display scaling checks". All four scales, on the 6d432c9 code.
- 100, 125 and 175 %: UI scenario PASS. **150 %: FAIL (13 failed checks), and again on a 150 % rerun.** The first mouse pick (the room's right wall) missed by about 4 DIPs, and the rest followed from it. The app had fitted the drawing at 16.8 DIP/ft, against 17.36 in the run that passed.
- Cause: a real flaw added by the earlier change that docked the zoom readout before the toggles. At 150 % the toggles only just fit on one line. The readout's width followed its text, so a longer zoom text pushed the toggles onto a second line. The canvas got shorter for a moment, ZOOM E fitted to it, and then the bar went back to one line. The canvas could change height whenever the readout's text changed length.
- Fix 1: the zoom readout (96 DIPs, right-aligned) and the coordinate readout (260 DIPs, the old minimum) have fixed widths and cut longer text with an ellipsis. The units list was narrowed from 120 to 104 DIPs. The 150 % rerun then passed the first pick. Its one failure, "LWT off draws hairlines again (ink pixels 15334)", showed the same flaw from another side: the bar was on two lines in one screenshot and on one in another.
- Fix 2: the toggles' on and off dots (○ and ●) differ in width, so turning LWT on or off could re-wrap the bar. The dot now has a fixed 9-DIP box. The ISO toggle has a minimum width for "ISO Right", and the annotation scale button one for labels such as "Anno 1:100". Whether the bar wraps now depends only on the window's width. At 150 % it wraps, with "Anno 1:1" on a second line.
- Test: `StatusToggleWidthTests` (3) loads the real toggle style and checks that GRID F7, LWT and ISO Top measure the same on and off. With the fixed width removed it fails (72.55 against 69.72 DIPs), and with it in place it passes.
- Final run, all four scales: UI scenario **PASS at 100, 125, 150 and 175 %, 263 checks each**. a11y audit: PASS at 100 % (51 checks); at 125–175 % no failures but the keyboard sections were skipped, because VS Code held keyboard focus and Windows does not let a background program take it. The script sends no keys in that case. The keyboard sections passed in full at 150 % in the rerun before the fix (51 checks). The display was restored to 125 % after every run.
- Full suite: 1,010 tests, 1,009 passed, 1 skipped (the existing skip).
- Not rebuilt: the installers are the 6d432c9 build, without these two fixes.

### Installers rebuilt as 1.0.0-rc.2 with the status bar width fix (2026-12-19)
- Rebuilt from commit 4aba72f. The version stays 1.0.0-rc.2. The packages are replaced, and the checksums recorded above for the 6d432c9 build (fb734224…, e3b4bdfc…) no longer match. The shipped CHANGELOG.md has the status bar note.
- `scripts/package.ps1`: clean self-contained publish (444 files). The published-app smoke test passed with private preferences (`UserFilesUntouched : True`) and a startup time of 4.6 s. Product version 1.0.0-rc.2+4aba72f.
- Packages (unsigned):
  - AxisCAD-1.0.0-rc.2-win-x64-setup.exe, 68.3 MB, SHA-256 32341f20f182fc2a77858f023dcbc31d9fbe78d5a8e8cef6c9708bf0c6a4c910
  - AxisCAD-1.0.0-rc.2-win-x64.zip, 97.2 MB, SHA-256 9dc5b2bb31d96303cb8d9367a4f880802536b794315408cef4327c7c26983757
- Found in the smoke screenshot (1600 x 1000 pixels at 125 %, so 1280 DIPs wide): the window draws normally, but the status bar wraps "Anno 1:1" onto a second line with space visible beside it. The fixed and minimum widths from 4aba72f total about 46 DIPs more than this width allows, where the 6d432c9 build fitted on one line. The bar is stable (it no longer jumps), but it is about 20 DIPs taller at this width, which is also a 1920 x 1080 screen at 150 %. Tightened afterwards (next entry); these packages were not installed.

### Status bar widths tightened to fit one line at 1280 DIPs (2026-12-19)
- Requested: tighten the widths, rerun the scaling checks and rebuild.
- Measured with the real styles (temporary test, removed): "ISO Right" 78.8 DIPs, "Anno 1:1" 59.3, "Anno 1:50" 65.2, "Anno 1:100" 71.1, typical feet coordinates 191, millimetre coordinates 165, the widest feet coordinates 244.
- First trim: coordinate readout 230, ISO minimum 80, Anno minimum 72 (covers 1:100, so the common scales do not change the button's width). Four-scale run: UI scenario PASS (263) at 100, 150 and 175 %. At 125 % the Windows print dialog did not appear within 60 s; a rerun then stopped when the Windows Open dialog did not appear within 8 s; a second rerun passed (263). These are the same slow system dialogs as before, not a layout fault. But the 150 % screenshot still showed "Anno 1:1" on a second line: about 85 DIPs were free beside LWT, against 86 needed (72 plus the button's and the group's margins).
- Second trim: the toggle group's side margins 8 to 4 DIPs, the coordinate readout 230 to 224. The smoke test at 1600 x 1000 pixels at 125 % (1280 DIPs, the same width as 150 % full screen) shows the status bar on one line, with "Anno 1:1" and "0.5436 DIP/mm" in full.
- Four-scale run on this code: **no result**. At 23:14:52 a Windows file-picker window (process PickerHost) opened and took keyboard focus. The scenario was at a step that opens no file dialog, and AxisCAD was not running afterwards, so it came from another program. Every later scenario stopped before sending input ("Keyboard focus is in another application"). Before that, 100 %: a11y audit PASS (51 checks) and the UI scenario's first 41 checks passed. The PickerHost window was left alone, as it is not this run's. The display was restored to 125 %.
- Rerun after the file picker was closed (2026-12-20): UI scenario **PASS at 100, 125, 150 and 175 %, 263 checks each**. The 150 % screenshot shows the status bar on one line, with "Anno 1:1" and "17.36 DIP/ft" in full. a11y audit: PASS at 100 % (51 checks); at 125–175 % no failures, but the keyboard sections were skipped because VS Code held keyboard focus. The display was restored to 125 %.
- Full suite: 1,010 tests, 1,009 passed, 1 skipped (the existing skip).
- Packages built straight after this run were discarded: `scripts/package.ps1` built them from the uncommitted change, so their version stamp (1.0.0-rc.2+4aba72f) named a commit without it. The script does not check for uncommitted changes.

### Installers rebuilt as 1.0.0-rc.2 with the one-line status bar (2026-12-20)
- Rebuilt from commit 9f538fb, after committing the width change (the packages built before that commit were discarded, see above). The version stays 1.0.0-rc.2. The packages are replaced, and the checksums recorded above for the 4aba72f build (32341f20…, 9dc5b2bb…) no longer match.
- `scripts/package.ps1`: clean self-contained publish (444 files). The published-app smoke test passed with private preferences (`UserFilesUntouched : True`) and a startup time of 3.0 s. Product version 1.0.0-rc.2+9f538fb. The screenshot was checked by eye: at 1600 x 1000 pixels at 125 % (1280 DIPs) the window draws normally and the status bar is on one line, with "Anno 1:1" and "0.5436 DIP/mm" in full.
- Packages (unsigned):
  - AxisCAD-1.0.0-rc.2-win-x64-setup.exe, 68.3 MB, SHA-256 6f5ae0f9a12f0e8e73cb47ba4c02859b4c2a2107b45710c8325db183c52bf752
  - AxisCAD-1.0.0-rc.2-win-x64.zip, 97.2 MB, SHA-256 7762ebfd86f38056cc4d69757c6221c127bb1620878f1402a9ef49d9f12de508
- Install test on the user's PC (requested: "install rc.2 on my PC and test it"), with the same script as before: **PASS, 29 checks**.
  - Hash, silent per-user install with the association, version 1.0.0-rc.2+9f538fb.
  - Double-clicking the sample started the installed copy in 1.2 s and showed 19 objects in inches; the Parametric tab is there.
  - PLOT gave a vector PDF; the app closed with the drawing unchanged.
  - Silent uninstall removed the program, shortcut, association and Apps entry, and kept the user's files.
  - Afterwards: nothing installed, no AxisCAD running. Preferences.json is byte-identical to the backup.
- Not rerun on these packages: the Sandbox test (blocked by Smart App Control until the files are signed).

### Package script refuses uncommitted changes (2026-12-20)
- Requested: "make the package script refuse uncommitted changes". Follows the discarded 2026-12-19 build whose stamp named a commit without the packaged change.
- `scripts/package.ps1` runs `git status --porcelain --untracked-files=all` before anything else. If anything is listed, it stops and shows up to 20 of the files; if git fails, it also stops. `-AllowUncommitted` builds anyway with a warning that the stamp does not match the code.
- Checked:
  - With only `scripts/package.ps1` modified: exit 1, "Uncommitted changes (1)" with ` M scripts/package.ps1`. artifacts/release was untouched (same times and sizes as the 9f538fb packages).
  - With a temporary untracked file added under src/: "Uncommitted changes (2)", listing it as `??`. The file was then deleted.
  - Not run: the clean-tree path and `-AllowUncommitted`. Both would rebuild and replace the tested 9f538fb packages; the clean path will run at the next rebuild.
- Documented in D-034 (DECISIONS) and the README.

### Screen-reader walk after the status bar width changes (2026-12-20)
- Requested: "check the app with Narrator". The same UI Automation walk as on 2026-12-19 (the source Narrator reads from, not Narrator's speech), on the Debug build of the 9f538fb app code, with private preferences. Keys went only to AxisCAD.
- The transcript (174 lines) was compared with the 2026-12-19 walk, ignoring times and generated file names. It is identical, object rectangles included, apart from:
  - the date line;
  - the walk script's dialog heading, which again reported "<NO NAME>" for the Layer colour dialog. This is the same script artifact as in the third walk (a probe then showed only the main window); the dialog's own lines, its hint and its error are identical.
- The fixed-width readouts, the fixed-width on/off dot and the minimum widths do not change what is announced.
- Not repeated: listening by ear (last done 2026-12-19), as nothing that is spoken has changed.

### Display scaling checks repeated (2026-12-20)
- Requested: "run the display scaling checks". The app code is unchanged since 9f538fb (only the package script and records changed since), so this repeats the 2026-12-20 pass.
- UI scenario: **PASS at 100, 125, 150 and 175 %, 263 checks each**, with no failed checks or errors.
- a11y audit: PASS at 100 % (51 checks). At 125, 150 and 175 % no failures (32 checks), but the keyboard and dialog sections were skipped again because VS Code held keyboard focus; the script sends no keys in that case. The keyboard sections last ran in full at a scale other than 100 % on 2026-12-19 (150 %, 51 checks, before the status bar width fixes).
- Window DPI scale reported by the app: 1, 1.25, 1.5 and 1.75. The display was restored to 125 % ("a new process sees 125 %").

### Screen-reader walk repeated (2026-12-20)
- Requested: "check the app with Narrator". The app code is unchanged since the previous walk (9f538fb). The same UI Automation walk (not Narrator's speech), private preferences, keys only to AxisCAD.
- The transcript (174 lines) is identical to the previous walk's, ignoring times and generated file names. That includes the expected refusal message when a drawing item is selected during LINE. AxisCAD closed afterwards.
- Not repeated: listening by ear (last done 2026-12-19), as nothing that is spoken has changed.

### Display scaling checks repeated again (2026-12-20, 08:22)
- Requested: "run the display scaling checks". App code unchanged since 9f538fb.
- UI scenario: **PASS at 100, 125, 150 and 175 %, 263 checks each**, with no failed checks or errors.
- a11y audit: PASS at 100 % (51 checks). At 125, 150 and 175 %, no failures (32 checks), and the keyboard sections were skipped because VS Code held keyboard focus. The audit's `Test-CanType` asks Windows for the foreground six times, then clicks AxisCAD's own title bar, but only when AxisCAD's window is the one under that point. Both failed, so VS Code's window was in front of AxisCAD, and the script correctly sends nothing into another program. These sections need a run with VS Code minimised.
- The display was restored to 125 %.

### Screen-reader walk repeated, with one disturbed run (2026-12-20)
- Requested: "check the app with Narrator". The app code is unchanged since 9f538fb. The same UI Automation walk (not Narrator's speech), private preferences, keys only to AxisCAD.
- First run: two lines differed from the previous walk.
  - "LAYER R Walls" was answered "There is no layer named 'Walls'" instead of "New name for 'Walls':", although the walk creates that layer at its start.
  - "After Esc, a dialog is still open" read False instead of True.
  - The user sent a one-letter message ("R") while this run was going. Keys typed while AxisCAD was in front would have reached its command line, which can explain the rename answer.
- Rerun with no typing: the rename step reads "New name for 'Walls':" again. The transcript (174 lines) is identical to the earlier walk apart from the Esc line, which read False again. False is the correct answer: the Layer colour dialog closes on Esc. The True in earlier walks came from the walk script's dialog detection (the "<NO NAME>" window; a probe on 2026-12-19 showed only the main window), so that line is not a stable measure. The dialog's own lines, its hint and its error, are identical in all runs.
- Conclusion: no change in what a screen reader is given. The disturbed run's rename answer is attributed to outside input, not to the app.

### Display scaling checks repeated (2026-12-20, 09:05)
- Requested: "run the display scaling checks". App code unchanged since 9f538fb. The user was asked to minimise VS Code and not type during the run.
- UI scenario: **PASS at 100, 125, 150 and 175 %, 263 checks each**, with no failed checks.
- a11y audit: no failed checks at any scale, but no full keyboard result either:
  - 100 %: sections 1 and 3 passed (32 checks). At the start of section 2 (Tab order), keyboard focus was in VS Code (process Code), and the audit stopped without sending input; it reports this as "FAIL (1)", the abort, with 0 failed checks.
  - 125, 150 and 175 %: the keyboard sections were skipped because VS Code held focus.
- The display was restored to 125 %.

### Open source under MIT; GitHub release prepared (2026-12-20)
- Requested: "yes, use MIT and prepare the GitHub release", after the user pointed to SignPath Foundation's free code signing (signpath.org/apply). Decision D-058.
- Added:
  - LICENSE (MIT, "Copyright (c) 2026 AxisCAD contributors").
  - PRIVACY.md: no network connections, and the four local data folders. Checked against the source: no HTTP, socket or web-link code, and no Process.Start.
  - CODE_SIGNING_POLICY.md: signing applied for, what is signed, team roles, privacy.
  - `.github/workflows/release.yml`.
- Changed:
  - README, THIRD_PARTY_NOTICES.md, CHANGELOG, REQUIREMENTS_STATUS NFR-06.
  - The copyright in Directory.Build.props and the installer. AxisCAD.exe now reports "Copyright (c) 2026 AxisCAD contributors. MIT License."
  - `scripts/publish.ps1` ships LICENSE and PRIVACY.md.
- `.github/workflows/ci.yml` already existed; it was overwritten by mistake, then restored from HEAD. Its only change is the action versions: checkout v4 to v7, setup-dotnet v4 to v6, upload-artifact v4 to v7.
- Checked:
  - Build clean; full suite 1,010 tests, 1,009 passed, 1 skipped.
  - The release workflow's PowerShell steps were run locally with stand-in values. The tag check passes for v1.0.0-rc.2 and refuses v9.9.9. The `gh release create` arguments come out as release, create, the tag, the three files, --draft, --title "AxisCAD 1.0.0-rc.2", --notes, --prerelease.
  - The workflows were not YAML-validated (no parser installed) and have not run on GitHub.
- Facts read on 2026-12-20:
  - signpath.org/terms: the SignPath conditions.
  - The GitHub windows-2025 image readme: .NET SDK 10.0.405, Inno Setup 6.7.1, GitHub CLI 2.107.0.
  - The actions' release pages: checkout v7.0.1, setup-dotnet v6.1.0, upload-artifact v7.0.2.
- Found before publishing (the user's decision): all 64 commits carry the user's personal email as author, and docs/PROGRESS.md names the user's country (in the code-signing entry). A scan of tracked files found no Windows user name or local paths and no third-party assets; the only binaries are the generated icon and the manifest.
- Not done: no GitHub repository was created and nothing was pushed. The installers were not rebuilt with LICENSE and PRIVACY.md.

### Fresh first commit for the public repository (2026-12-20)
- Requested: "yes, commit and use a fresh first commit". The commit is authored with the GitHub noreply address of the account that owns the repository (below); its number comes from GitHub's public API, and only the username was sent.
- Before it: the user's country was removed from this log (commit 9e87e69). The scan of tracked files found no other personal details: the PDF names in the log are generic ("Drawing1-Model.pdf", "test 1.pdf"), and no Windows user name, local path, settings file or secret is tracked.
- Local branch `public`: one commit with no parents, made with `git commit-tree` from the tree of `main` (author and committer use the GitHub noreply address). Its tree is identical to `main`'s. `main`, its history and the working files were not changed.
- Scan of the `public` branch: no personal email, user name or country. The only "gmail" is a third-party author address inside Microsoft's .NET runtime notices.
- First attempt: github.com/unitedsiera/AxisCAD (public, empty). The push was refused ("Permission to unitedsiera/AxisCAD.git denied to azhar0305-glitch"): the browser was signed in to the user's other GitHub account. Nothing was pushed there. A push from the background shell also waited on the credential manager with no window; it was stopped, and later pushes pass `-c credential.gitHubAuthModes=browser` for that command only.
- Requested: "use account azhar0305". GitHub has no account of that exact name (the profile API returns 404), and the account the browser used is azhar0305-glitch (id 222664344, from the public API). The user created github.com/azhar0305-glitch/AxisCAD: public, empty, default branch main, no licence or description (API checked).
- The `public` branch was remade with the author and committer address 222664344+azhar0305-glitch@users.noreply.github.com, from the tree of `main` after this entry was committed. The remote `origin` now points to github.com/azhar0305-glitch/AxisCAD.
- Pushed: "* [new branch] public -> main"; GitHub's main is 31e6ebe (checked with `git ls-remote`).

### First GitHub CI run (2026-12-20)
- Run 50590123552 on 31e6ebe: "Windows build and test" passed every step (locked restore, Release build, tests, publish, upload). "Core libraries on Linux" failed at "Test core projects" with exit code 2 (the only annotation). The job log needs a signed-in account, so the failing test names were not seen.
- Cause found by reading the code: `Bad_values_fall_back_individually_and_relative_paths_are_dropped` (IO tests) expected `C:\Drawings\plan.axcad` to be kept as a recent file. `PreferencesStore` keeps only fully qualified paths, and on Linux a drive-letter path is not one, so the test cannot pass there. The program is right; the test now uses an absolute path for the system it runs on (`/drawings/plan.axcad` off Windows).
- Searched the Geometry, Model, Commands and IO tests and core code for other system-dependent paths: only RecoveryStore tests use a `C:\` path, and they store and read it back as text, which works on Linux.
- Checked on Windows: IO tests 153 of 153 passed. Not yet checked on Linux (no WSL or Docker here); the next CI run will show whether other Linux-only failures remain.
- Committed as 7eb2de6 and pushed as the second public commit dd98468 (no-reply author). CI run 50592145544: "Windows build and test" and "Core libraries on Linux" both passed.

### Installers rebuilt with the licence files (2026-12-20)
- Requested: "rebuild the installers". Built by scripts/package.ps1 from the clean tree at 7eb2de6 (the uncommitted-change check passed). Smoke test PASS: startup 2,774 ms, 1600x1000 window, user files untouched.
- AxisCAD.exe version 1.0.0-rc.2+7eb2de6fcf6ab07df678ac516c38dd184e3a0da5, copyright "Copyright (c) 2026 AxisCAD contributors. MIT License."
- The zip holds LICENSE, PRIVACY.md, THIRD_PARTY_NOTICES.md, CHANGELOG.md and the licenses folder; the installer takes the whole publish folder, so it installs the same files.
- SHA-256: setup 5fe8b3abd5dda555747adf35bc4f023afb5326c60701d7464ae3cba6cd672450, zip 2e5c28690eaa633bca8345740f40e719aa8eff70d71e9337f2419d85af4ba49a. Unsigned.
- Install test on this PC (same script as for 9f538fb, plus a check for LICENSE and PRIVACY.md): PASS, 30 checks. The installer hash matched SHA256SUMS.txt. The silent per-user install put the files, shortcut and .axcad association in place for the current user only, with nothing machine-wide. Opening the sample through the association showed 19 objects in inches and the Parametric tab. PLOT wrote a valid vector-only PDF, and AxisCAD closed with the drawing unchanged. The silent uninstall removed the program, shortcut, association and Apps entry, and kept the drawing, PDF, preferences and recovery folder. The user's Preferences.json was backed up first and restored. A first attempt stopped before installing anything, because the shell dropped a backslash in the release path; it was rerun with the path quoted.

### Tag v1.0.0-rc.2 and the GitHub-built installer (2026-12-20)
- Requested: "tag v1.0.0-rc.2 and create the release". A lightweight tag (no tagger name or email) on the public commit 237a0eb was pushed on its own. The release workflow, run 50594216990, passed every step: the tag matched the version, then restore, build and tests, packaging (smoke test skipped on the runner), upload, and the draft release. That created a draft pre-release "AxisCAD 1.0.0-rc.2" with the installer, zip and SHA256SUMS.txt. It is not public until the maintainer publishes it.
- The user downloaded the GitHub installer and SHA256SUMS.txt. The installer's SHA-256 01934e9005de11dc2b5ae156fcc1f373ca9e7424446f9abb81c72dc5cd9249a7 matches the list (zip bb306e3a…2c434f, not tested). It is unsigned (Authenticode: NotSigned). The browser held the download as "Unconfirmed": the warning an unsigned, rarely downloaded program gets.
- Install test on this PC: PASS with 30 checks (12:26). The version is 1.0.0-rc.2+237a0eb, and every check was the same as for the local 7eb2de6 build.
- Two earlier attempts failed while the user was using the PC:
  - 12:17: another program came to the front, so the test stopped without sending keys.
  - 12:19: keys sent to AxisCAD had no effect, most likely because focus moved straight after the check.
  - Both cleaned up and restored Preferences.json.
- Found by the 12:17 attempt: the cleanup uninstall ran while the test's AxisCAD was still open. It exited without error and removed the Apps entry, shortcut and association, but left all 78 program files, which Windows had locked. The leftover files were deleted by hand. The installer has no AppMutex or other running-program check: an open issue, not yet fixed.

### Setup and uninstall refuse while AxisCAD runs (2026-12-20, D-059)
- Requested: "yes" (fix the uninstall-while-open gap found above). AxisCAD now holds the named mutex `AxisCAD.Running` while it runs, and installer/AxisCAD.iss has `AppMutex=AxisCAD.Running`.
- Tests: RunningMarkerTests, 2 of 2 passed (the marker exists while created; the installer names the same mutex). Build clean; full suite 1,012 tests, 1,011 passed, 1 skipped.
- Trial installer built from the uncommitted change (package.ps1 -AllowUncommitted -SkipSmoke; not kept). On this PC:
  - Silent per-user install: exit 0. AxisCAD opened from the installed copy, and the mutex was visible.
  - Silent uninstall (/VERYSILENT /SUPPRESSMSGBOXES) while it ran: exit 1. The program files, uninstaller and Apps entry all stayed, and AxisCAD kept running.
  - Silent setup while it ran: exit 1.
  - After the trial's own AxisCAD was stopped, the mutex was gone and the uninstall removed everything (exit 0, folder gone). Preferences.json was backed up and restored.
- Not observed: Inno Setup's interactive "currently running" OK/Cancel message, which is described in Inno Setup's AppMutex help.
- The local install test script now stops its own AxisCAD if it does not close, before its cleanup uninstall.
- Release: the draft GitHub release for tag v1.0.0-rc.2 was built from 237a0eb, without this fix.

### Release candidate 1.0.0-rc.3 (2026-12-20)
- Requested: "push it and release it as rc.3". rc.3 was chosen instead of moving the pushed rc.2 tag. The version is now 1.0.0-rc.3 (Directory.Build.props, README, user guide, installer comment, release workflow examples), and the changelog's "Unreleased" section became the rc.3 section. The file and DXF code (src/AxisCAD.IO.Native, IO.Dxf, Model) is unchanged since f86b381, the rc.2 version commit (git diff), so the drawing file format is the same as rc.2. The locked restore still passes. Build clean; full suite 1,012 tests, 1,011 passed, 1 skipped. Committed as 646fd18.
- Packages from the clean tree at 646fd18:
  - First attempt: the smoke test opened AxisCAD (PASS), but the script stopped because the user's preferences or recovery folder had changed during the test ("UserFilesUntouched: False"). No AxisCAD was running and no file had changed in the past hour, so the cause was not found.
  - The only leftover was an empty session folder in the user's Recovery folder, from 12:31. The mutex trial made it: that trial started AxisCAD without private settings and stopped it forcibly. It was removed, being empty.
  - The rerun passed: startup 4,338 ms, user files untouched. SHA-256: setup e8b4ff23a43548fe8f5b78629d643904cab6fb90a4430665e9eea1d71a5a68d6, zip aad747632ccf109f71bae0612f5f475841bbcf1d7c4667c4aab4a6c0e7415af1. Unsigned.
- Install test on this PC: PASS, 34 checks, version 1.0.0-rc.3+646fd18. The script now takes the expected version as a parameter and has a new step. With the sample open in AxisCAD, the silent uninstall and the silent setup each exited with code 1; the program and uninstaller stayed installed, and AxisCAD kept running. Afterwards AxisCAD closed normally and the silent uninstall removed everything, as before.
- Fixed in this log: the D-059 entry above had replaced the "Remaining for the M6 gate" heading by mistake; the heading is restored below.

### Tag v1.0.0-rc.3 and the GitHub-built installer (2026-12-20)
- The three commits above were pushed as public commits 7189ba6, edec449 and df548d5 (no-reply author; the tree equals main's). CI run 50612169302 on df548d5: both jobs passed.
- A lightweight tag, v1.0.0-rc.3, on df548d5 was pushed on its own. Release run 50612480768 passed every step and created the draft pre-release "AxisCAD 1.0.0-rc.3" (installer, zip, SHA256SUMS.txt). It is not public until the maintainer publishes it. The rc.2 draft is left for the maintainer to delete.
- The user downloaded GitHub's installer and SHA256SUMS.txt. The installer's SHA-256 dc7c7758d5ab76819c0e1a65667ac8ee7df64373734535be8f36fa5537ea1313 matches the list (zip 47503c1a…ff1a, not tested). Authenticode: NotSigned.
- Install test on this PC: PASS with 34 checks at the first attempt (15:54), version 1.0.0-rc.3+df548d5. This includes the D-059 step: with AxisCAD open, the silent uninstall and silent setup each exited with code 1, and nothing was removed. Afterwards: no AxisCAD running, nothing installed, the Recovery folder empty, Preferences.json restored.

### rc.3 published; code signing policy ready for SignPath (2026-12-20)
- The user replaced the draft's notes with the release notes written for downloaders (unsigned-build warnings, the SHA-256 check, features, what is new, not supported, before 1.0) and published "AxisCAD 1.0.0-rc.3" as a pre-release.
- The public API (no sign-in) shows the release as published and a pre-release, with all three files. GitHub's own digests match: the installer dc7c7758…ea1313 and the zip 47503c1a…ff1a.
- An anonymous download of the installer from the release page broke off after about 20 minutes at 50.1 MB of 68.3 MB. Resumed, it arrived complete (68,333,449 bytes) with SHA-256 dc7c7758…ea1313, matching SHA256SUMS.txt and the installer tested above. Drafts are not visible without signing in, so whether the rc.2 draft was deleted was not checked.
- Two outdated changelog lines were corrected on main after the tag: the licence item, and the Narrator limitation.
- SignPath's conditions (signpath.org/terms, read 2026-12-20) ask for team roles with links to the members. CODE_SIGNING_POLICY.md now uses their role names (Authors, Reviewers, Approvers) and links the maintainer's GitHub account, azhar0305-glitch. The application form at signpath.org/apply loads in the browser and could not be read by fetching it. Applying and turning on two-factor sign-in are the maintainer's steps.

### Crosshair size and colour; X/Y axis icon (2026-12-20, D-060)
- Requested: "add crosshair size and colour settings", then "Show y and x axis" (with a screenshot of an L-shaped X/Y marker at the origin).
- New commands: CURSORSIZE (1 to 100 percent of the drawing area's larger side; 100 runs edge to edge), CURSORCOLOR (#RRGGBB, R,G,B, or T for the theme's colour) and AXISICON (On/Off; Enter switches). They are display preferences saved in Preferences.json; they do not touch the drawing or the undo history.
- Tests:
  - CursorCommandTests (8): values, rejected input, Theme, no undo entry.
  - CursorAndAxisIconTests (5): arm length, a short crosshair stops at its arm in the chosen colour, full size reaches the edges, icon placement at the origin or the corner, icon pixels on and off.
  - PreferencesStoreTests: the round trip includes the new values; bad values fall back individually; older files get the defaults.
  - Build clean; full suite 1,029 tests, 1,028 passed, 1 skipped.
- Seen in the real app (smoke.ps1 with private preferences, screenshot): the first version drew the icon's arms in the axis colours, right on top of the red and green axis lines, so only the labels and square showed. They are now drawn in the theme's foreground colour. The second screenshot shows the white L with X and Y labels and the square at the origin. CURSORSIZE and CURSORCOLOR were checked by the rendering and command tests, not yet by hand in the running app.

### Installers rebuilt after D-060 (2026-12-20)
- On request ("rebuild the installers"), scripts/package.ps1 rebuilt artifacts/release from commit c2a0e4d. They are still named rc.3; the version reads 1.0.0-rc.3+c2a0e4d. Package smoke test: PASS. Setup SHA-256 51f126b8…7068f4, zip 58e15b8a…3d7610.
- Not install-tested and not published. A public release of these changes should be numbered rc.4.

### Settings dialogs (2026-12-20, D-061)
- Requested: commands that open pop-up windows for styles and settings, as in CADCraft (functional reference only). The user chose all four groups: dimension styles; text and leader styles; units and drafting settings; and a new options window.
- New:
  - DIMSTYLE, STYLE and MLEADERSTYLE open style windows: list, New, Set current, settings, a sample line for dimension styles.
  - UNITS: units, what happens to existing objects, decimal places and inch fraction, sample.
  - DSETTINGS (also OSNAP): snap spacing, grid snap, grid, angle constraint, polar angle, tracking, dynamic input, object snap and its 14 modes.
  - OPTIONS: crosshair size and colour, axis icon, theme, properties panel, autosave.
  - The command-line versions are -DIMSTYLE, -STYLE, -MLEADERSTYLE, -UNITS and -OSNAP; the registry accepts one leading minus.
  - The ribbon gained View › Settings (Units, Drafting settings, Options).
- Each style window commits its whole table in one transaction (StyleTableEdits). The units window applies units and precision in one transaction (UnitChange.Apply was split so it can join a caller's transaction). Drafting aids and options are preferences, applied at once.
- Tests:
  - SettingsDialogTests (10): a dimension style edit plus a new current style in one undo step, restyling an existing dimension, and undone in one Ctrl+Z; Standard keeps its name; duplicate names are rejected; an unchanged table adds no undo step; styles cannot be removed; bad field values are rejected and leave the style unchanged; text and leader tables; units with fraction precision rescaled in one step and undone; unitless keeps the numbers; bad precision is rejected; drafting settings (snap spacing as an edit, polar, snap modes); options validation; the -NAME commands resolve.
  - Existing tests moved to the -NAME commands. RibbonLayoutTests lists the window's dialog commands.
  - Build clean; full suite 1,039 tests, 1,038 passed, 1 skipped.
- Seen in the real app with a scratchpad UI Automation script (private preferences and recovery folder; aborts if another program has focus): RESULT PASS.
  - Each command (DIMSTYLE, D, STYLE, MLEADERSTYLE, UNITS, DSETTINGS, OS, OPTIONS) opened its window with keyboard focus inside AxisCAD.
  - DIMSTYLE overall scale 50 restyled a 3600 mm dimension (text drawn 125 high) and the status read "Dimension styles: 1 changed. Current dimension style: 'Standard'."
  - A text height of -1 kept the window open with "Text height must be greater than zero."; Esc left "Cancelled: nothing changed."
  - UNITS decimal places 3 gave "Lengths show 3 decimal places."
  - OPTIONS crosshair 20 % showed a short crosshair.
  - -DIMSTYLE still prompted at the command line.
- The screenshots showed three faults, fixed before the final run:
  - The style list kept the system's white list colours in the dark theme. Its rows now use the theme, and the selected row is raised with an accent bar.
  - Check box text was grey on the dark panel.
  - Lengths were rounded to the display precision (0.625 read 0.62). They now show up to six decimals.
  - Windows without a list also had an empty strip on the left.
- Not run: the full ui-scenario.ps1 (its UNITS step now types -UNITS), Narrator on the new windows, the light theme.

### Everyday commands and ease of use (2026-12-20, D-062 to D-067)
- Requested: after "WHAT ELSE ARE MISSING", the user chose "1. 2. A, B AND C": the whole list of missing everyday commands, plus the new-drawing setup (A), zoom to objects drawn outside the view (B) and Esc keeping LINE and PLINE segments (C). The properties panel default (E) was not chosen and is unchanged.
- New:
  - NEW opens a setup window: units, print scale, paper, orientation, with a summary of the sheet area; the drawing opens zoomed to it (D-062).
  - Esc in LINE and PLINE keeps the segments drawn so far as one undo step (D-062).
  - A commit that adds objects outside the view zooms out to show them; ZOOM P goes back; an OPTIONS check box turns it off (D-062).
  - Clipboard: COPYCLIP, CUTCLIP, COPYBASE, PASTECLIP, PASTEORIG with Ctrl+C, Ctrl+X, Ctrl+Shift+C, Ctrl+V, Ctrl+Shift+V (D-063).
  - OOPS, SELECTSIMILAR, SCALETEXT, TXT2MTXT, LAYISO, LAYUNISO, LAYOFF, LAYFRZ, LAYON, LAYTHW, LAYMRG, DIVIDE, MEASURE, ALIGN, PURGE, OVERKILL, WBLOCK (D-064).
  - AUDIT and RECOVER, sharing `DrawingRepair` (D-065).
  - GROUP and UNGROUP; picks select whole groups (OPTIONS or Ctrl+Shift+A turn it off) (D-066).
  - DIMBREAK (D-067).
  - Native format schema 14 (groups, dimension breaks), written only when a drawing uses them.
  - Ribbon: Draw (Divide, Measure), Modify (Align), a Groups group, Dimensions (Break), Blocks (Write), View › Clean up (Purge, Overkill, Audit, Recover), with original icons.
- Tests (new classes): ClipboardCommandTests (5), DrawingSetupTests (3), EverydayToolTests (7), CleanupAndLayoutToolTests (5), WriteBlockAndAuditTests (4), GroupCommandTests (3), DimBreakCommandTests (2), RecoverFormatTests (3), GroupFormatTests (1), DrawingRepairTests (2); engine tests for Esc; the commit event's added objects; preferences round trip. Build clean; full suite 1,076 tests, 1,075 passed, 1 skipped, 0 failed.
- Seen in the real app with a scratchpad UI Automation script (private preferences and recovery folder; input only to its own AxisCAD, aborting if another program has focus): RESULT PASS.
  - NEW with print scale 1:50 showed "A3 landscape at 1:50 covers 21000 × 14850 mm of the drawing" and opened at that area with annotation scale 1:50.
  - LINE with three points then Esc: "Kept the 2 segments drawn."
  - A line to 100000,60000 zoomed the view out to show it ("Zoomed out to show what was drawn outside the view…"); ZOOM P went back.
  - GROUP of a line and a circle; one mouse pick on the line then ERASE erased 2 objects; OOPS restored 2; after Ctrl+Shift+A one pick erased 1.
  - DIMBREAK on a dimension crossed by a line: "Broke 1 dimension at 1 crossing." The screenshot shows the gap.
  - The View tab shows the Clean up group.
- Not run in the real app:
  - Ctrl+C/Ctrl+V on the Windows clipboard: this would have replaced whatever the user had copied. The commands are tested with an in-memory clipboard; the Windows clipboard adapter has no automated test.
  - The WBLOCK save dialog and the RECOVER open dialog and report.
  - Narrator on the new windows; the light theme.
- Limits, as recorded in the decisions: dimension breaks are fixed points (run DIMBREAK again after changes); copies of grouped objects are not grouped; RECOVER cannot read files that are not valid JSON; AUDIT normally finds nothing in an open drawing, because every commit is validated.

### Release candidate 1.0.0-rc.4 (2026-12-21)
- Requested: "rebuild the installers and release it as rc.4". The version is now 1.0.0-rc.4 (Directory.Build.props, README, user guide, installer comment, release workflow examples), and the changelog's "Unreleased" section became the rc.4 section. Unlike rc.3, the file format changed: drawings with groups or dimension breaks are saved as schema 14, which rc.3 cannot open (stated in the changelog). The locked restore passes. Build clean; full suite 1,076 tests, 1,075 passed, 1 skipped. Version commit 3e99fc2.
- Packages from the clean tree at 3e99fc2:
  - The first attempt stopped before building: an AxisCAD the user had started from artifacts\publish held its files. It was not stopped; the user closed it.
  - The rerun passed the smoke test: startup 4,362 ms, user files untouched. SHA-256: setup e1e6b2356e3e8a438efcbe993b5e045077db006d588c629b6136deea4e3a1a9a, zip 4ebc6c62b3fac347e875ffcc5a038bb1dcf7f0d8ffc81843fb2a1d816d607368. Unsigned.
- Install test on this PC: not run. The script stopped before doing anything because AxisCAD is already installed for the user (C:\Users\<user>\AppData\Local\Programs\AxisCAD), and it does not touch an existing installation. Preferences.json was restored from its backup. The Windows Sandbox test still cannot install unsigned builds (Smart App Control, see 2026-12-18).

### Tag v1.0.0-rc.4 and the GitHub-built installer (2026-12-21)
- The rc.4 commits were pushed as public commits 1b83973 and 19d2afe (no-reply author; the tree equals main's). CI run 50722315118 on 19d2afe: both jobs passed.
- A lightweight tag, v1.0.0-rc.4, on 19d2afe was pushed on its own. Release run 50722630600 passed every step and created the draft pre-release "AxisCAD 1.0.0-rc.4" (installer, zip, SHA256SUMS.txt). It is not public until the maintainer publishes it.
- The user downloaded GitHub's installer and SHA256SUMS.txt. The installer's SHA-256 3b342f1c1e63aa9e301f427bcdef6a3f11a07d332832714ed2d519add9b876ca matches the list (zip 7c9be242…d66d58, not tested). Authenticode: NotSigned.
- Install test on this PC (09:40): PASS with 34 checks at the first attempt, version 1.0.0-rc.4+19d2afe. The user had approved removing the installed rc.3 for the test, but it was already gone when the test began, together with its preferences and recovery folder, so upgrading over an installed rc.3 was not tested.
- With the user's approval, rc.4 was then installed for them from the same installer (default choices: the .axcad association, no desktop shortcut). The preferences file the test had created was removed first.

### Clipboard, WBLOCK and RECOVER in the running program (2026-12-21)
- These had automated tests only. They were checked in the installed rc.4 (1.0.0-rc.4+19d2afe) through UI Automation, with private preferences and recovery folders: RESULT PASS, 19 checks, 57 s.
  - Clipboard: Ctrl+C puts AxisCAD objects on the Windows clipboard; Ctrl+V pastes them at a typed point and one Ctrl+Z undoes it; Ctrl+X then Ctrl+Shift+V puts them back at exactly the same coordinates; pasting into a second AxisCAD process works; ordinary text on the clipboard is refused with a message.
  - WBLOCK: the save window writes a file holding the two objects with the right geometry; cancelling the window writes nothing.
  - RECOVER: a file with a zero-radius circle is reported, its line is kept and it opens in a new tab; the damaged file is unchanged; a truncated file is refused.
- The first run reported two failures, both after Ctrl+V. The script was at fault: the original objects stay selected after a paste, and the properties panel shows the drawing's object count only when nothing is selected. The script now clears the selection before counting; the program was not changed.
- Two wording and layout flaws seen in the RECOVER report, not fixed in rc.4 (fixed afterwards, below): it says "1 objects were kept", and its last line runs past the edge of the box, so it has to be scrolled sideways to read "is not changed".

### RECOVER report wording and wrapping (2026-12-21, after rc.4)
- The heading and the status line now use the singular for one object ("1 object was kept"); the wording moved to RecoverText, with 6 test cases.
- The report box wraps long lines and no longer scrolls sideways. The DXF import, DXF export and PDF import reports use the same window, so they wrap too; none of them relies on aligned columns.
- Evidence: Debug build with 0 warnings; full suite 1,082 total, 1,081 passed, 1 skipped, 0 failed. UI Automation run in the Debug app: RESULT PASS, 10 checks, 52 s (RECOVER with one and with two objects kept, and a DXF import report). The DXF export and PDF import reports were not opened in this run.
- AUDIT's "Checked 1 objects, 1 layers" had the same flaw and is fixed the same way. It appeared on every sound drawing with a single layer, and an existing test had expected the wrong wording; that test was corrected and one for a single object added. Full suite afterwards: 1,083 total, 1,082 passed, 1 skipped, 0 failed, 0 warnings.
- The status message after opening a drawing ("Opened part.axcad (1 object).") had the same flaw and is fixed.
- Both were checked in the running Debug app through UI Automation: RESULT PASS, 3 checks (AUDIT with one object; opening files with one and with two objects). The opened message has no automated test in the suite.
- Not in the rc.4 packages; listed under "Unreleased" in CHANGELOG.md.

### Release candidate 1.0.0-rc.5 (2026-12-21)
- Requested: "rebuild the installers and release it as rc.5". The version is now 1.0.0-rc.5 (Directory.Build.props, README, user guide, installer comment, release workflow examples), and the changelog's "Unreleased" section became the rc.5 section. The only changes since rc.4 are the message and report-window corrections above.
- Full suite (Debug): 1,083 total, 1,082 passed, 1 skipped, 0 failed, 0 warnings.
- Packages built on this PC with scripts/package.ps1 from a clean tree: smoke test PASS (startup 6,315 ms, user files untouched). SHA-256: setup 3ea4caa38d3ce9b3f681a355a805c78b34af98bf511c649a8f6690e056698e28, zip 384544ae0ee0cb702923088b7a50d982c02a984cf7a15f6298b15c9fc70fd6c4. Unsigned. This local build was not install-tested.
- Pushed as public commit bcec307 (no-reply author; the tree equals main's). CI run 50806112940 on it: both jobs passed. Only then was the lightweight tag v1.0.0-rc.5 pushed, on its own. Release run 50806627419 passed every step, including "Create draft release". The draft is not public until the maintainer publishes it.
- The user downloaded GitHub's installer and SHA256SUMS.txt. The installer's SHA-256 aa5c08dbf945ad5dd5277404a7ee766b655255132a82c4ff8afd049e50ba6567 matches the list (zip 180aa829…ace555a6, not tested). Authenticode: NotSigned.
- Upgrade test on this PC (18:54, 53 s), with the user's approval: GitHub's rc.5 installed silently over the installed rc.4, without task options. 25 of 26 checks passed in the run; the other one, "one entry in Apps", failed because the script counted a single entry wrongly. Read directly afterwards, there is exactly one entry, AxisCAD 1.0.0-rc.5. The script was corrected; the upgrade was not repeated.
  - Setup refused while rc.4 was open and left it unchanged. After the upgrade: version 1.0.0-rc.5+bcec307, same folder, one uninstaller, every AxisCAD file is the new version, and the installed file names are those of the package plus the uninstaller's two, so nothing is left over from rc.4.
  - Kept: the .axcad association, the choice of no desktop shortcut, the preferences file (a test one; the user had none, and it was removed afterwards), the recovery folder and the drawing file.
  - rc.5 opened a drawing copied from rc.4's samples through the association (19 objects, inches) and plotted it to a vector PDF.
  - Not covered: an upgrade through the setup window rather than silently, an upgrade from rc.3 (the last public release; tested below), and a clean install or uninstall of rc.5 (both tested below). The installer script is unchanged since rc.4, whose install and uninstall were tested, except for the version in a comment.
- rc.5 stays installed for the user.
- Upgrade from rc.3 to rc.5 on this PC (23:40, 76 s), at the user's request: PASS, 34 checks. rc.3 came from the public release page (setup SHA-256 dc7c7758d5ab76819c0e1a65667ac8ee7df64373734535be8f36fa5537ea1313, as listed there) and was installed fresh with the default choices; GitHub's rc.5 then went over it silently.
  - rc.3 itself showed the properties panel, added a line to a drawing and saved it. After the upgrade the preferences file was unchanged and the panel still shown, and rc.5 opened the drawing with all 20 objects and plotted it to a vector PDF.
  - Setup refused while rc.3 was open. Afterwards: one entry in Apps, same folder, no files left over from rc.3, the .axcad association and the choice of no desktop shortcut kept.
  - A first attempt at 18:58 stopped before the upgrade, because a copy of AxisCAD was opened from Windows Explorer while rc.3 was being installed; rc.3 stayed installed until the second run. The program was not at fault.
  - The user's preferences file was set aside during the test and restored unchanged. rc.5 is installed again.
  - Still not covered: an upgrade by clicking through the setup window (tested below).
- Upgrade from rc.3 to rc.5 through the setup window (2026-12-22 13:57, 40 s), at the user's request: PASS, 19 checks. rc.3 from the public release was installed silently with the .axcad association turned off, so that the window had an earlier choice to keep. Setup was driven by posting a click message (BM_CLICK) to its buttons: they show in UI Automation as panes without patterns, and no keys or mouse input were sent.
  - With rc.3 open, setup showed "Setup has detected that AxisCAD is currently running. … click OK to continue, or Cancel to exit." Cancel closed setup and left rc.3 unchanged and open. The OK path (close AxisCAD, then OK) was not tried.
  - With rc.3 closed, the pages were: Select Additional Tasks, Ready to Install, Installing, Completing; no folder question. The choices page showed both boxes unticked (read from the screenshot; the check list does not expose its ticks), so the earlier choice was kept over the default. The last page had "Start AxisCAD" ticked, and Finish started the installed rc.5.
  - Afterwards: version 1.0.0-rc.5+bcec307, one entry in Apps, no files left over from rc.3, and still no association or desktop shortcut, as chosen before.
  - The association was then turned back on with a silent rc.5 run (/TASKS="associate"), as the user had it, and the user's preferences file was restored unchanged. rc.5 is installed.
  - Earlier runs of the same test that morning: two stopped at the Cancel button (the script looked for UI Automation buttons; one of these runs also used the unedited script by mistake) and one had 4 failed checks, all script mistakes (an empty list read as "no page", a text the check list does not expose, and two miscounted Apps entries); a direct reading showed one entry. Each run put rc.5, the association and the preferences back.
- Clean install and uninstall of GitHub's rc.5 on this PC (2026-12-22 20:55, 36 s), at the user's request: PASS, 34 checks, with the same script as for rc.4. The installed rc.5 was uninstalled silently first (exit 0, folder removed).
  - Install with the .axcad association: version 1.0.0-rc.5+bcec307, licence texts, LICENSE and PRIVACY.md, samples, Start menu shortcut, open command and Apps entry for the current user only.
  - A sample opened through the association (window after 2.2 s; 19 objects, inches, Parametric tab) and plotted to a vector PDF. Silent setup and uninstall both refused while it was open.
  - Silent uninstall removed the program, shortcut, association and Apps entry, and kept the drawing, the PDF, the preferences and the recovery folder.
  - Afterwards rc.5 was installed again for the user with the association (/TASKS="associate"): one Apps entry, no desktop shortcut, preferences unchanged.
  - The uninstall window's questions were tested afterwards (below).
- Uninstall window questions on GitHub's rc.5, on this PC (2026-12-22 23:12, 40 s), at the user's request: PASS, 22 checks. Both data folders (the user's preferences file; the log and an empty recovery folder) were copied first and put back byte for byte at the end; rc.5 was then installed again with the association. Buttons were pressed by posting BM_CLICK to them.
  - A: "No" to "Are you sure you want to completely remove AxisCAD and all of its components?" closed the uninstaller; AxisCAD stayed installed.
  - B: "Yes", then "No" to both questions. The preferences question names %APPDATA%\AxisCAD and the recovery question %LOCALAPPDATA%\AxisCAD; both say drawings are not stored there, and the recovery one warns that recovery copies can hold unsaved work. "AxisCAD was successfully removed" followed. Program and Apps entry removed; both folders kept.
  - C: after a silent reinstall, "Yes" to everything removed the program, the Apps entry and both folders.
  - The questions open inside the uninstall progress window, and the uninstaller runs as _unins.tmp from a folder in %TEMP%. Two earlier runs missed them because the script looked only at top-level windows and at other process names; one of them left an uninstaller waiting at its first question, which was stopped by its process id with nothing removed. In the first of those runs the "successfully removed" message appeared about a minute after "Yes" without the script answering the questions; that run is not explained (the questions may have been answered by hand), and the passing run shows them within 2 s.
  - Inno Setup leaves an is-…-uninstall.tmp folder in %TEMP% after an uninstall (with a _unins-done.tmp marker); the two left by these runs were deleted.
  - Not checked: which button has keyboard focus on each question (the Sandbox test of 2026-12-18 found No).

### rc.5 published (2026-12-22)
- The maintainer published "AxisCAD 1.0.0-rc.5" as a pre-release at 19:11 UTC. Several earlier attempts that day had not gone through: from outside the account the release stayed a draft (the public API and Releases page listed only rc.3 and the download links answered 404).
- Checked from outside the account: draft false, pre-release true. All three files downloaded; setup and zip match SHA256SUMS.txt, and the setup and the checksum list are byte-identical to the ones install-tested (setup aa5c08db…6ba6567).
- The first published text was the workflow's one-line default ("Unsigned build from bcec307…"), because the notes had not been pasted into the edit box. The maintainer then pasted artifacts/release-notes-rc5.md; the published notes are identical to that file (updated 19:35 UTC). A first comparison wrongly reported a garbled ellipsis: the check read GitHub's reply in the console's code page, not UTF-8.
- The rc.4 draft is not visible from outside the account; whether it has been deleted is not known here.

### Remaining for the M6 gate
- Narrator by ear: done 2026-12-19 (above), for the main window, the drawing and Layer colour.
- Physical 100-mm print check (carried over from M5; needs the user and a printer).
- User decisions: the licence (MIT, D-058) and CI on a hosted runner (GitHub Actions, passing since 2026-12-20) are done.
- Decided 2026-12-18: per-object and ByBlock linetype/lineweight (LAY-02) and right-to-left/Dhivehi text (ANN-01) are left out of Release 1 (D-033).