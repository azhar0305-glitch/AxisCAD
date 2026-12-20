using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>One grip: entity, grip index on that entity, and its model position.</summary>
public readonly record struct GripRef(EntityId EntityId, int Index, Point2 Position);

/// <summary>
/// Grip points and grip edits (C-04). Line: start, midpoint (moves the line), end. Circle: centre (moves),
/// four quadrants (radius). Point: location. Polyline: each vertex (moves that vertex, bulges kept), then one grip
/// per segment midpoint: dragging a straight segment's midpoint adds a vertex there, an arc segment's bends the arc.
/// A single polyline vertex grip also offers Remove vertex.
/// Ellipse: centre (moves), axis ends (axis length/direction), and for elliptical arcs start and end.
/// </summary>
public static class Grips
{
    /// <summary>Above this many selected objects no grips are shown (keeps large selections fast).</summary>
    public const int MaxGripObjects = 100;

    public static IReadOnlyList<Point2> For(Entity entity) => entity switch
    {
        LineEntity l => [l.Start, l.MidPoint, l.End],
        CircleEntity c =>
        [
            c.Center,
            new Point2(c.Center.X + c.Radius, c.Center.Y),
            new Point2(c.Center.X, c.Center.Y + c.Radius),
            new Point2(c.Center.X - c.Radius, c.Center.Y),
            new Point2(c.Center.X, c.Center.Y - c.Radius),
        ],
        PointEntity p => [p.Location],
        ArcEntity a => [a.StartPoint, a.MidPoint, a.EndPoint, a.Center],
        PolylineEntity pl => [.. pl.Vertices.Select(v => v.Position), .. pl.Curves().Select(c => c.MidPoint)],
        EllipseEntity el => EllipseGrips(el),
        TextEntity t => [t.Position],
        AttributeDefinitionEntity a => [a.Position],
        TableEntity tb => [tb.Position],
        ConstructionLineEntity cl => [cl.Base],
        InsertEntity i => [i.Position],
        DimensionEntity { Kind: DimensionKind.Radius or DimensionKind.Diameter or DimensionKind.ArcLength } d => [d.LinePoint],
        DimensionEntity { Kind: DimensionKind.Ordinate } d => [d.LinePoint, d.P1],
        DimensionEntity { Kind: DimensionKind.Angular } d => [d.LinePoint, d.P1, d.P2, d.P3],
        DimensionEntity d => [d.LinePoint, d.P1, d.P2],
        LeaderEntity l => [l.Landing, .. l.Lines.SelectMany(line => line.Points)],
        SplineEntity s => [.. SplineGrips.Grips(s)],
        WipeoutEntity w => [.. w.Vertices],
        RegionEntity { Loops.Length: > 0 } r => [r.Loops[0].Pieces[0].Start],
        ImageEntity im => [im.Origin, im.Origin + im.U + im.V],
        _ => [],
    };

    /// <summary>Ellipse: 0 centre, 1–4 axis ends (+major, +minor, −major, −minor); elliptical arc also 5 start, 6 end.</summary>
    private static List<Point2> EllipseGrips(EllipseEntity el)
    {
        var e = el.Ellipse;
        var m = e.MinorAxis;
        var list = new List<Point2> { el.Center, el.Center + el.MajorAxis, el.Center + m, el.Center - el.MajorAxis, el.Center - m };
        if (!el.IsFull)
        {
            list.Add(el.StartPoint);
            list.Add(el.EndPoint);
        }

        return list;
    }

    private static EllipseEntity? EditEllipse(EllipseEntity el, int index, Point2 to)
    {
        var tol = Tolerance.Default.Linear;
        var e = el.Ellipse;
        Ellipse2 result;
        switch (index)
        {
            case 0:
                return el with { Center = to };
            case 1 or 3:
                {
                    // Major-axis end: new major direction and length; the minor radius is kept.
                    var major = index == 1 ? to - el.Center : el.Center - to;
                    if (!(major.Length > tol))
                    {
                        return null;
                    }

                    result = e with { MajorAxis = major, Ratio = el.MinorRadius / major.Length };
                    break;
                }

            case 2 or 4:
                {
                    var b = el.Center.DistanceTo(to);
                    if (!(b > tol))
                    {
                        return null;
                    }

                    result = e with { Ratio = b / el.MajorRadius };
                    break;
                }

            case 5 or 6 when !el.IsFull:
                {
                    var t = e.ParamOf(to);
                    var start = index == 5 ? t : el.StartParam;
                    var end = index == 6 ? t : el.StartParam + el.Sweep;
                    var sweep = Angles.Normalize(end - start);
                    if (sweep <= 1e-9)
                    {
                        return null;
                    }

                    result = e with { StartParam = start, Sweep = sweep };
                    break;
                }

            default:
                throw new ArgumentOutOfRangeException(nameof(index), "The entity has no such grip.");
        }

        return EllipseEntity.Create(el.Id, el.LayerId, result) with { Color = el.Color };
    }

