using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Input;

/// <summary>
/// An object snap: the exact model point and the kind of geometric feature it came from. Extension and Parallel snaps
/// also give the point their dashed guide starts from.
/// </summary>
public readonly record struct SnapResult(Point2 Point, ObjectSnapModes Kind, Point2? GuideFrom = null)
{
    public string Label => Kind switch
    {
        ObjectSnapModes.Endpoint => "Endpoint",
        ObjectSnapModes.Midpoint => "Midpoint",
        ObjectSnapModes.Center => "Centre",
        ObjectSnapModes.Quadrant => "Quadrant",
        ObjectSnapModes.Intersection => "Intersection",
        ObjectSnapModes.Perpendicular => "Perpendicular",
        ObjectSnapModes.Nearest => "Nearest",
        ObjectSnapModes.Node => "Node",
        ObjectSnapModes.Tangent => "Tangent",
        ObjectSnapModes.Insertion => "Insertion",
        ObjectSnapModes.GeometricCenter => "Geometric centre",
        ObjectSnapModes.ApparentIntersection => "Apparent intersection",
        ObjectSnapModes.Extension => "Extension",
        ObjectSnapModes.Parallel => "Parallel",
        _ => Kind.ToString(),
    };
}

/// <summary>
/// Finds the object snap nearest the cursor within an aperture given in drawing units (the caller converts
/// its pixel aperture with the view scale, so results are the same at every DPI for the same world
/// aperture). Hidden and frozen layers are ignored; locked layers can be snapped to. Candidate ranking:
/// the closest feature wins, ties go to the more specific kind. Extension and Parallel (points along a guide, which
/// would otherwise beat real features) are used only when no feature point is in range, and Nearest only after them.
/// Extension, Parallel and Apparent intersection use the curves in a <see cref="SnapMemory"/> (D-043).
/// </summary>
public static class ObjectSnapper
{
    /// <summary>Upper bound on entities examined for intersections, to keep the cursor responsive.</summary>
    public const int MaxIntersectionCurves = 64;

    public static SnapResult? Find(DrawingState state, Point2 cursor, double aperture, ObjectSnapModes modes, Point2? anchor, Tolerance tolerance) =>
        Find(state, cursor, aperture, modes, anchor, tolerance, null, 0);

    /// <param name="memory">Curves picked up by hovering; updated with what is under the pointer now. Null: none.</param>
    /// <param name="nowMs">A monotonic clock in milliseconds, for the hover delay.</param>
    public static SnapResult? Find(DrawingState state, Point2 cursor, double aperture, ObjectSnapModes modes, Point2? anchor, Tolerance tolerance,
        SnapMemory? memory, long nowMs)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (modes == ObjectSnapModes.None || !(aperture > 0) || !cursor.IsFinite)
        {
            return null;
        }

        var probe = Bounds2.FromCenter(cursor, aperture, aperture);
        var layers = state.Layers.ToDictionary(l => l.Id);
        var best = default(SnapResult?);
        var bestDistance = double.PositiveInfinity;
        var nearCurves = new List<Curve2>();

        void Offer(Point2 p, ObjectSnapModes kind)
        {
            if ((modes & kind) == 0)
            {
                return;
            }

            var d = cursor.DistanceTo(p);
            if (d > aperture)
            {
                return;
            }

            // Strictly closer wins; at equal distance the more specific kind wins (see Priority).
            if (best is null || d < bestDistance - (1e-12 * aperture)
                || (Math.Abs(d - bestDistance) <= 1e-12 * aperture && Priority(kind) < Priority(best.Value.Kind)))
            {
                best = new SnapResult(p, kind);
                bestDistance = d;
            }
        }

