# AxisCAD — Product requirements

Status: baseline specification. Version: 0.1. Product name is provisional.

## 1. Product goal and boundaries
An offline Windows 2D drafting application with accurate editable vector geometry, familiar CAD keyboard workflows, dependable file interchange and print output. Primary users: residential drafting, property subdivision diagrams, construction planning, technical drafting. Default installation works without internet. Windows 11 x64 is the initial supported platform; test Windows 10 only where its OS/runtime support policy and target environment permit. Explicitly publish supported OS versions. ARM64 is optional later. No representation that drafts are certified surveys, construction approvals or structural designs.

Priority labels: P0 = foundational milestone; P1 = required for intended 2D v1; P2 = optional post-v1. Only mark complete when acceptance tests pass. See docs/ROADMAP.md for release gates.

## 2. Document/session and workspace
- DOC-01 P0: New/Open/Save/Save As/Close, dirty indicator, recent files, unsaved-change prompt, recovery, document settings and native .axcad file. Multiple document tabs with isolated viewport, selection, undo and command contexts by P1.
- DOC-02 P0: Default model units selectable: mm, cm, m, inch, foot or unitless. Drawing model is 1:1. Unit changes explicitly distinguish rescale geometry versus reinterpret units; imported unitless files require a choice. Default templates metric mm and imperial inch. Decimal and architectural feet/inches display with configurable precision; use strict supported syntax (see COMMANDS). Round only displayed values, not stored geometry.
- UI-01 P0: original dark-neutral shell, top file and document controls, contextual tool options, left tool rail, central canvas, right collapsible inspector, bottom console/status. Model/layout tabs on bottom, responsive docking, resizable menus, light/dark themes. No unauthorized assets.
- UI-02 P0: canvas crosshair, cursor coordinates, grid, axes, selection highlighting, transient previews, zoom and pan, fit/zoom extents, keyboard focus. Distinguish model grid from paper appearance. Work on 100%, 125%, 150% and 200% Windows display scaling.
- UI-03 P1: layer and property inspector with editable validated fields; selection count, mixed values, layer filter, search, context menu; hide tools if unavailable. Keyboard navigation and accessible names for controls. Support configurable shortcut aliases, status toggles and user preferences.
- UI-04 P1: multiple documents and per-document undo/redo; no accidental command targeting inactive document. Confirm or cancel active transaction before switching.

## 3. Drawing and precision tools
| ID | Priority | Requirement / acceptance |
|---|---|---|
| DRW-01 | P0 | LINE, POINT, CIRCLE center/radius or diameter, RECTANG opposite corners, PLINE connected segments open/closed. Preview shows coordinates and geometry; cancel creates nothing; coordinate entry produces exact stored geometry. |
| DRW-02 | P1 | ARC three-point and center/start/end; ELLIPSE center/major/minor axis; polyline bulge arcs, closed polygon, construction/ray lines, spline only after evaluated curve implementation. Reject collinear arcs or zero-length curves. Spline is a release stretch goal if not supported in DXF correctly; disable explicitly if deferred. |
| PRE-01 | P0 | World Cartesian coordinates, absolute, relative and polar input; grid and configurable snap increments; ORTHO horizontal/vertical; midpoint, endpoint, center and nearest object snapping. |
| PRE-02 | P1 | Intersection, perpendicular, tangent, quadrant, insertion, node and geometric-center where mathematically defined. Polar increment tracking, object-snap tracking and one-shot snap override. Resolve deterministic candidates, visually confirm snap, honor visible/unlocked target policy. |
| PRE-03 | P1 | Dist, area, list, angle and ID coordinate inquiry. Closed polygon/bulged area, distance and perimeter in correct units; explain unsupported boundaries and never present nonclosed paths as area. |
| SEL-01 | P0 | Click, multi-select, Shift remove, left-to-right enclosing window, right-to-left crossing window; empty click clears; hidden/locked entities handled consistently. Hit tolerance independent of zoom. |
| SEL-02 | P1 | Property filters, select all eligible, grip editing of points/endpoints/radii/polyline vertices and vertex insertion/deletion. Entity handles are stable across redo. |

## 4. Modification and organization
| ID | Priority | Requirement / acceptance |
|---|---|---|
| MOD-01 | P0 | ERASE, MOVE, COPY, ROTATE, SCALE, MIRROR; specify base point and deltas/angle/factor; repeated copy option; previews and exact transactions. |
| MOD-02 | P1 | OFFSET line, circle, arc and supported polylines; TRIM and EXTEND against valid boundaries with click-side selection; FILLET radius, CHAMFER distances, BREAK and JOIN where valid. Explicitly reject unsupported self-intersections, invalid arc cases or disjoint joins. |
| MOD-03 | P1 | STRETCH via crossing window with selected vertices; EXPLODE block/polyline preserving effective layer/style; ARRAY rectangular/polar; PEDIT open/close/edit vertices. Preserve source unless explicitly selected for deletion. |
| MOD-04 | P1 | MATCHPROP, Draw order (front/back), duplicate detection optional. Do not modify locked layer entities. All operations undoable and editable. |
| LAY-01 | P0 | Layer 0 always present; create, rename, assign, make current, visible, freeze, lock, color, linetype, lineweight, plot flag. Unique case-insensitive names; prevent deleting in-use layer without reassignment; no deletion of layer 0. |
| LAY-02 | P1 | ByLayer, ByBlock and explicit values, with coherent nested-block resolution. Linetype dash pattern in model units, continuous/dashed/center/hidden patterns, configurable display lineweight; plot weights in physical mm. |
| HIS-01 | P0 | Undo/redo command transaction restores exact model and references; new edit clears redo. Selection/preview not history unless model changes. Memory budget and save-point tracking. |

