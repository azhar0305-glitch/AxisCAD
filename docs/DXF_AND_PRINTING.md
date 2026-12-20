# File interoperability and plotting

## Native drawing contract
Extension .axcad is provisional. Versioned JSON root has format identifier "AxisCAD", schemaVersion, documentId, units, settings, ordered layers/linetypes/textStyles/dimStyles/leaderStyles (schema 7, only when leaders are used; D-044)/blocks (schema 8 adds arcLength and ordinate dimension kinds, written only when used; D-045; schema 9 adds spline and wipeout entities, written only when used; D-046; schema 10 adds attdef and table entities and insert attribute values, written only when used; D-047; schema 11 adds object and layer transparency, the annotation scale, annotative styles and dimension and leader size factors, written only when used; D-048; schema 12 adds region and image entities, gradient hatch patterns and external-reference blocks (path only, no contents), written only when used; D-049–D-052)/entities/layouts/constraints (schema 13, written only when a drawing has parametric constraints: id, kind, references to an object part by entity id, part and vertex or segment index, sense, fixed X and Y, and for dimensional constraints name, value and label location; an older schema containing constraints is refused; D-054). Entity discriminators and identifiers stable across reload. Persist model-space ownership separately from block and paper-space collections. Maintain ordered serialization for reproducible fixture comparisons; unknown fields follow explicit migration/forward compatibility policy. Store doubles as numeric JSON, no NaN/Infinity; use validated schema or explicit reader, never type-name execution. Recovery and atomic storage per architecture.

## DXF scope
Target ASCII R2000 (AC1015) and R2018 (AC1032) after adapter prototype verification; report actual supported versions and test on another independent reader. Binary DXF is optional. Evaluate netDxf (MIT, archived upstream) against maintained alternatives; verify current license, supported types, package restore, .NET 10 runtime and limitations. Do not implement proprietary DWG parsing; if future commercial SDK is proposed, obtain user approval.

| Feature | Import/export contract |
|---|---|
| HEADER and units | Read $INSUNITS; warn if unitless/unknown. NEVER rescale silently. Preserve or explicitly convert on export. Respect known angle/base conventions where relevant. |
| LINE, POINT, CIRCLE, ARC | Exact analytic model geometry, correct radians/degrees and arc direction. DXF OCS/extrusion must be transformed if planar and supported, otherwise warn. |
| LWPOLYLINE, POLYLINE | 2D vertices, closed flag, signed bulge. Unsupported 3D vertices, widths or mesh flags explicitly reported. |
| ELLIPSE, SPLINE | Validate ellipse axes and parameterization. SPLINE (D-046): flat splines are read exactly from degree, knots, control points and weights; fit-point-only splines are fitted by AxisCAD and reported; written in control-point form. WIPEOUT is not read (reported); it is written as its outline polyline and reported. |
| LAYER, LTYPE | Names, visibility/freeze/lock, color, ACI/truecolor, plot flags, lineweights and supported dash patterns. Preserve ByLayer/ByBlock; no arbitrary pattern approximations without warning. Transparency (D-048): object transparency is group code 440 both ways (ByBlock is read as ByLayer); layer transparency is the `AcCmTransparency` extended data (code 1071) both ways. Annotative styles are written as plain styles with objects at their current size, and reported. |
| BLOCK, INSERT | Base point, transform, nested references, inherited effective styling; validate cycles. Nonuniform transforms unsupported. Attributes (D-047): ATTDEF in blocks and ATTRIB values on inserts are read and written; per-reference attribute positions are not kept; constant/multi-line attributes are reported. ACAD_TABLE is read as a block of its graphics; AxisCAD tables are written as lines and text (reported). |
| TEXT, MTEXT | Content, height, rotation, style, supported alignment; explicitly report font replacement or unsupported formatting. |
| DIMENSION, HATCH | Supported kinds and styles; preserve associativity only when mapped correctly; report detached imported dimensions, unsupported hatch boundaries and output approximations. Linear, aligned, angular (3-point and 2-line), radius, diameter, ordinate (X/Y) and arc length (ARC_DIMENSION) are read and written; a rotated ordinate is written as the nearer X or Y type and reported (D-045). |
| Layouts/viewports | Map paper-space content and view scale only if verified. Preserve unsupported layouts through original file retention, not false claims. |
| XREF, proxy/3D, ACIS, images | Unsupported initial release; no remote resolution. List entity type/count, source handles and impact. |

### Import safety and behavior
1. Preflight file extension/header/size, choose units and mode (new document or transactional import into existing document with conflict resolution).
2. Parse into staging model; validate entity counts, finite values, reference integrity, encoding and supported geometry. Enforce depth/resource limits and cancellation strategy.
3. Produce ImportReport: file name/version, interpreted units, total entity count, imported count, unsupported/degraded count by type, warnings/errors and entity identifiers/handles. Count unique records; make degraded vs skipped distinctions clear. If critical parse failure leave active document unchanged.
4. Preview/confirm import if loss exists. Keep original source untouched. Suggested default is Save As native file after import. If supported, preserve opaque original DXF records only when safe, with well-defined semantics; otherwise retain source separately and disclose that re-export cannot preserve unsupported data.
5. Export to staging file, validate and replace after user confirmation. Show ExportReport before lossy conversion; user must explicitly accept degraded or skipped content. Do not overwrite original DXF by default.

