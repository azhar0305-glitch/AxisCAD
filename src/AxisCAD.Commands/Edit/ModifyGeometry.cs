using System.Collections.Immutable;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>Result of a trim: replacement entities (the first keeps the target's identifier) and the removed part for preview.</summary>
public sealed record TrimResult(IReadOnlyList<Entity> Kept, Entity Removed);

/// <summary>
/// UI-independent geometry for TRIM, EXTEND, OFFSET, FILLET and CHAMFER (G-05). Every method either
/// returns a complete result or null with a reason; callers commit results in one transaction, so
/// unsupported cases fail atomically.
/// </summary>
public static class ModifyGeometry
{
    // ------------------------------------------------------------------ TRIM

    public static TrimResult? Trim(Entity target, Point2 pick, IEnumerable<Curve2> boundaries, Tolerance tolerance, out string? error)
    {
        error = null;
        if (CurvePath.From(target) is not { } path)
        {
            error = $"A {target.TypeName.ToLowerInvariant()} cannot be trimmed.";
            return null;
        }

        var tol = tolerance.Linear;
        var cuts = path.IntersectionParameters(boundaries, tol).ToList();
        if (!path.IsClosed)
        {
            // Touching exactly at an end is not a cut.
            cuts.RemoveAll(s => path.PointAt(s).DistanceTo(path.PointAt(0)) <= tol || path.PointAt(s).DistanceTo(path.PointAt(path.Length)) <= tol);
        }

        var sp = path.Project(pick);
        if (cuts.Any(s => path.PointAt(s).DistanceTo(path.PointAt(sp)) <= tol))
        {
            error = "The pick is exactly on a crossing point; pick the part to remove.";
            return null;
        }

        if (path.IsClosed)
        {
            if (cuts.Count < 2)
            {
                error = "A closed object must cross the boundaries at least twice to be trimmed.";
                return null;
            }

            var before = cuts.Where(s => s < sp).DefaultIfEmpty(cuts[^1]).Max();
            var after = cuts.Where(s => s > sp).DefaultIfEmpty(cuts[0]).Min();
            var keepEnd = before > after ? before : before + path.Length;
            var removedEnd = after > before ? after : after + path.Length;
            return new TrimResult([path.Rebuild(after, keepEnd, target.Id)], path.Rebuild(before, removedEnd, default));
        }

        var a = cuts.Where(s => s < sp).Select(s => (double?)s).LastOrDefault();
        var b = cuts.Where(s => s > sp).Select(s => (double?)s).FirstOrDefault();
        if (a is null && b is null)
        {
            error = "The object does not cross any boundary edge.";
            return null;
        }

        var kept = new List<Entity>();
        if (a is { } left)
        {
            kept.Add(path.Rebuild(0, left, target.Id));
        }

        if (b is { } right)
        {
            kept.Add(path.Rebuild(right, path.Length, kept.Count == 0 ? target.Id : EntityId.New()));
        }

        return new TrimResult(kept, path.Rebuild(a ?? 0, b ?? path.Length, default));
    }

    // ------------------------------------------------------------------ EXTEND

    public static Entity? Extend(Entity target, Point2 pick, IEnumerable<Curve2> boundaries, Tolerance tolerance, out string? error)
    {
        error = null;
        if (CurvePath.From(target) is not { IsClosed: false } path)
        {
            error = target is CircleEntity || target is PolylineEntity { IsClosed: true } || target is EllipseEntity { IsFull: true }
                ? "A closed object has no end to extend."
                : $"A {target.TypeName.ToLowerInvariant()} cannot be extended.";
            return null;
        }

        var tol = tolerance.Linear;
        var atEnd = path.Project(pick) > path.Length / 2;
        var piece = atEnd ? path.Pieces[^1] : path.Pieces[0].Reversed(); // oriented toward the free end
        double? bestT = null;
        Point2 best = default;
        foreach (var boundary in boundaries)
        {
            foreach (var p in CurveIntersections.Intersect(piece, boundary, tol, extendA: true))
            {
                var t = Beyond(piece, p, tol);
                if (t is { } v && (bestT is null || v < bestT))
                {
                    bestT = v;
                    best = p;
                }
            }
        }

        if (bestT is null)
        {
            error = "No boundary edge lies in the direction of that end.";
            return null;
        }

        var extended = Reach(piece, best);
        if (!atEnd)
        {
            extended = extended.Reversed();
        }

        return Replace(target, path, atEnd ? path.Pieces.Count - 1 : 0, extended);
    }

    /// <summary>How far beyond the free end <paramref name="p"/> lies along the oriented piece (null when not beyond).</summary>
    private static double? Beyond(Curve2 piece, Point2 p, double tol)
    {
        if (piece.Kind == CurveKind.Segment)
        {
            var t = piece.ParameterOf(p);
            var len = piece.Length;
            return (t - 1) * len > tol ? t : null;
        }

        if (piece.Kind == CurveKind.Ellipse)
        {
            var e = piece.Ellipse;
            var dir = Math.Sign(e.Sweep);
            var relParam = dir > 0 ? Angles.Normalize(e.ParamOf(p) - e.EndParam) : Angles.Normalize(e.EndParam - e.ParamOf(p));
            var roomParam = Angles.TwoPi - Math.Abs(e.Sweep);
            var reach = e.LengthBetween(e.EndParam, e.EndParam + (dir * relParam));
            return reach > tol && relParam < roomParam - 1e-9 ? relParam : null;
        }

        var sign = Math.Sign(piece.Arc.Sweep);
        var endAngle = piece.Arc.EndAngle;
        var angle = (p - piece.Arc.Center).Angle;
        var rel = sign > 0 ? Angles.Normalize(angle - endAngle) : Angles.Normalize(endAngle - angle);
        var room = Angles.TwoPi - Math.Abs(piece.Arc.Sweep);
        return rel * piece.Arc.Radius > tol && rel < room - 1e-9 ? rel : null;
    }

    /// <summary>The oriented piece lengthened so that it ends at <paramref name="p"/>.</summary>
    private static Curve2 Reach(Curve2 piece, Point2 p)
    {
        if (piece.Kind == CurveKind.Segment)
        {
            return Curve2.Segment(piece.Start, p);
        }

        if (piece.Kind == CurveKind.Ellipse)
        {
            var e = piece.Ellipse;
            var dir = Math.Sign(e.Sweep);
            var relParam = dir > 0 ? Angles.Normalize(e.ParamOf(p) - e.EndParam) : Angles.Normalize(e.EndParam - e.ParamOf(p));
            return Curve2.FromEllipse(e with { Sweep = e.Sweep + (dir * relParam) });
        }

        var a = piece.Arc;
        var sign = Math.Sign(a.Sweep);
        var angle = (p - a.Center).Angle;
        var rel = sign > 0 ? Angles.Normalize(angle - a.EndAngle) : Angles.Normalize(a.EndAngle - angle);
        return Curve2.FromArc(new Arc2(a.Center, a.Radius, a.StartAngle, a.Sweep + (sign * rel)), piece.Start, p);
    }

    /// <summary>The entity with piece <paramref name="index"/> replaced (same orientation as the original piece).</summary>
    private static Entity Replace(Entity target, CurvePath path, int index, Curve2 piece)
    {
        switch (target)
        {
            case LineEntity l:
                return l with { Start = piece.Start, End = piece.End };
            case ArcEntity a:
                return ArcEntity.Create(a.Id, a.LayerId, piece.Arc) with { Color = a.Color };
            case EllipseEntity el:
                return EllipseEntity.Create(el.Id, el.LayerId, piece.Ellipse) with { Color = el.Color };
            case PolylineEntity pl:
                {
                    var v = pl.Vertices.ToBuilder();
                    var bulge = piece.Kind == CurveKind.Segment ? 0 : Math.Tan(piece.Arc.Sweep / 4);
                    v[index] = new PolylineVertex(piece.Start, bulge);
                    v[index + 1] = v[index + 1] with { Position = piece.End };
                    return pl with { Vertices = v.ToImmutable() };
                }

            default:
                throw new NotSupportedException($"{target.TypeName} cannot be extended.");
        }
    }

    // ------------------------------------------------------------------ OFFSET

    public static Entity? Offset(Entity source, double distance, Point2 side, Tolerance tolerance, out string? error)
    {
        error = null;
        var tol = tolerance.Linear;
        if (!(distance > tol) || !double.IsFinite(distance))
        {
            error = "Offset distance must be greater than zero.";
            return null;
        }

        switch (source)
        {
            case LineEntity l:
                {
                    var dir = l.End - l.Start;
                    var s = Math.Sign(dir.Cross(side - l.Start));
                    if (s == 0 || !dir.TryNormalize(tol, out var u))
                    {
                        error = "The side point lies on the line; pick a point to one side.";
                        return null;
                    }

                    var shift = u.Perpendicular * (distance * s);
                    return l with { Id = EntityId.New(), Start = l.Start + shift, End = l.End + shift };
                }

            case ConstructionLineEntity cl:
                {
                    var s = Math.Sign(cl.Direction.Cross(side - cl.Base));
                    if (s == 0)
                    {
                        error = "The side point lies on the line; pick a point to one side.";
                        return null;
                    }

                    return cl with { Id = EntityId.New(), Base = cl.Base + (cl.Direction.Perpendicular * (distance * s)) };
                }

            case CircleEntity c:
                {
                    var r = RadialOffset(c.Radius, c.Center.DistanceTo(side), distance, tol, out error);
                    return r is null ? null : c with { Id = EntityId.New(), Radius = r.Value };
                }

            case ArcEntity a:
                {
                    var r = RadialOffset(a.Radius, a.Center.DistanceTo(side), distance, tol, out error);
                    return r is null ? null : a with { Id = EntityId.New(), Radius = r.Value };
                }

            case PolylineEntity pl:
                return OffsetPolyline(pl, distance, side, tolerance, out error);
            case EllipseEntity:
                error = "The offset of an ellipse is not an ellipse, so OFFSET does not support ellipses.";
                return null;
            default:
                error = $"A {source.TypeName.ToLowerInvariant()} cannot be offset.";
                return null;
        }
    }

    private static double? RadialOffset(double radius, double sideDistance, double distance, double tol, out string? error)
    {
        error = null;
        if (Math.Abs(sideDistance - radius) <= tol)
        {
            error = "The side point lies on the curve; pick a point inside or outside.";
            return null;
        }

        var r = sideDistance < radius ? radius - distance : radius + distance;
        if (!(r > tol))
        {
            error = "The offset distance is larger than the radius.";
            return null;
        }

        return r;
    }

    private static PolylineEntity? OffsetPolyline(PolylineEntity pl, double distance, Point2 sidePoint, Tolerance tolerance, out string? error)
    {
        error = null;
        var tol = tolerance.Linear;
        var path = CurvePath.From(pl)!;
        var pieces = path.Pieces;
        var s = path.Project(sidePoint);
        var k = Math.Min((int)Math.Floor(s), pieces.Count - 1);
        var t = s - k;
        var near = pieces[k].PointAt(t);
        var side = Math.Sign(pieces[k].TangentAt(t).Cross(sidePoint - near)); // +1 = left
        if (side == 0 || near.DistanceTo(sidePoint) <= tol)
        {
            error = "The side point lies on the polyline; pick a point to one side.";
            return null;
        }

        // Offset each piece independently.
        var off = new Curve2[pieces.Count];
        for (var i = 0; i < pieces.Count; i++)
        {
            var c = pieces[i];
            if (c.Kind == CurveKind.Segment)
            {
                var n = c.TangentAt(0).Perpendicular * (distance * side);
                off[i] = Curve2.Segment(c.Start + n, c.End + n);
            }
            else
            {
                var a = c.Arc;
                var r = a.Radius - (side * distance * Math.Sign(a.Sweep)); // left of a CCW arc is towards its centre
                if (!(r > tol))
                {
                    error = "The offset distance is larger than the radius of an arc segment.";
                    return null;
                }

                var arc = new Arc2(a.Center, r, a.StartAngle, a.Sweep);
                off[i] = Curve2.FromArc(arc, arc.StartPoint, arc.EndPoint);
            }
        }

        // Join neighbours at their carriers' intersection nearest the original vertex.
        var starts = off.Select(c => c.Start).ToArray();
        var ends = off.Select(c => c.End).ToArray();
        var joints = pl.IsClosed ? pieces.Count : pieces.Count - 1;
        for (var i = 0; i < joints; i++)
        {
            var j = (i + 1) % pieces.Count;
            if (ends[i].DistanceTo(starts[j]) <= tol)
            {
                starts[j] = ends[i];
                continue;
            }

            var candidates = CurveIntersections.Intersect(off[i], off[j], tol, extendA: true, extendB: true);
            if (candidates.Count == 0)
            {
                error = "The offset segments do not meet at a vertex; this polyline shape is not supported by OFFSET.";
                return null;
            }

            var vertex = pieces[i].End;
            var join = candidates.OrderBy(p => p.DistanceTo(vertex)).First();
            ends[i] = join;
            starts[j] = join;
        }

        var vertices = ImmutableArray.CreateBuilder<PolylineVertex>();
        for (var i = 0; i < pieces.Count; i++)
        {
            var bulge = 0.0;
            if (pieces[i].Kind == CurveKind.Segment)
            {
                if ((ends[i] - starts[i]).Dot(pieces[i].End - pieces[i].Start) <= 0 || starts[i].DistanceTo(ends[i]) <= tol)
                {
                    error = "The offset is too large for this polyline: a segment would reverse or vanish.";
                    return null;
                }
            }
            else
            {
                var a = off[i].Arc;
                var sign = Math.Sign(a.Sweep);
                var a0 = (starts[i] - a.Center).Angle;
                var a1 = (ends[i] - a.Center).Angle;
                var sweep = sign > 0 ? Angles.Normalize(a1 - a0) : -Angles.Normalize(a0 - a1);
                if (Math.Abs(sweep) * a.Radius <= tol || Math.Abs(sweep) > Math.Abs(a.Sweep) + Math.PI)
                {
                    error = "The offset is too large for this polyline: an arc segment would reverse or vanish.";
                    return null;
                }

                bulge = Math.Tan(sweep / 4);
            }

            vertices.Add(new PolylineVertex(starts[i], bulge));
        }

        if (!pl.IsClosed)
        {
            vertices.Add(new PolylineVertex(ends[^1]));
        }

        return pl with { Id = EntityId.New(), Vertices = vertices.ToImmutable() };
    }

    // ------------------------------------------------------------------ FILLET / CHAMFER

    /// <summary>Corner solution: trim/extend points on each side and, for a fillet, the arc between them.</summary>
    public sealed record Corner(Point2 OnA, Point2 OnB, Point2 FarA, Point2 FarB, Arc2? Arc);

    /// <summary>
    /// Solves a fillet (radius ≥ 0) or chamfer (two distances) between two straight segments, keeping the
    /// side of each segment where it was picked. Parallel or collinear segments, and sizes too large for
    /// the kept parts, are reported.
    /// </summary>
    public static Corner? SolveCorner(Point2 a0, Point2 a1, Point2 pickA, Point2 b0, Point2 b1, Point2 pickB,
        double? radius, double chamferA, double chamferB, Tolerance tolerance, out string? error)
    {
        error = null;
        var tol = tolerance.Linear;
        var da = a1 - a0;
        var db = b1 - b0;
        var relation = CurveIntersections.LineLine(a0, da, b0, db, tol, out var t);
        if (relation != LineRelation.Intersecting)
        {
            error = relation == LineRelation.Coincident ? "The segments are collinear." : "The segments are parallel; they have no corner.";
            return null;
        }

        var x = a0 + (da * t);
        if (!Kept(a0, a1, pickA, x, tol, out var ua, out var farA, out var reachA) || !Kept(b0, b1, pickB, x, tol, out var ub, out var farB, out var reachB))
        {
            error = "Pick each object on the part to keep, away from the corner.";
            return null;
        }

        var cos = Math.Clamp(ua.Dot(ub), -1, 1);
        var theta = Math.Acos(cos); // angle between the kept directions
        if (theta <= tolerance.Angular || Math.PI - theta <= tolerance.Angular)
        {
            error = "The segments are collinear.";
            return null;
        }

        double dA, dB;
        Arc2? arc = null;
        if (radius is { } r)
        {
            var d = r / Math.Tan(theta / 2);
            dA = d;
            dB = d;
            if (r > tol)
            {
                if (!(ua + ub).TryNormalize(0, out var bisector))
                {
                    error = "The segments are collinear.";
                    return null;
                }

                var center = x + (bisector * (r / Math.Sin(theta / 2)));
                var onA = x + (ua * d);
                var onB = x + (ub * d);
                var v0 = onA - center;
                var v1 = onB - center;
                var sweep = Math.Atan2(v0.Cross(v1), v0.Dot(v1));
                arc = new Arc2(center, r, v0.Angle, sweep);
            }
        }
        else
        {
            dA = chamferA;
            dB = chamferB;
        }

        if (dA > reachA + tol || dB > reachB + tol)
        {
            error = radius is not null ? "The radius is too large for these segments." : "The chamfer distances are too large for these segments.";
            return null;
        }

        return new Corner(x + (ua * dA), x + (ub * dB), farA, farB, arc);
    }

    /// <summary>Direction from the corner toward the picked side, the far end kept, and how long that kept part is.</summary>
    private static bool Kept(Point2 s0, Point2 s1, Point2 pick, Point2 x, double tol, out Vector2 u, out Point2 far, out double reach)
    {
        u = default;
        far = default;
        reach = 0;
        if (!(s1 - s0).TryNormalize(tol, out var dir))
        {
            return false;
        }

        var side = (pick - x).Dot(dir);
        if (Math.Abs(side) <= tol)
        {
            // Picked at the corner: keep the longer part.
            side = (s0 - x).Dot(dir) + (s1 - x).Dot(dir);
        }

        u = side >= 0 ? dir : -dir;
        var e0 = (s0 - x).Dot(u);
        var e1 = (s1 - x).Dot(u);
        far = e0 >= e1 ? s0 : s1;
        reach = Math.Max(e0, e1);
        return reach > tol;
    }
}