## 5. Annotation and symbols
- ANN-01 P1: single-line text and multiline text, styles/fonts, height, rotation, alignment and editable content. Use available/redistributable fonts; substitution warnings. No borrowed SHX fonts. Unicode including Dhivehi right-to-left shaping should be tested separately; do not promise full support until verified.
- ANN-02 P1: associative linear horizontal/vertical and aligned dimensions, angular, radial, diameter; dimension styles for text height, precision, units, arrows, extension gaps and offsets, scale and override text. Recompute on source changes; if reference missing show detached/unresolved state, not a false measurement. Dimension geometry remains vector on plot.
- ANN-03 P1: hatch solid and basic parallel-line patterns within supported closed boundaries; support holes and reject self-intersections; associativity for supported boundaries. Pattern origin, angle, spacing, scale. Warn for unsupported DXF pattern definitions.
- BLK-01 P1: named block definitions with basepoint, insert translation/rotation/scale, reusable geometry, block edit updates instances, nested blocks with cycle detection, explode. Uniform transforms required first; nonuniform scale must preserve transformed curves via valid type conversion or reject. P2: attributes and dynamic block-like behaviors.

## 6. Interoperability, printing and layouts
- IO-01 P0: native save/open and automatic recovery; schema versioning, atomic writes, backup, validated import, readable diagnostics; no silent data loss.
- IO-02 P1: DXF import/export of declared entity/style set; R2000 and R2018 ASCII targeted subject to verified adapter; units, layers, colors, line types, block references, text, curve orientation, dimensions and model/paper space when supported. Coverage report before saving unsupported items; never claim general DWG read/write.
- PRT-01 P1: model-space plot window/extents/display; A0–A4, Letter, Legal and custom sizes subject to printer capabilities; portrait/landscape; scale fit or exact 1:n, explicit units and paper margins; plot origin, centering and preview. Vector PDF plus Windows print dialog/queue. No browser print dependency.
- PRT-02 P1: paper-space layouts with physical paper units, one or more clipped model viewports, viewport scale and pan lock, model annotations and paper title blocks, layouts saved per document; no accidental model scaling.
- PRT-03 P1: color, monochrome, grayscale and custom color-to-pen weight settings, selectable saved plot profiles in an original JSON format; do not imply Autodesk CTB/STB file import. Correct physical lineweights and vector text/paths. Print at actual size, warn printer driver may scale.
- P2: DWG after approved licensing and tests; additional exchange formats SVG/STEP/IFC only with scope review.

## 7. Non-functional acceptance targets
- NFR-01 correctness: double precision, explicit tolerance policy; analytical geometry tests and round-trip errors documented. Precision display is configurable; no fixed-pixel geometry math. Unit conversion exact based on defined factors (1 ft = 304.8 mm).
- NFR-02 performance: on a reference Windows x64 machine (4+ CPU cores, 16 GB RAM, integrated graphics, documented screen/DPI), 10,000 typical visible entities should sustain median interactive frame time ≤33 ms during pan/zoom; target p95 ≤50 ms. A 100,000-entity document should remain usable with viewport culling and no sustained hang; record actual benchmark and limitations. Typical snap feedback target ≤50 ms. Use logs/profiling rather than claiming speed.
- NFR-03 recovery: configurable autosave interval default five minutes when dirty; recover without original file modification; no partial destination after failed save. Use safe storage in %LOCALAPPDATA%, explicit recovery UI and rotating backups.
- NFR-04 security: treat files as untrusted; bounded resource limits, validate finite coordinates/counts/strings/indexes, cancel long operations, avoid executing embedded content or remote links. No external requests by default. Never persist absolute sensitive paths unnecessarily.
- NFR-05 usability: responsive canvas, keyboard input while drafting, undo/redo available, clear unsupported operation reasons. UI focus must not hijack text editing. Readable errors and consistent shortcuts.
- NFR-06 distribution: signed installer if a trusted certificate is available, otherwise explicitly disclose unsigned status; versioned release, dependencies and third-party notices; no admin requirement for standard per-user install where feasible; uninstall must preserve user documents and offer explicit preference cleanup.
- NFR-07 validation: deterministic test fixtures, cross-platform tests for core algorithms and Windows runtime tests for UI/printing. Document supported versions/features with evidence. No simulated pass results.

## 8. User acceptance scenarios
A. Draw a 12 ft × 14 ft room by coordinate entry, snap wall openings, dimension in feet/inches, measure area = 168 sq ft and plot at an exact scale.
B. Create a 30 m × 20 m rectangular property, subdivide into ten 6 m × 10 m equal plots, each 60 m², total 600 m²; layers, labels, dimensions, native save/reopen and vector print.
C. Draw and edit an arc/polyline, trim/extend/offset, undo every action, redo and compare exact model snapshots.
D. Import a DXF from an independently generated sample; inspect unit/layer/block data, edit, export, reopen independently and review all import/export warnings.
E. Print a 5 m model dimension at 1:50; PDF vector geometry measures 100 mm on paper. Test A4/A3 and actual physical print without driver fit-to-page.
F. Close abruptly after an unsaved edit, restart, select a recovery copy, verify native original was not overwritten.

## 9. Out of scope for initial 2D release
True DWG compatibility, 3D modelling/rendering, BIM, parametric constraints, photorealistic rendering, civil survey adjustments/geodesy, plugins/scripts running untrusted code, collaboration, raster underlays, GIS projections, dynamic objects, full external references, AutoCAD UI reproduction. Optional improvements require explicit scope and milestone updates.
