using System.Collections.Immutable;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>Result of JOIN: the joined entity (keeps the first object's identifier) and the identifiers it absorbed.</summary>
public sealed record JoinResult(Entity Joined, IReadOnlyList<EntityId> Absorbed, int Skipped);

/// <summary>UI-independent geometry for STRETCH, JOIN, BREAK and EXPLODE.</summary>
public static class RestructureGeometry
{
    // ------------------------------------------------------------------ STRETCH

    /// <summary>
    /// STRETCH rule: an object wholly inside the window moves; otherwise its defining points inside the
    /// window move (line ends, polyline vertices). Circles, full ellipses, points and arcs that are not wholly
    /// inside move only if their centre/location is inside (circles, ellipses, points) or stay unchanged (circular
    /// and elliptical arcs). Returns null when unchanged.
    /// </summary>
    public static Entity? Stretch(Entity e, Bounds2 window, Vector2 displacement)
    {
        var move = Transform2.Translation(displacement);
        if (window.Contains(e.Bounds))
        {
            return e.Transform(move);
        }

        switch (e)
        {
            case LineEntity l:
                {
                    var s = window.Contains(l.Start) ? l.Start + displacement : l.Start;
                    var t = window.Contains(l.End) ? l.End + displacement : l.End;
                    return s == l.Start && t == l.End ? null : l with { Start = s, End = t };
                }

            case PolylineEntity pl:
                {
                    var changed = false;
                    var v = pl.Vertices.Select(x =>
                    {
                        if (!window.Contains(x.Position))
                        {
                            return x;
                        }

                        changed = true;
                        return x with { Position = x.Position + displacement };
                    }).ToImmutableArray();
                    return changed ? pl with { Vertices = v } : null;
                }

            case CircleEntity c when window.Contains(c.Center):
                return c.Transform(move);
            case EllipseEntity { IsFull: true } el when window.Contains(el.Center):
                return el.Transform(move);
            case PointEntity p when window.Contains(p.Location):
                return p.Transform(move);
            case TextEntity t when window.Contains(t.Position):
                return t.Transform(move);
            case AttributeDefinitionEntity a when window.Contains(a.Position):
                return a.Transform(move);
            case TableEntity tb when window.Contains(tb.Position):
                return tb.Transform(move);
            case InsertEntity i when window.Contains(i.Position):
                return i.Transform(move);
            case LeaderEntity l:
                {
                    Point2 M(Point2 p) => window.Contains(p) ? p + displacement : p;
                    var moved = l with
                    {
                        Lines = [.. l.Lines.Select(line => new LeaderLine([.. line.Points.Select(M)]))],
                        Landing = M(l.Landing),
                    };
                    return moved.Equals(l) ? null : moved;
                }

            case SplineEntity s:
                return SplineGrips.Stretch(s, window, displacement);
            case WipeoutEntity w:
                {
                    var moved = w with { Vertices = [.. w.Vertices.Select(p => window.Contains(p) ? p + displacement : p)] };
                    return moved.Equals(w) ? null : moved;
                }

            case DimensionEntity { Kind: DimensionKind.ArcLength } d:
                {
                    // The arc's points move together or not at all: a partly moved arc would no longer be an arc.
                    var all = window.Contains(d.P1) && window.Contains(d.P2) && window.Contains(d.P3);
                    var moved = all ? d.Transform(move) : window.Contains(d.LinePoint) ? d with { LinePoint = d.LinePoint + displacement } : d;
                    return moved == d ? null : moved;
                }

            case DimensionEntity d:
                {
                    Point2 M(Point2 p) => window.Contains(p) ? p + displacement : p;
                    var moved = d with { P1 = M(d.P1), P2 = M(d.P2), P3 = M(d.P3), LinePoint = M(d.LinePoint) };
                    return moved == d ? null : moved;
                }
            default:
                return null;
        }
    }

    // ------------------------------------------------------------------ JOIN

    /// <summary>
    /// Joins lines, arcs and open polylines that meet end to end (within tolerance) into one object:
    /// collinear touching or overlapping lines become one line; any other chain becomes a polyline, closed
    /// when its ends meet. Objects that do not connect to the chain are skipped and counted.
    /// </summary>
    public static JoinResult? Join(IReadOnlyList<Entity> entities, Tolerance tolerance, out string? error)
    {
        error = null;
        var tol = tolerance.Linear;
        var usable = entities.Where(e => e is LineEntity or ArcEntity || e is PolylineEntity { IsClosed: false }).ToList();
        if (usable.Count < 2)
        {
            error = "Select at least two lines, arcs or open polylines.";
            return null;
        }

        if (usable.All(e => e is LineEntity) && JoinCollinear(usable.Cast<LineEntity>().ToList(), tolerance) is { } line)
        {
            return new JoinResult(line, usable.Skip(1).Select(e => e.Id).ToList(), entities.Count - usable.Count);
        }

        // Build the chain as a list of oriented curve pieces.
        var chain = new LinkedList<Curve2>(Pieces(usable[0]));
        var members = new List<Entity> { usable[0] };
        var pending = usable.Skip(1).ToList();
        var progress = true;
        while (progress && pending.Count > 0)
        {
            progress = false;
            foreach (var e in pending.ToList())
            {
                var pieces = Pieces(e);
                var start = pieces[0].Start;
                var end = pieces[^1].End;
                var head = chain.First!.Value.Start;
                var tail = chain.Last!.Value.End;
                if (tail.DistanceTo(start) <= tol)
                {
                    pieces.ForEach(p => chain.AddLast(p));
                }
                else if (tail.DistanceTo(end) <= tol)
                {
                    Reverse(pieces).ForEach(p => chain.AddLast(p));
                }
                else if (head.DistanceTo(end) <= tol)
                {
                    pieces.AsEnumerable().Reverse().ToList().ForEach(p => chain.AddFirst(p));
                }
                else if (head.DistanceTo(start) <= tol)
                {
                    Reverse(pieces).AsEnumerable().Reverse().ToList().ForEach(p => chain.AddFirst(p));
                }
                else
                {
                    continue;
                }

                members.Add(e);
                pending.Remove(e);
                progress = true;
            }
        }

        if (members.Count < 2)
        {
            error = "The objects do not touch end to end.";
            return null;
        }

        var list = chain.ToList();
        var closed = list.Count > 1 && list[^1].End.DistanceTo(list[0].Start) <= tol;
        var vertices = ImmutableArray.CreateBuilder<PolylineVertex>();
        foreach (var piece in list)
        {
            vertices.Add(new PolylineVertex(piece.Start, piece.Kind == CurveKind.Segment ? 0 : Math.Tan(piece.Arc.Sweep / 4)));
        }

        if (!closed)
        {
            vertices.Add(new PolylineVertex(list[^1].End));
        }

        var first = members[0];
        var joined = new PolylineEntity(first.Id, first.LayerId, vertices.ToImmutable(), closed) { Color = first.Color };
        return new JoinResult(joined, members.Skip(1).Select(m => m.Id).ToList(), entities.Count - members.Count);
    }

    private static LineEntity? JoinCollinear(IReadOnlyList<LineEntity> lines, Tolerance tolerance)
    {
        var first = lines[0];
        if (!(first.End - first.Start).TryNormalize(tolerance.Linear, out var u))
        {
            return null;
        }

        foreach (var l in lines)
        {
            // Both ends on the first line's carrier.
            if (Math.Abs((l.Start - first.Start).Cross(u)) > tolerance.Linear || Math.Abs((l.End - first.Start).Cross(u)) > tolerance.Linear)
            {
                return null;
            }
        }

        // Intervals along the carrier must overlap or touch to form one line.
        var spans = lines.Select(l => (Min: Math.Min((l.Start - first.Start).Dot(u), (l.End - first.Start).Dot(u)), Max: Math.Max((l.Start - first.Start).Dot(u), (l.End - first.Start).Dot(u))))
            .OrderBy(s => s.Min).ToList();
        var reach = spans[0].Max;
        foreach (var s in spans.Skip(1))
        {
            if (s.Min > reach + tolerance.Linear)
            {
                return null; // gap
            }

            reach = Math.Max(reach, s.Max);
        }

        var points = lines.SelectMany(l => new[] { l.Start, l.End }).ToList();
        var lo = points.MinBy(p => (p - first.Start).Dot(u));
        var hi = points.MaxBy(p => (p - first.Start).Dot(u));
        return first with { Start = lo, End = hi };
    }

    private static List<Curve2> Pieces(Entity e) => e.Curves().ToList();

    private static List<Curve2> Reverse(List<Curve2> pieces) => pieces.AsEnumerable().Reverse().Select(p => p.Reversed()).ToList();

    // ------------------------------------------------------------------ BREAK

    /// <summary>
    /// Removes the part between two points on the object (projected onto it). Open objects may become two
    /// pieces; a circle loses the counterclockwise part from the first to the second point; a closed
    /// polyline loses the part from the first point forward to the second. Equal points split an open object.
    /// </summary>
    public static IReadOnlyList<Entity>? Break(Entity target, Point2 first, Point2 second, Tolerance tolerance, out string? error)
    {
        error = null;
        if (CurvePath.From(target) is not { } path)
        {
            error = $"A {target.TypeName.ToLowerInvariant()} cannot be broken.";
            return null;
        }

        var tol = tolerance.Linear;
        var s1 = path.Project(first);
        var s2 = path.Project(second);
        var same = path.PointAt(s1).DistanceTo(path.PointAt(s2)) <= tol;
        if (path.IsClosed)
        {
            if (same)
            {
                error = "A closed object needs two different break points.";
                return null;
            }

            var end = s1 > s2 ? s1 : s1 + path.Length;
            return [path.Rebuild(s2, end, target.Id)];
        }

        var lo = Math.Min(s1, s2);
        var hi = Math.Max(s1, s2);
        var result = new List<Entity>();
        if (path.PointAt(lo).DistanceTo(path.PointAt(0)) > tol)
        {
            result.Add(path.Rebuild(0, lo, target.Id));
        }

        if (path.PointAt(hi).DistanceTo(path.PointAt(path.Length)) > tol)
        {
            result.Add(path.Rebuild(hi, path.Length, result.Count == 0 ? target.Id : EntityId.New()));
        }

        if (result.Count == 0)
        {
            error = "The break would remove the whole object; use ERASE instead.";
            return null;
        }

        if (same && result.Count < 2)
        {
            error = "Breaking at an end point changes nothing.";
            return null;
        }

        return result;
    }

    // ------------------------------------------------------------------ EXPLODE

    /// <summary>Splits a polyline into lines and arcs on the same layer with the same colour; null for other types.</summary>
    public static IReadOnlyList<Entity>? Explode(Entity e)
    {
        if (e is InsertEntity insert)
        {
            return insert.Block.IsExternal ? null : insert.Explode(); // one level; external references are bound first (XREF Bind)
        }

        if (e is LeaderEntity leader)
        {
            return leader.Explode();
        }

        if (e is TableEntity table)
        {
            // The grid as lines and each filled cell as multiline text.
            return
            [
                .. table.Curves().Select(c => (Entity)new LineEntity(EntityId.New(), table.LayerId, c.Start, c.End) { Color = table.Color }),
                .. table.CellTexts.Select(t => (Entity)(t with { Id = EntityId.New() })),
            ];
        }

        if (e is SplineEntity spline)
        {
            // A polyline through the drawn approximation (within the spline's chord tolerance).
            return [new PolylineEntity(EntityId.New(), spline.LayerId, [.. spline.Points.Select(p => new PolylineVertex(p))], isClosed: false) { Color = spline.Color }];
        }

        if (e is RegionEntity region)
        {
            // The boundary as lines, arcs, circles and ellipses (the area itself is not kept).
            return [.. region.Curves().Select(c => (Entity)(c.Kind switch
            {
                CurveKind.Segment => (Entity)new LineEntity(EntityId.New(), region.LayerId, c.Start, c.End),
                CurveKind.Arc => ArcEntity.Create(EntityId.New(), region.LayerId, c.Arc),
                CurveKind.Circle => new CircleEntity(EntityId.New(), region.LayerId, c.Arc.Center, c.Arc.Radius),
                _ => EllipseEntity.Create(EntityId.New(), region.LayerId, c.Ellipse),
            } with { Color = region.Color }))];
        }

        if (e is not PolylineEntity pl)
        {
            return null;
        }

        return pl.Curves().Select(c => c.Kind == CurveKind.Segment
                ? (Entity)new LineEntity(EntityId.New(), pl.LayerId, c.Start, c.End) { Color = pl.Color }
                : ArcEntity.Create(EntityId.New(), pl.LayerId, c.Arc) with { Color = pl.Color })
            .ToList();
    }
}
