namespace AxisCAD.Geometry;

/// <summary>
/// A closed boundary made of curve pieces joined end to start (the last piece ends where the first starts).
/// A single closed piece (circle, full ellipse) is a loop on its own. Used by AREA, and by HATCH for its
/// boundaries. The area is exact for segments, arcs and ellipse arcs (Green's theorem on each piece).
/// </summary>
public sealed class Loop2
{
    private Loop2(IReadOnlyList<Curve2> pieces) => Pieces = pieces;

    public IReadOnlyList<Curve2> Pieces { get; }

    /// <summary>Total length of the boundary.</summary>
    public double Perimeter => Pieces.Sum(p => p.Length);

    public Bounds2 Bounds => Pieces.Aggregate(Bounds2.Empty, (b, p) => b.Union(p.Bounds));

    /// <summary>Enclosed area, positive when the boundary runs counterclockwise.</summary>
    public double SignedArea
    {
        get
        {
            // Coordinates relative to the first point keep the sum accurate far from the origin.
            var origin = Pieces[0].Start;
            var sum = 0.0;
            foreach (var p in Pieces)
            {
                sum += Twice(p, origin);
            }

            return sum / 2;
        }
    }

    public double Area => Math.Abs(SignedArea);

    /// <summary>
    /// Builds a loop from pieces in order. Fails (with a reason) when a gap between consecutive pieces exceeds
    /// <paramref name="linearTolerance"/> or the pieces are degenerate.
    /// </summary>
    public static Loop2? TryCreate(IReadOnlyList<Curve2> pieces, double linearTolerance, out string? error)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        error = null;
        if (pieces.Count == 0)
        {
            error = "The boundary is empty.";
            return null;
        }

        if (pieces.Count == 1)
        {
            if (!pieces[0].IsClosed)
            {
                error = "The boundary is not closed.";
                return null;
            }

            return new Loop2([pieces[0]]);
        }

        for (var i = 0; i < pieces.Count; i++)
        {
            if (pieces[i].IsClosed)
            {
                error = "A closed curve cannot be part of a longer boundary.";
                return null;
            }

            var next = pieces[(i + 1) % pieces.Count];
            if (pieces[i].End.DistanceTo(next.Start) > linearTolerance)
            {
                error = "The boundary is not closed.";
                return null;
            }
        }

