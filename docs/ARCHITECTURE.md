# Technical architecture

## 1. Solution structure and dependencies

```text
AxisCAD.sln
global.json
Directory.Build.props
Directory.Packages.props
src/
  AxisCAD.Geometry/    (net10.0; pure math and predicates)
  AxisCAD.Model/       (net10.0; entities, documents, styles, layouts)
  AxisCAD.Commands/    (net10.0; command state machine, transactions)
  AxisCAD.IO.Native/   (net10.0; versioned JSON and recovery)
  AxisCAD.IO.Dxf/      (net10.0; isolated third-party adapters)
  AxisCAD.Rendering/   (net10.0; SkiaSharp, render/cache/plot contracts)
  AxisCAD.Plotting/    (net10.0; page transforms, vector output)
  AxisCAD.Desktop/     (net10.0-windows; WPF, MVVM, input, printer adapter)
tests/
  AxisCAD.Geometry.Tests/
  AxisCAD.Model.Tests/
  AxisCAD.Commands.Tests/
  AxisCAD.IO.Tests/
  AxisCAD.Rendering.Tests/
  AxisCAD.Plotting.Tests/
  AxisCAD.Desktop.Tests/  (net10.0-windows; printer adapter via XPS files, no printer needed)
fixtures/              (original DXF/native drawings + expected results)
installer/             (Inno Setup script)
docs/
.github/workflows/     (Windows build/test and core tests)
artifacts/             (ignored release outputs)
```

Geometry has no dependency on other projects. Model depends on Geometry; Commands on Model and Geometry; IO adapters, Rendering and Plotting on Model/Geometry. Plotting (plot plans, vector traversal, PDF writer) does not depend on Rendering; Rendering depends on Plotting only to draw plot previews (D-031). Desktop composes all, maps input and controls and owns WPF/threading. Keep boundaries intentional instead of creating empty projects for unused features; scaffold in phases. No SQLite needed for drawings. No WebView or Electron.

## 2. Domain contracts (names illustrative)
- Point2, Vector2, Bounds2, Angle, Transform2 (double affine matrix) immutable value types. Distinguish point and displacement.
- GeometryContext / TolerancePolicy: model units, linear and angular tolerances, relative epsilon, scale-aware comparisons. Start with absolute linear tolerance 1e-7 drawing units, relative 1e-12 at operation scale, angular 1e-10 rad; adjust through tests and documented physical tolerance policy. Use local-origin calculations for large coordinates and never merge distinct tiny features solely due to huge global origin.
- Intersections return typed results (none, point, tangent, overlap, coincident, invalid). Don't divide by near-zero; handle parallel lines, overlapping segments, zero-length input and discriminant clamping only within numerical tolerance. Use robust predicates when required. Bounds account for arc extrema and transformed entities.
- CadDocument: stable Guid, schema version, units, revision, dictionaries of layers/styles/entities/blocks/layouts, ordered model-space entity references, active settings and metadata. Use immutable snapshot or controlled copy-on-write state; no renderer fields or UI pointers.
- CadEntity: stable EntityId, layerId, property overrides, draw order and explicit geometry type. Concrete lines, points, circles, arcs, polylines with bulge, ellipses, spline (only with verified semantics), text, dimensions, hatch, insert, construction entities. Define invariant checks for each. ARC stores center/radius/start angle/sweep signed using a single convention; DXF adapter handles conversion. Circle radius > 0; vertices not repeated except intentional closure; bulge = tan(signed sweep/4). Store angles in radians internal, command angles in degrees.
- Layer: stable ID/name, visible, frozen, locked, plottable, color/lineweight/linetype. Default layer 0. Computed effective style resolves ByLayer/ByBlock correctly; keep hidden/locked policy distinct.
- BlockDefinition: ID/name/basepoint/owned entities; Insert: instance transform and definition reference. Detect cycles, recursion limit; nested draw traversal and hit paths. Ensure dimension refs include entity path/feature rather than absolute endpoints when associative.
- Dimension: kind, associative references (entity id + named feature, optional stable vertex ID), fallback geometry, offset/style, override text/status. Evaluate measured value from source geometry; mark invalid or detached rather than fabricating values.
- Layout: name, paper mm, margins, page orientation, plot style, ordered paper entities, list of viewports (paper bounds, target/model center and view orientation, denominator, lock state). Viewport entities refer to model not duplicate geometry.
- IUserPreferences, IClock, IFileSystem or equivalent abstractions only where they improve testing.
- IDrawingSerializer / IDxfAdapter returns ImportResult with document, entity coverage/warning list and source metadata. No model dependency on DXF classes.
- IPlotService creates immutable PlotPlan with physical page dimensions, transform, clip and render options. Screen and plot share scene semantics, not pixel output.

