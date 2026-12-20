using AxisCAD.Commands.Edit;
using AxisCAD.Commands.Input;
using AxisCAD.Commands.Properties;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Inquiry;

/// <summary>Shared measurement helpers for the inquiry and dimension commands.</summary>
public static class Measure
{
    /// <summary>
    /// The closed boundary of a circle, full ellipse or closed polyline. Other objects are not closed, so no
    /// area is reported for them (PRE-03).
    /// </summary>
    public static Loop2? LoopOf(Entity entity, Tolerance tolerance, out string? error)
    {
        ArgumentNullException.ThrowIfNull(entity);
        switch (entity)
        {
            case CircleEntity:
            case EllipseEntity { IsFull: true }:
            case PolylineEntity { IsClosed: true }:
                return Loop2.TryCreate([.. entity.Curves()], tolerance.Linear, out error);
            case PolylineEntity:
                error = "The polyline is open, so it has no area. Close it first.";
                return null;
            default:
                error = $"A {entity.TypeName.ToLowerInvariant()} does not enclose an area.";
                return null;
        }
    }

    /// <summary>The straight piece of a line or polyline nearest to <paramref name="point"/>, or null.</summary>
    public static (Point2 Start, Point2 End)? StraightPieceNear(Entity entity, Point2 point, Tolerance tolerance) =>
        StraightSegmentNear(entity, point, tolerance) is { } s ? (s.Start, s.End) : null;

    /// <summary>As <see cref="StraightPieceNear"/>, with the polyline segment index (0 for a line).</summary>
    public static (Point2 Start, Point2 End, int Index)? StraightSegmentNear(Entity entity, Point2 point, Tolerance tolerance)
    {
        ArgumentNullException.ThrowIfNull(entity);
        switch (entity)
        {
            case LineEntity l:
                return (l.Start, l.End, 0);
            case PolylineEntity pl:
                PolylineSegment? best = null;
                var bestIndex = -1;
                var bestD = double.PositiveInfinity;
                var i = 0;
                foreach (var s in pl.Segments(tolerance))
                {
                    var d = s.Arc is { } arc ? arc.DistanceTo(point) : Intersections.ClosestPointOnSegment(point, s.Start, s.End).DistanceTo(point);
                    if (d < bestD)
                    {
                        bestD = d;
                        best = s;
                        bestIndex = i;
                    }

                    i++;
                }

                return best is { Arc: null } seg && seg.Start.DistanceTo(seg.End) > tolerance.Linear ? (seg.Start, seg.End, bestIndex) : null;
            default:
                return null;
        }
    }

    /// <summary>
    /// Angle between two lines on the side of the picked points: the rays run from the intersection toward
    /// each pick (or toward the farther end when a pick is at the intersection). Null when parallel.
    /// </summary>
    public static (Point2 Vertex, Vector2 Ray1, Vector2 Ray2)? AngleBetween(
        (Point2 Start, Point2 End) a, Point2 pickA, (Point2 Start, Point2 End) b, Point2 pickB, Tolerance tolerance)
    {
        var ra = a.End - a.Start;
        var rb = b.End - b.Start;
        if (CurveIntersections.LineLine(a.Start, ra, b.Start, rb, tolerance.Linear, out var t) != LineRelation.Intersecting)
        {
            return null;
        }

        var vertex = a.Start + (ra * t);
        return (vertex, Ray(a, pickA, vertex, tolerance), Ray(b, pickB, vertex, tolerance));
    }

    private static Vector2 Ray((Point2 Start, Point2 End) line, Point2 pick, Point2 vertex, Tolerance tolerance)
    {
        var dir = line.End - line.Start;
        var along = (pick - vertex).Dot(dir);
        if (Math.Abs(along) > tolerance.Linear * dir.Length)
        {
            return along > 0 ? dir : -dir;
        }

        return line.End.DistanceTo(vertex) >= line.Start.DistanceTo(vertex) ? line.End - vertex : line.Start - vertex;
    }

    /// <summary>Unsigned angle between two vectors in [0, π].</summary>
    public static double Included(Vector2 u, Vector2 v) => Math.Abs(Math.Atan2(u.Cross(v), u.Dot(v)));
}

/// <summary>ID: reports the coordinates of one point.</summary>
public sealed class IdCommand : CadCommand
{
    public override string Name => "ID";

