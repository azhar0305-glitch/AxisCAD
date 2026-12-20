using System.Collections.Immutable;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// Vertex-level polyline edits (PEDIT, vertex grips): insert and remove vertices, reshape one segment. Each returns
/// a new polyline, or null when the result would not be a valid polyline.
/// </summary>
public static class PolylineEdits
{
    /// <summary>
    /// Inserts a vertex on segment <paramref name="segment"/> at the point of that segment nearest
    /// <paramref name="near"/>. An arc segment is split into two arcs on the same circle.
    /// </summary>
    public static PolylineEntity? InsertVertex(PolylineEntity pl, int segment, Point2 near, Tolerance tolerance)
    {
        ArgumentNullException.ThrowIfNull(pl);
        if (segment < 0 || segment >= pl.SegmentCount)
        {
            return null;
        }

        var a = pl.Vertices[segment];
        var b = pl.Vertices[(segment + 1) % pl.Vertices.Length];
        PolylineVertex before, inserted;
        if (Arc2.TryFromBulge(a.Position, b.Position, a.Bulge, tolerance.Linear, out var arc))
        {
            var curve = Curve2.FromArc(arc, a.Position, b.Position);
            var f = Math.Clamp(curve.ParameterOf(near), 0, 1);
            var theta = 4 * Math.Atan(a.Bulge);
            before = a with { Bulge = Math.Tan(theta * f / 4) };
            inserted = new PolylineVertex(arc.PointAt(arc.StartAngle + (arc.Sweep * f)), Math.Tan(theta * (1 - f) / 4));
        }
        else
        {
            before = a;
            inserted = new PolylineVertex(Intersections.ClosestPointOnSegment(near, a.Position, b.Position));
        }

        var vertices = pl.Vertices.SetItem(segment, before).Insert(segment + 1, inserted);
        return Valid(pl with { Vertices = vertices }, tolerance);
    }

    /// <summary>
    /// Inserts a vertex at exactly <paramref name="at"/> after vertex <paramref name="segment"/>, both new segments
    /// straight (dragging a straight segment's midpoint grip).
    /// </summary>
    public static PolylineEntity? InsertVertexAt(PolylineEntity pl, int segment, Point2 at, Tolerance tolerance)
    {
        ArgumentNullException.ThrowIfNull(pl);
        if (segment < 0 || segment >= pl.SegmentCount)
        {
            return null;
        }

        var vertices = pl.Vertices.SetItem(segment, pl.Vertices[segment] with { Bulge = 0 }).Insert(segment + 1, new PolylineVertex(at));
        return Valid(pl with { Vertices = vertices }, tolerance);
    }

    /// <summary>Removes vertex <paramref name="index"/>; its neighbours are joined by a straight segment.</summary>
    public static PolylineEntity? RemoveVertex(PolylineEntity pl, int index, Tolerance tolerance)
    {
        ArgumentNullException.ThrowIfNull(pl);
        if (index < 0 || index >= pl.Vertices.Length || pl.Vertices.Length <= 2)
        {
            return null;
        }

        var vertices = pl.Vertices.RemoveAt(index);
        var previous = index - 1;
        if (previous >= 0)
        {
            vertices = vertices.SetItem(previous, vertices[previous] with { Bulge = 0 });
        }
        else if (pl.IsClosed)
        {
            vertices = vertices.SetItem(vertices.Length - 1, vertices[^1] with { Bulge = 0 });
        }

        return Valid(pl with { Vertices = vertices }, tolerance);
    }

    /// <summary>Reshapes segment <paramref name="segment"/> into the arc through its ends and <paramref name="through"/> (straight when collinear).</summary>
    public static PolylineEntity? BendSegment(PolylineEntity pl, int segment, Point2 through, Tolerance tolerance)
    {
        ArgumentNullException.ThrowIfNull(pl);
        if (segment < 0 || segment >= pl.SegmentCount)
        {
            return null;
        }

        var a = pl.Vertices[segment];
        var b = pl.Vertices[(segment + 1) % pl.Vertices.Length];
        var bulge = Arc2.TryFromThreePoints(a.Position, through, b.Position, tolerance.Linear, out var arc) ? Math.Tan(arc.Sweep / 4) : 0;
        return Valid(pl with { Vertices = pl.Vertices.SetItem(segment, a with { Bulge = bulge }) }, tolerance);
    }

    /// <summary>The polyline with all segments straight.</summary>
    public static PolylineEntity Straighten(PolylineEntity pl)
    {
        ArgumentNullException.ThrowIfNull(pl);
        return pl with { Vertices = [.. pl.Vertices.Select(v => v with { Bulge = 0 })] };
    }

    /// <summary>Index of the vertex nearest <paramref name="p"/> within <paramref name="reach"/>, or -1.</summary>
    public static int NearestVertex(PolylineEntity pl, Point2 p, double reach)
    {
        ArgumentNullException.ThrowIfNull(pl);
        var best = -1;
        var bestDistance = reach;
        for (var i = 0; i < pl.Vertices.Length; i++)
        {
            var d = pl.Vertices[i].Position.DistanceTo(p);
            if (d <= bestDistance)
            {
                best = i;
                bestDistance = d;
            }
        }

        return best;
    }

    /// <summary>Index of the segment nearest <paramref name="p"/>, or -1 when the polyline has none.</summary>
    public static int NearestSegment(PolylineEntity pl, Point2 p)
    {
        ArgumentNullException.ThrowIfNull(pl);
        var best = -1;
        var bestDistance = double.PositiveInfinity;
        var i = 0;
        foreach (var c in pl.Curves())
        {
            var d = c.DistanceTo(p);
            if (d < bestDistance)
            {
                best = i;
                bestDistance = d;
            }

            i++;
        }

        return best;
    }

    private static PolylineEntity? Valid(PolylineEntity pl, Tolerance tolerance) => pl.Validate(tolerance) is null ? pl : null;
}