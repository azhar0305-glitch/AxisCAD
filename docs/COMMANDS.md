# CAD command and input specification

## Shared dispatch and prompts
Command line, tool icons and context menus use one registry. Commands are case-insensitive; full name and aliases resolve when idle. Dynamic autocomplete lists supported commands only. Prompt shows requested point/quantity/selection and bracketed valid options. Enter confirms current input or finishes sequence where permitted; idle Enter repeats last successfully finished command, not undo/file operations unless explicitly enabled. Esc cancels active command and discards staged changes, second Esc clears selection; Ctrl+Z / Ctrl+Y undo/redo when drawing focus (text fields retain normal editing). Keyboard aliases are configurable and collisions reported. Right-click context menu must not accidentally complete geometry. Mouse wheel zoom at cursor, middle button pan, optional wheel double-click extents. F3 OSNAP, F7 grid, F8 ORTHO, F9 grid snap, F10 polar tracking, F11 object tracking only when implemented. Delete invokes ERASE when focus is canvas. CTRL+S/O/N standard actions. Coordinate status and toggle states must reflect real engine state.

## Grammar
- Absolute Cartesian: 100,200 (x,y in current drawing units). WCS origin.
- Relative Cartesian: @100,200 (from last accepted point of current command; if none, prompt for base point).
- Relative polar: @100<45 (distance 100 units, angle 45 degrees counterclockwise from +X).
- Decimal scalar: 25.4; signed where allowed. Invariant decimal dot and comma coordinate separator. Reject mixed locale ambiguity, NaN, infinity and malformed values.
- Direct distance entry: positive distance in current cursor direction after anchor, respecting ortho/polar if enabled; if direction undefined request a point.
- Imperial: explicit syntax such as 12' 6-1/2" and 12' 6.5" when chosen; parse fractions strictly, denominator nonzero; convert using exact unit factors. For first release of imperial parsing, support labeled scalar lengths and comma-delimited coordinate pairs, document accepted syntax and reject ambiguous unit mixes.
- Angle numbers in degrees, internally radians; normalize where required, reject invalid sweeps/radii/factors and provide clear messages. Input precedence explicit numeric point > snap/tracking > free pointer; explicit coordinates are never silently snapped. ORTHO and polar mutually exclusive by default.
- Every prompt supports a legal cancel path and validation retries; invalid tokens no model changes.

## Command catalogue
P0 foundational, P1 Release 1, P2 deferred. Select tools accept preselection where valid and prompt otherwise. Prompt lists show minimum implementation; further options only when tested.

