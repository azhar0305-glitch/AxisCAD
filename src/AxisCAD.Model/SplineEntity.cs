using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// A B-spline curve (D-046): degree, control points and knot vector, optionally rational (<see cref="Weights"/>).
/// The curve runs over the knot domain [Knots[Degree], Knots[ControlPoints.Length]]. A spline made through points
/// keeps them in <see cref="FitPoints"/>; editing a fit point fits the curve again (<see cref="SplineFit"/>).
/// Display, picking and snapping use a cached polyline approximation within <see cref="ChordTolerance"/> of the curve.
/// </summary>
public sealed record SplineEntity : Entity
{
    public const int MaxDegree = 11;
    public const int MaxControlPoints = 100_000;

    private static readonly ConditionalWeakTable<SplineEntity, Point2[]> Tessellations = new();

    public SplineEntity(EntityId id, LayerId layerId, int degree, ImmutableArray<Point2> controlPoints, ImmutableArray<double> knots)
        : base(id, layerId)
    {
        Degree = degree;
        ControlPoints = controlPoints.IsDefault ? [] : controlPoints;
        Knots = knots.IsDefault ? [] : knots;
    }

    public int Degree { get; init; }

    public ImmutableArray<Point2> ControlPoints { get; init; }

    public ImmutableArray<double> Knots { get; init; }

    /// <summary>One weight per control point; empty when every weight is 1 (non-rational).</summary>
    public ImmutableArray<double> Weights { get; init; } = [];

    /// <summary>The points the curve was fitted through (empty when drawn by control vertices or imported).</summary>
    public ImmutableArray<Point2> FitPoints { get; init; } = [];

    public override string TypeName => "Spline";

    public double DomainStart => Knots[Degree];

    public double DomainEnd => Knots[ControlPoints.Length];

    public Point2 StartPoint => Evaluate(DomainStart);

    public Point2 EndPoint => Evaluate(DomainEnd);

    public bool IsClosed => StartPoint.DistanceTo(EndPoint) <= 1e-9 * Math.Max(1, Size);

    public bool IsRational => !Weights.IsEmpty;

    /// <summary>Largest distance between the drawn approximation and the curve.</summary>
    public double ChordTolerance => Math.Max(Size * 1e-5, 1e-9);

    private double Size
    {
        get
        {
            var b = Bounds2.Empty;
            foreach (var p in ControlPoints)
            {
                b = b.Include(p);
            }

            return b.IsEmpty ? 0 : Math.Max(b.Width, b.Height);
        }
    }

    /// <summary>The approximating polyline, start to end.</summary>
    public IReadOnlyList<Point2> Points => Tessellations.GetValue(this, static s => s.Tessellate());

    public double Length
    {
        get
        {
            var pts = Points;
            var sum = 0.0;
            for (var i = 1; i < pts.Count; i++)
            {
                sum += pts[i - 1].DistanceTo(pts[i]);
            }

            return sum;
        }
    }

    public override Bounds2 Bounds => Points.Aggregate(Bounds2.Empty, (b, p) => b.Include(p));

    public override string? Validate(Tolerance tolerance)
    {
        var n = ControlPoints.Length;
        if (Degree < 1 || Degree > MaxDegree)
        {
            return $"A spline's degree must be 1–{MaxDegree}.";
        }

        if (n < Degree + 1 || n > MaxControlPoints)
        {
            return $"A spline of degree {Degree} needs {Degree + 1}–{MaxControlPoints} control points.";
        }

        if (Knots.Length != n + Degree + 1)
        {
            return "A spline's knot count must be its control point count + degree + 1.";
        }

        for (var i = 0; i < Knots.Length; i++)
        {
            if (!double.IsFinite(Knots[i]) || (i > 0 && Knots[i] < Knots[i - 1]))
            {
                return "A spline's knots must be finite and never decrease.";
            }
        }

        if (!(DomainEnd > DomainStart))
        {
            return "A spline's knot domain is empty.";
        }

        if (!Weights.IsEmpty && (Weights.Length != n || Weights.Any(w => !double.IsFinite(w) || w <= 0)))
        {
            return "A spline needs one positive weight per control point.";
        }

        foreach (var p in ControlPoints.Concat(FitPoints))
        {
            if (CheckFinite(p, "Spline point") is { } e)
            {
                return e;
            }
        }

        if (Size <= tolerance.Linear)
        {
            return "A spline must not have zero size.";
        }

        return null;
    }