        return new Loop2([.. pieces]);
    }

    /// <summary>Closed polygon through <paramref name="points"/> (the closing edge is implied).</summary>
    public static Loop2? TryFromPoints(IReadOnlyList<Point2> points, double linearTolerance, out string? error)
    {
        ArgumentNullException.ThrowIfNull(points);
        var distinct = new List<Point2>(points.Count);
        foreach (var p in points)
        {
            if (distinct.Count == 0 || distinct[^1].DistanceTo(p) > linearTolerance)
            {
                distinct.Add(p);
            }
        }

        if (distinct.Count > 1 && distinct[^1].DistanceTo(distinct[0]) <= linearTolerance)
        {
            distinct.RemoveAt(distinct.Count - 1);
        }

        if (distinct.Count < 3)
        {
            error = "At least three distinct points are needed.";
            return null;
        }

        var pieces = new Curve2[distinct.Count];
        for (var i = 0; i < distinct.Count; i++)
        {
            pieces[i] = Curve2.Segment(distinct[i], distinct[(i + 1) % distinct.Count]);
        }

        return TryCreate(pieces, linearTolerance, out error);
    }

    /// <summary>
    /// A point where the boundary touches or crosses itself, or null when the loop is simple. Neighbouring
    /// pieces may meet only at their shared end; pieces that are not neighbours may not meet at all.
    /// </summary>
    public Point2? FindSelfIntersection(double linearTolerance)
    {
        var n = Pieces.Count;
        if (n == 1)
        {
            return null;
        }

        // Sweep along x: only pieces whose x-extents overlap are compared.
        var order = Enumerable.Range(0, n).Select(i => (Index: i, Box: Pieces[i].Bounds.Inflate(linearTolerance)))
            .OrderBy(x => x.Box.MinX).ToArray();
        for (var a = 0; a < order.Length; a++)
        {
            for (var b = a + 1; b < order.Length && order[b].Box.MinX <= order[a].Box.MaxX; b++)
            {
                if (!order[a].Box.Intersects(order[b].Box))
                {
                    continue;
                }

                var (i, j) = (Math.Min(order[a].Index, order[b].Index), Math.Max(order[a].Index, order[b].Index));
                if (Conflict(i, j, linearTolerance) is { } hit)
                {
                    return hit;
                }
            }
        }

        return null;
    }

    private Point2? Conflict(int i, int j, double tol)
    {
        var p = Pieces[i];
        var q = Pieces[j];
        var n = Pieces.Count;
        var nextNeighbour = j == i + 1;               // p.End joins q.Start
        var wrapNeighbour = i == 0 && j == n - 1;      // q.End joins p.Start
        Point2? shared1 = nextNeighbour ? q.Start : wrapNeighbour ? p.Start : null;
        Point2? shared2 = n == 2 ? (nextNeighbour ? p.Start : null) : null; // two pieces share both ends

        foreach (var x in CurveIntersections.Intersect(p, q, tol))
        {
            if (!IsNear(x, shared1, tol) && !IsNear(x, shared2, tol))
            {
                return x;
            }
        }

        // Overlaps (collinear segments, concentric arcs) give no isolated intersection points: test whether an
        // end of one piece lies on the other.
        foreach (var (end, other) in new[] { (p.Start, q), (p.End, q), (q.Start, p), (q.End, p) })
        {
            if (!IsNear(end, shared1, tol) && !IsNear(end, shared2, tol) && other.DistanceTo(end) <= tol)
            {
                return end;
            }
        }

        // Neighbours that double back along each other overlap beyond the shared end.
        if ((nextNeighbour || wrapNeighbour) && (p.DistanceTo(q.MidPoint) <= tol || q.DistanceTo(p.MidPoint) <= tol))
        {
            return p.DistanceTo(q.MidPoint) <= tol ? q.MidPoint : p.MidPoint;
        }

        return null;
    }

    /// <summary>Ray direction for inside tests: an irrational-looking angle, so rays rarely pass through vertices.</summary>
    private static readonly Vector2 RayDirection = Vector2.FromPolar(1, 0.7853981 * 0.3183);

    /// <summary>Number of times a ray from <paramref name="p"/> crosses the boundary (odd: inside).</summary>
    public int Crossings(Point2 p)
    {
        var b = Bounds;
        var reach = ((b.Width + b.Height + p.DistanceTo(b.Center)) * 2) + 1;
        var ray = Curve2.Segment(p, p + (RayDirection * reach));
        var tol = 1e-12 * reach;
        var hits = new List<Point2>();
        foreach (var piece in Pieces)
        {
            foreach (var x in CurveIntersections.Intersect(piece, ray, tol))
            {
                if (!hits.Any(h => h.DistanceTo(x) <= tol * 8))
                {
                    hits.Add(x);
                }
            }
        }

        return hits.Count;
    }

    /// <summary>True when <paramref name="p"/> lies inside the boundary (points on it may go either way).</summary>
    public bool Contains(Point2 p) => Bounds.Contains(p) && Crossings(p) % 2 == 1;

    private static bool IsNear(Point2 p, Point2? q, double tol) => q is { } v && p.DistanceTo(v) <= tol;

    /// <summary>Twice the signed area swept from <paramref name="o"/> by one piece: ∮ (P − O) × dP.</summary>
    private static double Twice(Curve2 piece, Point2 o)
    {
        switch (piece.Kind)
        {
            case CurveKind.Segment:
                return (piece.Start - o).Cross(piece.End - o);
            case CurveKind.Arc:
            case CurveKind.Circle:
                {
                    // P(θ) = C + r(cos θ, sin θ): ∫ (C − O) × P' dθ + r² Δθ.
                    var arc = piece.Arc;
                    var chord = piece.Kind == CurveKind.Circle ? Vector2.Zero : piece.End - piece.Start;
                    return (arc.Center - o).Cross(chord) + (arc.Radius * arc.Radius * arc.Sweep);
                }

            default:
                {
                    // P(t) = C + M cos t + m sin t: ∫ (C − O) × P' dt + (M × m) Δt.
                    var e = piece.Ellipse;
                    var chord = e.IsFull ? Vector2.Zero : e.EndPoint - e.StartPoint;
                    return (e.Center - o).Cross(chord) + (e.MajorAxis.Cross(e.MinorAxis) * e.Sweep);
                }
        }
    }
}
