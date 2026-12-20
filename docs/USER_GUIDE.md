# AxisCAD user guide (1.0.0-rc.3)

AxisCAD is a 2D drafting program for Windows. You can use it for floor plans, site and subdivision layouts, and general line drawings, in metric or imperial units. It works completely offline. It sends nothing over the internet and has no telemetry.

## Install

**Requirements:** Windows 10 version 2004 (build 19041) or later, or Windows 11, on a 64-bit PC. You do not need administrator rights or a separately installed .NET, because everything AxisCAD needs is included.

**Installer** (`AxisCAD-<version>-win-x64-setup.exe`):
1. Run the installer. It installs for your Windows account only, into `%LOCALAPPDATA%\Programs\AxisCAD`.
2. Optionally, let it make AxisCAD open `.axcad` drawings when you double-click them, and add a desktop shortcut.
3. The installer is **not code-signed**. Windows SmartScreen may show "Windows protected your PC". Choose *More info* → *Run anyway* only if the file came from a source you trust. You can check the file against the SHA-256 value published with it: `Get-FileHash <file> -Algorithm SHA256` in PowerShell.

**Zip** (`AxisCAD-<version>-win-x64.zip`):
1. Extract the zip to a folder of your choice.
2. Run `AxisCAD.exe`. Nothing is registered with Windows. To remove it, delete the folder.

**Samples:** the `Samples` folder next to AxisCAD.exe contains two original example drawings: an imperial two-bedroom plan and a 30 m × 20 m metric subdivision.

## Uninstall

Use *Settings → Apps → Installed apps → AxisCAD → Uninstall*.
- Your drawings are never removed, wherever they are saved.
- The uninstaller asks two separate questions; the default answer to both is *No*:
  - whether to remove your preferences and plot profiles;
  - whether to remove recovery copies and logs.
- A silent uninstall (`unins000.exe /SILENT`) keeps both.

## Where AxisCAD keeps data

| What | Where | Removed by uninstall? |
|---|---|---|
| Your drawings | Wherever you save them (`.axcad`, `.dxf`, `.pdf`) | Never |
| Preferences, recent drawings list | `%APPDATA%\AxisCAD\Preferences.json` | Only if you answer Yes |
| Plot profiles | `%APPDATA%\AxisCAD\PlotProfiles` | Only if you answer Yes |
| Autosave and recovery copies | `%LOCALAPPDATA%\AxisCAD\Recovery` | Only if you answer Yes |
| Diagnostic log (event names only; no drawing content) | `%LOCALAPPDATA%\AxisCAD\logs` | Only if you answer Yes |
| Program files | `%LOCALAPPDATA%\Programs\AxisCAD` (installer) or your folder (zip) | Yes (installer) |

**Saving:** each save writes a complete new file and then swaps it in, so an interrupted save never damages the previous version. The previous version is kept next to the drawing as `<name>.axcad.bak`.

**Autosave and recovery:** changed drawings are autosaved every 5 minutes by default (type AUTOSAVE to change the interval; 0 turns it off). If AxisCAD ends unexpectedly, the next start offers to recover them. Recovered drawings open as new, unsaved tabs; your original files are never overwritten.

## Commands

Type a command or its alias in the command line at the bottom of the drawing, or use the toolbar at the top. The prompt shows what is needed next; options appear in brackets and as buttons.

**The toolbar** has four tabs:
- **Draft:** drawing and modify tools, the current layer, and object colour.
- **Annotate:** text, dimensions, hatch and blocks.
- **Output:** plot, page setup, DXF import and export, and PDF import.
- **View:** zoom and pan, measuring tools, and the properties panel.

Clicking a tool again cancels it. The arrow button next to the theme button hides the toolbar, leaving only the tabs; click it, or any tab, to bring the toolbar back. On a narrow window some buttons show only their icon; hover over one to see its name. On a very short window the toolbar hides itself and only the tabs stay; click a tab to use it.

**Current layer and colour:** with nothing selected, the layer list on the Draft tab sets the current layer for new objects. With objects selected, it moves them to the chosen layer, and the colour list changes their colour. Each colour shows a swatch and its red, green and blue values (0–255). **More colours…** lets you type any colour as `R,G,B` (for example `94,103,175`), `#RRGGBB` or Foreground. ByLayer's swatch shows the layer's colour. Linetype and lineweight come from the layer in this release.

