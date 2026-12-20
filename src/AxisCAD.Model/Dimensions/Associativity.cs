using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// Keeps associative dimensions on their source objects (ANN-02). Runs inside every transaction commit, after the
/// edit and before validation, so a dimension and its sources always change in the same undo step. A dimension
/// whose source is erased, or no longer has the referenced feature, becomes detached: it keeps its last geometry
/// and stops following, and its value still matches what it shows.
/// </summary>
public static class Associativity
{
    /// <summary>Re-evaluates associative dimensions that are touched or depend on touched entities (all when null).</summary>
    public static DrawingState Update(DrawingState state, IReadOnlySet<EntityId>? touched, ICollection<EntityId>? changed = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (touched is { Count: 0 })
        {
            return state;
        }

        Dictionary<EntityId, Entity>? updates = null;
        foreach (var e in state.Entities.Values)
        {
            Entity next;
            if (e is DimensionEntity { IsAssociative: true } d)
            {
                if (touched is not null && !touched.Contains(d.Id) && !Depends(d, touched))
                {
                    continue;
                }

                next = Reevaluate(d, state);
            }
            else if (e is HatchEntity { IsAssociative: true } h)
            {
                var sourceTouched = touched is null || h.Boundaries.Any(touched.Contains);
                if (!sourceTouched && !touched!.Contains(h.Id))
                {
                    continue;
                }

                next = ReevaluateHatch(h, state, sourceTouched);
            }
            else
            {
                continue;
            }

            if (!ReferenceEquals(next, e))
            {
                (updates ??= [])[e.Id] = next;
            }
        }

        if (updates is null)
        {
            return state;
        }

        var builder = state.Entities.ToBuilder();
        foreach (var (id, e) in updates)
        {
            builder[id] = e;
            changed?.Add(id);
        }

        return state with { Entities = builder.ToImmutable() };
    }

    /// <summary>
    /// An associative hatch rebuilt from its source boundaries. When a source changed, the hatch adopts the new loops,
    /// or detaches (keeping its last loops) if a source is gone or the loops are no longer a valid region. When only
    /// the hatch itself was edited and its loops no longer match the sources, it detaches.
    /// </summary>
    public static HatchEntity ReevaluateHatch(HatchEntity h, DrawingState state, bool sourceTouched)
    {
        ArgumentNullException.ThrowIfNull(h);
        ArgumentNullException.ThrowIfNull(state);
        if (!h.IsAssociative)
        {
            return h;
        }

        var loops = new List<HatchLoop>(h.Boundaries.Length);
        foreach (var id in h.Boundaries)
        {
            if (!state.Entities.TryGetValue(id, out var source) || HatchGeometry.LoopFrom(source, out _) is not { } loop)
            {
                return Detach(h);
            }

            loops.Add(loop);
        }

        if (loops.SequenceEqual(h.Loops))
        {
            return h;
        }

        if (!sourceTouched)
        {
            return Detach(h);
        }

        var next = h with { Loops = [.. loops] };
        return next.Validate(Tolerance.Default) is null ? next : Detach(h);
    }

    private static HatchEntity Detach(HatchEntity h) => h with { IsDetached = true, Boundaries = [] };

    private static bool Depends(DimensionEntity d, IReadOnlySet<EntityId> touched) =>
        (d.Ref1 is { } a && touched.Contains(a.Entity)) || (d.Ref2 is { } b && touched.Contains(b.Entity));

    /// <summary>The dimension moved onto its sources' current geometry, detached if a source is lost; the same instance when unchanged.</summary>
    public static DimensionEntity Reevaluate(DimensionEntity d, DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(d);
        ArgumentNullException.ThrowIfNull(state);
        if (!d.IsAssociative)
        {
            return d;
        }

        var result = d.Kind switch
        {
            DimensionKind.Linear or DimensionKind.Aligned => LinearFollow(d, state),
            DimensionKind.Angular => AngularFollow(d, state),
            DimensionKind.ArcLength => ArcLengthFollow(d, state),
            DimensionKind.Ordinate => OrdinateFollow(d, state),
            _ => RadialFollow(d, state),
        };
        if (result is null)
        {
            return d with { IsDetached = true, Ref1 = null, Ref2 = null };
        }

        return result.P1 == d.P1 && result.P2 == d.P2 && result.P3 == d.P3 && result.LinePoint == d.LinePoint ? d : result;
    }

