namespace AxisCAD.Geometry;

/// <summary>Helpers on single curve pieces shared by regions, boundaries and images.</summary>
public static class CurveOps
{
    /// <summary>True when some point of <paramref name="curve"/> lies inside or on <paramref name="box"/>.</summary>
    public static bool IntersectsBounds(Curve2 curve, Bounds2 box, double linearTolerance)
    {
        if (box.IsEmpty)
        {
            return false;
        }

        switch (curve.Kind)
        {
            case CurveKind.Segment:
                return Intersections.SegmentIntersectsBounds(curve.Start, curve.End, box);
            case CurveKind.Circle:
                return Intersections.CircleCurveIntersectsBounds(curve.Arc.Center, curve.Arc.Radius, box);
            case CurveKind.Arc:
                return Intersections.ArcIntersectsBounds(curve.Arc, box, linearTolerance);
            default:
                if (box.Contains(curve.Start))
                {
                    return true;
                }

                var c = box.Corners().ToArray();
                for (var i = 0; i < 4; i++)
                {
                    if (CurveIntersections.Intersect(curve, Curve2.Segment(c[i], c[(i + 1) % 4]), linearTolerance).Count > 0)
                    {
                        return true;
                    }
                }

                return false;
        }
    }

    /// <summary>
    /// The image of <paramref name="curve"/> under a similarity (uniform scale, rotation, mirror, move). Arcs keep their
    /// exact end points; a mirror reverses the turning direction of arcs and elliptical arcs. Throws
    /// <see cref="NotSupportedException"/> for other transforms (arcs would become ellipses).
    /// </summary>
    public static Curve2 TransformSimilar(Curve2 curve, Transform2 t)
    {
        if (!t.TryGetUniformScale(1e-12, out var s))
        {
            throw new NotSupportedException("Curved boundaries can only be transformed by uniform scale, rotation, mirror or move.");
        }

        switch (curve.Kind)
        {
            case CurveKind.Segment:
                return Curve2.Segment(t.Apply(curve.Start), t.Apply(curve.End));
            case CurveKind.Circle:
                return Curve2.Circle(t.Apply(curve.Arc.Center), curve.Arc.Radius * s);
            case CurveKind.Arc:
                {
                    var a = curve.Arc;
                    var center = t.Apply(a.Center);
                    var start = t.Apply(curve.Start);
                    var sweep = t.IsMirroring ? -a.Sweep : a.Sweep;
                    return Curve2.FromArc(new Arc2(center, a.Radius * s, (start - center).Angle, sweep), start, t.Apply(curve.End));
                }

            default:
                {
                    // A mirror maps the point at parameter θ to the point at −θ of the image ellipse.
                    var e = curve.Ellipse;
                    var image = e with { Center = t.Apply(e.Center), MajorAxis = t.Apply(e.MajorAxis) };
                    if (t.IsMirroring && !e.IsFull)
                    {
                        image = image with { StartParam = -e.StartParam, Sweep = -e.Sweep };
                    }

                    return Curve2.FromEllipse(image);
                }
        }
    }

    /// <summary>
    /// The loop as closed-polyline vertices (bulge = tan(sweep/4), positive counterclockwise), or null when a piece is
    /// an ellipse, which a polyline cannot hold. A whole circle becomes two half arcs.
    /// </summary>
    public static IReadOnlyList<(Point2 Position, double Bulge)>? PolylineVertices(Loop2 loop)
    {
        ArgumentNullException.ThrowIfNull(loop);
        var list = new List<(Point2, double)>();
        foreach (var p in loop.Pieces)
        {
            switch (p.Kind)
            {
                case CurveKind.Segment:
                    list.Add((p.Start, 0));
                    break;
                case CurveKind.Arc:
                    list.Add((p.Start, Math.Tan(p.Arc.Sweep / 4)));
                    break;
                case CurveKind.Circle:
                    {
                        var c = p.Arc.Center;
                        var r = p.Arc.Radius;
                        list.Add((new Point2(c.X + r, c.Y), 1));
                        list.Add((new Point2(c.X - r, c.Y), 1));
                        break;
                    }

                default:
                    return null;
            }
        }

        return list;
    }
}