| Name (alias) | Priority | Minimum sequence/options |
|---|---|---|
| LINE (L) | P0 | Start; next point(s); Enter finishes; Close after ≥3 distinct vertices or Undo last staged point. Line chain is atomic. |
| PLINE (PL) | P0/P1 arcs | Start; next vertex; Close/Undo/Enter; P1 Arc/Line modes with bulge. |
| CIRCLE (C) | P0 | Center; radius or Diameter option; cursor preview. |
| RECTANG (REC) | P0 | First corner; opposite corner; reject zero area; closed polyline. |
| POINT (PO) | P0 | Specify point; finish. |
| ARC (A) | P1 | Three points or Center/Start/End with explicit direction; reject collinear/zero radius. |
| ELLIPSE (EL) | P1 | Center; major axis endpoint; minor radius; validate. |
| SPLINE (SPL) | P1 stretch | Implemented after rc.1 (D-046); see the row below. |
| POLYGON (POL) | P1 | Sides ≥3; center; inscribed/circumscribed radius; orientation. |
| XLINE (XL) / RAY | P1 | Origin and direction; infinite or half-infinite; safe viewport clipping. |
| ERASE (E) | P0 | Select eligible; Enter confirm. |
| MOVE (M) / COPY (CO) | P0 | Select; base; destination; COPY Repeat/Enter. |
| ROTATE (RO) | P0 | Select; base; angle or reference. |
| SCALE (SC) | P0 | Select; base; positive factor or reference length. |
| MIRROR (MI) | P0 | Select; two axis points; Delete source? default No. |
| OFFSET (O) | P1 | positive distance; select entity; choose side; repeated or Enter. |
| TRIM (TR) / EXTEND (EX) | P1 | Boundary selection; Enter; target and click-side; repeat; Enter. |
| FILLET (F) | P1 | Radius; pick two supported segments near desired corner; Trim option; report impossible. |
| CHAMFER (CHA) | P1 | Two distances; select two supported segments; Trim option. |
| BREAK (BR) | P1 | Select curve; first/second points; preview retained geometry. |
| JOIN (J) / PEDIT (PE) | P1 | Select curves; validate shared endpoints/tolerance; close/open/edit as applicable. |
| STRETCH (S) | P1 | Crossing window; base; displacement; move included vertices. |
| ARRAY (AR) | P1 | Select; Rectangular or Polar; counts and spacing/center & angle; preview. |
| EXPLODE (X) | P1 | Select eligible instances/polyline; confirm; preserve effective styles. Leaders (D-044) become lines, a solid-hatch arrow (open arrows: lines) and their note as text. |
| MATCHPROP (MA) | P1 | Source then destination(s); property selection. |
| LAYER (LA) | P0 | Open manager or options; create/current/rename/toggle/lock. Implemented options: New, Set, Rename, On/Off, Freeze/Thaw, Lock/Unlock, Color, Linetype, Lineweight (LW: mm 0–10 or Default; M6), Plot/NoPlot (P/NP; M6), Delete. The layer panel has the same operations (Weight button, Plt toggle). |
| PROPERTIES (PR) | P0 | Toggle inspector; read/edit supported selected fields. |
| DIST (DI) / ID | P1 | Two points / one point; report units and coordinates. |
| AREA (AA) | P1 | Closed boundary or point polygon; area and perimeter. |
| ANGLE / LIST | P1 | Pick two directions / entity; report model data. |
| TEXT (T) / MTEXT (MT) | P1 | Placement, height, angle, style, content; multi-line editor. |
| DIMLINEAR (DL) / DIMALIGNED (DAL) | P1 | Extension points or supported source; placement and style. |
| DIMANGULAR (DAN) | P1 | Two lines or vertex/points; select angular placement. |
| DIMRADIUS (DRA) / DIMDIAMETER (DDI) | P1 | Select circle/arc; placement. |
| DIMSTYLE (D) | P1 | Create/select/update style with preview. |
| SPLINE (SPL) — implemented (D-046) | P2 | Points the curve passes through (Method → CV for control vertices); Close (smooth), Undo; Enter finishes. One undo step. |
| DONUT (DO) — implemented (D-046) | P2 | Inside and outside diameters, then centres until Enter; each donut is a solid-filled ring and its own undo step. |
| REVCLOUD — implemented (D-046) | P2 | Two corners (default), Polygonal points, or Object (closed polyline, circle, ellipse or spline, replaced); Arc length sets the chord. |
| WIPEOUT — implemented (D-046) | P2 | Corners of an area that hides what is behind it (Enter closes), Polyline (optionally erased), Frames On/Off for all wipeouts. |
| REGION (REG) — implemented (D-049) | P2 | Select closed objects, or lines, arcs and open polylines that meet end to end; each loop becomes a region and its objects are erased. Self-crossing loops are refused. One undo step. |
| UNION (UNI) / INTERSECT (IN) — implemented (D-049) | P2 | Select two or more regions: they become one region (the first keeps its identity). INTERSECT of regions that do not overlap changes nothing and says so. |
| SUBTRACT (SU) — implemented (D-049) | P2 | Regions to keep, Enter, then regions to take away (erased). Holes are kept as inner boundaries. |
| BOUNDARY (BO) — implemented (D-049) | P2 | Pick points inside areas enclosed by any objects (crossing lines included); a closed polyline (Object type Polyline) or a region (Region) is drawn around each. Islands Yes/No. Edges along part of an ellipse always give a region. Enter commits all in one undo step. |
| LENGTHEN (LEN) — implemented (D-046) | P2 | Pick to measure; DElta / Percent / Total / DYnamic, then picks near the end to change (lines, arcs, open polylines). One undo step per change. |
| DIMARC (DAR) — implemented (D-045) | P2 | Select an arc, then the dimension arc location (Text option). Follows the arc. |
| DIMORDINATE (DOR) — implemented (D-045) | P2 | Feature point, then leader end: X distance for a mostly vertical leader, Y for a mostly horizontal one; Xdatum / Ydatum / Text options. Datum is the drawing origin. |
| DIMBASELINE (DBA) / DIMCONTINUE (DCO) — implemented (D-045) | P2 | Pick a linear, aligned, angular or ordinate dimension, then points; one undo step per dimension; Select picks another base; Enter finishes. |
| QDIM — implemented (D-045) | P2 | Select objects, Enter, then the dimension line position; Continuous (default) / Baseline / Ordinate. One undo step. |
| MLEADER (MLD) — implemented (D-044) | P2 | Arrow tip, landing location, then the note in the multi-line editor (`\P` on the command line; Enter for no note). The note goes on the side of the landing away from the tip. Current leader style, text style and layer; one undo step. TEXTEDIT (ED) edits the note; the inspector edits contents, leader style, text style and landing, and can empty the note. |
| MLEADERADD (MLA) / MLEADERREMOVE (MLR) — implemented (D-044) | P2 | Pick a leader (or have one selected), then arrow tips to add, or leader lines to remove; each pick is one undo step; Enter finishes. The last line cannot be removed. |
| MLEADERALIGN (MLAL) — implemented (D-045) | P2 | Select leaders, Enter, pick the leader to align to, then a direction; landings move onto that line, arrow tips stay. One undo step. |
| MLEADERSTYLE (MLS) — implemented (D-044) | P2 | New / Current / Rename / Arrow kind (Closed, Open, Dot, None) / Arrow size / Text height / Landing length (0 = none) / List. A change restyles every leader using the style, as one undo step. The toolbar's leader style list sets the current style, or the style of selected leaders. |
| HATCH (H) | P1 | Pick supported closed loop(s)/boundary; pattern/style; apply. Internal point also works among crossing objects: the area found is filled with its computed boundary (not associative) unless it is exactly one closed object and its islands (D-049). |
| GRADIENT (GD) — implemented (D-050) | P2 | HATCH with a gradient fill: Pattern › GRadient asks for the shape (Linear, Cylinder, Radial) and the second colour (#RRGGBB or R,G,B); the first colour is the hatch's own. Angle sets the direction. |
| BLOCK (B) | P1 | Name; base; select; create definition and optional replace with insert. |
| INSERT (I) | P1 | Definition; insertion; scale; angle. |
| INSERTFILE | P1 | Choose an `.axcad` drawing; its model objects become a block named after the file (base point: the file's origin), then insertion as INSERT. Units converted; layers and styles matched by name; an existing block of that name is redefined (D-041). |
| XATTACH (XA) — implemented (D-052) | P2 | Choose an `.axcad` or `.dxf` drawing; it is attached as an external reference named after the file and placed with INSERT's prompts. Its contents are read from the file each time the drawing opens; its layers appear as `name$layer`. |
| XREF (XR) — implemented (D-052) | P2 | List (Enter), Reload (reads every attached file again), Bind (name: becomes an ordinary block saved in the drawing), Detach (name: removes the reference and every placement). One undo step each. |
| IMAGEATTACH (IAT) — implemented (D-051) | P2 | Choose a picture (PNG, JPEG, BMP, GIF, WebP, TIFF); lower-left corner, then width or a second point (sets rotation); Enter places it at 96 pixels per inch. The file stays outside the drawing. |
| IMAGE (IM) — implemented (D-051) | P2 | List (Enter; shows whether each file is found), Reload, Detach (file name), Frames ON/OFF. |
| SYMBOL (SYM) | P1 | Symbol name (`?` lists the 8 built-in symbols), then insertion as INSERT. A block of the same name already in the drawing is reused unchanged (D-041). |
| BEDIT (BE) — implemented (D-047) | P1 | Block name (or the selected reference's block): opens it in its own tab; Save (Ctrl+S) puts it back as one undo step; BCLOSE or closing the tab offers to save. |
| BCLOSE — implemented (D-047) | P1 | Finish the block editor in the active tab (offers to save). |
| ATTDEF (ATT) — implemented (D-047) | P2 | Tag (Invisible toggles), question, default value, then start point, height and rotation as for TEXT. |
| ATTEDIT (ATE) — implemented (D-047) | P2 | Pick a block reference, then a value for each attribute (Enter keeps). INSERT asks for values of a block with attributes. |
| TABLE (TB) — implemented (D-047) | P2 | Columns, rows, top-left corner (Column width, Text height options); then each cell's text in turn (\P new line, "." empties, click another cell, Enter finishes). |
| TABLEDIT — implemented (D-047) | P2 | Click a cell, then type cells in turn as for TABLE. |
| FIND — implemented (D-047) | P2 | Words in text, notes, dimension overrides, attribute values and table cells of the selection or the drawing; Match case / Whole words; replacement, Remove, or Enter to select the matches. One undo step. |
| ZOOM (Z) | P0 | Extents/Window/Previous/factor; no model mutation. |
| PAN (P) | P0 | Drag/point pair; no model mutation. |
| UNDO (U), REDO | P0 | Revert/reapply latest transaction or clear disabled state. |
| NEW, OPEN, SAVE, SAVEAS | P0 | Native dialogs, errors and unsaved prompts. |
| DXFIN, DXFOUT | P1 | Import/export dialog and coverage summary. |
| PDFIMPORT (PDFIN) | P2 | Choose a PDF → page and scale (real size = paper × N) and "keep as one block" → convert on a worker (Esc cancels) → report when anything was changed or left out → pick the lower-left corner; scale/rotation options as INSERT. Vector content only; one undo step (D-042). |
| IMPORT (DXFIN) — implemented M4 | P1 | File dialog (OPEN also accepts .dxf) → parse on a worker (Esc cancels) → report of degraded/skipped records with handles, units choice for unitless files (numbers never rescaled) → Open drawing opens a new tab named after the file; the DXF is never modified. |
| EXPORT (DXFOUT) — implemented M4 | P1 | File dialog: DXF R2018 or R2000 → converted in memory and read back → report (losses need explicit "Write DXF") → atomic replace. Replacing the DXF the drawing came from needs a second confirmation. |
| AUTOSAVE — implemented M4 | P1 | Interval in minutes (default 5, 0 = off) for recovery copies of changed drawings. Command line: --autosave-minutes=N, --autosave-seconds=N, --recovery-dir=PATH. |
| LAYOUT (LO) — implemented M5 | P1 | Options New (name, default LayoutN; switches to it) / Set / Rename / Delete (removes the objects on it; undoable) / Model / List. The Model and layout tabs under the canvas do the same (right-click: Page setup, Plot, Rename, Move left/right, Delete); "+" adds a layout. Switching space is not an undo step. |
| MVIEW (MV) — implemented M5 | P1 | Layouts only. Two corners in paper mm, or Fit (the printable area). The new viewport shows the model extents; VPSCALE sets an exact scale. |
| VPSCALE — implemented M5 | P1 | Pick a viewport (or preselect one), then 1:50, 1/50, 50, 2:1, imperial 1/4"=1'-0" or Fit. Refused on a locked viewport. |
| VPLOCK — implemented M5 | P1 | On/Off, then pick viewports; a locked viewport keeps its scale and view (VPSCALE, VPPAN and the inspector refuse changes). |
| VPPAN — implemented M5 | P1 | Pick a viewport, base point, second point (paper); the model view moves with the cursor. |
| PLOT (PRINT), Ctrl+P — implemented M5 | P1 | Dialog: output (vector PDF or an installed printer), paper (A4-A0, Letter, Legal, custom), orientation, margins, model area (Extents/Display/Window corners) and scale (Fit or exact, never shrunk), centre or offset, plot profile with editor; live preview from the same plot plan with every warning. PDF: save dialog with overwrite confirmation, worker with Stop, atomic write. Printer: system print dialog, capability check (paper, scaling, printable area) with explicit confirmation of mismatches; reports queue submission, not printing. Layouts plot at 1:1 on their own page. |
| PUBLISH (PUB) — implemented (D-053) | P2 | Dialog: the model (when it has content) and layouts of this drawing, plus drawings added from files; tick, remove and reorder sheets; Publish writes one PDF with a page per sheet in the background (Cancel stops; no partial file). |
| PAGESETUP — implemented M5 | P1 | Paper, orientation, margins and profile. On a layout it is saved in the drawing (undoable); in model space it is kept for the open drawing and used by PLOT. |
| XLINE (XL) — implemented M6 | P1 | A point, or Horizontal / Vertical / Angle (degrees); then one or more through points; Enter finishes. Each line is its own undo step. Unbounded (D-032): kept out of extents and ZOOM E, clipped to the view and to the plot area. OFFSET, MOVE/COPY/ROTATE/MIRROR, grips (base point) and the inspector work; TRIM refuses them with a message. |
| RAY — implemented M6 | P1 | Start point, then through points; half-unbounded, otherwise as XLINE. |
| PAN (P) — implemented M6 | P0 | Base point, second point; the view moves by the difference. Not an undo step and never changes the drawing. Middle-button drag still pans. |
| PRECISION (PREC) — implemented M6 | P0 (DOC-02) | Metric and unitless drawings: decimal places 0–8 (defaults: mm 2, others 4). Feet and inches: smallest fraction of an inch, 1/n with n = 1, 2, 4 … 256 (default 16). D restores the default. Display only; geometry is never rounded. Stored in the file and undoable; also in the inspector ("Precision") with nothing selected. Layout paper millimetres keep their default. |
| LTSCALE (LTS) — implemented M6 | P1 | Positive factor (≤ 10⁶) for all dash patterns; stored in the file and undoable; also in the inspector ("Linetype scale"). |
| LAYER … LT — implemented M6 | P0 | LAYER option LT (Linetype): layer name, then Continuous, Dashed, Hidden, Center, Phantom, DashDot or Dot (any case). The layer panel's "Linetype" button does the same. |
| OSNAP … TAN — implemented M6 | P1 | Tangent snap from the previous point to circles, arcs and ellipses (and their polyline arcs). |
| OSNAP … INS, GCE, APP, EXT, PAR — implemented (D-043) | P1 | Insertion (text and block insertion points), Geometric centre (closed polylines), Apparent intersection, Extension and Parallel. The last three use objects the pointer has rested on (250 ms). Also: right-click or Shift+F10 on the OSNAP status button for a checklist of all snaps. |
| PEDIT (PE) — implemented M6 | P1 | Pick a polyline, then Close/Open, Insert vertex (point on the polyline; an arc segment splits into two arcs), Delete vertex (neighbours joined straight), Straighten (all arcs to lines). Each option is one undo step; Enter exits. Grips: segment midpoints insert a vertex (straight) or bend the arc; a single selected vertex grip offers RV (Remove vertex). |
| MATCHPROP (MA) — implemented M6 | P1 | Pick the source, then destinations (or preselect them): layer and colour; text also gets style and height, dimensions their style. Locked destinations are refused. |
| DRAWORDER (DR) — implemented M6 | P1 | Select, then Front or Back; locked layers are refused; one undo step. |
| SELECTALL, Ctrl+A — implemented M6 | P1 | Selects every selectable object in the active space (not hidden, frozen or locked layers). |
| QSELECT — implemented M6 | P1 | Object type (from the types present, or All), then an optional layer name and colour; selects the matches in the active space. |
| Recent drawings — implemented M6 | P1 | Toolbar "Recent": the last 10 drawings opened, saved or imported (numbered, with "Clear list"); a missing file offers removal. |

| OTRACK, F11 — implemented (D-048) | P1 | Object snap tracking, off by default (status button OTRACK). Rest on a snap point for 250 ms to pick it up (again to drop it); guides run horizontally and vertically from it, or at every polar increment with polar on, or along the isometric axes in isometric drafting. A crossing of two guides wins over one guide. A typed distance on one guide is measured from the tracked point. |
| DYN, F12 — implemented (D-048) | P1 | Dynamic input, on by default: the prompt and what is typed (or the distance and angle from the previous point, or the coordinates) beside the pointer. Display only; input still goes to the command line. |
| ISODRAFT (ISO), F5 — implemented (D-048) | P2 | Left / Top / Right / Off; Enter turns it on in the current plane. Status button ISO; F5 moves to the next plane. ORTHO follows the plane's axes, grid snap uses the isometric lattice, the grid and crosshair follow. |
| CURSORSIZE — implemented (D-060) | P2 | Crosshair size: a whole number from 1 to 100, the arm length as a percentage of the drawing area's larger side; 100 (the default) runs the lines edge to edge. Enter keeps the current size. Kept between sessions; does not change the drawing. |
| CURSORCOLOR — implemented (D-060) | P2 | Crosshair colour as #RRGGBB or R,G,B, or Theme (T) for the theme's colour (the default). The pick box takes the same colour. Kept between sessions; does not change the drawing. |
| AXISICON — implemented (D-060) | P2 | On / Off; Enter switches. The X/Y axis icon (on by default) is drawn in model space at the origin when the whole icon fits there, otherwise at the lower-left corner. Kept between sessions; does not change the drawing. |
| ELLIPSE … I — implemented (D-048) | P2 | Isocircle, offered in isometric drafting: centre, then radius or a point on it, on the current plane. |
| Transparency — implemented (D-048) | P2 | Properties panel row Transparency: ByLayer or 0–90 (%), for one or many objects. Layer panel button Transparency: 0–90. MATCHPROP copies it. Plots stay opaque. |
| ANNOSCALE (CANNOSCALE) — implemented (D-048) | P2 | Annotation scale as 1:50, 1/50, 50, 2:1 or 1/4"=1'-0"; also the Anno status button and the inspector row "Annotation scale" with nothing selected. Annotative objects in model space are resized in one undo step. |
| STYLE / DIMSTYLE / MLEADERSTYLE … AN — implemented (D-048) | P2 | Annotative on or off: sizes become paper sizes, drawn × the annotation scale in model space. |

| GEOMCONSTRAINT (GC) — implemented (D-054) | P2 | Choose Horizontal, Vertical, PErpendicular, PArallel, Tangent, Coincident, COLlinear, CONcentric, Equal or Fix, then pick as the GC command of that kind. |
| GCCOINCIDENT — implemented (D-054) | P2 | Pick two points (the nearest end, centre or vertex is used); the first stays, the second moves to it. Option Object: the second pick is a line, segment, circle or arc the point must lie on. |
| GCHORIZONTAL, GCVERTICAL — implemented (D-054) | P2 | Pick a line or a straight polyline segment; option 2Points: two points kept level (or one above the other). |
| GCPARALLEL, GCPERPENDICULAR, GCCOLLINEAR — implemented (D-054) | P2 | Pick two lines or straight polyline segments; the second turns (or moves) to meet the first. |
| GCTANGENT, GCCONCENTRIC, GCEQUAL — implemented (D-054) | P2 | Tangent: a line and a circle or arc, or two circles or arcs, kept touching on the side they are on now. Concentric: two circles or arcs. Equal: two lines (length) or two circles or arcs (radius). |
| GCFIX — implemented (D-054) | P2 | Pick a point; it stays where it is. |
| DIMCONSTRAINT (DCON) — implemented (D-054) | P2 | Choose ALigned, Horizontal, Vertical, Radius, Diameter or ANgular, then as the DC command of that kind. |
| DCALIGNED, DCHORIZONTAL, DCVERTICAL — implemented (D-054) | P2 | Pick two points (option Object: a line or segment, its two ends), place the label, then type a length or press Enter to keep the measured one. Named d1, d2, … |
| DCRADIUS, DCDIAMETER, DCANGULAR — implemented (D-054) | P2 | Pick a circle or arc (angular: two lines or segments), place the label, then a value (angles in degrees) or Enter. |
| PARAMETERS (PAR) — implemented (D-054) | P2 | Lists the dimensional constraints. Type `name=value` (for example `d1=2500` or `width=12'`) to change one; the geometry follows in one undo step. Rename asks for the old and the new name. Enter finishes. |
| DELCONSTRAINT — implemented (D-054) | P2 | Select objects and Enter (or preselect): their constraints are removed and the objects stay where they are. Option All removes every constraint. One undo step. |
| AUTOCONSTRAIN — implemented (D-054) | P2 | Select up to 150 objects: adds coincident ends, horizontal and vertical lines and segments, and line–circle tangencies they already meet; ones that would over-constrain are skipped and counted. One undo step. |
| CONSTRAINTBAR (CBAR) — implemented (D-054) | P2 | Show or Hide the constraint markers and labels (Enter toggles); also the Parametric tab's Show button. Screen only; a user preference. |

Not implemented in Release 1, with user approval (M6, D-033): SPLINE (added after rc.1, D-046), BEDIT (added after rc.1, D-047), object-snap tracking (F11, added after rc.1, D-048), one-shot snap overrides, insertion and geometric-centre snaps, layer filter/search, configurable aliases, per-object and ByBlock linetype and lineweight, right-to-left text.

## State and test examples
LINE: start (0,0), then @10,0, then @10<90, Enter → two segments, final point (10,10) within tolerance; one undo removes both. Esc before finish removes all staged points. Invalid @foo,1 re-prompts.

CIRCLE: center 100,100, Diameter, 40 → radius 20; negative or zero diameter rejected.

ORTHO: pointer near (8,2) after (0,0) gives horizontal candidate (8,0); explicit (8,2) remains exact. Endpoint snap on eligible line near its actual endpoint returns exact endpoint and marker. Coordinate readout and preview must agree.

TRIM: select valid intersecting boundaries and target side; show prospective result, confirm; nonintersecting or coincident ambiguity yields message and unchanged model. Locked layer can be read as a boundary but not changed.

Window selection: left-to-right selects wholly enclosed entities; right-to-left selects intersecting or enclosed; curves use exact geometry, not bounding box alone. Verify across zoom/DPI.
