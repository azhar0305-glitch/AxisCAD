namespace AxisCAD.Desktop;

/// <summary>How a toolbar entry behaves when clicked.</summary>
public enum RibbonItemKind
{
    /// <summary>Starts an interactive command; shown pressed while the command runs, a second click cancels it.</summary>
    Tool,

    /// <summary>Runs a command at once (dialogs and settings).</summary>
    Command,

    /// <summary>A window action handled in code (zoom extents, recent drawings, panel toggles).</summary>
    Action,
}

/// <summary>One toolbar entry. <paramref name="Id"/> is the command name (Tool, Command) or the action name, and the icon key.</summary>
public sealed record RibbonItem(string Id, string Label, string ToolTip, RibbonItemKind Kind = RibbonItemKind.Tool, bool Large = false, string? ShortLabel = null)
{
    /// <summary>The visible text; the accessible name is always the full <see cref="Label"/>, which contains it.</summary>
    public string Caption => ShortLabel ?? Label;
}

/// <summary>A captioned group of entries. A group with <paramref name="Special"/> also gets fields built in code (layer and colour lists).</summary>
public sealed record RibbonGroup(string Caption, IReadOnlyList<RibbonItem> Items, string? Special = null);

/// <summary>A toolbar tab.</summary>
public sealed record RibbonTab(string Name, IReadOnlyList<RibbonGroup> Groups);

/// <summary>
/// AxisCAD's toolbar: tabs of grouped tools above the drawing (D-039). The grouping follows the usual drafting workflow
/// (draw, modify, annotate, output); names, icons and arrangement are AxisCAD's own.
/// </summary>
public static class RibbonLayout
{
    /// <summary>Action ids handled by the window rather than the command engine.</summary>
    public const string ZoomExtentsAction = "ZOOMEXT";
    public const string RecentAction = "RECENT";
    public const string InspectorAction = "PANEL";
    public const string SymbolsAction = "SYMBOLS";
    public const string ConstraintsAction = "SHOWCONSTRAINTS";
    public const string LayerSpecial = "layers";
    public const string PropertiesSpecial = "properties";
    public const string LeaderSpecial = "leaders";

    /// <summary>Buttons left of the tabs, always visible.</summary>
    public static IReadOnlyList<RibbonItem> QuickAccess { get; } =
    [
        new("NEW", "New drawing", "New drawing (Ctrl+N)", RibbonItemKind.Command),
        new("OPEN", "Open drawing", "Open drawing (Ctrl+O)", RibbonItemKind.Command),
        new(RecentAction, "Recent drawings", "Recently opened or saved drawings", RibbonItemKind.Action),
        new("SAVE", "Save drawing", "Save drawing (Ctrl+S)", RibbonItemKind.Command),
        new("SAVEAS", "Save drawing as", "Save drawing as a new file (Ctrl+Shift+S)", RibbonItemKind.Command),
        new("UNDO", "Undo", "Undo (Ctrl+Z)", RibbonItemKind.Command),
        new("REDO", "Redo", "Redo (Ctrl+Y)", RibbonItemKind.Command),
        new("PLOT", "Plot", "Plot to a vector PDF or a Windows printer with preview (Ctrl+P)", RibbonItemKind.Command),
    ];

