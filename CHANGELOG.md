# Changelog

## 1.0.0-rc.5 — 2026-12-21 (release candidate, unsigned)

Fifth release candidate. It is rc.4 with the corrections below; drawings are saved in the same formats as in rc.4. The open release items at the end still apply.

- The RECOVER report says "1 object was kept" instead of "1 objects were kept"; the status line after it follows the same rule.
- AUDIT counts correctly in words too: "Checked 1 object, 1 layer and 0 blocks". So does the message after opening a drawing: "Opened plan.axcad (1 object)."
- Long lines in the RECOVER, DXF and PDF report windows wrap instead of running past the edge.

## 1.0.0-rc.4 — 2026-12-21 (release candidate, unsigned)

Fourth release candidate. It contains everything in rc.3 plus the sections below. Drawings that use object groups or dimension breaks are saved in format version 14, which rc.3 and earlier cannot open; other drawings open in rc.3 as before. The open release items at the end still apply.

### Display
- Crosshair size and colour can be set and are remembered: CURSORSIZE (1 to 100 percent of the drawing area; 100 runs edge to edge, as before) and CURSORCOLOR (#RRGGBB or R,G,B, or T for the theme's colour).
- An X/Y axis icon shows the directions of the axes in model space: at the origin when it fits there, otherwise in the lower-left corner. AXISICON turns it off or on. It is on by default.

### Settings windows
- DIMSTYLE, STYLE and MLEADERSTYLE open windows to create styles, change their settings and choose the current one. OK applies everything as one undo step.
- UNITS opens a window for units and display precision; DSETTINGS (also OSNAP) for snap spacing, grid, ortho or polar tracking and the object snaps; OPTIONS (new) for crosshair, axis icon, theme, properties panel and autosave. The View tab has a Settings group for these three.
- The command-line versions are now -DIMSTYLE, -STYLE, -MLEADERSTYLE, -UNITS and -OSNAP. Scripts that typed the old names need the minus added.

### Easier everyday drawing
- NEW asks for units, print scale, paper and orientation, and opens the drawing zoomed to the sheet area at that scale.
- Esc in LINE and PLINE keeps the segments drawn so far (it used to discard them).
- When a command adds objects outside the view, the view zooms out to show them (ZOOM P goes back; OPTIONS turns it off).

### New commands
- Clipboard: Ctrl+C, Ctrl+X, Ctrl+V (COPYCLIP, CUTCLIP, PASTECLIP), COPYBASE and PASTEORIG, between drawings and AxisCAD windows.
- GROUP and UNGROUP; picking one member picks the group (Ctrl+Shift+A toggles).
- PURGE, OVERKILL, AUDIT and RECOVER.
- ALIGN, DIVIDE, MEASURE, OOPS, SELECTSIMILAR, WBLOCK.
- SCALETEXT, TXT2MTXT, DIMBREAK.
- LAYISO, LAYUNISO, LAYOFF, LAYFRZ, LAYON, LAYTHW, LAYMRG.
- Drawings with groups or dimension breaks are saved in format version 14, which earlier AxisCAD releases cannot open; other drawings keep their older version.

## 1.0.0-rc.3 — 2026-12-20 (release candidate, unsigned)

Third release candidate and the first public one, built by GitHub Actions from github.com/azhar0305-glitch/AxisCAD. It contains everything in rc.2 plus the sections below. The drawing file format is the same as in rc.2 (the file and DXF code is unchanged). The open release items at the end still apply.

### Licence and project
- AxisCAD is now open source under the MIT License (LICENSE). The installer and zip include LICENSE and PRIVACY.md.
- Added a privacy statement (PRIVACY.md) and a code signing policy (CODE_SIGNING_POLICY.md) for an application to SignPath Foundation's free code signing for open source projects.
- Added a GitHub Actions release workflow: from a version tag it tests, builds the installer and zip, and creates a draft release. The existing build-and-test workflow now uses the current action versions. Both have run on GitHub (github.com/azhar0305-glitch/AxisCAD) and passed.

### Installer
- Setup and uninstall now refuse to go ahead while AxisCAD is open, and ask the user to close it. Before, uninstalling with AxisCAD open reported success but left the program files behind.

### Screen readers and keyboard
- Narrator and other screen readers now read out the command prompt, each result and error, and status-bar messages such as "Grid off". The messages from one keystroke are read together. Errors interrupt; everything else waits its turn. Typed commands are not repeated back.
- F6 and Shift+F6 move between the areas of the window. Each row of buttons (quick access, toolbar tabs, each toolbar group, status-bar toggles, layer buttons, drawing and layout tabs) is now one Tab stop, and the arrow keys move along it; one Tab round the window takes 28 stops instead of 91. In the layer list, only the highlighted layer's toggles are Tab stops.
- UI Automation's Toggle now works on the layer list's On, Frz, Lck and Plt toggles too.
- The drawing can be read by a screen reader. Each object in view (up to 300) is listed as an item with its type, layer and main values. Selecting an item selects the object. The drawing's help text summarises the space, the object counts and the selection, and selection changes are read out.
- Toolbar tabs are tab items for screen readers ("Draft tab, tab item, 1 of 5"). Each drawing item has a rectangle, horizontal and vertical lines included. Ctrl+A says the selection once, and the properties panel offers @dx,dy help only for point fields.
- In dialogs, error and status lines are read out when they change: Plot, Page setup, Plot profiles, Publish, PDF import, paragraph text, and the single-field dialogs. In single-field dialogs such as Layer colour, the format hint is read with the field.
- Checked by ear with Narrator on 2026-12-19: the prompts, errors, grid toggle, selection, F6 area names, object descriptions and the Layer colour dialog were all read correctly.

### Display scaling
- On a narrow window (for example 175 % on a 1920 x 1080 screen) the status-bar toggles wrap onto a second line instead of running off the edge, and the layers panel keeps three layer rows in view. The status bar's readouts and toggles keep fixed widths, so moving the pointer, zooming or turning a toggle on no longer re-wraps the bar and changes the drawing area's height.

## 1.0.0-rc.2 — 2026-12-19 (release candidate, unsigned)

Second release candidate. It contains everything in rc.1 plus all the sections marked "after rc.1" below: toolbar layout, blocks from files and symbols, PDF import, more object snaps, leaders, more dimensions, more drawing tools, tables and attributes, tracking and isometric drafting, regions and gradients, attached drawings and pictures, publish, and parametric constraints. Drawings saved by rc.2 that use these features have newer file versions that rc.1 cannot open. The open release items at the end still apply.

## 1.0.0-rc.1 — 2026-12-17 (release candidate, unsigned)

First release candidate of AxisCAD for Windows 10 (version 2004 or later) and Windows 11, x64. It is not a final release: the open release items are listed at the end.

### Drawing and editing
- Lines, polylines with arcs, circles, arcs, ellipses, rectangles, polygons, points and construction lines (XLINE, RAY).
- MOVE, COPY, ROTATE, SCALE, MIRROR, OFFSET, TRIM, EXTEND, FILLET, CHAMFER, BREAK, JOIN, STRETCH, ARRAY, EXPLODE, PEDIT, MATCHPROP, DRAWORDER, ERASE, and grip editing (polyline vertices can be added, removed and bent).
- Selection: click, window and crossing, SELECTALL (Ctrl+A), QSELECT.
- Every edit is a single undo step (Ctrl+Z / Ctrl+Y).
- Precision input: absolute, relative and polar coordinates, and imperial feet-inch entry.
- Drafting aids: grid, snap, ortho and polar tracking.
- Object snaps: endpoint, midpoint, centre, quadrant, intersection, perpendicular, nearest, node and tangent.

### Organisation and annotation
- Layers: colour, linetype (Continuous, Dashed, Hidden, Center, Phantom, DashDot, Dot), lineweight, on/off, freeze, lock and plot. LTSCALE sets the linetype scale.
- Text and multiline text with styles.
- Linear, aligned, angular, radius and diameter dimensions, associative to their geometry, with dimension styles.
- Associative hatches: solid, lines and cross-hatch.
- Blocks and inserts.
- Properties inspector, and measurement commands (DIST, ID, AREA, ANGLE, LIST).

### Files
- Native `.axcad` format: versioned JSON, written by atomic replace. This release writes schema 6 and opens schemas 1 to 5.
- DXF import and export (R2018 and R2000), with a conversion report before anything is written.
- Autosave of changed drawings and recovery after a crash.
- The Recent drawings list and your preferences are kept between sessions.

### Layouts and output
- Paper-space layouts and viewports at exact scales, including imperial scales such as 1/4" = 1'-0".
- Vector PDF output.
- Printing through Windows printers, with a printer capability check.
- Plot profiles (colour, grayscale, monochrome, pen tables).

### Fixed in this release candidate
- Layer lineweights and the plot flag can now be changed: LAYER options LW (lineweight), P and NP (plot / no plot), and the Weight button and Plt toggle in the layer panel.
- LWT in the status bar shows layer lineweights on screen at their printed width. It is off by default and remembered between sessions.
- Display precision can be set per drawing with PRECISION (PREC) or the Properties panel: decimal places for metric drawings, the smallest fraction of an inch for feet and inches. It is saved in the file (schema 6) and does not round the geometry.
- The unused Windows SDK projection (Microsoft.Windows.SDK.NET.dll, 25 MB) is no longer shipped, so the download is smaller and no Windows SDK licence terms apply to the release (see THIRD_PARTY_NOTICES.md).
- AxisCAD has its own application icon (program, windows, installer and `.axcad` files).
- Changing units with rescale now also converts objects on locked layers.
- Drop-down lists, scroll bars, context menus and dialog fields now follow the dark and light themes.
- Switching theme no longer leaves the Properties panel in the old colours.
- Accessibility and high display scaling:
  - At high display scaling the main window opened partly off the screen; it now opens centred inside it.
  - A click on a layer's On, Frz, Lck or Plt toggle was ignored when its row was only partly visible in the layer list.
  - Windows fit the screen at 150 % and 200 % scaling. Drawing tabs move to their own row on narrow windows instead of being cut off, and the layer list keeps a usable height.
  - Every dialog opens with keyboard focus in its first field. Esc closes Plot and Page setup.
  - Text in both themes meets a contrast ratio of at least 4.5:1, and input field borders at least 3:1.
  - Scroll bar areas and editable drop-downs have names for screen readers.

### Toolbar layout (after rc.1, 2026-12-18)
- A tabbed toolbar (Draft, Annotate, Output, View) with icons replaces the left tool rail. The icons and layout are AxisCAD's own.
- Quick-access buttons for files, undo, redo and plot. The toolbar can be hidden.
- Current-layer and object-colour lists on the Draft tab. Colours show a swatch and their R,G,B value; "More colours…" accepts any colour. Linetype and lineweight show a line preview.
- Colours can be typed as `R,G,B` (each 0–255) as well as `#RRGGBB`, in the command line, the layer panel and the inspector.
- The command line floats over the bottom of the drawing. Zoom extents and zoom window keep the drawing above it.
- On narrow windows the toolbar's small buttons show only their icons; on very short windows the toolbar hides itself until a tab is clicked.
- The properties and layers panel is hidden until shown (Layer panel button, or PROPERTIES), and AxisCAD remembers the choice.

### Blocks from files and symbols (after rc.1, 2026-12-18)
- INSERTFILE (Annotate › Blocks › From file) places another AxisCAD drawing as a block named after the file. Units are converted; layers and styles are matched by name; inserting a changed file again updates the copies already placed.
- SYMBOL (Annotate › Blocks › Symbols) places one of 8 original plan symbols: doors, a double door, a window, a north arrow, a bed, a WC and a washbasin.
- Each insert, with everything it adds to the drawing, is one undo step.

### PDF import (after rc.1, 2026-12-18)
- PDFIMPORT (Output › Import PDF) places one page of a vector PDF in the current drawing at the scale it was printed at, as separate objects or as one block. Lines, arcs, circles, solid fills and text are converted; a report lists anything changed or left out. Scanned PDFs and pictures cannot be converted.
- Ships PdfPig 0.1.16 (Apache-2.0) for reading PDFs; see THIRD_PARTY_NOTICES.md.

### More object snaps (after rc.1, 2026-12-18)
- New snaps: Insertion, Geometric centre, Apparent intersection, Extension and Parallel (OSNAP options INS, GCE, APP, EXT, PAR).
- Right-click (or Shift+F10) on the OSNAP status button opens a checklist of all 14 snaps.

### Leaders (after rc.1, 2026-12-18)
- New Leaders group on the Annotate tab: Leader (MLEADER) draws an arrow with a note; Add leader and Remove leader change the arrows of a leader; a leader style list and MLEADERSTYLE control arrow kind and size, text height and landing.
- DXF leaders from other programs are imported as leaders; AxisCAD writes leaders to DXF as lines, a filled arrow and text.
- Drawings that contain leaders are saved as format version 7, which 1.0.0-rc.1 cannot open. Drawings without leaders are still saved as version 6.

### More dimensions and aligned leaders (after rc.1, 2026-12-19)
- Arc length (DIMARC) and ordinate (DIMORDINATE) dimensions, associative to their objects, in DXF as arc length and ordinate dimensions.
- Baseline (DIMBASELINE) and continued (DIMCONTINUE) dimensions from linear, aligned, angular and ordinate dimensions.
- Quick dimension (QDIM): chains, baseline stacks or ordinates for all points of the selected objects in one step.
- Align leaders (MLEADERALIGN).
- Drawings with the new dimension kinds are saved as `.axcad` schema 8, which earlier versions cannot open; other drawings are unchanged.

### Parametric constraints (after rc.1, 2026-12-19)
- A new Parametric tab. Geometric constraints: coincident (or point on object), horizontal, vertical, parallel, perpendicular, collinear, tangent, concentric, equal and fix (GEOMCONSTRAINT and the GC commands).
- Dimensional constraints: aligned, horizontal and vertical distance, radius, diameter and angle, each named (d1, d2, …) with its value typed or measured (DIMCONSTRAINT and the DC commands). PARAMETERS changes a value by name, and the drawing follows.
- Every edit keeps the constraints true: moving an object, dragging a grip or changing a property moves the objects tied to it, in the same undo step. Edits that the constraints cannot allow, and constraints that would conflict or over-constrain, are refused with a message, and nothing changes.
- AUTOCONSTRAIN adds the coincident, horizontal, vertical and tangent constraints a selection already meets. DELCONSTRAINT removes constraints. Each new constraint reports the degrees of freedom left.
- Markers and value labels on screen (never plotted), shown or hidden with the Show button or CONSTRAINTBAR. LIST and the properties panel show an object's constraints.
- Drawings with constraints are saved as `.axcad` schema 13. DXF does not carry them: the export report says so and the objects are written where they are.

### Regions, boundaries, gradients, attached drawings and pictures, publish (after rc.1, 2026-12-19)
- Regions (REGION) with UNION, SUBTRACT and INTERSECT; area and perimeter in the properties panel; EXPLODE turns them back into curves.
- BOUNDARY draws a polyline or region around an area enclosed by any objects, including lines that cross.
- HATCH by internal point now also fills areas enclosed by crossing objects.
- Gradient fills (GRADIENT): linear, cylinder or radial blends between two colours, on screen, in PDF and on printers.
- Attached drawings (XATTACH, XREF: reload, bind, detach), read from their files each time a drawing opens.
- Attached pictures (IMAGEATTACH, IMAGE), kept as files next to the drawing; PDF output embeds them.
- PUBLISH: the model and layouts of one or more drawings as pages of one PDF, in the background with Cancel.
- Drawings with any of these are saved as `.axcad` schema 12. In DXF, regions are written as their boundaries, pictures as their frames (the DXF library cannot write pictures) and attached drawings as ordinary blocks; each loss is reported.

### Tracking, dynamic input, isometric drafting, transparency and annotation scale (after rc.1, 2026-12-19)
- Object snap tracking (OTRACK, F11): rest on snap points to pick them up, then follow horizontal, vertical, polar or isometric guides from them, or where two guides cross. A typed distance runs along the guide.
- Dynamic input (DYN, F12): the prompt, what you type, and the distance and angle are shown beside the pointer.
- Isometric drafting (ISODRAFT, the ISO button, F5 for the plane): ORTHO, grid snap, the grid and the crosshair follow the left, top or right plane; ELLIPSE draws isocircles.
- Transparency for objects (properties panel) and layers (layer panel), 0–90 %. It shows on screen; plots stay opaque. Read from and written to DXF.
- Annotation scale (ANNOSCALE, the Anno button) with annotative text, dimension and leader styles: their sizes are paper sizes, and changing the scale resizes them in one undo step.
- Drawings that use transparency, an annotation scale other than 1:1 or annotative styles are saved as `.axcad` schema 11.

### Tables, find and replace, attributes and the block editor (after rc.1, 2026-12-19)
- Tables (TABLE, TABLEDIT) with wrapping cell text and editable rows, columns and widths.
- Find and replace (FIND) across text, leader notes, dimension text, attribute values and table cells.
- Block attributes (ATTDEF, ATTEDIT); INSERT asks for attribute values. Attributes are read from and written to DXF.
- Block editor (BEDIT, BCLOSE): edit a block in its own tab and save it back in one undo step.
- Fixed: a command that switched drawing tabs while handling its own input could cause an error.
- Drawings with attributes or tables are saved as `.axcad` schema 10. In DXF, a table is written as lines and text.

### More drawing tools (after rc.1, 2026-12-19)
- Splines (SPLINE) through points or by control vertices, open or closed, with grip editing; DXF splines are now imported and exported.
- Donuts (DONUT), revision clouds (REVCLOUD) and wipeouts (WIPEOUT).
- LENGTHEN for lines, arcs and open polylines.
- Drawings with splines or wipeouts are saved as `.axcad` schema 9. In DXF, a wipeout is written as its outline only.

### Known limitations
- Not available: SPLINE, BEDIT, object snap tracking, one-off snap overrides, layer filters and search, configurable command aliases, per-object linetype or lineweight overrides, and right-to-left text (including Dhivehi).
- No DWG support.
- DXF does not carry layouts, and some content is converted with losses. Each conversion lists these losses in its report.
- Printed scale accuracy on paper has not yet been measured on a physical printer. PDF output and the Microsoft Print to PDF driver were measured.
- With LWT on, very large drawings redraw slowly when everything is visible (about 0.2 s per frame at 100,000 objects). Zoomed in, or with LWT off, they redraw quickly.
- Windows contrast themes (High Contrast) are not followed; AxisCAD uses its own dark or light palette.
- Display scaling was tested in real Windows sessions at 100, 125, 150 and 175 %. 200 % could not be set on the test display and was checked only at the window size it produces. Screen readers: Narrator was checked by ear on 2026-12-19 (see rc.3, "Screen readers and keyboard"); other screen readers have not been tried.

### Open release items (before 1.0.0)
- Physical print check with a ruler.
- Code signing: none. This build is **unsigned**, so Windows SmartScreen may warn when you run the installer, and on PCs with Smart App Control turned on Windows blocks the installer and AxisCAD.exe outright.
- Licence: done in rc.3. AxisCAD is open source under the MIT License (LICENSE); rc.1 and rc.2 had no licence.
