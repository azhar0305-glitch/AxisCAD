using System.Collections.Immutable;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>Hatch boundary rules and conversions shared by the entity, HATCH and associativity.</summary>
public static class HatchGeometry
{
    /// <summary>The hatch loop of a closed object (circle, full ellipse, closed polyline), or null with the reason.</summary>
    public static HatchLoop? LoopFrom(Entity entity, out string? error)
    {
        ArgumentNullException.ThrowIfNull(entity);
        error = null;
        switch (entity)
        {
            case CircleEntity c:
                return HatchLoop.FromCurve(Ellipse2.Full(c.Center, new Vector2(c.Radius, 0), 1));
            case EllipseEntity { IsFull: true } el:
                return HatchLoop.FromCurve(Ellipse2.Full(el.Center, el.MajorAxis, el.Ratio)); // normalised start, so equal shapes compare equal
            case PolylineEntity { IsClosed: true } pl:
                {
                    var v = pl.Vertices;
                    if (v.Length > 1 && v[^1].Position == v[0].Position)
                    {
                        v = v.RemoveAt(v.Length - 1); // an explicit closing vertex repeats the first
                    }

                    if (v.Length < 2)
                    {
                        error = "The polyline has too few vertices to enclose an area.";
                        return null;
                    }

                    return new HatchLoop(v);
                }

            case PolylineEntity:
                error = "An open polyline cannot bound a hatch. Close it first.";
                return null;
            default:
                error = $"A {entity.TypeName.ToLowerInvariant()} cannot bound a hatch; use circles, ellipses or closed polylines.";
                return null;
        }
    }

    /// <summary>Validates loops: each closed and simple, none crossing or touching another; pattern not too dense.</summary>
    public static string? Check(IReadOnlyList<HatchLoop> loops, HatchPattern pattern, Tolerance tolerance)
    {
        ArgumentNullException.ThrowIfNull(loops);
        ArgumentNullException.ThrowIfNull(pattern);
        var built = new List<Loop2>(loops.Count);
        foreach (var l in loops)
        {
            var loop = Loop2.TryCreate(l.Pieces(), tolerance.Linear, out var error);
            if (loop is null)
            {
                return "Hatch boundary: " + error;
            }

            if (loop.FindSelfIntersection(tolerance.Linear) is { } x)
            {
                return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"A hatch boundary crosses itself near ({x.X:G6}, {x.Y:G6}).");
            }

            if (!(loop.Area > tolerance.Linear * tolerance.Linear))
            {
                return "A hatch boundary encloses no area.";
            }

            built.Add(loop);
        }

        for (var i = 0; i < built.Count; i++)
        {
            for (var j = i + 1; j < built.Count; j++)
            {
                if (LoopsMeet(built[i], built[j], tolerance.Linear))
                {
                    return "Hatch boundaries cross or touch each other; inner boundaries must lie strictly inside outer ones.";
                }
            }
        }

        if (pattern.HasLines)
        {
            var bounds = built.Aggregate(Bounds2.Empty, (b, l) => b.Union(l.Bounds));
            var diagonal = Math.Sqrt((bounds.Width * bounds.Width) + (bounds.Height * bounds.Height));
            var lines = diagonal / pattern.EffectiveSpacing * (pattern.Kind == HatchPatternKind.Cross ? 2 : 1);
            if (!(lines <= HatchEntity.MaxPatternLines))
            {
                return $"The hatch spacing is too small for this area (over {HatchEntity.MaxPatternLines:N0} lines); increase the spacing or scale.";
            }
        }