**Blocks from other drawings and symbols:** on the Annotate tab, the Blocks group has two more buttons.
- **From file** (INSERTFILE) places another AxisCAD drawing as one block named after the file. The point you pick is where the other drawing's origin (0,0) lands, so draw reusable pieces around 0,0. The drawing is converted to your units, and its layers and styles are added unless you already have ones with the same names, in which case yours are used. Inserting a file again after changing it updates every copy already placed.
- **Symbols** (SYMBOL) lists plan symbols drawn for AxisCAD: two single doors, a double door, a window, a north arrow, a bed, a WC and a washbasin. Pick one, then the insertion point. Sizes are real millimetre sizes, converted to your units.
- In both, type S or R before picking the point to change the scale or rotation. One Ctrl+Z removes the copy together with anything it added. Use EXPLODE to turn a placed block back into separate objects.

**Importing a PDF:** Import PDF on the Output tab (or PDFIMPORT) places one page of a PDF into the current drawing.
- Choose the file, the page, and the scale the drawing was printed at. Real size is the size on paper times this number: 100 for a plan printed at 1:100, or 1 to keep paper size. If you don't know the scale, import at 1, then use SCALE with the Reference option on a length you know.
- Then pick where the page's lower-left corner goes. Type S or R first to scale or rotate it. One Ctrl+Z removes the whole page.
- Lines, arcs, circles, dots (as points), filled areas and text come in on the layers *PDF geometry*, *PDF fills* and *PDF text*. Tick *Keep the page as one block* to place it as a single block instead of separate objects.
- Only drawings saved as PDF from a drawing program can be converted. A scanned drawing or a photo is a picture, and pictures are not imported. Curves that are not parts of circles become short straight lines, text takes the drawing's text style, line widths and dashes are not kept, and white background fills are left out. When anything was changed or left out, a report lists it before you place the page.

**Tables, find and replace** (Annotate tab, Text group):
- **Table** (TABLE): type the number of columns and rows, then click the top-left corner (type W first for the column width, H for the text height). Then type each cell's text in turn and press Enter after each one; it moves along the row and then down. `\P` starts a new line in a cell, "." empties it, and clicking another cell jumps there. Press Enter on its own to finish. Rows grow to fit their text.
- **Edit table** (TABLEDIT): click a cell and type, as above. In the properties panel you can change the number of rows and columns (added or removed at the end), the column widths (one value for all, or one per column separated by semicolons), the text height and the cell alignment.
- **Find and replace** (FIND): type the words to find (MC turns on Match case, W Whole words), then the replacement, or RM to remove them, or just press Enter to select the objects that contain them. It looks in the selected objects, or the whole drawing when nothing is selected: text, leader notes, dimension text, attribute values and table cells. All replacements undo in one step.

**Block attributes and the block editor** (Annotate tab, Blocks group):
- **Attribute** (ATTDEF): makes a labelled value, such as a room number, that each copy of a block fills in. Type the tag (no spaces), the question to ask, the default value, then place it like text. Include it in the objects when you make the block with BLOCK.
- When you INSERT a block with attributes, it asks each question; press Enter to take the default. Change values later with **Values** (ATTEDIT) or in the properties panel, where each tag has its own row. Invisible attributes are stored but not drawn.
- **Editor** (BEDIT): opens a block in a tab of its own, with the base point at 0,0. Change it with any command, then press Ctrl+S to put it back: every copy of the block updates, and Ctrl+Z in the drawing undoes the whole edit. **Close** (BCLOSE) or closing the tab finishes, and offers to save if needed.
- EXPLODE turns attributes into plain text showing their values.