        foreach (var e in SpatialIndex.For(state).Query(probe.Inflate(aperture)))
        {
            if (!layers.TryGetValue(e.LayerId, out var layer) || !layer.IsDisplayed)
            {
                continue;
            }

            if (e is PointEntity pt)
            {
                Offer(pt.Location, ObjectSnapModes.Node);
                continue;
            }

            if (e is TextEntity text)
            {
                Offer(text.Position, ObjectSnapModes.Insertion); // the text alignment point
                continue;
            }

            if (e is AttributeDefinitionEntity attribute)
            {
                Offer(attribute.Position, ObjectSnapModes.Insertion);
                continue;
            }

            if (e is TableEntity table)
            {
                Offer(table.Position, ObjectSnapModes.Insertion); // the grid lines snap below
            }

            if (e is InsertEntity insert)
            {
                Offer(insert.Position, ObjectSnapModes.Insertion); // contents snap below
            }

            if (e is PolylineEntity { IsClosed: true } closed && (modes & ObjectSnapModes.GeometricCenter) != 0 && closed.Centroid is { } centroid)
            {
                Offer(centroid, ObjectSnapModes.GeometricCenter);
            }

            if (e is SplineEntity spline)
            {
                // The drawn pieces are only an approximation: offer the true ends (and fit points as nodes), and use
                // the pieces for nearest and intersections only.
                Offer(spline.StartPoint, ObjectSnapModes.Endpoint);
                Offer(spline.EndPoint, ObjectSnapModes.Endpoint);
                foreach (var f in spline.FitPoints)
                {
                    Offer(f, ObjectSnapModes.Node);
                }

                foreach (var c in spline.Curves())
                {
                    if (nearCurves.Count < MaxIntersectionCurves && c.DistanceTo(cursor) <= aperture)
                    {
                        nearCurves.Add(c);
                    }
                }

                continue;
            }

            foreach (var c in e.Curves())
            {
                OfferCurve(c, anchor, Offer);
                if (nearCurves.Count < MaxIntersectionCurves && c.DistanceTo(cursor) <= aperture)
                {
                    nearCurves.Add(c);
                }
            }
        }

        if ((modes & ObjectSnapModes.Intersection) != 0)
        {
            for (var i = 0; i < nearCurves.Count; i++)
            {
                for (var j = i + 1; j < nearCurves.Count; j++)
                {
                    foreach (var p in CurveIntersections.Intersect(nearCurves[i], nearCurves[j], tolerance.Linear))
                    {
                        Offer(p, ObjectSnapModes.Intersection);
                    }
                }
            }
        }

        const ObjectSnapModes guided = ObjectSnapModes.ApparentIntersection | ObjectSnapModes.Extension | ObjectSnapModes.Parallel;
        if (memory is not null && (modes & guided) != 0)
        {
            var hovered = nearCurves.Where(c => c.Kind != CurveKind.Ellipse).OrderBy(c => c.DistanceTo(cursor)).Cast<Curve2?>().FirstOrDefault();
            memory.Observe(hovered, anchor, nowMs);
        }

        var acquired = memory?.Acquired ?? [];
        if ((modes & ObjectSnapModes.ApparentIntersection) != 0)
        {
            var candidates = nearCurves.Concat(acquired).Where(c => c.Kind != CurveKind.Ellipse).Distinct().ToList();
            for (var i = 0; i < candidates.Count; i++)
            {
                for (var j = i + 1; j < candidates.Count; j++)
                {
                    foreach (var p in ExtendedIntersections(candidates[i], candidates[j]))
                    {
                        Offer(p, ObjectSnapModes.ApparentIntersection);
                    }
                }
            }
        }

        if (best is null && acquired.Count > 0 && (modes & (ObjectSnapModes.Extension | ObjectSnapModes.Parallel)) != 0)
        {
            var guide = default(SnapResult?);
            var guideDistance = aperture;
            void OfferGuide(Point2 p, ObjectSnapModes kind, Point2? from)
            {
                var d = cursor.DistanceTo(p);
                if ((modes & kind) != 0 && d <= guideDistance)
                {
                    guide = new SnapResult(p, kind, from);
                    guideDistance = d;
                }
            }

            foreach (var c in acquired)
            {
                foreach (var (p, from) in ExtensionPoints(c, cursor))
                {
                    OfferGuide(p, ObjectSnapModes.Extension, from);
                }

                if (anchor is { } a && ParallelPoint(c, a, cursor, aperture) is { } parallel)
                {
                    OfferGuide(parallel, ObjectSnapModes.Parallel, a);
                }
            }

            best = guide;
        }

        if (best is null && (modes & ObjectSnapModes.Nearest) != 0)
        {
            // Nearest only as a last resort, so it never hides an endpoint or intersection.
            var nearest = nearCurves.Select(c => c.ClosestPoint(cursor)).OrderBy(cursor.DistanceTo).FirstOrDefault();
            if (nearCurves.Count > 0 && cursor.DistanceTo(nearest) <= aperture)
            {
                best = new SnapResult(nearest, ObjectSnapModes.Nearest);
            }
        }