    public override Prompt Prompt => new("Specify point", PromptInput.Point, []);

    public override void OnPoint(Point2 point)
    {
        var f = Context.Formatter;
        Context.Info($"X = {f.Format(point.X)}   Y = {f.Format(point.Y)}");
        Finish();
    }
}

/// <summary>DIST: distance, angle and deltas between two points.</summary>
public sealed class DistCommand : CadCommand
{
    private Point2? _first;

    public override string Name => "DIST";

    public override Prompt Prompt => _first is { } f
        ? new Prompt("Specify second point", PromptInput.Point, [], f)
        : new Prompt("Specify first point", PromptInput.Point, []);

    public override void OnPoint(Point2 point)
    {
        if (_first is not { } a)
        {
            _first = point;
            return;
        }

        var f = Context.Formatter;
        var d = point - a;
        var angle = d.LengthSquared > 0 ? LengthFormatter.FormatAngle(d.Angle) : "undefined";
        Context.Info($"Distance = {f.Format(d.Length)}   Angle = {angle}   Delta X = {f.Format(d.X)}   Delta Y = {f.Format(d.Y)}");
        Finish();
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_first is { } a)
        {
            preview.Guides.Add((a, cursor));
        }
    }

    public override string? DescribeCursor(Point2 cursor) =>
        _first is { } a ? "Distance " + Context.Formatter.Format(a.DistanceTo(cursor)) : null;
}

/// <summary>
/// AREA: area and perimeter of a polygon through picked points (Enter to finish), or of a closed object
/// (option Object). Open or self-crossing boundaries are refused rather than given an ambiguous area.
/// </summary>
public sealed class AreaCommand : CadCommand
{
    private static readonly PromptOption ObjectOption = new("O", "Object");
    private readonly List<Point2> _points = [];
    private bool _objectMode;

    public override string Name => "AREA";

    public override Prompt Prompt =>
        _objectMode ? new Prompt("Select a closed object", PromptInput.Point | PromptInput.Pick, [])
        : _points.Count == 0 ? new Prompt("Specify first corner point", PromptInput.Point | PromptInput.Enter, [ObjectOption])
        : new Prompt("Specify next corner point, Enter to finish", PromptInput.Point | PromptInput.Enter, [], _points[^1]);

    public override void OnOption(string keyword)
    {
        if (_points.Count == 0 && !_objectMode && keyword == ObjectOption.Keyword)
        {
            _objectMode = true;
            return;
        }

        base.OnOption(keyword);
    }

    public override void OnPoint(Point2 point)
    {
        if (!_objectMode)
        {
            _points.Add(point);
            return;
        }

        if (Context.PickEntity(point) is not { } entity)
        {
            Context.Error("No object there.");
            return;
        }

        if (Measure.LoopOf(entity, Context.Tolerance, out var error) is not { } loop)
        {
            Context.Error(error!);
            return;
        }

        Report(loop, entity.TypeName);
    }

    public override void OnEnter()
    {
        if (_objectMode || _points.Count == 0)
        {
            Context.Info("Nothing measured.");
            Finish();
            return;
        }

        var loop = Loop2.TryFromPoints(_points, Context.Tolerance.Linear, out var error);
        if (loop is null)
        {
            Context.Error(error + " Nothing measured.");
            Finish();
            return;
        }

        Report(loop, "Polygon");
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_objectMode || _points.Count == 0)
        {
            return;
        }

        for (var i = 1; i < _points.Count; i++)
        {
            preview.Guides.Add((_points[i - 1], _points[i]));
        }

        preview.Guides.Add((_points[^1], cursor));
        if (_points.Count > 1)
        {
            preview.Guides.Add((cursor, _points[0]));
        }
    }

    private void Report(Loop2 loop, string what)
    {
        if (loop.FindSelfIntersection(Context.Tolerance.Linear) is { } x)
        {
            Context.Error($"The boundary crosses or touches itself near {Context.Formatter.FormatPoint(x)}, so its area is ambiguous.");
            if (!_objectMode)
            {
                Finish();
            }

            return;
        }

        var f = Context.Formatter;
        Context.Info($"{what}: Area = {f.FormatArea(loop.Area)}   Perimeter = {f.Format(loop.Perimeter)}");
        Finish();
    }
}