**More drawing tools** (Draft tab, Draw and Modify groups):
- **Spline** (SPLINE): click the points the curve should pass through, then press Enter, or type C to close it smoothly. Type M then CV first to place control points instead (the curve is pulled towards them). Drag a point's grip to reshape the curve.
- **Donut** (DONUT): type the inside and outside diameters, then click centres. Press Enter when done. An inside diameter of 0 gives a filled dot.
- **Revision cloud** (REVCLOUD): click two corners for a rectangular cloud, type P to click the corners of any shape, or O to turn a closed polyline, circle, ellipse or closed spline into a cloud. Type A first to set the size of the arcs.
- **Wipeout** (WIPEOUT): click the corners of an area to blank out what is behind it, and press Enter. Use Draw order to bring things in front of it. Type P to use a closed polyline, or F to show or hide the frames of all wipeouts. When a drawing is saved as DXF, a wipeout becomes just its outline.
- **Lengthen** (LENGTHEN): click a line, arc or open polyline to see its length. Type DE (add a length), P (percentage), T (total length) or DY (drag), then click near the end to change.

**More dimensions:** the Dimensions group on the Annotate tab also has:
- **Arc length** (DIMARC): pick an arc, then where the dimension arc goes. The value has a small arc sign above it.
- **Ordinate** (DIMORDINATE): click a point, then the end of the leader. A leader pulled up or down shows the point's X distance from the drawing origin (0,0); pulled sideways, its Y distance. Type X or Y first to choose.
- **Baseline** and **Continue** (DIMBASELINE, DIMCONTINUE): pick an existing dimension, then click more points. Baseline measures every point from the first dimension's start and stacks the lines; Continue chains each dimension on from the last. Press Enter when done. Ctrl+Z removes the dimensions one at a time.
- **Quick dim** (QDIM): select objects, press Enter, then click where the dimension line goes. AxisCAD dimensions all their end points, corners and centres at once: horizontally if you click above or below them, vertically if you click beside them. Type B for a baseline stack or O for ordinates first.

**Leaders:** the Leaders group on the Annotate tab draws an arrow pointing at something, with a note.
- **Leader** (MLEADER): click where the arrow points, then where the note goes, then type the note in the editor (Enter on an empty editor for no note). The note sits on the far side of the short landing line.
- **Add leader** and **Remove leader**: pick a leader, then click more arrow tips, or click the arrows to remove. Press Enter when done. A leader always keeps at least one arrow.
- The style list sets the leader style for new leaders (or changes it for selected leaders). **Style** (MLEADERSTYLE) opens the leader styles window, to create and change styles: arrow kind (closed, open, dot or none), arrow size, text height and landing length.
- Change the note with Edit text (TEXTEDIT) or in the properties panel; drag the grips to move the note or an arrow tip. EXPLODE turns a leader into separate lines, a filled arrow and text.
- **Align** (MLEADERALIGN): select leaders, press Enter, click the leader to line up with, then click a direction (straight up for a column of notes). The notes move; the arrows keep pointing where they did.
- In DXF files, leaders from other programs come in as leaders. AxisCAD writes its leaders to DXF as lines, a filled arrow and text, and the export report says so. A drawing that contains leaders is saved in a newer file version that AxisCAD 1.0.0-rc.1 cannot open.

**Regions and boundaries** (Draft tab, Regions group):
- **Region** (REGION) turns closed objects, or lines and arcs that meet end to end, into regions: flat areas with an area and perimeter shown in the properties panel. **Union**, **Subtract** and **Intersect** combine regions; Subtract asks first for the regions to keep, then for the ones to cut away. EXPLODE turns a region back into lines and arcs.
- **Boundary** (BOUNDARY) draws a closed polyline around the area you click in, even when it is enclosed by lines that cross rather than by one closed object. Option Object type › Region makes a region instead; Islands › No ignores objects inside the area.
- **Hatch** and **Gradient** › Internal point work the same way: clicking between crossing lines fills the area they enclose. Such a fill does not follow later changes to the lines; a fill inside one closed object (with its islands) still does.
- **Gradient** (GRADIENT) fills with a blend from the object's colour to a second colour (type it as #RRGGBB or R,G,B): Linear, Cylinder (light in the middle) or Radial, at the angle you choose. Gradients print in PDF and on printers.