        return best;
    }

    /// <summary>Tie-break order at the same location: lower is preferred.</summary>
    public static int Priority(ObjectSnapModes kind) => kind switch
    {
        ObjectSnapModes.Endpoint => 0,
        ObjectSnapModes.Intersection => 1,
        ObjectSnapModes.Midpoint => 2,
        ObjectSnapModes.Center => 3,
        ObjectSnapModes.Quadrant => 4,
        ObjectSnapModes.Node => 5,
        ObjectSnapModes.Insertion => 6,
        ObjectSnapModes.ApparentIntersection => 7,
        ObjectSnapModes.GeometricCenter => 8,
        ObjectSnapModes.Perpendicular => 9,
        ObjectSnapModes.Tangent => 10,
        _ => 11,
    };

    /// <summary>
    /// Where two lines, arcs or circles cross when lines are taken as infinite and arcs as full circles (Apparent
    /// intersection). Parallel lines and circles that do not meet give nothing.
    /// </summary>
    public static IEnumerable<Point2> ExtendedIntersections(Curve2 a, Curve2 b)
    {
        if (a.Kind == CurveKind.Ellipse || b.Kind == CurveKind.Ellipse)
        {
            return [];
        }

        if (a.Kind == CurveKind.Segment && b.Kind == CurveKind.Segment)
        {
            return LineLine(a.Start, a.End - a.Start, b.Start, b.End - b.Start);
        }

        if (a.Kind == CurveKind.Segment)
        {
            return LineCircle(a.Start, a.End - a.Start, b.Arc.Center, b.Arc.Radius);
        }

        if (b.Kind == CurveKind.Segment)
        {
            return LineCircle(b.Start, b.End - b.Start, a.Arc.Center, a.Arc.Radius);
        }

        return CircleCircle(a.Arc.Center, a.Arc.Radius, b.Arc.Center, b.Arc.Radius);
    }

    /// <summary>
    /// The pointer's projection onto the continuation of a line beyond either end, or onto the rest of an arc's circle
    /// (Extension). Each result carries the end its guide starts from (null for an arc, whose guide is not straight).
    /// </summary>
    public static IEnumerable<(Point2 Point, Point2? From)> ExtensionPoints(Curve2 c, Point2 cursor)
    {
        if (c.Kind == CurveKind.Segment)
        {
            var d = c.End - c.Start;
            var lengthSquared = d.LengthSquared;
            if (lengthSquared > 0)
            {
                var t = (cursor - c.Start).Dot(d) / lengthSquared;
                if (t > 1)
                {
                    yield return (c.Start + (d * t), c.End);
                }
                else if (t < 0)
                {
                    yield return (c.Start + (d * t), c.Start);
                }
            }

            yield break;
        }

        if (c.Kind == CurveKind.Arc && (cursor - c.Arc.Center).TryNormalize(0, out var u) && !c.Arc.ContainsAngle(u.Angle))
        {
            yield return (c.Arc.Center + (u * c.Arc.Radius), null);
        }
    }

    /// <summary>
    /// The pointer's projection onto the line through <paramref name="anchor"/> parallel to a straight curve, when the
    /// pointer is within <paramref name="aperture"/> of it and far enough from the anchor for a direction (Parallel).
    /// </summary>
    public static Point2? ParallelPoint(Curve2 c, Point2 anchor, Point2 cursor, double aperture)
    {
        if (c.Kind != CurveKind.Segment || !(c.End - c.Start).TryNormalize(0, out var u))
        {
            return null;
        }

        var d = cursor - anchor;
        if (!(d.Length > aperture) || Math.Abs(d.Cross(u)) > aperture)
        {
            return null;
        }

        return anchor + (u * d.Dot(u));
    }

    private static IEnumerable<Point2> LineLine(Point2 p, Vector2 u, Point2 q, Vector2 v)
    {
        var denominator = u.Cross(v);
        if (Math.Abs(denominator) <= 1e-12 * u.Length * v.Length)
        {
            yield break;
        }

        yield return p + (u * ((q - p).Cross(v) / denominator));
    }

    private static IEnumerable<Point2> LineCircle(Point2 p, Vector2 u, Point2 centre, double radius)
    {
        var lengthSquared = u.LengthSquared;
        if (!(lengthSquared > 0))
        {
            yield break;
        }

        var foot = p + (u * ((centre - p).Dot(u) / lengthSquared));
        var h2 = (radius * radius) - (centre - foot).LengthSquared;
        if (h2 < -1e-12 * radius * radius)
        {
            yield break;
        }

        var along = u / Math.Sqrt(lengthSquared) * Math.Sqrt(Math.Max(0, h2));
        yield return foot + along;
        if (along.Length > 0)
        {
            yield return foot - along;
        }
    }

    private static IEnumerable<Point2> CircleCircle(Point2 c1, double r1, Point2 c2, double r2)
    {
        var d = c2 - c1;
        var distance = d.Length;
        if (!(distance > 0) || distance > r1 + r2 || distance < Math.Abs(r1 - r2))
        {
            yield break;
        }

        var a = ((r1 * r1) - (r2 * r2) + (distance * distance)) / (2 * distance);
        var h = Math.Sqrt(Math.Max(0, (r1 * r1) - (a * a)));
        var unit = d / distance;
        var mid = c1 + (unit * a);
        var normal = new Vector2(-unit.Y, unit.X);
        yield return mid + (normal * h);
        if (h > 0)
        {
            yield return mid - (normal * h);
        }
    }

    private static void OfferCurve(Curve2 c, Point2? anchor, Action<Point2, ObjectSnapModes> offer)
    {
        if (!c.IsClosed)
        {
            offer(c.Start, ObjectSnapModes.Endpoint);
            offer(c.End, ObjectSnapModes.Endpoint);
            offer(c.MidPoint, ObjectSnapModes.Midpoint);
        }

        if (c.Kind == CurveKind.Ellipse)
        {
            offer(c.Ellipse.Center, ObjectSnapModes.Center);
            foreach (var q in c.Ellipse.AxisPoints())
            {
                offer(q, ObjectSnapModes.Quadrant); // axis ends
            }
        }
        else if (c.Kind != CurveKind.Segment)
        {
            offer(c.Arc.Center, ObjectSnapModes.Center);
            foreach (var q in c.Arc.AxisExtrema())
            {
                offer(q, ObjectSnapModes.Quadrant);
            }
        }

        if (anchor is { } a)
        {
            foreach (var foot in PerpendicularFeet(c, a))
            {
                offer(foot, ObjectSnapModes.Perpendicular);
            }

            foreach (var touch in TangentPoints(c, a))
            {
                offer(touch, ObjectSnapModes.Tangent);
            }
        }
    }

    /// <summary>Points on a circle, arc or ellipse where a line from <paramref name="from"/> just touches it.</summary>
    public static IEnumerable<Point2> TangentPoints(Curve2 c, Point2 from)
    {
        if (c.Kind == CurveKind.Segment)
        {
            yield break;
        }

        if (c.Kind == CurveKind.Ellipse)
        {
            var e = c.Ellipse;
            foreach (var t in e.TangentParams(from).Where(t => e.ContainsParam(t)))
            {
                yield return e.PointAtParam(t);
            }

            yield break;
        }

        var arc = c.Arc;
        var toFrom = from - arc.Center;
        var d = toFrom.Length;
        if (!(d > arc.Radius * (1 + 1e-12)))
        {
            yield break; // on or inside the circle: no tangent line from here
        }

        var beta = Math.Acos(arc.Radius / d);
        var u = toFrom / d;
        foreach (var dir in new[] { u.Rotate(beta), u.Rotate(-beta) })
        {
            var p = arc.Center + (dir * arc.Radius);
            if (c.Kind == CurveKind.Circle || arc.ContainsAngle(dir.Angle))
            {
                yield return p;
            }
        }
    }

    /// <summary>Points on the curve where a line from <paramref name="from"/> meets it at a right angle.</summary>
    public static IEnumerable<Point2> PerpendicularFeet(Curve2 c, Point2 from)
    {
        if (c.Kind == CurveKind.Segment)
        {
            var t = c.ParameterOf(from);
            if (t is >= 0 and <= 1)
            {
                yield return c.PointAt(t);
            }

            yield break;
        }

        if (c.Kind == CurveKind.Ellipse)
        {
            var e = c.Ellipse;
            foreach (var t in e.PerpendicularParams(from).Where(t => e.ContainsParam(t)))
            {
                yield return e.PointAtParam(t);
            }

            yield break;
        }

        var radial = from - c.Arc.Center;
        if (!radial.TryNormalize(0, out var u))
        {
            yield break;
        }

        foreach (var p in new[] { c.Arc.Center + (u * c.Arc.Radius), c.Arc.Center - (u * c.Arc.Radius) })
        {
            if (c.Kind == CurveKind.Circle || c.Arc.ContainsAngle((p - c.Arc.Center).Angle))
            {
                yield return p;
            }
        }
    }
}
