# Requirements status (Release 1, Milestone 6)

Every P0 and P1 requirement in PROJECT_REQUIREMENTS.md is traced here to its evidence and to anything that is not done. The status words mean:
- **Met** — implemented end to end, with tests or UI-scenario evidence.
- **Partial** — what is missing is listed.
- **Deferred** — left out of Release 1 with the user's approval (DECISIONS D-033). "Met except deferred items" means everything else in the requirement is met.

Evidence names:
- Test classes are under `tests/`.
- "UI scenario" means `scripts/ui-scenario.ps1`, run against the real application (see PROGRESS.md for its runs).
- "Sandbox" means `scripts/sandbox-test.ps1`.

Last updated 2026-12-19.

## Documents and user interface

| ID | Pri | Status | Evidence | Not done / notes |
|---|---|---|---|---|
| DOC-01 | P0 (tabs P1) | Met | NativeFormatTests, AtomicFileWriterTests, RecoveryStoreTests, MultiDocumentTests, PreferencesStoreTests (recent list); UI scenario: save, reopen, forced stop and recovery, Recent menu | — |
| DOC-02 | P0 | Met | UnitConversionTests, UnitChangeTests (rescale vs reinterpret), DxfTests (unitless import asks), PrecisionTests (configurable display precision, M6) | — |
| UI-01 | P0 | Met | UI scenario screenshots; a11y audit (layout at small sizes); ThemeContrastTests (dark/light) | Windows contrast themes not followed (D-035, disclosed) |
| UI-02 | P0 | Met | Real Windows sessions at 100, 125, 150 and 175 %: UI scenario 130 checks and a11y audit 45 checks each (`scripts/display-scale-check.ps1`, PROGRESS); SceneRendererTests (same DIP position at 100–200 %), WindowFitTests. Toolbar layout (D-039): audit 51 checks at the six small-screen sizes at 125 %. Rerun 2026-12-19 after the toolbar and status-bar additions: UI scenario 263 checks PASS at all four scales, after fixing the status bar running off the edge and the layer list shrinking to half a row at 175 % (LayerPanelFitTests); a11y audit PASS at 100 %, keyboard sections skipped at 125–175 % because another process held focus | 200 % is not offered on the 1920×1080 test display; covered by the audit's layout pass at the 200 % window size only |
| UI-03 | P1 | Partial | LayerAndPropertyTests (validated inspector fields, mixed values), a11y audit (names, Tab order) | Deferred: layer filter and search, configurable aliases. Narrator checked by ear on 2026-12-19 (main window, drawing items, Layer colour dialog: all read correctly); Narrator's own item navigation and the other dialogs not yet heard |
| UI-04 | P1 | Met | MultiDocumentTests (per-document undo, switching cancels the active command) | — |

## Drawing, precision, selection

| ID | Pri | Status | Evidence | Not done / notes |
|---|---|---|---|---|
| DRW-01 | P0 | Met | CurveCommandTests, AcceptanceScenarioTests, InputParserTests; UI scenario | — |
| DRW-02 | P1 | Met except SPLINE | CurveCommandTests (ARC), EllipseCommandTests, PolylineEditTests (bulges), ConstructionLineCommandTests | Deferred: SPLINE (the requirement allows it only after an evaluated curve exists) |
| PRE-01 | P0 | Met | InputParserTests (absolute, relative, polar, feet-inch), SnapTests (grid, ortho, endpoint, midpoint, centre, nearest) | — |
| PRE-02 | P1 | Partial | SnapTests (intersection, perpendicular, tangent, quadrant, node, polar tracking), MoreSnapTests (insertion, geometric centre, apparent intersection, extension, parallel; D-043); after rc.1: TrackingIsometricTests (object snap tracking, crossings, polar guides, typed distance from a tracked point, isometric ORTHO and grid snap, isocircles; D-048), UI scenario OTRACK, DYN and ISO steps | Object snap tracking added after rc.1 (D-048). Deferred: one-shot overrides |
| PRE-03 | P1 | Met | InquiryCommandTests (DIST, AREA with bulges, LIST, ANGLE, ID; open paths refused) | — |
| SEL-01 | P0 | Met | SelectionTests (window/crossing, Shift remove, hidden/locked, zoom-independent tolerance) | — |
| SEL-02 | P1 | Met | OrganizeCommandTests (QSELECT), SelectionTests, GripTests (vertex add/remove, stable ids on redo) | — |

## Modification, layers, history