### Round-trip acceptance
Fixture includes exact endpoints, arc angles/sweep, bulge, colors/weights/layers, 2 nested block instances and metric/imperial document units. Compare semantic geometry after native→DXF→native, ignoring expected handle/name normalization. Tolerance documented per entity and unit. Include unitless, legacy version, non-planar geometry, malformed file, huge counts, duplicate/cyclic block definitions, unsupported entities, text encoding and empty files. Where possible validate using independently generated fixtures and reader, not merely the same library on both sides. Document feature matrix per released version.

## Plot model and page geometry
All paper coordinates expressed in mm. Model remains at 1:1. For scale 1:n, paper length mm = model length drawingUnits × mmPerDrawingUnit / n. Example 5,000 mm at 1:50 = 100 mm on paper; 12 ft at 1:48 = 76.2 mm. PDF uses 72 points/inch, thus point length = mm × 72 / 25.4. Windows WPF print geometry uses device independent units (96 / inch); final printer adapter transforms validated paper coordinates exactly once. Unitless model requires explicit physical unit selection for exact-scale plot. Plot Fit computes largest uniform scale inside printable area; distinguish it clearly from an exact-scale job, report actual denominator.

Paper sizes A0 841×1189, A1 594×841, A2 420×594, A3 297×420, A4 210×297 mm; Letter and Legal use actual inch dimensions converted to mm. Swap width/height for landscape. Printer capabilities supply supported sizes, imageable area, orientation and margins; PDF supports custom sizes safely. Warn if exact-scale content clips; never silently shrink. Plot region: extents, window or visible view; calculate origin, centering, clipping, lineweight and styles from PlotPlan. Layout: paper viewport rect maps model center/rotation to physical scale; clip model content inside viewport; viewport border independently plottable; paper content drawn at physical paper size. Preview is same plan and ordering, transformed to screen. Transparency (D-048) is not plotted: plots and the preview draw objects opaque.

## Plot styles and output
- Profile has name, mode (screen color / grayscale / monochrome / custom), optional color-to-output-color and weight overrides, linetype policies, print lineweights toggle, background white default. Save own JSON format. Provide CTB-inspired workflow but no CTB/STB import promises.
- Effective entity weight is mm on paper, independent of model scale; hairline handling explicit. Include ByLayer/ByBlock resolution. Dashes follow documented scaling policy. Text, hatch, curves and dimension symbols vector where possible; font embedding/subsetting subject to license, otherwise explicit path conversion or font fallback. No screenshot-based PDF.
- Evaluate SkiaSharp PDF document API or alternative vector writer as an isolated adapter. Verify output page size and path content from independent PDF tools; test unsupported effects. For direct Windows printer path, use WPF PrintDialog and actual PrintTicket/PrintCapabilities with vector DrawingVisual or validated XPS paginator; avoid routing raster screen snapshot. Do not launch external PDF viewer silently to print.
- Preview show paper size, scale, margins, plot area, warnings, current printer and profile. Export PDF to requested path with confirmation on overwrite; printer send reports actual queue submission, not physical print completion.
- Test 100 mm measured vector line, 0.25/0.5 mm strokes, landscape and margins, hidden/non-plot layers, clipped viewports, color/grayscale/monochrome, multiple layouts, Unicode text, unavailable printer/cancel and invalid path. Physically measure sample output on Windows with driver scaling disabled before claiming print accuracy.

## Regions, gradients, pictures and attached drawings (D-049–D-053)
| AxisCAD | DXF export | DXF import |
|---|---|---|
| Region | Closed polylines, circles and ellipses of its boundary; reported as a loss (REGION holds solid-modelling data) | REGION is not read (unsupported, reported) |
| Gradient hatch | Solid HATCH with gradient data LINEAR / CYLINDER / SPHERICAL, both colours as true colours | Gradient hatches read with both colours (true colours taken from group 421 in ASCII DXF); inverted forms swap colours; other shapes become radial and are reported |
| Picture (IMAGE) | Its frame as a closed polyline, reported as a loss: the DXF library cannot write IMAGE | IMAGE with its IMAGEDEF path, pixel size and U/V vectors; clipping is reported and ignored |
| External reference | An ordinary block with its current contents, reported as a loss | A block with the XRef or overlay flag and a path becomes an external reference, loaded from its file when the drawing is opened |

Plotting: gradients are PDF shadings (type 2 axial, type 3 radial, a stitched function for cylinder) and WPF gradient brushes on Windows printers. Pictures are PDF image XObjects (RGB with an SMask when the picture has transparency) and bitmaps on printers. A picture whose file is missing prints as a crossed box. PUBLISH writes several sheets as pages of one PDF using the same plans as PLOT.

## Parametric constraints (D-054)
| AxisCAD | DXF export | DXF import |
|---|---|---|
| Geometric and dimensional constraints | Not written; the objects are written where they are now, and the report lists the number of constraints lost | DXF parametric data (ACAD_ASSOCNETWORK and related objects) is not read; the objects come in unconstrained |

Constraint markers and value labels are screen-only: PLOT, PUBLISH and PDF export never draw them.