    /// <summary>The point at parameter <paramref name="t"/> (clamped to the domain), by de Boor's algorithm.</summary>
    public Point2 Evaluate(double t)
    {
        var p = Degree;
        var n = ControlPoints.Length;
        t = Math.Clamp(t, DomainStart, DomainEnd);
        var k = p;
        while (k < n - 1 && t >= Knots[k + 1])
        {
            k++;
        }

        Span<double> x = stackalloc double[p + 1];
        Span<double> y = stackalloc double[p + 1];
        Span<double> w = stackalloc double[p + 1];
        for (var j = 0; j <= p; j++)
        {
            var i = k - p + j;
            var wi = Weights.IsEmpty ? 1 : Weights[i];
            x[j] = ControlPoints[i].X * wi;
            y[j] = ControlPoints[i].Y * wi;
            w[j] = wi;
        }

        for (var r = 1; r <= p; r++)
        {
            for (var j = p; j >= r; j--)
            {
                var i = k - p + j;
                var denom = Knots[i + p - r + 1] - Knots[i];
                var a = denom == 0 ? 0 : (t - Knots[i]) / denom;
                x[j] = ((1 - a) * x[j - 1]) + (a * x[j]);
                y[j] = ((1 - a) * y[j - 1]) + (a * y[j]);
                w[j] = ((1 - a) * w[j - 1]) + (a * w[j]);
            }
        }

        return new Point2(x[p] / w[p], y[p] / w[p]);
    }

    private Point2[] Tessellate()
    {
        var tol = ChordTolerance;
        var result = new List<Point2> { Evaluate(DomainStart) };
        for (var k = Degree; k < ControlPoints.Length; k++)
        {
            double a = Knots[k], b = Knots[k + 1];
            if (!(b > a))
            {
                continue;
            }

            // At least four pieces per span, then halve where the curve leaves the chord by more than the tolerance.
            const int Pieces = 4;
            for (var i = 0; i < Pieces; i++)
            {
                var t0 = a + ((b - a) * i / Pieces);
                var t1 = a + ((b - a) * (i + 1) / Pieces);
                Refine(t0, Evaluate(t0), t1, Evaluate(t1), tol, 0, result);
            }
        }

        return [.. result];
    }

    private void Refine(double t0, Point2 p0, double t1, Point2 p1, double tol, int depth, List<Point2> output)
    {
        var tm = (t0 + t1) / 2;
        var pm = Evaluate(tm);
        if (depth < 10 && Intersections.DistanceToSegment(pm, p0, p1) > tol)
        {
            Refine(t0, p0, tm, pm, tol, depth + 1, output);
            Refine(tm, pm, t1, p1, tol, depth + 1, output);
            return;
        }

        output.Add(p1);
    }

    public override double DistanceTo(Point2 p)
    {
        var pts = Points;
        var best = double.PositiveInfinity;
        for (var i = 1; i < pts.Count; i++)
        {
            best = Math.Min(best, Intersections.DistanceToSegment(p, pts[i - 1], pts[i]));
        }

        return best;
    }