    private static DimensionEntity? LinearFollow(DimensionEntity d, DrawingState state)
    {
        Point2? p1 = d.Ref1 is { } r1 ? ResolvePoint(state, r1) : d.P1;
        Point2? p2 = d.Ref2 is { } r2 ? ResolvePoint(state, r2) : d.P2;
        if (p1 is not { } a || p2 is not { } b)
        {
            return null;
        }

        if (a == d.P1 && b == d.P2)
        {
            return d;
        }

        Point2 line;
        var oldAxis = d.P2 - d.P1;
        var newAxis = b - a;
        if (d.Kind == DimensionKind.Aligned && oldAxis.Length > 0 && newAxis.Length > 0)
        {
            // Keep the dimension line's offset from the measured points and its relative position along them.
            var u0 = oldAxis / oldAxis.Length;
            var u1 = newAxis / newAxis.Length;
            var rel = d.LinePoint - d.P1;
            var along = rel.Dot(u0) / oldAxis.Length;
            var offset = rel.Dot(u0.Perpendicular);
            line = a + (u1 * (along * newAxis.Length)) + (u1.Perpendicular * offset);
        }
        else
        {
            line = d.LinePoint + (Point2.Midpoint(a, b) - Point2.Midpoint(d.P1, d.P2));
        }

        return d with { P1 = a, P2 = b, LinePoint = line };
    }

    /// <summary>Arc length: takes the arc's current ends; the dimension arc keeps its distance from the arc.</summary>
    private static DimensionEntity? ArcLengthFollow(DimensionEntity d, DrawingState state)
    {
        if (d.Ref1 is not { } r || state.Entities.GetValueOrDefault(r.Entity) is not ArcEntity arc || r.Feature != DimFeature.Curve)
        {
            return null;
        }

        var oldR = d.P1.DistanceTo(d.P3);
        var offset = d.LinePoint.DistanceTo(d.P3) - oldR;
        var mid = arc.MidPoint - arc.Center;
        var line = arc.Center + (mid / mid.Length * Math.Max(arc.Radius + offset, arc.Radius * 0.05));
        return d with { P1 = arc.StartPoint, P2 = arc.EndPoint, P3 = arc.Center, LinePoint = line };
    }

    /// <summary>Ordinate: the feature point follows its source; the leader end keeps its offset from it.</summary>
    private static DimensionEntity? OrdinateFollow(DimensionEntity d, DrawingState state)
    {
        if (d.Ref1 is not { } r || ResolvePoint(state, r) is not { } p)
        {
            return null;
        }

        return p == d.P1 ? d : d with { P1 = p, LinePoint = d.LinePoint + (p - d.P1) };
    }

    private static DimensionEntity? RadialFollow(DimensionEntity d, DrawingState state)
    {
        if (d.Ref1 is not { } r || ResolveCurve(state, r) is not { } curve)
        {
            return null;
        }

        var oldR = d.P1.DistanceTo(d.P3);
        if (!(d.P1 - d.P3).TryNormalize(0, out var dir) || !(oldR > 0))
        {
            return null;
        }

        var p1 = curve.Center + (dir * curve.Radius);
        var line = curve.Center + ((d.LinePoint - d.P3) * (curve.Radius / oldR));
        return d with { P3 = curve.Center, P1 = p1, LinePoint = line };
    }

    private static DimensionEntity? AngularFollow(DimensionEntity d, DrawingState state)
    {
        if (d.Ref1 is not { } r1 || d.Ref2 is not { } r2
            || ResolveSegment(state, r1) is not { } l1 || ResolveSegment(state, r2) is not { } l2)
        {
            return null;
        }

        var u1 = l1.B - l1.A;
        var u2 = l2.B - l2.A;
        if (CurveIntersections.LineLine(l1.A, u1, l2.A, u2, 1e-9, out var t) != LineRelation.Intersecting)
        {
            return null;
        }

        var v = l1.A + (u1 * t);
        Point2 Follow(Point2 old, Vector2 dir)
        {
            var unit = dir / dir.Length;
            var w = old - d.P3;
            return v + (unit * (w.Dot(unit) >= 0 ? w.Length : -w.Length));
        }

        var p1 = Follow(d.P1, u1);
        var p2 = Follow(d.P2, u2);
        var turn = (p1 - v).Angle - (d.P1 - d.P3).Angle;
        var line = v + (d.LinePoint - d.P3).Rotate(turn);
        return d with { P1 = p1, P2 = p2, P3 = v, LinePoint = line };
    }