    /// <summary>All grips of the editable selected entities, or none when the selection is too large.</summary>
    public static IReadOnlyList<GripRef> ForSelection(DrawingState state, IReadOnlyList<EntityId> selection)
    {
        if (selection.Count > MaxGripObjects)
        {
            return [];
        }

        var result = new List<GripRef>();
        foreach (var id in selection)
        {
            if (state.Entities.TryGetValue(id, out var e) && SelectionSet.IsSelectable(state, e))
            {
                var points = For(e);
                for (var i = 0; i < points.Count; i++)
                {
                    result.Add(new GripRef(id, i, points[i]));
                }
            }
        }

        return result;
    }

    /// <summary>The grip nearest <paramref name="p"/> within <paramref name="reach"/>, plus every grip at the same location.</summary>
    public static IReadOnlyList<GripRef> HitTest(IReadOnlyList<GripRef> grips, Point2 p, double reach, double tolerance)
    {
        GripRef? best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var g in grips)
        {
            var d = Math.Max(Math.Abs(g.Position.X - p.X), Math.Abs(g.Position.Y - p.Y)); // square grip box
            if (d <= reach && d < bestDistance)
            {
                best = g;
                bestDistance = d;
            }
        }

        return best is { } hit
            ? grips.Where(g => g.Position.DistanceTo(hit.Position) <= tolerance).ToList()
            : [];
    }

    /// <summary>
    /// The entity with grip <paramref name="index"/> moved to <paramref name="to"/>, or null when the result
    /// cannot exist (e.g. an arc through three collinear points).
    /// </summary>
    public static Entity? Apply(Entity entity, int index, Point2 to)
    {
        switch (entity)
        {
            case ArcEntity a when index is >= 0 and <= 2:
                {
                    // End and mid grips reshape the arc through three points; the other two stay put.
                    var s = index == 0 ? to : a.StartPoint;
                    var m = index == 1 ? to : a.MidPoint;
                    var e = index == 2 ? to : a.EndPoint;
                    return Arc2.TryFromThreePoints(s, m, e, Tolerance.Default.Linear, out var arc)
                        ? ArcEntity.Create(a.Id, a.LayerId, arc) with { Color = a.Color }
                        : null;
                }

            case ArcEntity a when index == 3:
                return a with { Center = to };
            case LineEntity l when index == 0:
                return l with { Start = to };
            case LineEntity l when index == 1:
                return l.Transform(Transform2.Translation(to - l.MidPoint));
            case LineEntity l when index == 2:
                return l with { End = to };
            case CircleEntity c when index == 0:
                return c with { Center = to };
            case CircleEntity c when index is >= 1 and <= 4:
                return c with { Radius = c.Center.DistanceTo(to) };
            case ConstructionLineEntity cl when index == 0:
                return cl with { Base = to };
            case TextEntity t when index == 0:
                return t with { Position = to };
            case AttributeDefinitionEntity a when index == 0:
                return a with { Position = to };
            case TableEntity tb when index == 0:
                return tb with { Position = to };
            case InsertEntity i when index == 0:
                return i with { Position = to };
            case SplineEntity s when index >= 0:
                return SplineGrips.Move(s, index, to);
            case WipeoutEntity w when index >= 0 && index < w.Vertices.Length:
                return w with { Vertices = w.Vertices.SetItem(index, to) };
            case RegionEntity { Loops.Length: > 0 } r when index == 0:
                return r.Transform(Transform2.Translation(to - r.Loops[0].Pieces[0].Start));
            case ImageEntity im when index == 0:
                return im with { Origin = to };
            case ImageEntity im when index == 1:
                return ScaleImage(im, to);
            case DimensionEntity d when index == 0:
                return d with { LinePoint = to };
            case DimensionEntity { Kind: DimensionKind.Angular } d when index is >= 1 and <= 3:
                // A moved definition point no longer follows the lines: the dimension becomes non-associative.
                return (index == 1 ? d with { P1 = to } : index == 2 ? d with { P2 = to } : d with { P3 = to }) with { Ref1 = null, Ref2 = null, IsDetached = false };
            case DimensionEntity d when index == 1:
                return d with { P1 = to, Ref1 = null };
            case DimensionEntity d when index == 2:
                return d with { P2 = to, Ref2 = null };
            case PointEntity p when index == 0:
                return p with { Location = to };
            case LeaderEntity l when index == 0:
                // The landing carries the note; the arrow tips stay where they point.
                return l with { Landing = to };
            case LeaderEntity l when index > 0:
                {
                    var k = index - 1;
                    for (var i = 0; i < l.Lines.Length; i++)
                    {
                        var points = l.Lines[i].Points;
                        if (k < points.Length)
                        {
                            return l with { Lines = l.Lines.SetItem(i, new LeaderLine(points.SetItem(k, to))) };
                        }

                        k -= points.Length;
                    }

                    return null;
                }

            case EllipseEntity el:
                return EditEllipse(el, index, to);
            case PolylineEntity pl when index >= 0 && index < pl.Vertices.Length:
                return pl with { Vertices = pl.Vertices.SetItem(index, pl.Vertices[index] with { Position = to }) };
            case PolylineEntity pl when index >= pl.Vertices.Length && index < pl.Vertices.Length + pl.SegmentCount:
                {
                    var segment = index - pl.Vertices.Length;
                    return pl.Vertices[segment].Bulge == 0
                        ? PolylineEdits.InsertVertexAt(pl, segment, to, Tolerance.Default)
                        : PolylineEdits.BendSegment(pl, segment, to, Tolerance.Default);
                }
            default:
                throw new ArgumentOutOfRangeException(nameof(index), "The entity has no such grip.");
        }
    }

    /// <summary>The far corner grip resizes a picture about its lower-left corner, keeping its proportions and angle.</summary>
    private static ImageEntity ScaleImage(ImageEntity image, Point2 to)
    {
        var diagonal = image.U + image.V;
        var factor = (to - image.Origin).Dot(diagonal) / diagonal.LengthSquared;
        return factor > 1e-6 ? image with { U = image.U * factor, V = image.V * factor } : image;
    }
}

