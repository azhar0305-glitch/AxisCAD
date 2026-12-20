using System.Collections.Immutable;
using System.Globalization;
using AxisCAD.Commands.Input;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Properties;

public enum PropertyKind
{
    /// <summary>Display only.</summary>
    ReadOnly,

    /// <summary>Free text parsed by the editor (points, lengths, angles).</summary>
    Text,

    /// <summary>Choose one of the drawing's layers by name.</summary>
    Layer,

    /// <summary>ByLayer, ByBlock, Foreground, #RRGGBB or R,G,B.</summary>
    Color,

    /// <summary>Yes/No.</summary>
    Boolean,
}

/// <summary>One inspector row. <see cref="Key"/> identifies the field for <see cref="PropertyEditor.Apply"/>.</summary>
public sealed record PropertyRow(string Key, string Label, string Value, PropertyKind Kind);

/// <summary>
/// UI-independent inspector logic: describes the selection as rows formatted in drawing units, and applies
/// an edited value as one transaction. Geometry fields are editable for a single object; layer and colour
/// for any selection. Invalid input changes nothing and returns the reason.
/// </summary>
public static class PropertyEditor
{
    public const string Varies = "*varies*";
    private const int MaxVertexRows = 50;

    /// <summary>Row key prefix for a block reference's attribute value (followed by the tag).</summary>
    public const string AttributeKeyPrefix = "attr:";