    public override bool Crosses(Bounds2 window, Tolerance tolerance)
    {
        var pts = Points;
        for (var i = 1; i < pts.Count; i++)
        {
            if (Intersections.SegmentIntersectsBounds(pts[i - 1], pts[i], window))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Affine transforms map a B-spline exactly by mapping its control (and fit) points.</summary>
    public override Entity Transform(Transform2 transform) => this with
    {
        ControlPoints = [.. ControlPoints.Select(transform.Apply)],
        FitPoints = [.. FitPoints.Select(transform.Apply)],
    };

    /// <summary>The approximating segments (snapping, cutting edges and linetype drawing use these).</summary>
    public override IEnumerable<Curve2> Curves()
    {
        var pts = Points;
        for (var i = 1; i < pts.Count; i++)
        {
            if (pts[i] != pts[i - 1])
            {
                yield return Curve2.Segment(pts[i - 1], pts[i]);
            }
        }
    }

    public bool Equals(SplineEntity? other) =>
        other is not null && base.Equals(other) && Degree == other.Degree && ControlPoints.SequenceEqual(other.ControlPoints)
        && Knots.SequenceEqual(other.Knots) && Weights.SequenceEqual(other.Weights) && FitPoints.SequenceEqual(other.FitPoints);

    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Degree, ControlPoints.Length, Knots.Length, FitPoints.Length);
}

/// <summary>Building splines: through fit points (C2 cubic) or from control vertices (clamped or periodic).</summary>
public static class SplineFit
{
    /// <summary>
    /// A C2 cubic through <paramref name="fit"/> with chord-length parameters, natural ends when open, periodic when
    /// <paramref name="closed"/>. Each piece is stored in Bézier form (interior knots of multiplicity 3), so the
    /// result is exact and any program that reads B-splines reads it. Null when fewer than 2 distinct points.
    /// </summary>
    public static SplineEntity? ThroughPoints(EntityId id, LayerId layer, IReadOnlyList<Point2> fit, bool closed)
    {
        ArgumentNullException.ThrowIfNull(fit);
        var pts = new List<Point2>();
        foreach (var p in fit)
        {
            if (pts.Count == 0 || pts[^1] != p)
            {
                pts.Add(p);
            }
        }

        if (closed && pts.Count > 1 && pts[0] == pts[^1])
        {
            pts.RemoveAt(pts.Count - 1);
        }

        if (pts.Count < 2 || (closed && pts.Count < 3))
        {
            return null;
        }

        var m = closed ? pts.Count : pts.Count - 1; // pieces
        var h = new double[m];
        for (var i = 0; i < m; i++)
        {
            h[i] = pts[i].DistanceTo(pts[(i + 1) % pts.Count]);
        }

        var dx = Derivatives(pts.Select(p => p.X).ToArray(), h, closed);
        var dy = Derivatives(pts.Select(p => p.Y).ToArray(), h, closed);
        var control = new List<Point2>();
        var knots = new List<double> { 0, 0, 0, 0 };
        var u = 0.0;
        for (var i = 0; i < m; i++)
        {
            var j = (i + 1) % pts.Count;
            var a = pts[i];
            var b = pts[j];
            if (i == 0)
            {
                control.Add(a);
            }

            control.Add(new Point2(a.X + (h[i] / 3 * dx[i]), a.Y + (h[i] / 3 * dy[i])));
            control.Add(new Point2(b.X - (h[i] / 3 * dx[j]), b.Y - (h[i] / 3 * dy[j])));
            control.Add(b);
            u += h[i];
            knots.AddRange(i == m - 1 ? [u, u, u, u] : [u, u, u]);
        }

        var fitPoints = closed ? pts.Append(pts[0]) : pts;
        return new SplineEntity(id, layer, 3, [.. control], [.. knots]) { FitPoints = [.. fitPoints] };
    }

    /// <summary>The same spline fitted again through new fit points (keeps open or closed).</summary>
    public static SplineEntity? Refit(SplineEntity s, IReadOnlyList<Point2> fit)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(fit);
        var closed = s.FitPoints.Length > 2 && s.FitPoints[0] == s.FitPoints[^1];
        if (closed)
        {
            // The first and last fit points are one point: keep them together.
            var list = fit.ToList();
            if (list[0] != s.FitPoints[0])
            {
                list[^1] = list[0];
            }
            else
            {
                list[0] = list[^1];
            }

            fit = list;
        }

        return ThroughPoints(s.Id, s.LayerId, fit, closed) is { } r ? r with { Color = s.Color } : null;
    }

    /// <summary>
    /// A spline with the given control vertices: clamped (passes through the first and last) when open; periodic
    /// (smooth all round) when <paramref name="closed"/>. Degree 3, or less when there are few vertices.
    /// </summary>
    public static SplineEntity? FromControlVertices(EntityId id, LayerId layer, IReadOnlyList<Point2> vertices, bool closed)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        var n = vertices.Count;
        if (n < 2 || (closed && n < 3))
        {
            return null;
        }

        var p = Math.Min(3, closed ? n - 1 : n - 1);
        if (!closed)
        {
            var knots = new List<double>();
            for (var i = 0; i <= p; i++)
            {
                knots.Add(0);
            }

            var interior = n - p - 1;
            for (var i = 1; i <= interior; i++)
            {
                knots.Add(i);
            }

            for (var i = 0; i <= p; i++)
            {
                knots.Add(interior + 1);
            }

            return new SplineEntity(id, layer, p, [.. vertices], [.. knots]);
        }