**Attached drawings and pictures** (Annotate tab, Reference group):
- **Attach drawing** (XATTACH) shows another drawing (`.axcad` or `.dxf`) inside this one, placed like a block. Its contents are read from its file each time you open your drawing, so changes to that file show up; XREF › Reload reads it again at once. Its layers appear as `name$layer`. XREF › Bind copies it into your drawing as an ordinary block; XREF › Detach removes it. You cannot edit an attached drawing here: open its own file.
- **Attach image** (IMAGEATTACH) places a picture (PNG, JPEG, BMP, GIF, WebP or TIFF) by its lower-left corner and width. The picture is not copied into the drawing: keep the file with the drawing (in the same folder is best, as AxisCAD then stores a relative path). A missing picture shows as a crossed box. IMAGE lists pictures, reloads them, detaches them and turns their frames on or off.

**Publish** (Output tab): PUBLISH lists the model and the layouts of your drawing. Add other drawings, untick or reorder sheets, then Publish writes them as pages of one PDF. Each layout uses its own page setup; the model prints everything, fitted to the page set for model plots. Cancel stops it without leaving a half-written file.

**The properties and layers panel** is hidden at first. Show it with the Layer panel button (Draft tab), the Properties panel button (View tab), or the PROPERTIES command. AxisCAD remembers whether it was shown.
- **Enter** confirms. Enter on an empty line repeats the last command.
- **Esc** cancels; press it again to clear the selection.
- **Ctrl+Z** undoes, **Ctrl+Y** redoes, **Ctrl+A** selects everything.
- **F6** moves to the next area of the window: command line, properties, layers, model and layout tabs, status bar, quick access, toolbar, drawing tabs, then back to the drawing. **Shift+F6** goes the other way. **Tab** moves between controls. In a row of buttons (quick access, the toolbar tabs, each toolbar group, the status-bar toggles, the layer buttons, the drawing and layout tabs) Tab stops once, and the **arrow keys** move along the row (Home and End go to its ends).
- **F3** object snap, **F7** grid, **F8** ortho, **F9** snap, **F10** polar, **F11** object snap tracking, **F12** dynamic input, **F5** next isometric plane.
- **Object snap tracking** (OTRACK in the status bar): rest the pointer on a snap point, such as a line's end, for a moment; a small cross marks it. Move away horizontally or vertically (or at your polar angle) and a dashed guide locks the pointer to that line, or to where two guides cross. Type a distance to place the point that far along the guide. Rest on the cross again to drop it.
- **Dynamic input** (DYN): beside the pointer you see the prompt and what you type, or the distance and angle from the last point. Typing still goes to the command line.
- **New drawing:** NEW (Ctrl+N) asks for the units, the scale you will print at, the paper size and orientation, and says how much of the drawing that sheet covers (for example, A3 landscape at 1:50 covers 21000 × 14850 mm). The drawing opens zoomed to that area, and at a scale other than 1:1 text and dimension sizes are set for printing at that scale.
- **Esc keeps what you drew:** in LINE and PLINE, Esc finishes and keeps the segments drawn so far. Ctrl+Z removes them in one step.
- **New objects stay in view:** when a command adds objects outside the part of the drawing you can see, the view zooms out to show them. ZOOM P goes back; OPTIONS turns this off.
- **Copy and paste:** select objects and press **Ctrl+C** (or Ctrl+X to cut), then **Ctrl+V** and pick where they go, in this drawing, another tab or another AxisCAD window. Ctrl+Shift+C asks for a base point first; Ctrl+Shift+V pastes them back where they were copied from.
- **Groups:** GROUP names selected objects as a group; picking one of them then picks them all. UNGROUP removes the group. Ctrl+Shift+A (or OPTIONS) turns group picking off to pick one member.
- **Tidying a drawing:** PURGE removes layers, styles and blocks that nothing uses; OVERKILL removes duplicate objects and merges overlapping lines; AUDIT checks the drawing for errors and fixes them; RECOVER opens a damaged drawing file, repairing what it can, in a new tab. These are in the View tab's **Clean up** group.
- **More editing tools:** ALIGN moves and turns objects so two points meet two others; DIVIDE and MEASURE place points (or blocks) along an object; OOPS brings back what the last ERASE removed; SELECTSIMILAR selects everything like the selection; SCALETEXT changes text heights; TXT2MTXT joins texts into one multiline text; WBLOCK saves selected objects or a block as a new drawing; DIMBREAK leaves gaps in dimension lines where other objects cross them.
- **Layer tools:** LAYISO keeps only the layers of the selected objects on and LAYUNISO undoes that; LAYOFF and LAYFRZ turn off or freeze the layers of selected objects; LAYON and LAYTHW turn every layer back on or thaw it; LAYMRG moves everything from some layers onto another and deletes them.
- **Settings dialogs:** DIMSTYLE, STYLE and MLEADERSTYLE open a window listing the dimension, text or leader styles: pick one to change its settings, **New** copies it under a new name, **Set current** makes it the style new objects use. UNITS sets the drawing units and how many decimals lengths show; DSETTINGS (or OSNAP) sets snap spacing, grid, ortho or polar tracking and ticks the object snaps; OPTIONS sets the crosshair, axis icon, theme, properties panel and autosave interval. The View tab's **Settings** group has buttons for the last three. **OK** applies everything at once, and one Ctrl+Z undoes a style or units change; **Cancel** or Esc changes nothing. To work from the command line instead, put a minus in front: -DIMSTYLE, -STYLE, -MLEADERSTYLE, -UNITS, -OSNAP.
- **Crosshair:** CURSORSIZE (or OPTIONS) sets its size, from 1 to 100 percent of the drawing area; 100, the default, runs the lines from edge to edge, and 5 gives a small cross. CURSORCOLOR sets its colour, such as #FFB000 or 255,176,0; T goes back to the theme's colour. Both are remembered.
- **X/Y axis icon:** a small L marked X and Y shows which way the axes run. It sits on the origin (0,0) when that is in view, and otherwise in the lower-left corner. AXISICON turns it off or on.
- **Isometric drafting** (ISO in the status bar, or ISODRAFT): for drawings that look 3D on paper. Ortho, snap, the grid and the crosshair follow the left, top or right face; F5 moves to the next face. ELLIPSE then offers **Isocircle** (I) for circles drawn on that face.
- **Transparency:** the Transparency row in the properties panel makes selected objects see-through (0–90 %, or ByLayer); the layer panel's Transparency button does it for a layer. It shows on screen only: plots and PDFs stay opaque.
- **Annotation scale** (the Anno button in the status bar, or ANNOSCALE): set it to the scale you will print at, such as 1:50. Mark a text, dimension or leader style annotative (the Annotative box in the STYLE, DIMSTYLE or MLEADERSTYLE window), and its sizes become sizes on paper: at 1:50, 2.5 mm text is drawn 125 mm high. Changing the annotation scale resizes all of them at once (one Ctrl+Z undoes it). Each object has one size, so set the annotation scale to match the viewport you plot.
- **Object snaps:** right-click the OSNAP button in the status bar (or focus it and press Shift+F10) to tick the snaps you want: Endpoint, Midpoint, Centre, Geometric centre (middle of a closed polyline), Node, Quadrant, Intersection, Extension, Insertion (text and block points), Perpendicular, Tangent, Nearest, Apparent intersection and Parallel. For Extension and Parallel, rest the pointer on a line for a moment to pick it up, then move along its continuation (Extension) or, while drawing, move roughly parallel to it (Parallel). A dashed guide shows the snap. Apparent intersection finds where two lines or arcs would meet if they were longer.
- **Constraints** (the Parametric tab) make a drawing keep its shape while you change it. Geometric constraints (Coincident, Horizontal, Vertical, Parallel, Perpendicular, Collinear, Tangent, Concentric, Equal, Fix) tie objects together: pick the object that should stay first and the one that should move second. Dimensional constraints (Aligned, Horizontal, Vertical, Radius, Diameter, Angular) keep a named size such as `d1 = 2500`; PARAMETERS changes it (type `d1=3000`) and the drawing follows. AUTOCONSTRAIN adds the constraints a selection already meets, for example the corners and sides of a rectangle drawn with lines. After each new constraint the command line tells you how many degrees of freedom are left; 0 means the shape is fully decided. If an edit would break a constraint, the rest of the drawing moves to keep it; if that is impossible, nothing changes and the message says which constraint is in the way. DELCONSTRAINT removes constraints, and the Show button (or CBAR) hides the markers. Constraints are saved in `.axcad` files only, not in DXF.
- **LWT** in the status bar shows layer lineweights on screen at their printed width; off, every line is drawn thin. Set a layer's lineweight with the Weight button in the layer panel or `LAYER` › `LW`.