    public static IReadOnlyList<PropertyRow> Describe(DrawingState state, IReadOnlyList<EntityId> selection)
    {
        ArgumentNullException.ThrowIfNull(state);
        var f = LengthFormatter.For(state);
        var selected = selection.Select(id => state.Entities.GetValueOrDefault(id)).OfType<Entity>().ToList();
        var rows = new List<PropertyRow>();
        if (selected.Count == 0)
        {
            rows.Add(Ro("Selection", "None"));
            rows.Add(Ro("Objects", state.ActiveOrder.Count.ToString(CultureInfo.CurrentCulture)));
            rows.Add(Ro("Units", UnitConversion.Abbreviation(state.ActiveUnits) + (state.IsPaperSpace ? " (paper)" : "")));
            rows.Add(new PropertyRow("currentLayer", "Current layer", state.CurrentLayer.Name, PropertyKind.Layer));
            rows.Add(new PropertyRow("snap", "Snap spacing", f.Format(state.SnapSpacing), PropertyKind.Text));
            rows.Add(new PropertyRow("ltscale", "Linetype scale", state.LinetypeScale.ToString("G6", CultureInfo.CurrentCulture), PropertyKind.Text));
            rows.Add(new PropertyRow("precision", "Precision", LengthFormatter.For(state, state.Units).DescribePrecision(), PropertyKind.Text));
            rows.Add(new PropertyRow("annoscale", "Annotation scale", AnnotationScaling.Describe(state.AnnotationScale), PropertyKind.Text));
            return rows;
        }

        var editable = selected.All(e => SelectionSet.IsSelectable(state, e));
        var common = editable ? PropertyKind.Layer : PropertyKind.ReadOnly;
        if (selected.Count > 1)
        {
            rows.Add(Ro("Selection", $"{selected.Count} objects"));
            foreach (var group in selected.GroupBy(e => e.TypeName).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                rows.Add(Ro(group.Key, group.Count().ToString(CultureInfo.CurrentCulture)));
            }

            var layers = selected.Select(e => e.LayerId).Distinct().ToList();
            rows.Add(new PropertyRow("layer", "Layer", layers.Count == 1 ? state.FindLayer(layers[0])?.Name ?? "?" : Varies, common));
            var colors = selected.Select(e => e.Color).Distinct().ToList();
            rows.Add(new PropertyRow("color", "Colour", colors.Count == 1 ? FormatColor(colors[0]) : Varies,
                editable ? PropertyKind.Color : PropertyKind.ReadOnly));
            var transparencies = selected.Select(e => e.Transparency).Distinct().ToList();
            rows.Add(new PropertyRow("transparency", "Transparency", transparencies.Count == 1 ? LayerEdits.FormatTransparency(transparencies[0]) : Varies,
                editable ? PropertyKind.Text : PropertyKind.ReadOnly));
            return rows;
        }

        var entity = selected[0];
        var text = editable ? PropertyKind.Text : PropertyKind.ReadOnly;
        rows.Add(Ro("Type", entity.TypeName));
        rows.Add(new PropertyRow("layer", "Layer", state.FindLayer(entity.LayerId)?.Name ?? "?", common));
        rows.Add(new PropertyRow("color", "Colour", FormatColor(entity.Color), editable ? PropertyKind.Color : PropertyKind.ReadOnly));
        rows.Add(new PropertyRow("transparency", "Transparency", LayerEdits.FormatTransparency(entity.Transparency), text));
        if (AnnotationScaling.IsAnnotative(entity))
        {
            var paper = state.Layouts.Any(l => l.PaperOrder.Contains(entity.Id));
            rows.Add(Ro("Annotative", paper ? "Yes (on a layout: paper size)" : $"Yes (follows {AnnotationScaling.Describe(state.AnnotationScale)})"));
        }
        switch (entity)
        {
            case LineEntity l:
                rows.Add(new PropertyRow("start", "Start", f.FormatPoint(l.Start), text));
                rows.Add(new PropertyRow("end", "End", f.FormatPoint(l.End), text));
                rows.Add(Ro("Delta X", f.Format(l.End.X - l.Start.X)));
                rows.Add(Ro("Delta Y", f.Format(l.End.Y - l.Start.Y)));
                rows.Add(new PropertyRow("length", "Length", f.Format(l.Length), text));
                rows.Add(new PropertyRow("angle", "Angle", LengthFormatter.FormatAngle((l.End - l.Start).Angle), text));
                break;
            case CircleEntity c:
                rows.Add(new PropertyRow("center", "Centre", f.FormatPoint(c.Center), text));
                rows.Add(new PropertyRow("radius", "Radius", f.Format(c.Radius), text));
                rows.Add(new PropertyRow("diameter", "Diameter", f.Format(c.Diameter), text));
                rows.Add(Ro("Circumference", f.Format(c.Circumference)));
                rows.Add(Ro("Area", f.FormatArea(c.Area)));
                break;
            case PointEntity p:
                rows.Add(new PropertyRow("location", "Location", f.FormatPoint(p.Location), text));
                break;
            case ConstructionLineEntity cl:
                rows.Add(Ro(cl.IsRay ? "Start" : "Through point", f.FormatPoint(cl.Base)));
                rows.Add(Ro("Angle", LengthFormatter.FormatAngle(cl.Direction.Angle)));
                break;
            case ArcEntity a:
                rows.Add(new PropertyRow("center", "Centre", f.FormatPoint(a.Center), text));
                rows.Add(new PropertyRow("radius", "Radius", f.Format(a.Radius), text));
                rows.Add(new PropertyRow("startAngle", "Start angle", LengthFormatter.FormatAngle(a.StartAngle), text));
                rows.Add(new PropertyRow("endAngle", "End angle", LengthFormatter.FormatAngle(a.EndAngle), text));
                rows.Add(Ro("Included angle", LengthFormatter.FormatAngle(a.Sweep)));
                rows.Add(Ro("Arc length", f.Format(a.Length)));
                rows.Add(Ro("Start", f.FormatPoint(a.StartPoint)));
                rows.Add(Ro("End", f.FormatPoint(a.EndPoint)));
                break;
            case EllipseEntity el:
                rows.Add(new PropertyRow("center", "Centre", f.FormatPoint(el.Center), text));
                rows.Add(new PropertyRow("majorRadius", "Major radius", f.Format(el.MajorRadius), text));
                rows.Add(new PropertyRow("minorRadius", "Minor radius", f.Format(el.MinorRadius), text));
                rows.Add(new PropertyRow("rotation", "Rotation", LengthFormatter.FormatAngle(Angles.Normalize(el.Rotation)), text));
                rows.Add(Ro("Length", f.Format(el.Length)));
                if (el.Area is { } ellipseArea)
                {
                    rows.Add(Ro("Area", f.FormatArea(ellipseArea)));
                }
                else
                {
                    rows.Add(Ro("Start", f.FormatPoint(el.StartPoint)));
                    rows.Add(Ro("End", f.FormatPoint(el.EndPoint)));
                }

                break;
            case TextEntity t:
                rows.Add(new PropertyRow("content", "Contents", t.Content.Replace("\n", "\\P", StringComparison.Ordinal), text));
                rows.Add(new PropertyRow("textStyle", "Style", t.Style.Name, text));
                rows.Add(new PropertyRow("position", "Position", f.FormatPoint(t.Position), text));
                rows.Add(new PropertyRow("height", "Height", f.Format(t.Height), text));
                rows.Add(new PropertyRow("rotation", "Rotation", LengthFormatter.FormatAngle(t.Rotation), text));
                rows.Add(new PropertyRow("justify", "Justify", Annotate.TextPlacement.FormatJustify(t.HAlign, t.VAlign), text));
                if (t.IsMultiline)
                {
                    rows.Add(new PropertyRow("wrapWidth", "Width", t.WrapWidth > 0 ? f.Format(t.WrapWidth) : "None", text));
                    rows.Add(Ro("Lines", t.Layout.Lines.Count.ToString(CultureInfo.CurrentCulture)));
                }

                break;
            case DimensionEntity d:
                rows.Add(Ro("Measurement", d.MeasuredText));
                rows.Add(new PropertyRow("dimText", "Text", d.Override ?? DimensionEntity.ValuePlaceholder, text));
                rows.Add(new PropertyRow("dimStyle", "Dimension style", d.Style.Name, text));
                rows.Add(Ro("Associative", d.IsAssociative ? "Yes" : d.IsDetached ? "Detached (source lost)" : "No"));
                rows.Add(new PropertyRow("linePoint", "Line location", f.FormatPoint(d.LinePoint), text));
                break;
            case LeaderEntity l:
                rows.Add(new PropertyRow("content", "Contents", l.Content.Replace("\n", "\\P", StringComparison.Ordinal), text));
                rows.Add(new PropertyRow("leaderStyle", "Leader style", l.Style.Name, text));
                rows.Add(new PropertyRow("textStyle", "Text style", l.TextStyle.Name, text));
                rows.Add(new PropertyRow("landing", "Landing", f.FormatPoint(l.Landing), text));
                rows.Add(Ro("Leader lines", l.Lines.Length.ToString(CultureInfo.CurrentCulture)));
                break;
            case InsertEntity i:
                rows.Add(new PropertyRow("blockName", "Block", i.Block.Name, text));
                rows.Add(new PropertyRow("position", "Position", f.FormatPoint(i.Position), text));
                rows.Add(new PropertyRow("blockScale", "Scale", i.Scale.ToString("0.######", CultureInfo.CurrentCulture), text));
                rows.Add(new PropertyRow("rotation", "Rotation", LengthFormatter.FormatAngle(i.Rotation), text));
                rows.Add(Ro("Mirrored", i.Mirrored ? "Yes" : "No"));
                rows.Add(Ro("Objects in block", i.Block.Entities.Length.ToString(CultureInfo.CurrentCulture)));
                foreach (var a in i.Block.Attributes)
                {
                    rows.Add(new PropertyRow(AttributeKeyPrefix + a.Tag, a.Invisible ? $"{a.Tag} (invisible)" : a.Tag, i.ValueOf(a), text));
                }

                break;
            case TableEntity tb:
                rows.Add(new PropertyRow("tableColumns", "Columns", tb.ColumnCount.ToString(CultureInfo.CurrentCulture), text));
                rows.Add(new PropertyRow("tableRows", "Rows", tb.RowCount.ToString(CultureInfo.CurrentCulture), text));
                rows.Add(new PropertyRow("columnWidths", "Column widths", string.Join("; ", tb.ColumnWidths.Select(f.Format)), text));
                rows.Add(new PropertyRow("rowHeights", "Row heights (least)", string.Join("; ", tb.RowHeights.Select(f.Format)), text));
                rows.Add(new PropertyRow("height", "Text height", f.Format(tb.TextHeight), text));
                rows.Add(new PropertyRow("textStyle", "Style", tb.Style.Name, text));
                rows.Add(new PropertyRow("cellAlign", "Cell text", tb.CellAlign.ToString(), text));
                rows.Add(new PropertyRow("position", "Top-left corner", f.FormatPoint(tb.Position), text));
                rows.Add(new PropertyRow("rotation", "Rotation", LengthFormatter.FormatAngle(tb.Rotation), text));
                rows.Add(Ro("Size", $"{f.Format(tb.Width)} × {f.Format(tb.Height)}"));
                break;
            case AttributeDefinitionEntity ad:
                rows.Add(new PropertyRow("attTag", "Tag", ad.Tag, text));
                rows.Add(new PropertyRow("attPrompt", "Question", ad.PromptText, text));
                rows.Add(new PropertyRow("attDefault", "Default value", ad.DefaultValue, text));
                rows.Add(new PropertyRow("attInvisible", "Invisible", ad.Invisible ? "Yes" : "No", editable ? PropertyKind.Boolean : PropertyKind.ReadOnly));
                rows.Add(new PropertyRow("textStyle", "Style", ad.Style.Name, text));
                rows.Add(new PropertyRow("position", "Position", f.FormatPoint(ad.Position), text));
                rows.Add(new PropertyRow("height", "Height", f.Format(ad.Height), text));
                rows.Add(new PropertyRow("rotation", "Rotation", LengthFormatter.FormatAngle(ad.Rotation), text));
                rows.Add(new PropertyRow("justify", "Justify", Annotate.TextPlacement.FormatJustify(ad.HAlign, ad.VAlign), text));
                break;
            case HatchEntity h:
                rows.Add(new PropertyRow("hatchPattern", "Pattern", h.Pattern.Describe(), text));
                if (h.Pattern.Kind == HatchPatternKind.Gradient)
                {
                    rows.Add(new PropertyRow("gradientShape", "Gradient shape", HatchPattern.DescribeShape(h.Pattern.Gradient), text));
                    rows.Add(new PropertyRow("hatchAngle", "Angle", LengthFormatter.FormatAngle(h.Pattern.Angle), text));
                    rows.Add(new PropertyRow("gradientColor", "Second colour", DisplayColor(h.Pattern.GradientColor), text));
                }

                if (h.Pattern.HasLines)
                {
                    rows.Add(new PropertyRow("hatchAngle", "Angle", LengthFormatter.FormatAngle(h.Pattern.Angle), text));
                    rows.Add(new PropertyRow("hatchSpacing", "Spacing", f.Format(h.Pattern.Spacing), text));
                    rows.Add(new PropertyRow("hatchScale", "Scale", h.Pattern.Scale.ToString("0.####", CultureInfo.CurrentCulture), text));
                    rows.Add(new PropertyRow("hatchOrigin", "Origin", f.FormatPoint(h.Pattern.Origin), text));
                }

                rows.Add(Ro("Area", f.FormatArea(h.Area)));
                rows.Add(Ro("Boundaries", h.Loops.Length.ToString(CultureInfo.CurrentCulture)));
                rows.Add(Ro("Associative", h.IsAssociative ? "Yes" : h.IsDetached ? "Detached (boundary lost)" : "No"));
                break;
            case ViewportEntity vp:
                {
                    var model = LengthFormatter.For(state, state.Units);
                    rows.Add(new PropertyRow("center", "Centre", f.FormatPoint(vp.Center), text));
                    rows.Add(new PropertyRow("vpWidth", "Width", f.Format(vp.Width), text));
                    rows.Add(new PropertyRow("vpHeight", "Height", f.Format(vp.Height), text));
                    rows.Add(new PropertyRow("vpScale", "Scale", DrawingScale.Describe(vp.Scale, state.Units), vp.IsLocked ? PropertyKind.ReadOnly : text));
                    rows.Add(new PropertyRow("vpViewCenter", "View centre", model.FormatPoint(vp.ViewCenter), vp.IsLocked ? PropertyKind.ReadOnly : text));
                    rows.Add(new PropertyRow("vpLocked", "Display locked", vp.IsLocked ? "Yes" : "No", editable ? PropertyKind.Boolean : PropertyKind.ReadOnly));
                    break;
                }

            case SplineEntity sp:
                rows.Add(Ro("Degree", sp.Degree.ToString(CultureInfo.CurrentCulture)));
                rows.Add(Ro("Control points", Edit.SplineGrips.UniqueControlCount(sp).ToString(CultureInfo.CurrentCulture)));
                rows.Add(Ro("Fit points", sp.FitPoints.IsEmpty ? "None" : sp.FitPoints.Length.ToString(CultureInfo.CurrentCulture)));
                rows.Add(Ro("Closed", sp.IsClosed ? "Yes" : "No"));
                rows.Add(Ro("Length", f.Format(sp.Length)));
                rows.Add(Ro("Start", f.FormatPoint(sp.StartPoint)));
                rows.Add(Ro("End", f.FormatPoint(sp.EndPoint)));
                break;
            case RegionEntity rg:
                rows.Add(Ro("Area", f.FormatArea(rg.Area)));
                rows.Add(Ro("Perimeter", f.Format(rg.Perimeter)));
                rows.Add(Ro("Boundaries", rg.Loops.Length.ToString(CultureInfo.CurrentCulture)));
                break;
            case WipeoutEntity w:
                rows.Add(Ro("Corners", w.Vertices.Length.ToString(CultureInfo.CurrentCulture)));
                rows.Add(new PropertyRow("wipeoutFrame", "Frame shown", w.ShowFrame ? "Yes" : "No", editable ? PropertyKind.Boolean : PropertyKind.ReadOnly));
                rows.Add(Ro("Area", f.FormatArea(w.Area)));
                break;
            case PolylineEntity pl:
                rows.Add(Ro("Vertices", pl.Vertices.Length.ToString(CultureInfo.CurrentCulture)));
                rows.Add(new PropertyRow("closed", "Closed", pl.IsClosed ? "Yes" : "No", editable ? PropertyKind.Boolean : PropertyKind.ReadOnly));
                rows.Add(Ro("Length", f.Format(pl.Length)));
                if (pl.SignedArea is { } area)
                {
                    rows.Add(Ro("Area", f.FormatArea(Math.Abs(area))));
                }

                var b = pl.Bounds;
                rows.Add(Ro("Width", f.Format(b.Width)));
                rows.Add(Ro("Height", f.Format(b.Height)));
                for (var i = 0; i < Math.Min(pl.Vertices.Length, MaxVertexRows); i++)
                {
                    rows.Add(new PropertyRow($"vertex{i}", $"Vertex {i + 1}", f.FormatPoint(pl.Vertices[i].Position), text));
                }

                if (pl.Vertices.Length > MaxVertexRows)
                {
                    rows.Add(Ro("More", $"{pl.Vertices.Length - MaxVertexRows} more vertices"));
                }

                break;
        }

        var constraintIndex = 0;
        foreach (var line in Parametric.ConstraintText.Describe(state, entity.Id, f.Format))
        {
            rows.Add(new PropertyRow("constraint:" + constraintIndex++.ToString(CultureInfo.InvariantCulture), "Constraint", line, PropertyKind.ReadOnly));
        }

        return rows;
    }