        var wrapped = vertices.Concat(vertices.Take(p)).ToList();
        var uniform = Enumerable.Range(0, wrapped.Count + p + 1).Select(i => (double)i).ToList();
        return new SplineEntity(id, layer, p, [.. wrapped], [.. uniform]);
    }

    /// <summary>First derivatives at the points of a C2 cubic interpolant (natural ends, or periodic).</summary>
    private static double[] Derivatives(double[] v, double[] h, bool closed)
    {
        var n = v.Length;
        var m = h.Length;

        // Unknown second derivatives M at the points; solve the standard tridiagonal (or cyclic) system.
        var M = new double[n];
        if (closed)
        {
            var a = new double[n];
            var b = new double[n];
            var c = new double[n];
            var r = new double[n];
            for (var i = 0; i < n; i++)
            {
                var hp = h[(i - 1 + n) % n];
                var hn = h[i];
                a[i] = hp;
                b[i] = 2 * (hp + hn);
                c[i] = hn;
                r[i] = 6 * (((v[(i + 1) % n] - v[i]) / hn) - ((v[i] - v[(i - 1 + n) % n]) / hp));
            }

            M = SolveCyclic(a, b, c, r);
        }
        else if (n > 2)
        {
            var size = n - 2;
            var a = new double[size];
            var b = new double[size];
            var c = new double[size];
            var r = new double[size];
            for (var k = 0; k < size; k++)
            {
                var i = k + 1;
                a[k] = h[i - 1];
                b[k] = 2 * (h[i - 1] + h[i]);
                c[k] = h[i];
                r[k] = 6 * (((v[i + 1] - v[i]) / h[i]) - ((v[i] - v[i - 1]) / h[i - 1]));
            }

            var inner = SolveTridiagonal(a, b, c, r);
            for (var k = 0; k < size; k++)
            {
                M[k + 1] = inner[k];
            }
        }

        var d = new double[n];
        for (var i = 0; i < m; i++)
        {
            var j = (i + 1) % n;
            var slope = (v[j] - v[i]) / h[i];
            d[i] = slope - (h[i] * ((2 * M[i]) + M[j]) / 6);
            if (!closed && i == m - 1)
            {
                d[j] = slope + (h[i] * (M[i] + (2 * M[j])) / 6);
            }
        }

        return d;
    }

    private static double[] SolveTridiagonal(double[] a, double[] b, double[] c, double[] r)
    {
        var n = b.Length;
        var cp = new double[n];
        var rp = new double[n];
        cp[0] = c[0] / b[0];
        rp[0] = r[0] / b[0];
        for (var i = 1; i < n; i++)
        {
            var m = b[i] - (a[i] * cp[i - 1]);
            cp[i] = c[i] / m;
            rp[i] = (r[i] - (a[i] * rp[i - 1])) / m;
        }

        var x = new double[n];
        x[n - 1] = rp[n - 1];
        for (var i = n - 2; i >= 0; i--)
        {
            x[i] = rp[i] - (cp[i] * x[i + 1]);
        }

        return x;
    }

    /// <summary>Cyclic tridiagonal system (Sherman–Morrison): a[0] couples to the last unknown, c[n-1] to the first.</summary>
    private static double[] SolveCyclic(double[] a, double[] b, double[] c, double[] r)
    {
        var n = b.Length;
        if (n == 3)
        {
            // Every row touches all three unknowns: solve directly.
            var full = new double[3, 3] { { b[0], c[0], a[0] }, { a[1], b[1], c[1] }, { c[2], a[2], b[2] } };
            return SolveDense(full, r);
        }

        var gamma = -b[0];
        var bb = (double[])b.Clone();
        bb[0] = b[0] - gamma;
        bb[n - 1] = b[n - 1] - (c[n - 1] * a[0] / gamma);
        var x = SolveTridiagonal(a, bb, c, r);
        var u = new double[n];
        u[0] = gamma;
        u[n - 1] = c[n - 1];
        var z = SolveTridiagonal(a, bb, c, u);
        var fact = (x[0] + (a[0] * x[n - 1] / gamma)) / (1 + z[0] + (a[0] * z[n - 1] / gamma));
        for (var i = 0; i < n; i++)
        {
            x[i] -= fact * z[i];
        }

        return x;
    }

    private static double[] SolveDense(double[,] m, double[] r)
    {
        var n = r.Length;
        var a = (double[,])m.Clone();
        var x = (double[])r.Clone();
        for (var col = 0; col < n; col++)
        {
            var pivot = col;
            for (var row = col + 1; row < n; row++)
            {
                if (Math.Abs(a[row, col]) > Math.Abs(a[pivot, col]))
                {
                    pivot = row;
                }
            }

            for (var k = 0; k < n; k++)
            {
                (a[col, k], a[pivot, k]) = (a[pivot, k], a[col, k]);
            }

            (x[col], x[pivot]) = (x[pivot], x[col]);
            for (var row = col + 1; row < n; row++)
            {
                var f = a[row, col] / a[col, col];
                for (var k = col; k < n; k++)
                {
                    a[row, k] -= f * a[col, k];
                }

                x[row] -= f * x[col];
            }
        }

        for (var row = n - 1; row >= 0; row--)
        {
            for (var k = row + 1; k < n; k++)
            {
                x[row] -= a[row, k] * x[k];
            }

            x[row] /= a[row, row];
        }

        return x;
    }
}