## 3. Transaction engine
ToolSession per active document is a state machine; input events include pointer points, picked IDs, option tokens, numeric/coordinate entry, enter, escape. CommandRegistry maps names and aliases to factories. ICommandSession produces prompts, preview, validation, then one or more proposed model mutations. Edits are committed through TransactionService, returning change set (old/new entities, definitions, references, layer rules, revision). Apply atomically; roll back entire change set on invalid state. Undo/redo stores inverse or before/after deltas with stable IDs, bounded memory and save-point identity (not simply undo stack count). New edit invalidates redo. Tools whose interaction commits repeatedly (e.g. consecutive LINE segments) must group entries by finished command and explicitly define Esc after a segment; use transient staging until Enter for the initial implementation.

Selection service tracks eligible entity IDs and transient grips; reconcile after undo/remove/layer changes. Previews are separate and never enter file serialization or spatial index. Use transaction events to invalidate render caches, bounding boxes and affected dimension references. Dependency graph avoids cyclic references.

## 4. View transform and rendering
World X right, Y up, Z absent in initial geometry. Screen origin top left, Y down. For unrotated orthographic view in WPF DIPs:
```text
screenX = width/2  + (worldX - centerX) * scale
screenY = height/2 - (worldY - centerY) * scale
worldX = centerX + (screenX - width/2) / scale
worldY = centerY - (screenY - height/2) / scale
```
Scale is positive DIPs per drawing unit, clamped to safe finite bounds. Apply DPI exactly once from DIP to Skia pixel canvas (read actual canvas/client size), and invert consistently for hit testing. Preserve world under the pointer during wheel zoom; pan delta in DIPs divided by scale. Test round trip at several DPI/scales and large offset coordinates.

Use SKElement initially. Render grid/axes, committed geometry, selection/grips, previews and UI overlays separately. Use camera-relative doubles before casting to SKPoint floats; never store geometry in float. Adaptive grid spacing (1/2/5 × powers of 10), avoid drawing excessive lines, clipping and culling; avoid per-entity WPF controls. Build renderer facade to support later GPU path. Cache paths/styles with version keys; bounded caches, dispose native objects. Distinguish screen-pixel line weight/snap radius from model dimensions and paper-mm plot widths. Render linetypes consistently; evaluate text shaping, fallback fonts and right-to-left shaping separately.

Spatial index (R-tree or uniform grid benchmarked) maps world bounds to entity IDs; update transactionally. Search window or nearest snap only within tolerance converted from DIPs; exact geometry predicates decide crossing/enclosing/hit tests. Intersection snaps computed within cursor neighborhood and bounded candidates. Tie break by priority, pixel distance, stable ID. Never snap to hidden/frozen geometry; locked geometry may serve read-only snaps, not mutable selection. Make this configurable only with documented tests. Measure full frames and snap latency. Build immutable snapshot for background work; dispatch only UI changes on UI thread. Cancellation/frame coalescing prevents queue backlog.

## 5. Persistence, diagnostics and deployment
Versioned JSON native schema; explicit discriminators and migrations. Do not serialize arbitrary .NET type names or unsafe polymorphic classes. Round-trip finite doubles using invariant serialization. Validate all references, cycles, entity counts, bounds, strings and supported types before swapping active document. Unsupported newer schema is read-only or blocked with message, never rewritten. Use same-directory temporary file, flush, atomic replace/move, rotating backup; on failure keep original. Autosave separate path under LocalAppData, identify document and timestamp, recovery never overwrites user source automatically.

Structured local log (size/rotation limits), redact drawing content and user secrets. Error dialog with clear action and technical details optionally copyable. Untrusted DXF parse in bounded/cancellable worker; for very large/untrusted cases evaluate separate process with timeout and memory protections rather than assuming Task cancellation stops parser. Enforce preflight file byte size and limits (initial 100 MB, 500k entities, 64 nesting depth, configurable with validated boundaries); no embedded command execution. Report unsupported entities.

Release build self-contained directory, Windows installer, optional code signing, third-party notices, checksums, settings and recovery paths documented. Installer must test real native Skia dependencies on clean Windows. Keep user drawings outside installation and preserve on uninstall.

## 6. Future 3D architecture (not v1)
Maintain coordinate convention, transforms, entity ownership, command transactions, style and file adapter seams. Introduce Vector3/Point3, Transform3, camera and coordinate systems in a separate Geometry3D project; do not simply append Z to every 2D entity. Start with 3D wireframe and orthographic/isometric views, then face/extrusion/revolve, then B-rep/boolean kernel evaluation and mesh/tessellation. SkiaSharp is a 2D renderer, not solid modeling infrastructure. Choose GPU renderer/kernel only after a spike comparing accuracy, robustness, file interoperability, maintenance and licensing. Keep 2D regression suite green; extend native schema via migrations. STEP/IGES/solid DXF/ DWG separately gated. No commercial SDK purchase without user approval.