    /// <summary>Applies an edited value to the selection as one transaction.</summary>
    public static EditResult Apply(CadDocument document, IReadOnlyList<EntityId> selection, string key, string value)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(key);
        var text = value?.Trim() ?? string.Empty;
        var state = document.State;

        if (key == "currentLayer")
        {
            return LayerEdits.FindByName(state, text) is { } current
                ? LayerEdits.SetCurrent(document, current.Id)
                : EditResult.Fail($"There is no layer named '{text}'.");
        }

        if (key == "snap")
        {
            var s = InputParser.ParseLength(text, state.ActiveUnits);
            if (!s.Success || !(s.Value > 0))
            {
                return EditResult.Fail(s.Error ?? "Snap spacing must be greater than zero.");
            }

            return Commit(document, "Snap spacing", tx => tx.Update(st => st with { SnapSpacing = s.Value }), "Snap spacing changed.");
        }

        if (key == "ltscale")
        {
            var n = InputParser.ParseNumber(text);
            if (!n.Success)
            {
                return EditResult.Fail(n.Error ?? "Enter a number such as 1 or 0.5.");
            }

            if (Linetypes.ValidateScale(n.Value) is { } scaleError)
            {
                return EditResult.Fail(scaleError);
            }

            return Commit(document, "Linetype scale", tx => tx.Update(st => st with { LinetypeScale = n.Value }), "Linetype scale changed.");
        }