/// <summary>
/// Grip edit started by clicking a grip: the next point (picked or typed, @ relative to the grip) moves every
/// grip at that location. One transaction; the selection is kept; Esc changes nothing.
/// </summary>
public sealed class GripEditCommand : CadCommand
{
    private readonly IReadOnlyList<GripRef> _grips;

    public GripEditCommand(IReadOnlyList<GripRef> grips)
    {
        ArgumentNullException.ThrowIfNull(grips);
        if (grips.Count == 0)
        {
            throw new ArgumentException("At least one grip is required.", nameof(grips));
        }

        _grips = grips;
    }

    public override string Name => "GRIP";

    public Point2 HotPoint => _grips[0].Position;

    private static readonly PromptOption RemoveVertex = new("RV", "Remove vertex");

    public override Prompt Prompt => new(
        IsMidpointGrip ? "Specify new vertex point" : "Specify stretch point",
        PromptInput.Point,
        RemovableVertex is null ? [] : [RemoveVertex],
        HotPoint);

    /// <summary>The polyline and vertex index when the hot grip is exactly one polyline vertex.</summary>
    private (PolylineEntity Polyline, int Index)? RemovableVertex =>
        _grips.Count == 1 && Context.State.Entities.GetValueOrDefault(_grips[0].EntityId) is PolylineEntity pl && _grips[0].Index < pl.Vertices.Length
            ? (pl, _grips[0].Index)
            : null;

    private bool IsMidpointGrip =>
        _grips.Count == 1 && Context.State.Entities.GetValueOrDefault(_grips[0].EntityId) is PolylineEntity pl
        && _grips[0].Index >= pl.Vertices.Length && pl.Vertices[_grips[0].Index - pl.Vertices.Length].Bulge == 0;

    public override void OnOption(string keyword)
    {
        if (keyword != RemoveVertex.Keyword || RemovableVertex is not { } target)
        {
            base.OnOption(keyword);
            return;
        }

        if (PolylineEdits.RemoveVertex(target.Polyline, target.Index, Context.Tolerance) is not { } edited)
        {
            Context.Error("That vertex cannot be removed: the polyline would have too few vertices or a zero-length segment.");
            return;
        }

        if (Context.TryCommit("Remove vertex", tx => tx.Replace(edited)))
        {
            Context.Info("Vertex removed.");
            Finish();
        }
    }

    public override void OnPoint(Point2 point)
    {
        var edited = Edit(point);
        if (edited is null)
        {
            Context.Error("That point does not give a valid shape. Specify another point.");
            return;
        }

        if (edited.Count == 0)
        {
            Context.Error("The object no longer exists.");
            Finish();
            return;
        }

        if (Context.TryCommit(edited.Count == 1 ? "Grip edit" : $"Grip edit {edited.Count} objects", tx =>
            {
                foreach (var e in edited)
                {
                    tx.Replace(e);
                }
            }))
        {
            Finish();
        }
    }

    public override void OnEnter()
    {
        Context.Info("Nothing changed.");
        Finish();
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        foreach (var entity in Edit(cursor) ?? [])
        {
            if (entity.Validate(Context.Tolerance) is null)
            {
                preview.Entities.Add(entity);
            }
        }

        preview.Guides.Add((HotPoint, cursor));
    }

    /// <summary>Edited entities for a target point; null when any of them cannot take that shape.</summary>
    private List<Entity>? Edit(Point2 point)
    {
        var state = Context.State;
        var edited = new List<Entity>();
        foreach (var group in _grips.GroupBy(g => g.EntityId))
        {
            if (!state.Entities.TryGetValue(group.Key, out var entity))
            {
                continue;
            }

            Entity? current = entity;
            foreach (var g in group)
            {
                current = current is null ? null : Grips.Apply(current, g.Index, point);
            }

            if (current is null)
            {
                return null;
            }

            edited.Add(current);
        }

        return edited;
    }

    public override string? DescribeCursor(Point2 cursor) => MoveCommand.DescribeDisplacement(Context, HotPoint, cursor);
}
