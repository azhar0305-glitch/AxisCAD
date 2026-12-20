using WpfGeometry = System.Windows.Media.Geometry;

namespace AxisCAD.Desktop;

/// <summary>
/// AxisCAD's own toolbar icons: simple line drawings on a 20 × 20 grid, stroked in the theme's text colour so they
/// follow the dark and light themes. Drawn for AxisCAD; no third-party artwork.
/// </summary>
public static class RibbonIcons
{
    private static readonly Dictionary<string, string> Data = new(StringComparer.Ordinal)
    {
        // File and history
        ["NEW"] = "M5,2 H12 L16,6 V18 H5 Z M12,2 V6 H16",
        ["OPEN"] = "M2,5 H8 L10,7 H18 V16 H2 Z M2,9 H18",
        ["RECENT"] = "M10,3 A7,7 0 1 0 10.01,3 M10,6 V10 L13,12",
        ["SAVE"] = "M3,3 H14 L17,6 V17 H3 Z M6,3 V7 H13 V3 M6,17 V12 H14 V17",
        ["SAVEAS"] = "M3,3 H13 L16,6 V10 M3,3 V17 H9 M6,3 V7 H12 V3 M11,17 L16.5,11.5 L18,13 L12.5,18.5 H11 Z",
        ["UNDO"] = "M7,3 L3,7 L7,11 M3,7 H12 A5,5 0 0 1 12,17 H8",
        ["REDO"] = "M13,3 L17,7 L13,11 M17,7 H8 A5,5 0 0 0 8,17 H12",
        ["PLOT"] = "M5,7 V2 H15 V7 M3,7 H17 V14 H15 M5,14 H3 V7 M5,11 H15 V18 H5 Z",
        ["PAGESETUP"] = "M4,2 H16 V18 H4 Z M7,5 H13 V15 H7 Z",
        ["IMPORT"] = "M10,2 V11 M6,7 L10,11 L14,7 M3,12 V17 H17 V12",
        ["PDFIMPORT"] = "M5,2 H12 L16,6 V11 M12,2 V6 H16 M5,2 V11 M10,10 V18 M7,15 L10,18 L13,15",
        ["EXPORT"] = "M10,11 V2 M6,6 L10,2 L14,6 M3,12 V17 H17 V12",

        // Draw
        ["LINE"] = "M4,16 L16,4 M2,14.5 H5 V17.5 H2 Z M15,2.5 H18 V5.5 H15 Z",
        ["PLINE"] = "M2,16 L7,6 L12,13 L18,4",
        ["CIRCLE"] = "M3,10 A7,7 0 1 0 17,10 A7,7 0 1 0 3,10 M10,9 V11 M9,10 H11",
        ["ARC"] = "M3,16 A11,11 0 0 1 16,3 M2,14.5 H4.5 V17 H2 Z M15,1.8 H17.5 V4.3 H15 Z",
        ["RECTANG"] = "M3,5 H17 V15 H3 Z",
        ["ELLIPSE"] = "M2,10 A8,5 0 1 0 18,10 A8,5 0 1 0 2,10",
        ["POLYGON"] = "M6,3 H14 L18,10 L14,17 H6 L2,10 Z",
        ["POINT"] = "M10,5 V15 M5,10 H15 M8.5,8.5 H11.5 V11.5 H8.5 Z",
        ["XLINE"] = "M1,16 L19,4 M10,9 V11 M9,10 H11 M15,3.5 L19,4 L17.2,7.6",

        // Modify
        ["ERASE"] = "M4,14 L11,7 L16,12 L11,17 H7 Z M8,10 L13,15 M11,17 H18",
        ["MOVE"] = "M10,2 V18 M2,10 H18 M8,4 L10,2 L12,4 M8,16 L10,18 L12,16 M4,8 L2,10 L4,12 M16,8 L18,10 L16,12 M7.5,7.5 H12.5 V12.5 H7.5 Z",
        ["COPY"] = "M3,7 H12 V17 H3 Z M7,7 V3 H17 V13 H12",
        ["ROTATE"] = "M15.5,6 A6.5,6.5 0 1 0 16.5,12 M15.5,2 V6 H11.5",
        ["SCALE"] = "M3,10 H10 V17 H3 Z M3,10 V3 H17 V17 H10 M10,10 L15,5 M11.5,5 H15 V8.5",
        ["MIRROR"] = "M10,2 V18 M8,5 L3,15 H8 Z M12,5 L17,15 H12 Z",
        ["OFFSET"] = "M2,18 Q8,7 18,7 M2,13 Q7,3 18,3",
        ["TRIM"] = "M12,2 V18 M2,10 H12 M14.5,10 H16 M17.5,10 H19",
        ["EXTEND"] = "M17,2 V18 M2,10 H9 M10.5,10 H16 M13,7 L16,10 L13,13",
        ["FILLET"] = "M3,3 V8 A9,9 0 0 0 12,17 H17",
        ["CHAMFER"] = "M3,3 V9 L11,17 H17",
        ["STRETCH"] = "M3,4 H9 V16 H3 Z M9,4 H17 V16 H9 M12,10 H16 M14,8 L16,10 L14,12",
        ["ARRAY"] = "M2,2 H6 V6 H2 Z M8,2 H12 V6 H8 Z M14,2 H18 V6 H14 Z M2,8 H6 V12 H2 Z M8,8 H12 V12 H8 Z M14,8 H18 V12 H14 Z M2,14 H6 V18 H2 Z M8,14 H12 V18 H8 Z M14,14 H18 V18 H14 Z",
        ["BREAK"] = "M2,10 H7 M13,10 H18 M7,7 V13 M13,7 V13",
        ["JOIN"] = "M2,15 H9 L17,5 M7.8,13.8 H10.2 V16.2 H7.8 Z",
        ["EXPLODE"] = "M10,10 L5,5 M10,10 L15,5 M10,10 L5,15 M10,10 L15,15 M10,2 V4.5 M10,15.5 V18 M2,10 H4.5 M15.5,10 H18",
        ["PEDIT"] = "M2,16 L8,6 L13,13 L18,4 M6.8,4.8 H9.2 V7.2 H6.8 Z M11.8,11.8 H14.2 V14.2 H11.8 Z",
        // Property rows: a palette for colour, three weights of line, three dash patterns.
        ["COLOR"] = "M10,2.5 A7.5,7.5 0 1 0 10,17.5 C11.8,17.5 12,15.6 10.9,14.6 C9.8,13.6 10.6,11.8 12.2,11.8 H14.5 A3,3 0 0 0 17.5,8.8 C17.5,5.2 14.2,2.5 10,2.5 Z M6.5,9 A1,1 0 1 0 6.51,9 M9,6 A1,1 0 1 0 9.01,6 M13,6.2 A1,1 0 1 0 13.01,6.2",
        ["LINEWEIGHT"] = "M3,4.5 H17 M3,9 H17 M3,10 H17 M3,14 H17 M3,15 H17 M3,16 H17",
        ["LINETYPE"] = "M3,5 H17 M3,10 H6 M8,10 H11 M13,10 H17 M3,15 H4 M6,15 H7 M9,15 H10 M12,15 H13 M15,15 H16",
        ["MATCHPROP"] = "M3,17 C5,17 6,16 6,14 L13,7 L15,9 L8,16 C7,17 5,18 3,17 Z M13,7 L16,4 L18,6 L15,9",
        ["DRAWORDER"] = "M3,3 H12 V12 H3 Z M8,8 H17 V17 H8 Z",

        // Annotate
        ["TEXT"] = "M4,4 H16 M10,4 V17 M7,17 H13",
        ["MTEXT"] = "M3,4 H17 M3,8 H17 M3,12 H17 M3,16 H11",
        ["TEXTEDIT"] = "M3,4 H12 M7.5,4 V16 M11,17.5 L16.5,12 L18,13.5 L12.5,19 H11 Z",
        ["STYLE"] = "M2,16 L6,4 L10,16 M3.5,12 H8.5 M17,10 A3,3 0 1 0 17,14 M17,9 V16",
        ["DIMLINEAR"] = "M3,6 V17 M17,6 V17 M3,9 H17 M5.5,7.5 L3,9 L5.5,10.5 M14.5,7.5 L17,9 L14.5,10.5",
        ["DIMALIGNED"] = "M3,14 L6,17 M14,3 L17,6 M4.5,12.5 L15.5,1.5 M4.5,12.5 L7.5,12 M4.5,12.5 L5,9.5",
        ["DIMANGULAR"] = "M3,17 H17 M3,17 L13,5 M12,17 A9,9 0 0 0 9,10",
        ["DIMRADIUS"] = "M3,10 A7,7 0 1 0 17,10 A7,7 0 1 0 3,10 M10,10 L15,5 M12.5,5 H15 V7.5",
        ["DIMDIAMETER"] = "M3,10 A7,7 0 1 0 17,10 A7,7 0 1 0 3,10 M5,15 L15,5",
        ["SPLINE"] = "M2,15 C5,3 9,3 11,10 C13,17 17,16 18,5",
        ["DONUT"] = "M3,10 A7,7 0 1 0 17,10 A7,7 0 1 0 3,10 M7,10 A3,3 0 1 0 13,10 A3,3 0 1 0 7,10",
        ["REVCLOUD"] = "M3,8 A2.6,2.6 0 0 1 8,6 A2.6,2.6 0 0 1 13,6 A2.6,2.6 0 0 1 17,9 A2.6,2.6 0 0 1 16,14 A2.6,2.6 0 0 1 11,16 A2.6,2.6 0 0 1 6,16 A2.6,2.6 0 0 1 3,12 A2.6,2.6 0 0 1 3,8 Z",
        ["WIPEOUT"] = "M2,10 H5 M15,10 H18 M2,6 H5 M15,6 H18 M2,14 H5 M15,14 H18 M5,4 H15 V16 H5 Z",
        ["LENGTHEN"] = "M3,10 H11 M13,10 H17 M15,8 L17,10 L15,12 M12,6 V14",
        ["DIMARC"] = "M5,17 A5,5 0 0 1 15,17 M2.5,13 A8,8 0 0 1 17.5,13 M8,5.5 A3,3 0 0 1 12,5.5",
        ["DIMORDINATE"] = "M3,17 H18 M3,17 V3 M8,17 V6 M14,17 V9 M6.5,6 H9.5 M12.5,9 H15.5",
        ["DIMBASELINE"] = "M3,5 V17 M10,10 V17 M17,5 V17 M3,7 H17 M3,12 H10",
        ["DIMCONTINUE"] = "M3,6 V17 M10,6 V17 M17,6 V17 M3,9 H17",
        ["QDIM"] = "M3,9 V17 M8,12 V17 M13,9 V17 M18,12 V17 M3,11 H18 M3,5 L6,3 L9,5 L12,3 L15,5",
        ["MLEADERALIGN"] = "M2,4 L7,6 M2,11 L7,10 M2,17 L7,15 M7,6 H12 M7,10 H15 M7,15 H13 M7,2 V18",
        ["DIMSTYLE"] = "M3,4 V10 M17,4 V10 M3,7 H17 M4,14 H16 M4,17 H11",
        // Leaders: an arrow tip, the leader line and landing, and note lines; plus, cross or extra lines mark the variants.
        ["MLEADER"] = "M3,17 L9,8 H12 M3,17 L3.6,13.6 M3,17 L6.2,15.6 M13.5,6 H18 M13.5,10 H17",
        ["MLEADERADD"] = "M3,17 L9,10 H12 M3,17 L3.6,13.6 M3,17 L6.2,15.6 M15,3 V9 M12,6 H18",
        ["MLEADERREMOVE"] = "M3,17 L9,10 H12 M3,17 L3.6,13.6 M3,17 L6.2,15.6 M12.5,3.5 L17.5,8.5 M17.5,3.5 L12.5,8.5",
        ["MLEADERSTYLE"] = "M3,17 L8,10 H11 M3,17 L3.6,13.6 M3,17 L6.2,15.6 M12,4 H18 M12,8 H18 M12,12 H16",
        ["FIND"] = "M8.5,3 A5.5,5.5 0 1 0 8.51,3 M12.5,12.5 L18,18 M6,8.5 H11",
        ["TABLE"] = "M2,3 H18 V17 H2 Z M2,7.5 H18 M2,12 H18 M8,3 V17 M13,3 V17",
        ["TABLEDIT"] = "M2,3 H16 V10 M2,3 V15 H9 M2,7.5 H16 M2,11.5 H9 M8,3 V15 M11,17.5 L16.5,12 L18,13.5 L12.5,19 H11 Z",
        ["BEDIT"] = "M3,7 L10,3 L17,7 L10,11 Z M3,7 V14 L10,18 M17,7 V10 M12,17.5 L17.5,12 L19,13.5 L13.5,19 H12 Z",
        ["BCLOSE"] = "M3,7 L10,3 L17,7 L10,11 Z M3,7 V14 L10,18 V11 M13,13 L18,18 M18,13 L13,18",
        ["ATTDEF"] = "M3,5 H17 V15 H3 Z M6,12 L8,8 L10,12 M6.8,10.5 H9.2 M12,8 H15 M13.5,8 V12",
        ["ATTEDIT"] = "M3,5 H14 V9 M3,5 V15 H9 M6,8 H11 M6,11 H9 M11,17.5 L16.5,12 L18,13.5 L12.5,19 H11 Z",
        ["GRADIENT"] = "M3,3 H17 V17 H3 Z M6,3 V17 M9,3 V17 M11.5,3 V17 M13.5,3 V17 M15,3 V17 M16.2,3 V17",
        ["REGION"] = "M3,6 L9,3 L17,6 L16,15 L8,17 L3,13 Z M6,7 L9,5.5 L14,7.5 L13.5,13 L8,14.5 L5.5,12 Z",
        ["BOUNDARY"] = "M2,5 H18 M2,15 H18 M5,2 V18 M15,2 V18 M7,7 H13 V13 H7 Z M10,10 L10.01,10",
        ["UNION"] = "M3,5 H12 V8 H17 V17 H8 V14 H3 Z",
        ["SUBTRACT"] = "M3,5 H12 V8 H8 V14 H3 Z M8,8 H17 V17 H8 Z",
        ["INTERSECT"] = "M3,5 H12 V14 H3 Z M8,8 H17 V17 H8 Z M8,8 L12,12 M8,11 L11,14 M9,8 L12,11",
        ["XATTACH"] = "M3,2 H11 L15,6 V12 M3,2 V18 H9 M11,2 V6 H15 M12,14 V20 M9,17 H15 M6,8 H10 M6,11 H9",
        ["IMAGEATTACH"] = "M2,4 H18 V16 H2 Z M2,14 L7,9 L11,13 L13,11 L18,15 M13.5,7.5 L13.51,7.5",
        ["XREF"] = "M3,3 H13 V13 H3 Z M7,7 H17 V17 H7 Z M5,6 H11 M5,9 H8",
        ["IMAGE"] = "M3,5 H17 V15 H3 Z M3,13 L7,9 L10,12 L12,10 L17,14 M5,17 H15 M5,3 H15",
        // Parametric constraints (D-054)
        ["AUTOCONSTRAIN"] = "M3,16 L3,6 L13,6 M3,16 L13,16 L13,6 M15,2 L16,4 L18,5 L16,6 L15,8 L14,6 L12,5 L14,4 Z",
        ["GCCOINCIDENT"] = "M2,10 H8 M12,10 H18 M10,8 A2,2 0 1 1 9.99,8 M10,6 A4,4 0 1 1 9.99,6",
        ["GCHORIZONTAL"] = "M2,10 H18 M2,7 V13 M18,7 V13",
        ["GCVERTICAL"] = "M10,2 V18 M7,2 H13 M7,18 H13",
        ["GCPARALLEL"] = "M3,17 L11,3 M9,17 L17,3",
        ["GCPERPENDICULAR"] = "M10,3 V16 M3,16 H17 M10,12 H14 V16",
        ["GCCOLLINEAR"] = "M2,15 L18,5 M5,13 L7,16 M13,8 L15,11",
        ["GCTANGENT"] = "M10,4 A5,5 0 1 1 9.99,4 M2,14 H18",
        ["GCCONCENTRIC"] = "M10,7 A3,3 0 1 1 9.99,7 M10,3 A7,7 0 1 1 9.99,3",
        ["GCEQUAL"] = "M4,7 H16 M4,13 H16",
        ["GCFIX"] = "M10,2 V12 M4,12 H16 M6,15 H14 M8,18 H12",
        ["DCALIGNED"] = "M3,16 L16,3 M2,12 L6,16 M12,2 L16,6 M6,11 L4,15 L8,13 M12,6 L14,4 L10,6",
        ["DCHORIZONTAL"] = "M3,12 H17 M3,8 V16 M17,8 V16 M6,10 L3,12 L6,14 M14,10 L17,12 L14,14",
        ["DCVERTICAL"] = "M12,3 V17 M8,3 H16 M8,17 H16 M10,6 L12,3 L14,6 M10,14 L12,17 L14,14",
        ["DCANGULAR"] = "M3,17 H17 M3,17 L13,4 M10,17 A7,7 0 0 0 7.5,11.5",
        ["DCRADIUS"] = "M10,3 A7,7 0 1 1 9.99,3 M10,10 L15,5",
        ["DCDIAMETER"] = "M10,3 A7,7 0 1 1 9.99,3 M5,15 L15,5",
        ["PARAMETERS"] = "M3,4 H17 M3,10 H17 M3,16 H17 M6,2 V6 M13,8 V12 M8,14 V18",
        ["SHOWCONSTRAINTS"] = "M2,10 C5,5 15,5 18,10 C15,15 5,15 2,10 Z M10,8 A2,2 0 1 1 9.99,8",
        ["DELCONSTRAINT"] = "M3,10 H17 M3,7 V13 M17,7 V13 M6,4 L14,16 M14,4 L6,16",
        ["PUBLISH"] = "M4,4 H12 V16 H4 Z M7,2 H15 V14 M10,0.5 H18 V12 M6,8 H10 M6,11 H10",
        ["HATCH"] = "M3,3 H17 V17 H3 Z M3,9 L9,3 M3,15 L15,3 M7,17 L17,7 M13,17 L17,13",
        ["BLOCK"] = "M3,7 L10,3 L17,7 L10,11 Z M3,7 V14 L10,18 V11 M17,7 V14 L10,18",
        ["INSERT"] = "M8,8 H17 V17 H8 Z M2,2 L10,10 M5.5,10 H10 V5.5",
        ["INSERTFILE"] = "M5,2 H12 L16,6 V18 H5 Z M12,2 V6 H16 M8,12 H13 M11,9.5 L13.5,12 L11,14.5",
        ["SYMBOLS"] = "M3,17 H17 M4,17 V4 M4,4 A13,13 0 0 1 17,17",

        // Layers, properties, inquiry
        ["LAYERS"] = "M10,3 L18,7 L10,11 L2,7 Z M2,10 L10,14 L18,10 M2,13 L10,17 L18,13",
        ["DIST"] = "M2,13 L13,2 L18,7 L7,18 Z M5,10 L7,12 M8,7 L10,9 M11,4 L13,6",
        ["AREA"] = "M3,15 L6,4 L16,3 L17,14 L9,17 Z M7,11 L11,7 M9,14 L14,9",
        ["LIST"] = "M3,4 H5 M8,4 H17 M3,10 H5 M8,10 H17 M3,16 H5 M8,16 H17",
        ["ID"] = "M10,2 V18 M2,10 H18 M7.5,7.5 H12.5 V12.5 H7.5 Z",
        ["ANGLE"] = "M3,17 H17 M3,17 L14,4 M9,17 A6,6 0 0 0 7.6,13",

        // View
        ["ZOOMEXT"] = "M2,6 V2 H6 M14,2 H18 V6 M18,14 V18 H14 M6,18 H2 V14 M9.5,6 A3.5,3.5 0 1 0 9.51,6 M12,12 L15,15",
        ["ZOOM"] = "M8.5,3 A5.5,5.5 0 1 0 8.51,3 M12.5,12.5 L18,18 M6,8.5 H11 M8.5,6 V11",
        ["DIVIDE"] = "M2,10 H18 M6,7 V13 M10,7 V13 M14,7 V13",
        ["MEASURE"] = "M2,14 H18 M2,11 V17 M7,11 V17 M12,11 V17 M2,6 H7 M2,4.5 V7.5 M7,4.5 V7.5",
        ["ALIGN"] = "M2,13 L5,10 L8,13 L5,16 Z M11,3 H17 V9 H11 Z M7,9 C7,6 8,5 11,5 M9.5,3.5 L11,5 L9.5,6.5",
        ["GROUP"] = "M2,5 V2 H5 M15,2 H18 V5 M18,15 V18 H15 M5,18 H2 V15 M5,5 H10 V10 H5 Z M12,9 A3,3 0 1 0 12,15 A3,3 0 1 0 12,9",
        ["UNGROUP"] = "M2,3 H8 V9 H2 Z M15,11 A3,3 0 1 0 15,17 A3,3 0 1 0 15,11 M9,10 L12,13 M10.5,13 H12 V11.5",
        ["DIMBREAK"] = "M3,5 V17 M17,5 V17 M3,9 H8 M12,9 H17 M10,3 V17",
        ["WBLOCK"] = "M3,6 L8,3 L13,6 L8,9 Z M3,6 V11 L8,14 V9 M13,6 V11 L8,14 M15.5,9 V17 M13,14.5 L15.5,17 L18,14.5",
        ["PURGE"] = "M5,6 H15 M8,6 V4 H12 V6 M6,6 L7,17 H13 L14,6 M9,9 V14 M11,9 V14",
        ["OVERKILL"] = "M2,5 H11 M7,8 H18 M10,10 V13 M8.5,11.5 L10,13 L11.5,11.5 M2,16 H18",
        ["AUDIT"] = "M8,3 A5,5 0 1 0 8,13 A5,5 0 1 0 8,3 M11.5,11.5 L17,17 M5.5,8 L7.5,10 L10.5,6",
        ["RECOVER"] = "M5,2 H12 L16,6 V18 H5 Z M12,2 V6 H16 M10.5,9 V15 M7.5,12 H13.5",
        ["UNITS"] = "M2,7 H18 V13 H2 Z M5,7 V10 M8,7 V11 M11,7 V10 M14,7 V11 M17,7 V10",
        ["DSETTINGS"] = "M3,3 V17 H17 M3,13 L13,3 M7,17 V14 M11,17 V14 M15,17 V14 M3,9 H6 M3,5 H6",
        ["OPTIONS"] = "M3,5 H17 M3,10 H17 M3,15 H17 M7,3 V7 M13,8 V12 M9,13 V17",
        ["PAN"] = "M10,2 V18 M2,10 H18 M7,5 L10,2 L13,5 M7,15 L10,18 L13,15 M5,7 L2,10 L5,13 M15,7 L18,10 L15,13",
        ["PANEL"] = "M2,3 H18 V17 H2 Z M12,3 V17 M14,6 H16 M14,9 H16 M14,12 H16",
        ["COLLAPSE"] = "M5,12 L10,7 L15,12",
        ["EXPAND"] = "M5,8 L10,13 L15,8",
    };

    private static readonly Dictionary<string, WpfGeometry> Cache = new(StringComparer.Ordinal);

    /// <summary>Every icon key (used by tests).</summary>
    public static IReadOnlyCollection<string> Keys => Data.Keys;

    /// <summary>The frozen geometry for <paramref name="key"/>; unknown keys throw so a missing icon is found at once.</summary>
    public static WpfGeometry Get(string key)
    {
        if (!Cache.TryGetValue(key, out var geometry))
        {
            geometry = WpfGeometry.Parse(Data[key]);
            geometry.Freeze();
            Cache[key] = geometry;
        }

        return geometry;
    }
}