    /// <summary>The current location of a point feature, or null when the entity or feature is gone.</summary>
    public static Point2? ResolvePoint(DrawingState state, DimRef r)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.Entities.TryGetValue(r.Entity, out var e))
        {
            return null;
        }

        return (e, r.Feature) switch
        {
            (LineEntity l, DimFeature.Start) => l.Start,
            (LineEntity l, DimFeature.End) => l.End,
            (LineEntity l, DimFeature.Mid) => l.MidPoint,
            (ArcEntity a, DimFeature.Start) => a.StartPoint,
            (ArcEntity a, DimFeature.End) => a.EndPoint,
            (ArcEntity a, DimFeature.Center) => a.Center,
            (CircleEntity c, DimFeature.Center) => c.Center,
            (EllipseEntity el, DimFeature.Center) => el.Center,
            (PolylineEntity pl, DimFeature.Vertex) when r.Index >= 0 && r.Index < pl.Vertices.Length => pl.Vertices[r.Index].Position,
            (PointEntity p, DimFeature.Node) => p.Location,
            _ => null,
        };
    }

    public static (Point2 Center, double Radius)? ResolveCurve(DrawingState state, DimRef r)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.Entities.GetValueOrDefault(r.Entity) switch
        {
            CircleEntity c when r.Feature == DimFeature.Curve => (c.Center, c.Radius),
            ArcEntity a when r.Feature == DimFeature.Curve => (a.Center, a.Radius),
            _ => null,
        };
    }

    public static (Point2 A, Point2 B)? ResolveSegment(DrawingState state, DimRef r)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (r.Feature != DimFeature.Segment)
        {
            return null;
        }

        switch (state.Entities.GetValueOrDefault(r.Entity))
        {
            case LineEntity l when l.Length > 0:
                return (l.Start, l.End);
            case PolylineEntity pl when r.Index >= 0 && r.Index < pl.SegmentCount:
                {
                    var a = pl.Vertices[r.Index];
                    var b = pl.Vertices[(r.Index + 1) % pl.Vertices.Length];
                    return a.Bulge == 0 && a.Position != b.Position ? (a.Position, b.Position) : null;
                }

            default:
                return null;
        }
    }

    /// <summary>
    /// A point feature of a displayed entity that coincides with <paramref name="p"/> (e.g. an object-snapped
    /// point), so a dimension placed there follows it. Null when there is none.
    /// </summary>
    public static DimRef? FindPointFeature(DrawingState state, Point2 p, double tolerance)
    {
        ArgumentNullException.ThrowIfNull(state);
        var probe = Bounds2.FromCenter(p, tolerance, tolerance);
        foreach (var e in SpatialIndex.For(state).Query(probe))
        {
            if (state.FindLayer(e.LayerId) is not { IsDisplayed: true })
            {
                continue;
            }

            foreach (var (feature, index, at) in PointFeatures(e))
            {
                if (at.DistanceTo(p) <= tolerance)
                {
                    return new DimRef(e.Id, feature, index);
                }
            }
        }

        return null;
    }

    private static IEnumerable<(DimFeature Feature, int Index, Point2 At)> PointFeatures(Entity e)
    {
        switch (e)
        {
            case LineEntity l:
                yield return (DimFeature.Start, 0, l.Start);
                yield return (DimFeature.End, 0, l.End);
                yield return (DimFeature.Mid, 0, l.MidPoint);
                break;
            case ArcEntity a:
                yield return (DimFeature.Start, 0, a.StartPoint);
                yield return (DimFeature.End, 0, a.EndPoint);
                yield return (DimFeature.Center, 0, a.Center);
                break;
            case CircleEntity c:
                yield return (DimFeature.Center, 0, c.Center);
                break;
            case EllipseEntity el:
                yield return (DimFeature.Center, 0, el.Center);
                break;
            case PolylineEntity pl:
                for (var i = 0; i < pl.Vertices.Length; i++)
                {
                    yield return (DimFeature.Vertex, i, pl.Vertices[i].Position);
                }

                break;
            case PointEntity pt:
                yield return (DimFeature.Node, 0, pt.Location);
                break;
        }
    }
}