    public static IReadOnlyList<RibbonTab> Tabs { get; } =
    [
        new("Draft",
        [
            new("Draw",
            [
                new("LINE", "Line", "LINE (L) — connected line segments", Large: true),
                new("PLINE", "Polyline", "PLINE (PL) — one polyline object", Large: true),
                new("CIRCLE", "Circle", "CIRCLE (C) — centre and radius or diameter", Large: true),
                new("ARC", "Arc", "ARC (A) — three points, or Centre then start and end", Large: true),
                new("RECTANG", "Rectangle", "RECTANG (REC) — two opposite corners"),
                new("ELLIPSE", "Ellipse", "ELLIPSE (EL) — centre, axis end point, other axis (or Axis end option)"),
                new("POLYGON", "Polygon", "POLYGON (POL) — sides, centre, inscribed or circumscribed radius"),
                new("POINT", "Point", "POINT (PO)"),
                new("DIVIDE", "Divide", "DIVIDE (DIV) — pick an object, then the number of equal parts: points (or a Block) mark the divisions"),
                new("MEASURE", "Measure", "MEASURE (ME) — pick near the end to start from, then the spacing: points (or a Block) every that distance"),
                new("SPLINE", "Spline", "SPLINE (SPL) — points the curve passes through (or Method CV for control vertices); Close, Undo; Enter finishes"),
                new("DONUT", "Donut", "DONUT (DO) — inside and outside diameters, then centres; Enter finishes"),
                new("REVCLOUD", "Revision cloud", "REVCLOUD — two corners, or Polygonal points, or Object to turn a closed object into a cloud; Arc length sets the arc size", ShortLabel: "Cloud"),
                new("WIPEOUT", "Wipeout", "WIPEOUT — corners of an area that hides what is behind it (Enter closes), Polyline, or Frames to show or hide frames"),
                new("XLINE", "Construction line", "XLINE (XL) — infinite line through two points, or Horizontal, Vertical or at an Angle; RAY starts at a point", ShortLabel: "Construction"),
            ]),
            new("Modify",
            [
                new("MOVE", "Move", "MOVE (M) — base point, then second point"),
                new("COPY", "Copy", "COPY (CO) — base point, then one or more destinations; Enter finishes"),
                new("STRETCH", "Stretch", "STRETCH (S) — move the ends and vertices inside a crossing window"),
                new("ROTATE", "Rotate", "ROTATE (RO) — base point, then angle or Reference"),
                new("MIRROR", "Mirror", "MIRROR (MI) — two points on the mirror line; keeps the source by default"),
                new("SCALE", "Scale", "SCALE (SC) — base point, then factor or Reference"),
                new("ALIGN", "Align", "ALIGN (AL) — first source and destination points, then a second pair (Enter to only move); optionally scale to fit"),
                new("TRIM", "Trim", "TRIM (TR) — boundaries (Enter = all), then pick parts to remove"),
                new("EXTEND", "Extend", "EXTEND (EX) — boundaries (Enter = all), then pick near the end to extend"),
                new("OFFSET", "Offset", "OFFSET (O) — distance, object, side; repeats until Enter"),
                new("FILLET", "Fillet", "FILLET (F) — round a corner between two lines or polyline segments"),
                new("CHAMFER", "Chamfer", "CHAMFER (CHA) — bevel a corner between two lines or polyline segments"),
                new("ARRAY", "Array", "ARRAY (AR) — copy objects in rows and columns or around a centre"),
                new("ERASE", "Erase", "ERASE (E) — or select and press Delete"),
                new("LENGTHEN", "Lengthen", "LENGTHEN (LEN) — pick to measure; DElta, Percent, Total or DYnamic, then pick near the end to change"),
                new("BREAK", "Break", "BREAK (BR) — remove the part of an object between two points"),
                new("JOIN", "Join", "JOIN (J) — join lines, arcs and polylines that meet end to end"),
                new("EXPLODE", "Explode", "EXPLODE (X) — split polylines into lines and arcs, and block references into their contents"),
                new("PEDIT", "Edit polyline", "PEDIT (PE) — close, open, insert or delete vertices, straighten. Selected polylines also show midpoint grips that add a vertex"),
                new("DRAWORDER", "Draw order", "DRAWORDER (DR) — bring the selection to the front or send it to the back"),
            ]),
            new("Groups",
            [
                new("GROUP", "Group", "GROUP (G) — select objects, then a name: picking one of them picks them all (Ctrl+Shift+A turns that off)"),
                new("UNGROUP", "Ungroup", "UNGROUP (UG) — select objects: the groups they belong to are removed; the objects stay"),
            ]),
            new("Regions",
            [
                new("REGION", "Region", "REGION (REG) — turn closed objects, or lines and arcs that meet end to end, into regions"),
                new("BOUNDARY", "Boundary", "BOUNDARY (BO) — pick inside areas enclosed by any objects; makes a polyline (or a region) around each. Islands and Object type options"),
                new("UNION", "Union", "UNION (UNI) — merge the selected regions into one"),
                new("SUBTRACT", "Subtract", "SUBTRACT (SU) — regions to keep, Enter, then regions to cut away"),
                new("INTERSECT", "Intersect", "INTERSECT (IN) — keep only the area the selected regions share"),
            ]),
            new("Layers",
            [
                new(InspectorAction, "Layer panel", "Show or hide the properties and layers panel (PROPERTIES)", RibbonItemKind.Action, Large: true),
            ], LayerSpecial),
            new("Properties",
            [
                new("MATCHPROP", "Match properties", "MATCHPROP (MA) — pick a source, select destinations, Enter: layer, colour, text and dimension style", ShortLabel: "Match"),
            ], PropertiesSpecial),
        ]),
        new("Annotate",
        [
            new("Text",
            [
                new("TEXT", "Text", "TEXT (T) — start point, height, rotation, then one line per Enter", Large: true),
                new("MTEXT", "Multiline text", "MTEXT (MT) — two corners for the width, then a multi-line editor", Large: true, ShortLabel: "Multiline"),
                new("TEXTEDIT", "Edit text", "TEXTEDIT (ED) — change the content of a text"),
                new("STYLE", "Text style", "STYLE (ST) — text styles dialog: create, choose and modify", RibbonItemKind.Command),
                new("FIND", "Find and replace", "FIND — words in text, notes, attributes and tables (the selection, or everything); then the replacement, Remove, or Enter to select them", ShortLabel: "Find"),
                new("TABLE", "Table", "TABLE (TB) — columns, rows, top-left corner; then type each cell's text in turn (Enter finishes)", Large: true),
                new("TABLEDIT", "Edit table", "TABLEDIT — click a cell, then type its text; it moves on to the next cell. \".\" empties a cell"),
            ]),
            new("Dimensions",
            [
                new("DIMLINEAR", "Linear dim", "DIMLINEAR (DLI) — two origins (snap to objects to make it associative) or Enter to select a line, then location", Large: true, ShortLabel: "Linear"),
                new("DIMALIGNED", "Aligned dim", "DIMALIGNED (DAL) — true distance between two points", ShortLabel: "Aligned"),
                new("DIMANGULAR", "Angular dim", "DIMANGULAR (DAN) — two lines, then the arc location", ShortLabel: "Angular"),
                new("DIMRADIUS", "Radius dim", "DIMRADIUS (DRA) — select a circle or arc", ShortLabel: "Radius"),
                new("DIMDIAMETER", "Diameter dim", "DIMDIAMETER (DDI) — select a circle or arc", ShortLabel: "Diameter"),
                new("DIMARC", "Arc length", "DIMARC (DAR) — select an arc, then the location of the dimension arc"),
                new("DIMORDINATE", "Ordinate", "DIMORDINATE (DOR) — feature point, then leader end: X or Y distance from the drawing origin"),
                new("DIMBASELINE", "Baseline", "DIMBASELINE (DBA) — pick a dimension, then more points measured from its first extension line; Enter finishes"),
                new("DIMCONTINUE", "Continue", "DIMCONTINUE (DCO) — pick a dimension, then more points continuing the chain; Enter finishes"),
                new("QDIM", "Quick dim", "QDIM — select objects, Enter, then the dimension line position (Continuous, Baseline or Ordinate)", Large: true),
                new("DIMBREAK", "Break dims", "DIMBREAK — select dimensions: gaps where other objects cross their lines (Remove takes them away)", ShortLabel: "Break"),
                new("DIMSTYLE", "Dimension style", "DIMSTYLE (D) — dimension styles dialog: create, choose and modify", RibbonItemKind.Command, ShortLabel: "Style"),
            ]),
            new("Leaders",
            [
                new("MLEADER", "Leader", "MLEADER (MLD) — arrow tip, landing, then the note (Enter for none)", Large: true),
                new("MLEADERADD", "Add leader", "MLEADERADD (MLA) — pick a leader, then more arrow tips; Enter finishes"),
                new("MLEADERREMOVE", "Remove leader", "MLEADERREMOVE (MLR) — pick a leader, then the leader lines to remove; Enter finishes"),
                new("MLEADERALIGN", "Align", "MLEADERALIGN (MLAL) — select leaders, Enter, pick the leader to align to, then a direction"),
                new("MLEADERSTYLE", "Leader style", "MLEADERSTYLE (MLS) — leader styles dialog: arrow kind and size, text height, landing", RibbonItemKind.Command, ShortLabel: "Style"),
            ], LeaderSpecial),
            new("Hatch",
            [
                new("HATCH", "Hatch", "HATCH (H) — select closed boundaries or pick an internal point (Internal point option); Pattern, Angle, Spacing, Origin", Large: true),
                new("GRADIENT", "Gradient", "GRADIENT (GD) — a fill that blends from the object colour to a second colour: Linear, Cylinder or Radial, at an angle", Large: true),
            ]),
            new("Blocks",
            [
                new("BLOCK", "Create block", "BLOCK (B) — name, base point, then objects; an existing name can be redefined", Large: true, ShortLabel: "Create"),
                new("INSERT", "Insert block", "INSERT (I) — block name (? lists), then the insertion point; Scale and Rotation options", Large: true, ShortLabel: "Insert"),
                new("INSERTFILE", "Insert from file", "INSERTFILE — choose an AxisCAD drawing: its model objects become a block named after the file, with the file's origin as the base point", RibbonItemKind.Command, ShortLabel: "From file"),
                new("WBLOCK", "Write block", "WBLOCK (W) — selected objects, or a Block's contents, saved as a new drawing; the base point becomes its origin", ShortLabel: "Write"),
                new("BEDIT", "Block editor", "BEDIT (BE) — edit a block's contents in a tab of their own; Save puts them back and every reference follows", ShortLabel: "Editor"),
                new("BCLOSE", "Close block editor", "BCLOSE — finish editing the block in this tab (offers to save it into its drawing)", RibbonItemKind.Command, ShortLabel: "Close"),
                new("ATTDEF", "Define attribute", "ATTDEF (ATT) — tag, question, default value and position of a labelled value; include it when you make the block", ShortLabel: "Attribute"),
                new("ATTEDIT", "Attribute values", "ATTEDIT (ATE) — pick a block reference, then a new value for each attribute (Enter keeps it)", ShortLabel: "Values"),
                new(SymbolsAction, "Symbols", "Doors, windows, fixtures and a north arrow drawn for AxisCAD, placed as blocks (SYMBOL)", RibbonItemKind.Action),
            ]),
            new("Reference",
            [
                new("XATTACH", "Attach drawing", "XATTACH (XA) — show another drawing in this one; it updates when that file changes (XREF Reload)", RibbonItemKind.Command, Large: true, ShortLabel: "Attach"),
                new("IMAGEATTACH", "Attach image", "IMAGEATTACH (IAT) — place a picture by its corner and width; the file stays outside the drawing", RibbonItemKind.Command, Large: true, ShortLabel: "Image"),
                new("XREF", "Drawing references", "XREF (XR) — list, reload, bind or detach attached drawings", ShortLabel: "References"),
                new("IMAGE", "Images", "IMAGE (IM) — list, reload or detach attached pictures; show or hide their frames"),
            ]),
        ]),
        new("Parametric",
        [
            new("Geometric",
            [
                new("AUTOCONSTRAIN", "Auto constrain", "AUTOCONSTRAIN — add the coincident, horizontal, vertical and tangent constraints the selected objects already meet", Large: true, ShortLabel: "Auto"),
                new("GCCOINCIDENT", "Coincident", "GCCOINCIDENT — keep two points together (the first stays); Object option: a point on a line or circle"),
                new("GCHORIZONTAL", "Horizontal", "GCHORIZONTAL — keep a line or polyline segment horizontal (2Points option: two points level)"),
                new("GCVERTICAL", "Vertical", "GCVERTICAL — keep a line or polyline segment vertical (2Points option: two points one above the other)"),
                new("GCPARALLEL", "Parallel", "GCPARALLEL — keep two lines parallel; the second turns to match the first"),
                new("GCPERPENDICULAR", "Perpendicular", "GCPERPENDICULAR — keep two lines at right angles"),
                new("GCCOLLINEAR", "Collinear", "GCCOLLINEAR — keep two lines on one line"),
                new("GCTANGENT", "Tangent", "GCTANGENT — keep a line and a circle or arc, or two circles, touching"),
                new("GCCONCENTRIC", "Concentric", "GCCONCENTRIC — keep circles and arcs on one centre"),
                new("GCEQUAL", "Equal", "GCEQUAL — keep two lines the same length, or two circles or arcs the same radius"),
                new("GCFIX", "Fix", "GCFIX — keep a point where it is"),
            ]),
            new("Dimensional",
            [
                new("DCALIGNED", "Aligned distance", "DCALIGNED — keep the distance between two points (Object option: a line's length); the value can be typed", Large: true, ShortLabel: "Aligned"),
                new("DCHORIZONTAL", "Horizontal distance", "DCHORIZONTAL — keep the horizontal distance between two points", ShortLabel: "Horizontal"),
                new("DCVERTICAL", "Vertical distance", "DCVERTICAL — keep the vertical distance between two points", ShortLabel: "Vertical"),
                new("DCANGULAR", "Angular", "DCANGULAR — keep the angle between two lines"),
                new("DCRADIUS", "Radius", "DCRADIUS — keep the radius of a circle or arc"),
                new("DCDIAMETER", "Diameter", "DCDIAMETER — keep the diameter of a circle or arc"),
            ]),
            new("Manage",
            [
                new("PARAMETERS", "Parameters", "PARAMETERS (PAR) — list the dimensional constraints; type name=value to change one, or Rename"),
                new(ConstraintsAction, "Show constraints", "Show or hide constraint markers and labels on screen (CONSTRAINTBAR); they are never plotted", RibbonItemKind.Action, ShortLabel: "Show"),
                new("DELCONSTRAINT", "Delete constraints", "DELCONSTRAINT — remove the constraints of the selected objects (All option: every constraint); the objects stay where they are", ShortLabel: "Delete"),
            ]),
        ]),
        new("Output",
        [
            new("Plot",
            [
                new("PLOT", "Plot", "Plot to a vector PDF or a Windows printer with preview (Ctrl+P)", RibbonItemKind.Command, Large: true),
                new("PAGESETUP", "Page setup", "Paper, orientation, margins and plot profile of the current space (PAGESETUP)", RibbonItemKind.Command, Large: true),
                new("PUBLISH", "Publish", "PUBLISH (PUB) — the model and layouts of this and other drawings, as pages of one PDF", RibbonItemKind.Command, Large: true),
            ]),
            new("Exchange",
            [
                new("IMPORT", "Import DXF", "Open a DXF file as a new drawing (IMPORT); a report lists anything that could not be converted", RibbonItemKind.Command, Large: true),
                new("PDFIMPORT", "Import PDF", "Place one page of a vector PDF in this drawing at a chosen scale (PDFIMPORT); scans and pictures cannot be converted", RibbonItemKind.Command, Large: true),
                new("EXPORT", "Export DXF", "Write the drawing as DXF R2018 or R2000 (EXPORT); losses are shown before writing", RibbonItemKind.Command, Large: true),
            ]),
        ]),
        new("View",
        [
            new("Navigate",
            [
                new(ZoomExtentsAction, "Zoom extents", "Fit the drawing (middle-button double-click)", RibbonItemKind.Action, Large: true),
                new("ZOOM", "Zoom window", "ZOOM (Z) — window, factor, Extents or Previous", Large: true),
                new("PAN", "Pan", "PAN (P) — base point and second point; or drag with the middle mouse button", Large: true),
            ]),
            new("Measure",
            [
                new("DIST", "Distance", "DIST (DI) — distance, angle and deltas between two points", Large: true),
                new("AREA", "Area", "AREA (AA) — area and perimeter of points or a closed object (Object option)"),
                new("LIST", "List", "LIST (LI) — stored data of the selected objects"),
                new("ID", "Point coordinates", "ID — coordinates of a point", ShortLabel: "Coordinates"),
                new("ANGLE", "Angle", "ANGLE — angle between two lines or at a vertex"),
            ]),
            new("Panels",
            [
                new(InspectorAction, "Properties panel", "Show or hide the properties and layers panel (PROPERTIES)", RibbonItemKind.Action, Large: true),
            ]),
            new("Clean up",
            [
                new("PURGE", "Purge", "PURGE (PU) — remove layers, styles and blocks that nothing uses (All, or one kind)"),
                new("OVERKILL", "Overkill", "OVERKILL — select objects: remove duplicates and merge overlapping lines"),
                new("AUDIT", "Audit", "AUDIT — check the drawing for errors and offer to fix them"),
                new("RECOVER", "Recover", "RECOVER — open a damaged drawing in a new tab, repairing what can be repaired; the file itself is not changed", RibbonItemKind.Command),
            ]),
            new("Settings",
            [
                new("UNITS", "Units", "UNITS (UN) — drawing units and how many decimal places lengths show", RibbonItemKind.Command, Large: true),
                new("DSETTINGS", "Drafting settings", "DSETTINGS (DS) — snap spacing, grid, ortho, polar angle and object snaps", RibbonItemKind.Command, Large: true, ShortLabel: "Drafting"),
                new("OPTIONS", "Options", "OPTIONS (OP) — crosshair size and colour, axis icon, theme, properties panel, autosave", RibbonItemKind.Command, Large: true),
            ]),
        ]),
    ];

    /// <summary>Every entry, quick access first.</summary>
    public static IEnumerable<RibbonItem> AllItems =>
        QuickAccess.Concat(Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Items));
}