        if (key == "annoscale")
        {
            return AnnotationScaling.TryParse(text, state.Units, out var annotation, out var annotationError)
                ? AnnotationScaling.SetScale(document, annotation)
                : EditResult.Fail(annotationError!);
        }

        if (key == "precision")
        {
            var (precision, precisionError) = ParsePrecision(state, text);
            return precision is null
                ? EditResult.Fail(precisionError ?? DisplayPrecision.DecimalPlacesRule)
                : Commit(document, "Display precision", tx => tx.Update(st => st with { Precision = precision }), "Display precision changed.");
        }

        var entities = selection.Select(id => state.Entities.GetValueOrDefault(id)).OfType<Entity>().ToList();
        if (entities.Count == 0)
        {
            return EditResult.Fail("Nothing is selected.");
        }

        if (entities.Any(e => !SelectionSet.IsSelectable(state, e)))
        {
            return EditResult.Fail("The selection includes objects on locked or hidden layers.");
        }

        switch (key)
        {
            case "layer":
                if (LayerEdits.FindByName(state, text) is not { } layer)
                {
                    return EditResult.Fail($"There is no layer named '{text}'.");
                }

                return ReplaceAll(document, entities, e => e with { LayerId = layer.Id }, "Change layer", $"Moved to layer '{layer.Name}'.");

            case "color":
                if (!TryParseColor(text, out var color))
                {
                    return EditResult.Fail("Colour must be ByLayer, ByBlock, Foreground, #RRGGBB or R,G,B (each 0-255).");
                }

                return ReplaceAll(document, entities, e => e with { Color = color }, "Change colour", $"Colour set to {FormatColor(color)}.");

            case "transparency":
                if (!LayerEdits.TryParseTransparency(text, allowByLayer: true, out var transparency))
                {
                    return EditResult.Fail("Transparency must be ByLayer or a whole percentage from 0 (opaque) to 90.");
                }

                return ReplaceAll(document, entities, e => e with { Transparency = transparency }, "Change transparency",
                    $"Transparency set to {LayerEdits.FormatTransparency(transparency)}.");
        }

        if (entities.Count != 1)
        {
            return EditResult.Fail("This property can only be edited for a single object.");
        }

        var entity = entities[0];
        string? error;
        var edited = entity switch
        {
            TextEntity t => EditText(state, t, key, text, document.Tolerance, out error),
            DimensionEntity d => EditDimension(state, d, key, text, out error),
            LeaderEntity l => EditLeader(state, l, key, text, out error),
            HatchEntity h => EditHatch(state, h, key, text, document.Tolerance, out error),
            InsertEntity i => EditInsert(state, i, key, text, out error),
            AttributeDefinitionEntity ad => EditAttributeDefinition(state, ad, key, text, document.Tolerance, out error),
            TableEntity tb => EditTable(state, tb, key, text, document.Tolerance, out error),
            ViewportEntity vp => EditViewport(state, vp, key, text, out error),
            _ => EditGeometry(entity, key, text, state.ActiveUnits, document.Tolerance, out error),
        };
        if (edited is null)
        {
            return EditResult.Fail(error ?? "This property cannot be edited.");
        }