The full list of commands and their options is in `docs/COMMANDS.md` in the source repository.

**Coordinates:**
- `100,200` is an absolute point.
- `@50,0` is relative to the last point.
- `@50<30` is a distance at an angle in degrees.
- In imperial drawings, `12'6"` and `3'-6 1/2"` are accepted.
- Numbers always use a decimal point, whatever your Windows language settings.

**Display precision:** PRECISION (PREC) sets how many decimal places lengths show, or in feet-and-inch drawings the smallest fraction of an inch (for example 32 for 1/32"). With nothing selected, the Properties panel shows it as "Precision". Only the display is rounded, never the drawing.

## File compatibility and limits

- **`.axcad`** is AxisCAD's own format (versioned JSON). This version writes schema 13 for drawings with parametric constraints, schema 12 for drawings with regions, gradient fills, pictures or attached drawings, schema 11 for drawings with transparency, an annotation scale other than 1:1 or annotative styles, schema 10 for drawings with block attributes or tables, schema 9 for drawings with splines or wipeouts, schema 8 for drawings with arc length or ordinate dimensions, schema 7 for drawings that use leaders or leader styles, and schema 6 for all others, and opens files from all earlier versions. Older AxisCAD versions cannot open files written in a newer schema.
- **DXF** (import and export, R2018 or R2000): before anything is written or opened, a report lists every object that was converted with losses or skipped. DXF does not carry AxisCAD layouts, and some objects are simplified.
- **Attached drawings and pictures** stay in their own files; send them along with the drawing. In DXF exports an attached drawing becomes an ordinary block and a picture becomes its frame only (the export report says so). Constraints are not written to DXF; the objects are written where they are.
- **Not supported:** DWG, 3D, per-object linetype or lineweight (everything is by layer), and right-to-left text such as Dhivehi.
- **PDF:** vector output at exact scale. Printer output depends on the printer driver; turn off any "fit to page" option in the printer settings. Physical print accuracy has not been verified on paper for this release.
- **Size:** drawings with 10,000 objects stay fast. Drawings with 100,000 objects work, but zooming out to show everything is slower (about 40 ms per redraw on a typical laptop).

## Troubleshooting

| Problem | What to do |
|---|---|
| SmartScreen blocks the installer | It is unsigned (see Install). Use the zip, or check the SHA-256 hash before you choose *Run anyway*. |
| "AxisCAD error" dialog | Choose OK to keep working, then save under a new name. Details are in `%LOCALAPPDATA%\AxisCAD\logs\axiscad.log`. |
| A drawing will not open | AxisCAD says why: a damaged file, a newer schema, or an unsupported DXF version. If a `.bak` file is next to the drawing, open that copy instead. |
| Printed size is wrong | In the printer's own settings, turn off scaling or "fit to page", and check the paper size. Plot to PDF to compare. |
| Preferences seem reset | If `Preferences.json` is damaged, AxisCAD starts with defaults and says so in the status bar. It never overwrites a file from a newer version. |
| Screen is cramped at 150–200 % scaling | Maximise the window. The drawing tabs move to a second row, and the line between Properties and Layers can be dragged (or moved with the arrow keys once it has focus) to make more room for layers. |
| Using a screen reader | The command prompt, results, errors and status-bar messages are read out when they change; you do not need to move focus. F6 moves between the areas of the window and says which one you are in; Tab and the arrow keys move inside them. The drawing lists each object in view as an item, for example "Line, layer Walls. Start 0,0. End 100,0. Length 100…"; move through them with your screen reader's item navigation (in Narrator, Caps Lock+arrow keys). Selecting an item selects the object, and the selection is read out. The drawing's help text gives a summary: the space, how many objects there are and how many are in view, and what is selected. Only objects in view are listed, at most 300; zoom or pan to reach others. LIST, the properties panel, DIST and AREA give more detail. |
| Windows High Contrast is on | AxisCAD keeps its own dark or light palette; both meet normal contrast ratios. Use the theme button to choose the one that is easier to read. |
| Dashed lines look solid | When dashes would be too small to see at the current zoom or scale, they are drawn solid. Adjust LTSCALE: in a foot drawing at 1/4" = 1'-0", use LTSCALE 48. |