/// <summary>
/// ANGLE: the angle between two lines (or straight polyline segments), measured on the side of the picks, or
/// (option Vertex) the angle at a vertex between two points.
/// </summary>
public sealed class AngleCommand : CadCommand
{
    private static readonly PromptOption VertexOption = new("V", "Vertex");
    private (Point2 Start, Point2 End)? _line1;
    private Point2 _pick1;
    private bool _vertexMode;
    private Point2? _vertex;
    private Point2? _firstEnd;

    public override string Name => "ANGLE";

    public override Prompt Prompt
    {
        get
        {
            if (_vertexMode)
            {
                return _vertex is null ? new Prompt("Specify angle vertex", PromptInput.Point, [])
                    : _firstEnd is null ? new Prompt("Specify first end point", PromptInput.Point, [], _vertex)
                    : new Prompt("Specify second end point", PromptInput.Point, [], _vertex);
            }

            return _line1 is null
                ? new Prompt("Select first line", PromptInput.Point | PromptInput.Pick, [VertexOption])
                : new Prompt("Select second line", PromptInput.Point | PromptInput.Pick, []);
        }
    }

    public override void OnOption(string keyword)
    {
        if (_line1 is null && !_vertexMode && keyword == VertexOption.Keyword)
        {
            _vertexMode = true;
            return;
        }

        base.OnOption(keyword);
    }

    public override void OnPoint(Point2 point)
    {
        if (_vertexMode)
        {
            OnVertexPoint(point);
            return;
        }

        var entity = Context.PickEntity(point);
        var piece = entity is null ? null : Measure.StraightPieceNear(entity, point, Context.Tolerance);
        if (piece is not { } line)
        {
            Context.Error(entity is null ? "No object there." : "Select a line or a straight polyline segment.");
            return;
        }

        if (_line1 is not { } first)
        {
            _line1 = line;
            _pick1 = point;
            return;
        }

        if (Measure.AngleBetween(first, _pick1, line, point, Context.Tolerance) is not { } m)
        {
            Context.Info("The lines are parallel: Angle = 0.00°");
            Finish();
            return;
        }

        Context.Info($"Angle = {LengthFormatter.FormatAngle(Measure.Included(m.Ray1, m.Ray2))}   Vertex = {Context.Formatter.FormatPoint(m.Vertex)}");
        Finish();
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_vertex is { } v)
        {
            if (_firstEnd is { } a)
            {
                preview.Guides.Add((v, a));
            }

            preview.Guides.Add((v, cursor));
        }
    }

    private void OnVertexPoint(Point2 point)
    {
        if (_vertex is not { } v)
        {
            _vertex = point;
            return;
        }

        if (point.DistanceTo(v) <= Context.Tolerance.Linear)
        {
            Context.Error("The point must differ from the vertex.");
            return;
        }

        if (_firstEnd is not { } a)
        {
            _firstEnd = point;
            return;
        }

        var u = a - v;
        var w = point - v;
        var ccw = Angles.Normalize(w.Angle - u.Angle);
        Context.Info($"Angle = {LengthFormatter.FormatAngle(Measure.Included(u, w))}   Counterclockwise from first to second = {LengthFormatter.FormatAngle(ccw)}");
        Finish();
    }
}

/// <summary>LIST: reports the stored data of the selected objects in drawing units.</summary>
public sealed class ListCommand : SelectionEditCommand
{
    /// <summary>More objects than this are summarised, so the history stays readable.</summary>
    public const int MaxListed = 25;

    public override string Name => "LIST";

    protected override Prompt StepPrompt => new("Press Enter", PromptInput.Enter, []);

    protected override void OnSelected()
    {
        var state = Context.State;
        foreach (var e in Sources.Take(MaxListed))
        {
            var layer = state.FindLayer(e.LayerId)?.Name ?? "?";
            Context.Info($"{e.TypeName}   Layer: {layer}   Id: {e.Id}");
            foreach (var row in PropertyEditor.Describe(state, [e.Id]).Where(r => r.Key is not ("Type" or "layer")))
            {
                Context.Info($"    {row.Label}: {row.Value}");
            }
        }

        if (Sources.Count > MaxListed)
        {
            Context.Info($"{Sources.Count - MaxListed} more objects not listed.");
        }

        Finish();
    }
}