        return ReplaceAll(document, entities, _ => edited, $"Edit {entity.TypeName.ToLowerInvariant()}", "Property changed.");
    }

    private static ViewportEntity? EditViewport(DrawingState state, ViewportEntity vp, string key, string text, out string? error)
    {
        error = null;
        if (vp.IsLocked && key is "vpScale" or "vpViewCenter")
        {
            error = "The viewport display is locked; unlock it to change its scale or view.";
            return null;
        }

        switch (key)
        {
            case "center":
                return Point(text, state.ActiveUnits, vp.Center, out var c, out error) ? vp with { Center = c } : null;
            case "vpWidth":
            case "vpHeight":
                {
                    var r = InputParser.ParseLength(text, state.ActiveUnits);
                    if (!r.Success || !(r.Value > 0))
                    {
                        error = r.Error ?? "The size must be greater than zero.";
                        return null;
                    }

                    return key == "vpWidth" ? vp with { Width = r.Value } : vp with { Height = r.Value };
                }

            case "vpScale":
                return DrawingScale.TryParse(text, state.Units, out var s, out error) ? vp with { Scale = s } : null;
            case "vpViewCenter":
                return Point(text, state.Units, vp.ViewCenter, out var v, out error) ? vp with { ViewCenter = v } : null;
            case "vpLocked":
                if (!TryParseBool(text, out var locked))
                {
                    error = "Enter Yes or No.";
                    return null;
                }

                return vp with { IsLocked = locked };
            default:
                error = "This property cannot be edited.";
                return null;
        }
    }

    public static string FormatColor(CadColor color) => color.Kind switch
    {
        CadColorKind.ByLayer => "ByLayer",
        CadColorKind.ByBlock => "ByBlock",
        CadColorKind.Foreground => "Foreground",
        _ => color.ToHex(),
    };

    public static bool TryParseColor(string text, out CadColor color)
    {
        var t = text.Trim().ToUpperInvariant();
        switch (t)
        {
            case "BYLAYER":
                color = CadColor.ByLayer;
                return true;
            case "BYBLOCK":
                color = CadColor.ByBlock;
                return true;
            case "FOREGROUND":
                color = CadColor.Foreground;
                return true;
            default:
                return CadColor.TryParseHex(t, out color) || TryParseRgbTriple(t, out color);
        }
    }

    /// <summary>"R,G,B" with whole numbers 0–255 (invariant digits, spaces allowed around each), e.g. "94,103,175".</summary>
    private static bool TryParseRgbTriple(string text, out CadColor color)
    {
        color = default;
        var parts = text.Split(',');
        if (parts.Length != 3)
        {
            return false;
        }

        var values = new byte[3];
        for (var i = 0; i < 3; i++)
        {
            if (!byte.TryParse(parts[i].Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out values[i]))
            {
                return false;
            }
        }

        color = CadColor.FromRgb(values[0], values[1], values[2]);
        return true;
    }

    /// <summary>A colour for display in lists: names for the special kinds, "R,G,B" for explicit colours.</summary>
    public static string DisplayColor(CadColor color) => color.Kind == CadColorKind.Rgb
        ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{color.R},{color.G},{color.B}")
        : FormatColor(color);

    private static Entity? EditGeometry(Entity entity, string key, string text, LengthUnit units, Tolerance tol, out string? error)
    {
        error = null;
        switch (entity, key)
        {
            case (LineEntity l, "start"):
                return Point(text, units, l.Start, out var s, out error) ? l with { Start = s } : null;
            case (LineEntity l, "end"):
                return Point(text, units, l.End, out var e, out error) ? l with { End = e } : null;
            case (LineEntity l, "length"):
                if (!Length(text, units, tol, out var len, out error))
                {
                    return null;
                }

                if (!(l.End - l.Start).TryNormalize(tol.Linear, out var dir))
                {
                    error = "The line has no direction.";
                    return null;
                }

                return l with { End = l.Start + (dir * len) };
            case (LineEntity l, "angle"):
                var a = InputParser.ParseAngleDegrees(text);
                if (!a.Success)
                {
                    error = a.Error;
                    return null;
                }

                var (sin, cos) = Transform2.ExactSinCos(a.Value);
                return l with { End = l.Start + (new Vector2(cos, sin) * l.Length) };
            case (CircleEntity c, "center"):
                return Point(text, units, c.Center, out var cc, out error) ? c with { Center = cc } : null;
            case (CircleEntity c, "radius"):
                return Length(text, units, tol, out var r, out error) ? c with { Radius = r } : null;
            case (CircleEntity c, "diameter"):
                return Length(text, units, tol, out var d, out error) ? c with { Radius = d / 2 } : null;
            case (ArcEntity arc, "center"):
                return Point(text, units, arc.Center, out var ac, out error) ? arc with { Center = ac } : null;
            case (ArcEntity arc, "radius"):
                return Length(text, units, tol, out var ar, out error) ? arc with { Radius = ar } : null;
            case (ArcEntity arc, "startAngle" or "endAngle"):
                var angle = InputParser.ParseAngleDegrees(text);
                if (!angle.Success)
                {
                    error = angle.Error;
                    return null;
                }

                var value = Angles.Normalize(angle.Value);
                // Changing one end keeps the other end's angle; the arc stays counterclockwise.
                var start = key == "startAngle" ? value : arc.StartAngle;
                var end = key == "endAngle" ? value : arc.EndAngle;
                var sweep = Angles.Normalize(end - start);
                if (sweep <= tol.Angular)
                {
                    error = "Start and end angles must differ.";
                    return null;
                }

                return arc with { StartAngle = start, Sweep = sweep };
            case (EllipseEntity el, "center"):
                return Point(text, units, el.Center, out var ec, out error) ? el with { Center = ec } : null;
            case (EllipseEntity el, "majorRadius" or "minorRadius"):
                {
                    if (!Length(text, units, tol, out var radius, out error))
                    {
                        return null;
                    }

                    // Setting either radius keeps the other; the longer one becomes the major axis.
                    var shape = el.Ellipse;
                    var edited = key == "majorRadius"
                        ? shape with { MajorAxis = el.MajorAxis * (radius / el.MajorRadius), Ratio = el.MinorRadius / radius }
                        : shape with { Ratio = radius / el.MajorRadius };
                    return EllipseEntity.Create(el.Id, el.LayerId, edited) with { Color = el.Color };
                }

            case (EllipseEntity el, "rotation"):
                {
                    var rot = InputParser.ParseAngleDegrees(text);
                    if (!rot.Success)
                    {
                        error = rot.Error;
                        return null;
                    }

                    var (rs, rc) = Transform2.ExactSinCos(rot.Value);
                    return el with { MajorAxis = new Vector2(rc, rs) * el.MajorRadius };
                }

            case (PointEntity p, "location"):
                return Point(text, units, p.Location, out var pp, out error) ? p with { Location = pp } : null;
            case (WipeoutEntity w, "wipeoutFrame"):
                if (!TryParseBool(text, out var frame))
                {
                    error = "Enter Yes or No.";
                    return null;
                }

                return w with { ShowFrame = frame };
            case (PolylineEntity pl, "closed"):
                if (!TryParseBool(text, out var closed))
                {
                    error = "Enter Yes or No.";
                    return null;
                }

                return pl with { IsClosed = closed };
            case (PolylineEntity pl, _) when key.StartsWith("vertex", StringComparison.Ordinal)
                && int.TryParse(key.AsSpan(6), NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                && index >= 0 && index < pl.Vertices.Length:
                if (!Point(text, units, pl.Vertices[index].Position, out var vp, out error))
                {
                    return null;
                }

                return pl with { Vertices = pl.Vertices.SetItem(index, pl.Vertices[index] with { Position = vp }) };
            default:
                error = "This property cannot be edited.";
                return null;
        }
    }

    private static DimensionEntity? EditDimension(DrawingState state, DimensionEntity d, string key, string text, out string? error)
    {
        error = null;
        switch (key)
        {
            case "dimText":
                {
                    var t = text.Trim();
                    if (t.Length > DimensionEntity.MaxOverrideLength || t.Any(char.IsControl))
                    {
                        error = "The text is too long or contains control characters.";
                        return null;
                    }

                    // Empty or "<>" alone shows the measured value.
                    return d with { Override = t.Length == 0 || t == DimensionEntity.ValuePlaceholder ? null : t };
                }

            case "dimStyle":
                if (DimStyleEdits.FindByName(state, text) is not { } style)
                {
                    error = $"There is no dimension style named '{text}'.";
                    return null;
                }

                return d with { Style = style };
            case "linePoint":
                return Point(text, state.ActiveUnits, d.LinePoint, out var p, out error) ? d with { LinePoint = p } : null;
            default:
                error = "This property cannot be edited.";
                return null;
        }
    }

    private static LeaderEntity? EditLeader(DrawingState state, LeaderEntity l, string key, string text, out string? error)
    {
        error = null;
        switch (key)
        {
            case "content":
                {
                    // Empty is allowed: a leader can point without a note.
                    var content = Annotate.LeaderCommand.ParseNote(text);
                    error = Annotate.LeaderCommand.CheckNote(content);
                    return error is null ? l with { Content = content } : null;
                }

            case "leaderStyle":
                if (LeaderStyleEdits.FindByName(state, text) is not { } style)
                {
                    error = $"There is no leader style named '{text}'.";
                    return null;
                }

                return l with { Style = style };
            case "textStyle":
                if (TextStyleEdits.FindByName(state, text) is not { } textStyle)
                {
                    error = $"There is no text style named '{text}'.";
                    return null;
                }

                return l with { TextStyle = textStyle };
            case "landing":
                return Point(text, state.ActiveUnits, l.Landing, out var p, out error) ? l with { Landing = p } : null;
            default:
                error = "This property cannot be edited.";
                return null;
        }
    }

    private static TableEntity? EditTable(DrawingState state, TableEntity t, string key, string text, Tolerance tol, out string? error)
    {
        error = null;
        var units = state.ActiveUnits;
        TableEntity? edited;
        switch (key)
        {
            case "tableColumns" or "tableRows":
                {
                    var n = InputParser.ParseNumber(text);
                    var max = key == "tableRows" ? TableEntity.MaxRows : TableEntity.MaxColumns;
                    if (!n.Success || n.Value < 1 || n.Value > max || Math.Abs(n.Value - Math.Round(n.Value)) > 1e-9)
                    {
                        error = $"Enter a whole number from 1 to {max}.";
                        return null;
                    }

                    var count = (int)Math.Round(n.Value);
                    edited = key == "tableRows" ? t.Resize(count, t.ColumnCount) : t.Resize(t.RowCount, count);
                    break;
                }

            case "columnWidths" or "rowHeights":
                {
                    var parts = text.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    var expected = key == "columnWidths" ? t.ColumnCount : t.RowCount;
                    if (parts.Length != 1 && parts.Length != expected)
                    {
                        error = $"Enter one length for all, or {expected} lengths separated by semicolons.";
                        return null;
                    }

                    var values = new double[parts.Length];
                    for (var k = 0; k < parts.Length; k++)
                    {
                        if (!Length(parts[k], units, tol, out values[k], out error))
                        {
                            return null;
                        }
                    }

                    var list = Enumerable.Range(0, expected).Select(k => values[parts.Length == 1 ? 0 : k]).ToImmutableArray();
                    edited = key == "columnWidths" ? t with { ColumnWidths = list } : t with { RowHeights = list };
                    break;
                }

            case "height":
                if (!Length(text, units, tol, out var h, out error))
                {
                    return null;
                }

                edited = t with { TextHeight = h };
                break;
            case "cellAlign":
                if (!Enum.TryParse<TextHAlign>(text.Trim(), ignoreCase: true, out var align) || !Enum.IsDefined(align))
                {
                    error = "Enter Left, Center or Right.";
                    return null;
                }

                edited = t with { CellAlign = align };
                break;
            default:
                {
                    // Style, corner and rotation are edited as a text at the corner would be.
                    if (EditText(state, new TextEntity(t.Id, t.LayerId, t.Position, "X", t.TextHeight, t.Rotation, t.Style), key, text, tol, out error) is not { } p)
                    {
                        return null;
                    }

                    edited = t with { Style = p.Style, Position = p.Position, Rotation = p.Rotation };
                    break;
                }
        }

        error = edited.Validate(tol);
        return error is null ? edited : null;
    }

    private static AttributeDefinitionEntity? EditAttributeDefinition(DrawingState state, AttributeDefinitionEntity a, string key, string text, Tolerance tol, out string? error)
    {
        error = null;
        switch (key)
        {
            case "attTag":
                {
                    var tag = AttributeDefinitionEntity.NormalizeTag(text);
                    error = AttributeDefinitionEntity.ValidateTag(tag);
                    return error is null ? a with { Tag = tag } : null;
                }

            case "attPrompt":
                error = AttributeDefinitionEntity.ValidateValue(text);
                return error is null ? a with { PromptText = text.Trim() } : null;
            case "attDefault":
                error = AttributeDefinitionEntity.ValidateValue(text);
                return error is null ? a with { DefaultValue = text.Trim() } : null;
            case "attInvisible":
                if (!TryParseBool(text, out var invisible))
                {
                    error = "Enter Yes or No.";
                    return null;
                }

                return a with { Invisible = invisible };
            default:
                // The text fields are edited as the text the definition draws.
                if (EditText(state, a.AsText(a.Tag), key, text, tol, out error) is not { } t)
                {
                    return null;
                }

                return a with { Style = t.Style, Position = t.Position, Height = t.Height, Rotation = t.Rotation, HAlign = t.HAlign, VAlign = t.VAlign };
        }
    }

    private static InsertEntity? EditInsert(DrawingState state, InsertEntity i, string key, string text, out string? error)
    {
        error = null;
        if (key.StartsWith(AttributeKeyPrefix, StringComparison.Ordinal))
        {
            var tag = key[AttributeKeyPrefix.Length..];
            error = AttributeDefinitionEntity.ValidateValue(text);
            return error is null ? i with { Attributes = i.Attributes.With(tag, text.Trim()) } : null;
        }

        switch (key)
        {
            case "blockName":
                if (BlockEdits.FindByName(state, text) is not { } block)
                {
                    error = $"There is no block named '{text}'.";
                    return null;
                }

                return i with { Block = block };
            case "position":
                return Point(text, state.ActiveUnits, i.Position, out var p, out error) ? i with { Position = p } : null;
            case "blockScale":
                {
                    var s = InputParser.ParseNumber(text);
                    if (!s.Success || !(s.Value > 0))
                    {
                        error = s.Error ?? "The scale must be greater than zero.";
                        return null;
                    }

                    return i with { Scale = s.Value };
                }

            case "rotation":
                {
                    var a = InputParser.ParseAngleDegrees(text);
                    if (!a.Success)
                    {
                        error = a.Error;
                        return null;
                    }

                    return i with { Rotation = Angles.Normalize(a.Value) };
                }

            default:
                error = "This property cannot be edited.";
                return null;
        }
    }

    private static HatchEntity? EditHatch(DrawingState state, HatchEntity h, string key, string text, Tolerance tol, out string? error)
    {
        error = null;
        var p = h.Pattern;
        HatchPattern? next = null;
        switch (key)
        {
            case "hatchPattern":
                next = text.ToUpperInvariant() switch
                {
                    "S" or "SOLID" => p with { Kind = HatchPatternKind.Solid },
                    "L" or "LINES" => p with { Kind = HatchPatternKind.Lines },
                    "C" or "CROSS" => p with { Kind = HatchPatternKind.Cross },
                    "GR" or "GRADIENT" => p with { Kind = HatchPatternKind.Gradient },
                    _ => null,
                };
                if (next is null)
                {
                    error = "The pattern must be Solid, Lines, Cross or Gradient.";
                    return null;
                }

                if (next.HasLines && !(next.Spacing > 0))
                {
                    next = next with { Spacing = Annotate.HatchCommand.DefaultSpacing(state.ActiveUnits), Scale = 1 };
                }

                break;
            case "hatchAngle":
                {
                    var a = InputParser.ParseAngleDegrees(text);
                    if (!a.Success)
                    {
                        error = a.Error;
                        return null;
                    }

                    next = p with { Angle = Angles.Normalize(a.Value) };
                    break;
                }

            case "hatchSpacing":
                if (!Length(text, state.ActiveUnits, tol, out var spacing, out error))
                {
                    return null;
                }

                next = p with { Spacing = spacing };
                break;
            case "hatchScale":
                {
                    var s = InputParser.ParseNumber(text);
                    if (!s.Success || !(s.Value > 0))
                    {
                        error = s.Error ?? "The scale must be greater than zero.";
                        return null;
                    }

                    next = p with { Scale = s.Value };
                    break;
                }

            case "gradientShape":
                {
                    GradientShape? shape = text.Trim().ToUpperInvariant() switch
                    {
                        "L" or "LINEAR" => GradientShape.Linear,
                        "C" or "CYLINDER" => GradientShape.Cylinder,
                        "R" or "RADIAL" => GradientShape.Radial,
                        _ => null,
                    };
                    if (shape is not { } sh)
                    {
                        error = "The gradient shape must be Linear, Cylinder or Radial.";
                        return null;
                    }

                    next = p with { Gradient = sh };
                    break;
                }

            case "gradientColor":
                if (!TryParseColor(text, out var end) || end.Kind != CadColorKind.Rgb)
                {
                    error = "Enter a colour as #RRGGBB or R,G,B.";
                    return null;
                }

                next = p with { GradientColor = end };
                break;
            case "hatchOrigin":
                if (!Point(text, state.ActiveUnits, p.Origin, out var origin, out error))
                {
                    return null;
                }

                next = p with { Origin = origin };
                break;
            default:
                error = "This property cannot be edited.";
                return null;
        }

        var edited = h with { Pattern = next };
        error = edited.Validate(tol);
        return error is null ? edited : null;
    }

    private static TextEntity? EditText(DrawingState state, TextEntity t, string key, string text, Tolerance tol, out string? error)
    {
        error = null;
        var units = state.ActiveUnits;
        switch (key)
        {
            case "content":
                {
                    var content = Annotate.TextPlacement.ParseContent(text);
                    if (!t.IsMultiline)
                    {
                        content = content.Replace('\n', ' ');
                    }

                    error = Annotate.TextPlacement.CheckContent(content);
                    return error is null ? t with { Content = content } : null;
                }

            case "textStyle":
                if (TextStyleEdits.FindByName(state, text) is not { } style)
                {
                    error = $"There is no text style named '{text}'.";
                    return null;
                }

                return t with { Style = style };
            case "position":
                return Point(text, units, t.Position, out var p, out error) ? t with { Position = p } : null;
            case "height":
                return Length(text, units, tol, out var h, out error) ? t with { Height = h } : null;
            case "rotation":
                {
                    var r = InputParser.ParseAngleDegrees(text);
                    error = r.Error;
                    return r.Success ? t with { Rotation = r.Value } : null;
                }

            case "justify":
                if (Annotate.TextPlacement.ParseJustify(text.Trim()) is not { } j)
                {
                    error = "Justify must be one of L, C, R, M, TL, TC, TR, ML, MC, MR, BL, BC, BR.";
                    return null;
                }

                return t with { HAlign = j.H, VAlign = j.V };
            case "wrapWidth":
                {
                    if (string.Equals(text.Trim(), "none", StringComparison.OrdinalIgnoreCase) || text.Trim() == "0")
                    {
                        return t with { WrapWidth = 0 };
                    }

                    return Length(text, units, tol, out var w, out error) ? t with { WrapWidth = w } : null;
                }

            default:
                error = "This property cannot be edited.";
                return null;
        }
    }

    private static bool Point(string text, LengthUnit units, Point2 current, out Point2 value, out string? error)
    {
        // Relative input (@dx,dy) is measured from the current value.
        var r = InputParser.ParsePoint(text, units, current);
        value = r.Success ? r.Value : default;
        error = r.Error;
        return r.Success;
    }

    private static bool Length(string text, LengthUnit units, Tolerance tol, out double value, out string? error)
    {
        var r = InputParser.ParseLength(text, units);
        value = r.Success ? r.Value : 0;
        error = r.Error;
        if (r.Success && !(r.Value > tol.Linear))
        {
            error = "The value must be greater than zero.";
            return false;
        }

        return r.Success;
    }

    private static bool TryParseBool(string text, out bool value)
    {
        switch (text.Trim().ToUpperInvariant())
        {
            case "YES" or "Y" or "TRUE":
                value = true;
                return true;
            case "NO" or "N" or "FALSE":
                value = false;
                return true;
            default:
                value = false;
                return false;
        }
    }

    private static EditResult ReplaceAll(CadDocument document, IReadOnlyList<Entity> entities, Func<Entity, Entity> change, string description, string message) =>
        Commit(document, description, tx =>
        {
            foreach (var e in entities)
            {
                tx.Replace(change(e));
            }
        }, message);

    private static EditResult Commit(CadDocument document, string description, Action<Transaction> edit, string message)
    {
        try
        {
            using var tx = document.BeginTransaction(description);
            edit(tx);
            tx.Commit();
            return EditResult.Ok(message);
        }
        catch (TransactionException ex)
        {
            return EditResult.Fail(ex.Message);
        }
        catch (NotSupportedException ex)
        {
            return EditResult.Fail(ex.Message);
        }
    }

    private static readonly HashSet<string> PointKeys = new(StringComparer.Ordinal)
    {
        "start", "end", "center", "location", "position", "landing", "linePoint", "hatchOrigin", "vpViewCenter",
    };

    /// <summary>True when the row's value is a point, which also accepts @dx,dy relative to its current value.</summary>
    public static bool IsPoint(string key) =>
        PointKeys.Contains(key) || (key.StartsWith("vertex", StringComparison.Ordinal) && key.Length > 6 && char.IsAsciiDigit(key[6]));

    private static PropertyRow Ro(string label, string value) => new(label, label, value, PropertyKind.ReadOnly);

    /// <summary>
    /// Inspector entry for display precision: decimal places ("2") for metric and unitless drawings, the smallest inch
    /// fraction ("16" or "1/16") for feet and inches, or "default".
    /// </summary>
    private static (DisplayPrecision? Precision, string? Error) ParsePrecision(DrawingState state, string text)
    {
        var t = text.Trim();
        var fractional = LengthFormatter.For(state.Units).Style == LengthDisplayStyle.Architectural;
        if (t.Equals("default", StringComparison.OrdinalIgnoreCase) || t.Equals("d", StringComparison.OrdinalIgnoreCase))
        {
            return (fractional ? state.Precision with { FractionDenominator = null } : state.Precision with { DecimalPlaces = null }, null);
        }

        // Accept the shown text too ("2 decimal places", "1/16 inch") by reading the leading number or fraction.
        var token = t.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        if (fractional && token.StartsWith("1/", StringComparison.Ordinal))
        {
            token = token[2..];
        }

        if (!int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var n))
        {
            return (null, fractional ? DisplayPrecision.FractionRule : DisplayPrecision.DecimalPlacesRule);
        }

        if (fractional)
        {
            return DisplayPrecision.IsValidFractionDenominator(n)
                ? (state.Precision with { FractionDenominator = n }, null)
                : (null, DisplayPrecision.FractionRule);
        }

        return DisplayPrecision.IsValidDecimalPlaces(n)
            ? (state.Precision with { DecimalPlaces = n }, null)
            : (null, DisplayPrecision.DecimalPlacesRule);
    }
}
