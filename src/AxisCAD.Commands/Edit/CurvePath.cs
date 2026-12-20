using System.Collections.Immutable;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>
/// An entity's curve as a chain of pieces with a global parameter s = pieceIndex + t (t in [0,1]).
/// Supports lines, arcs, circles, ellipses/elliptical arcs and polylines (straight and arc segments). Used by TRIM, EXTEND and
/// OFFSET to cut and rebuild entities while keeping exact end points where they are unchanged.
/// </summary>
public sealed class CurvePath
{
    private CurvePath(Entity source, IReadOnlyList<Curve2> pieces, bool closed)
    {
        Source = source;
        Pieces = pieces;
        IsClosed = closed;
    }

    public Entity Source { get; }

    public IReadOnlyList<Curve2> Pieces { get; }

    public bool IsClosed { get; }

    /// <summary>Upper end of the parameter range.</summary>
    public double Length => Pieces.Count;

    public static CurvePath? From(Entity entity) => entity switch
    {
        LineEntity or ArcEntity => new CurvePath(entity, entity.Curves().ToList(), false),
        CircleEntity => new CurvePath(entity, entity.Curves().ToList(), true),
        EllipseEntity el => new CurvePath(entity, entity.Curves().ToList(), el.IsFull),
        PolylineEntity pl when pl.SegmentCount > 0 => new CurvePath(entity, pl.Curves().ToList(), pl.IsClosed),
        _ => null,
    };

    public Point2 PointAt(double s)
    {
        var (i, t) = Split(s);
        return t == 0 ? Pieces[i].Start : t == 1 ? Pieces[i].End : Pieces[i].PointAt(t);
    }

    /// <summary>Parameter of the closest point on the path to <paramref name="p"/>.</summary>
    public double Project(Point2 p)
    {
        var best = 0.0;
        var bestDistance = double.PositiveInfinity;
        for (var i = 0; i < Pieces.Count; i++)
        {
            var c = Pieces[i];
            var t = Math.Clamp(c.ParameterOf(c.ClosestPoint(p)), 0, 1);
            var d = c.PointAt(t).DistanceTo(p);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = i + t;
            }
        }

        return best;
    }

    /// <summary>Sorted, de-duplicated parameters where the path meets any of <paramref name="boundaries"/>.</summary>
    public IReadOnlyList<double> IntersectionParameters(IEnumerable<Curve2> boundaries, double tolerance)
    {
        var result = new List<double>();
        foreach (var b in boundaries)
        {
            for (var i = 0; i < Pieces.Count; i++)
            {
                foreach (var p in CurveIntersections.Intersect(Pieces[i], b, tolerance))
                {
                    result.Add(i + Math.Clamp(Pieces[i].ParameterOf(p), 0, 1));
                }
            }
        }

        result.Sort();
        var unique = new List<double>();
        foreach (var s in result)
        {
            if (unique.Count == 0 || PointAt(s).DistanceTo(PointAt(unique[^1])) > tolerance)
            {
                unique.Add(s);
            }
        }

        // On a closed path the first and last may be the same point.
        if (IsClosed && unique.Count > 1 && PointAt(unique[0]).DistanceTo(PointAt(unique[^1])) <= tolerance)
        {
            unique.RemoveAt(unique.Count - 1);
        }

        return unique;
    }

    /// <summary>
    /// Rebuilds the source entity over [s0, s1] (for closed paths s1 may exceed <see cref="Length"/> to wrap).
    /// Keeps the identifier, layer and colour; the result is open.
    /// </summary>
    public Entity Rebuild(double s0, double s1, EntityId id)
    {
        if (!(s1 > s0))
        {
            throw new ArgumentException("The range must be increasing.", nameof(s1));
        }

        var src = Source;
        switch (src)
        {
            case LineEntity l:
                return l with { Id = id, Start = PointAt(s0), End = PointAt(s1) };
            case ArcEntity a:
                {
                    var sub = Pieces[0].Between(s0, s1).Arc;
                    return ArcEntity.Create(id, a.LayerId, sub) with { Color = a.Color };
                }

            case CircleEntity c:
                {
                    var arc = new Arc2(c.Center, c.Radius, Angles.TwoPi * s0, Angles.TwoPi * (s1 - s0));
                    return ArcEntity.Create(id, c.LayerId, arc) with { Color = c.Color };
                }

            case EllipseEntity el:
                {
                    // One piece; parameters past 1 wrap around a full ellipse (the parameter is linear in angle).
                    var sub = Pieces[0].Between(s0, s1).Ellipse;
                    return EllipseEntity.Create(id, el.LayerId, sub) with { Color = el.Color };
                }

            case PolylineEntity pl:
                return pl with { Id = id, Vertices = BuildVertices(s0, s1), IsClosed = false };
            default:
                throw new NotSupportedException($"{src.TypeName} cannot be rebuilt.");
        }
    }

    private ImmutableArray<PolylineVertex> BuildVertices(double s0, double s1)
    {
        var n = Pieces.Count;
        var builder = ImmutableArray.CreateBuilder<PolylineVertex>();
        var s = s0;
        while (s < s1 - 1e-12)
        {
            var index = (int)Math.Floor(s + 1e-12);
            var next = Math.Min(index + 1, s1);
            var piece = Pieces[Mod(index, n)];
            var t0 = s - index;
            var t1 = next - index;
            var bulge = piece.Kind == CurveKind.Segment ? 0 : Math.Tan(piece.Arc.Sweep * (t1 - t0) / 4);
            builder.Add(new PolylineVertex(PointAtWrapped(s), bulge));
            s = next;
        }

        builder.Add(new PolylineVertex(PointAtWrapped(s1)));
        return builder.ToImmutable();
    }

    private Point2 PointAtWrapped(double s)
    {
        if (!IsClosed)
        {
            return PointAt(Math.Clamp(s, 0, Length));
        }

        var w = s - (Math.Floor(s / Length) * Length);
        return PointAt(w);
    }

    private (int Index, double T) Split(double s)
    {
        if (s <= 0)
        {
            return (0, Math.Max(s, 0));
        }

        if (s >= Pieces.Count)
        {
            return (Pieces.Count - 1, 1);
        }

        var i = (int)Math.Floor(s);
        return (i, s - i);
    }

    private static int Mod(int a, int n) => ((a % n) + n) % n;
}