        return null;
    }

    private static bool LoopsMeet(Loop2 a, Loop2 b, double tol)
    {
        if (!a.Bounds.Inflate(tol).Intersects(b.Bounds))
        {
            return false;
        }

        foreach (var p in a.Pieces)
        {
            foreach (var q in b.Pieces)
            {
                if (p.Bounds.Inflate(tol).Intersects(q.Bounds)
                    && (CurveIntersections.Intersect(p, q, tol).Count > 0 || q.DistanceTo(p.Start) <= tol || p.DistanceTo(q.Start) <= tol))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Number of times a ray from <paramref name="p"/> crosses the loop (odd = inside).</summary>
    public static int Crossings(Loop2 loop, Point2 p)
    {
        ArgumentNullException.ThrowIfNull(loop);
        return loop.Crossings(p);
    }

    public static bool Inside(IReadOnlyList<Loop2> loops, Point2 p)
    {
        ArgumentNullException.ThrowIfNull(loops);
        var total = 0;
        foreach (var l in loops)
        {
            if (l.Bounds.Contains(p))
            {
                total += Crossings(l, p);
            }
        }

        return total % 2 == 1;
    }
}

/// <summary>Cached drawn geometry and measures of one hatch instance.</summary>
internal sealed class HatchGraphics
{
    private readonly HatchEntity _hatch;
    private readonly List<Loop2> _loops;
    private List<Point2[]>? _lines;

    public HatchGraphics(HatchEntity hatch)
    {
        _hatch = hatch;
        _loops = [.. hatch.Loops.Select(l => Loop2.TryCreate(l.Pieces(), 1e-9, out _)).OfType<Loop2>()];
        Bounds = _loops.Aggregate(Bounds2.Empty, (b, l) => b.Union(l.Bounds));
    }

    public Bounds2 Bounds { get; }

    public IReadOnlyList<Loop2> Loops => _loops;

    public double Area
    {
        get
        {
            var area = 0.0;
            foreach (var l in _loops)
            {
                // Depth = number of other loops containing this one; odd depth is a hole.
                var depth = _loops.Count(o => !ReferenceEquals(o, l) && o.Bounds.Contains(l.Pieces[0].Start) && HatchGeometry.Crossings(o, l.Pieces[0].Start) % 2 == 1);
                area += depth % 2 == 0 ? l.Area : -l.Area;
            }

            return area;
        }
    }

    public IEnumerable<DisplayPart> Parts(CadColor color, LayerId layer)
    {
        if (_loops.Count == 0)
        {
            yield break;
        }

        if (_hatch.Pattern.Kind == HatchPatternKind.Solid)
        {
            yield return new FillPart(_loops, color, layer);
            yield break;
        }

        if (_hatch.Pattern.Kind == HatchPatternKind.Gradient)
        {
            yield return new FillPart(_loops, color, layer) { Gradient = Gradient(_hatch.Pattern, Bounds) };
            yield break;
        }

        foreach (var s in PatternLines())
        {
            yield return new StrokePart(s, false, color, layer);
        }
    }

    /// <summary>
    /// Where a gradient runs (D-050), centred on the hatch: linear and cylinder blends span the extents along the
    /// pattern angle; a radial blend runs from the centre out to the farthest corner of the extents.
    /// </summary>
    public static FillGradient Gradient(HatchPattern pattern, Bounds2 bounds)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        var d = new Vector2(Math.Cos(pattern.Angle), Math.Sin(pattern.Angle));
        var c = bounds.Center;
        if (pattern.Gradient == GradientShape.Radial)
        {
            var radius = bounds.Corners().Max(k => k.DistanceTo(c));
            return new FillGradient(GradientShape.Radial, pattern.GradientColor, c, c + (d * radius));
        }

        var along = bounds.Corners().Select(k => (k - c).Dot(d)).ToArray();
        return new FillGradient(pattern.Gradient, pattern.GradientColor, c + (d * along.Min()), c + (d * along.Max()));
    }

    public double DistanceTo(Point2 p)
    {
        if (Bounds.Contains(p) && HatchGeometry.Inside(_loops, p))
        {
            return 0;
        }

        return _loops.SelectMany(l => l.Pieces).Select(c => c.DistanceTo(p)).DefaultIfEmpty(double.PositiveInfinity).Min();
    }

    public bool Crosses(Bounds2 window, Tolerance tolerance)
    {
        var corners = window.Corners().ToArray();
        var edges = Enumerable.Range(0, 4).Select(i => Curve2.Segment(corners[i], corners[(i + 1) % 4])).ToArray();
        foreach (var piece in _loops.SelectMany(l => l.Pieces))
        {
            if (!piece.Bounds.Intersects(window))
            {
                continue;
            }

            if (window.Contains(piece.Start) || edges.Any(e => CurveIntersections.Intersect(piece, e, tolerance.Linear).Count > 0))
            {
                return true;
            }
        }

        return HatchGeometry.Inside(_loops, window.Center);
    }

    /// <summary>Pattern line segments clipped to the region (even-odd), built once per instance.</summary>
    public IReadOnlyList<Point2[]> PatternLines()
    {
        if (_lines is not null)
        {
            return _lines;
        }

        var lines = new List<Point2[]>();
        var p = _hatch.Pattern;
        if (p.HasLines && _loops.Count > 0 && p.EffectiveSpacing > 0)
        {
            AddFamily(lines, p.Angle, p.EffectiveSpacing, p.Origin);
            if (p.Kind == HatchPatternKind.Cross)
            {
                AddFamily(lines, p.Angle + (Math.PI / 2), p.EffectiveSpacing, p.Origin);
            }
        }

        _lines = lines;
        return lines;
    }

    private void AddFamily(List<Point2[]> output, double angle, double spacing, Point2 origin)
    {
        var d = new Vector2(Math.Cos(angle), Math.Sin(angle));
        var n = d.Perpendicular;
        var corners = Bounds.Corners().ToArray();
        var offs = corners.Select(c => (c - origin).Dot(n)).ToArray();
        var alongs = corners.Select(c => (c - origin).Dot(d)).ToArray();
        var kMin = (long)Math.Ceiling(offs.Min() / spacing);
        var kMax = (long)Math.Floor(offs.Max() / spacing);
        if (kMax - kMin > HatchEntity.MaxPatternLines)
        {
            return;
        }

        var tMin = alongs.Min() - spacing;
        var tMax = alongs.Max() + spacing;
        var pieces = _loops.SelectMany(l => l.Pieces).Select(c =>
        {
            var o = c.Bounds.Corners().Select(q => (q - origin).Dot(n)).ToArray();
            return (Curve: c, Lo: o.Min(), Hi: o.Max());
        }).ToArray();
        var tol = 1e-9 * Math.Max(1, Math.Max(Bounds.Width, Bounds.Height));
        var hits = new List<double>();
        for (var k = kMin; k <= kMax; k++)
        {
            var off = k * spacing;
            var basePoint = origin + (n * off);
            var a = basePoint + (d * tMin);
            var b = basePoint + (d * tMax);
            var line = Curve2.Segment(a, b);
            hits.Clear();
            foreach (var (curve, lo, hi) in pieces)
            {
                if (off < lo - tol || off > hi + tol)
                {
                    continue;
                }

                foreach (var x in CurveIntersections.Intersect(curve, line, tol))
                {
                    hits.Add((x - a).Dot(d));
                }
            }

            hits.Sort();
            // Merge hits at shared vertices (a line through a vertex meets both pieces there).
            var merged = new List<double>(hits.Count);
            foreach (var h in hits)
            {
                if (merged.Count == 0 || h - merged[^1] > tol * 16)
                {
                    merged.Add(h);
                }
            }

            if (merged.Count % 2 == 0)
            {
                for (var i = 0; i + 1 < merged.Count; i += 2)
                {
                    output.Add([a + (d * merged[i]), a + (d * merged[i + 1])]);
                }

                continue;
            }

            // Odd count: the line grazes a vertex or touches a curve. Decide each interval by testing its midpoint.
            double? start = null;
            for (var i = 0; i + 1 < merged.Count; i++)
            {
                var inside = HatchGeometry.Inside(_loops, a + (d * ((merged[i] + merged[i + 1]) / 2)));
                if (inside && start is null)
                {
                    start = merged[i];
                }
                else if (!inside && start is { } s0)
                {
                    output.Add([a + (d * s0), a + (d * merged[i])]);
                    start = null;
                }
            }

            if (start is { } s1)
            {
                output.Add([a + (d * s1), a + (d * merged[^1])]);
            }
        }
    }
}