| ID | Pri | Status | Evidence | Not done / notes |
|---|---|---|---|---|
| MOD-01 | P0 | Met | TransformCommandTests, ModifyTests | — |
| MOD-02 | P1 | Met | ModifyTests (OFFSET, TRIM/EXTEND, FILLET, CHAMFER, BREAK, JOIN; refusals) | — |
| MOD-03 | P1 | Met | RestructureTests (STRETCH, EXPLODE, ARRAY), PolylineEditTests (PEDIT) | — |
| MOD-04 | P1 | Met | OrganizeCommandTests (MATCHPROP, DRAWORDER, locked layers untouched) | Duplicate detection is optional and not done |
| LAY-01 | P0 | Met | LayerAndPropertyTests (create, rename, current, on/off, freeze, lock, colour, linetype; lineweight and plot flag added in M6, D-038) | — |
| LAY-02 | P1 | Met except deferred items | LinetypeTests, LinetypePlotTests, SceneRendererTests (lineweight display, M6), ProfileAndScaleTests (plot weights in mm) | Deferred: per-object linetype and lineweight overrides and ByBlock; everything is ByLayer (D-033) |
| HIS-01 | P0 | Met | DocumentTransactionTests (exact restore, redo cleared, count budget 1000, save point) | — |

## Annotation and blocks

| ID | Pri | Status | Evidence | Not done / notes |
|---|---|---|---|---|
| ANN-01 | P1 | Met except deferred items | TextTests, TextCommandTests (styles, height, rotation, alignment; missing characters reported) | Deferred: right-to-left text and Dhivehi (D-033, D-022) |
| ANN-02 | P1 | Met | DimensionTests, DimensionCommandTests (associative recompute, styles, override text) | No ordinate, baseline or continue dimensions (not required) |
| ANN-03 | P1 | Met | HatchTests, HatchCommandTests (holes, self-intersection refused, associativity); after rc.1: RegionCommandTests (internal point among crossing lines, gradient fills), CurveArrangementTests, AttachFormatTests, AttachPlotTests, AttachRenderingTests (D-049, D-050) | Boundaries: circles, full ellipses and closed polylines (D-025); after rc.1 also any enclosed area by internal point (not associative unless one closed object), gradients (D-049, D-050). Areas bounded by part of an ellipse are refused |
| BLK-01 | P1 | Partial | BlockTests, BlockCommandTests, BlockFormatTests (insert transforms, nesting limits, redefinition updates instances in one undo step, explode); IncomingBlockTests (drawing files and built-in symbols as blocks: unit conversion, name matching, nesting, redefinition, one undo step; D-041); UI scenario Symbols and INSERTFILE steps; after rc.1: BlockEditorTests and AttributeCommandTests, AttributeFormatTests, UI scenario block editor and attribute steps (D-047) | Block editor (BEDIT) and attributes (P2) added after rc.1 (D-047); dynamic block behaviour not implemented |

## Files and output

| ID | Pri | Status | Evidence | Not done / notes |
|---|---|---|---|---|
| IO-01 | P0 | Met | NativeFormatTests (schemas 1–6, damaged files refused), LeaderFormatTests (schema 7, leaderless drawings kept at 6), AtomicFileWriterTests, RecoveryStoreTests; after rc.1: ConstraintFormatTests (schema 13, damaged constraints refused; D-054) | — |
| IO-02 | P1 | Met within its declared set | DxfTests, DxfSamples (R2000 and R2018 round trips, conversion report) | Layouts are not carried in DXF (reported). No commercial-reader check |
| PRT-01 | P1 | Partial | PlotPlannerTests, PdfOutputTests (100 mm measured in the PDF), DriverOutputTests (Microsoft Print to PDF) | Physical printer scale not measured with a ruler |
| PRT-02 | P1 | Met | LayoutTests, LayoutCommandTests, LayoutRenderingTests, LayoutFormatTests | — |
| PRT-03 | P1 | Met | ProfileAndScaleTests (colour, grayscale, monochrome, pen table, own JSON profiles) | — |

## Added beyond the Release 1 scope

| Item | Evidence | Notes |
|---|---|---|
| Parametric constraints (PROJECT_REQUIREMENTS §9 lists them as out of scope; built at the user's instruction, D-054) | NonlinearSolverTests, ConstraintSolvingTests, ConstraintCommandTests, ConstraintFormatTests, ConstraintRenderingTests, UI scenario Parametric step | Not done: expressions between parameters, reference constraints, constraints in blocks, ellipse and spline constraints, symmetric and smooth |

## Non-functional

| ID | Status | Evidence | Not done / notes |
|---|---|---|---|
| NFR-01 | Met | ToleranceTests, UnitConversionTests (1 ft = 304.8 mm exact), PrecisionTests (display precision) | — |
| NFR-02 | Met at 10k | `scripts/bench.ps1` (PROGRESS, M6 performance) | Renderer timings, not on-screen frames. 100k with everything visible: p95 just over 50 ms |
| NFR-03 | Met | RecoveryStoreTests; UI scenario forced stop and recovery | — |
| NFR-04 | Met | NativeFormatTests and DxfTests (limits, non-finite values, damaged input); no network code in the runtime | — |
| NFR-05 | Met | UI scenario (keyboard drafting, Esc, undo); a11y audit | — |
| NFR-06 | Met, unsigned | `scripts/package.ps1`; Sandbox clean install and uninstall (both questions tested) | Not code-signed (disclosed; SignPath Foundation applied for, D-058). Licence: MIT (D-058) |
| NFR-07 | Partial | 754 tests, UI scenario, a11y audit, Sandbox | CI on a hosted runner has not run (needs a push) |
