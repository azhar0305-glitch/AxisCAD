using AxisCAD.Geometry;

namespace AxisCAD.Commands.Input;

/// <summary>One object snap tracking result: the point and the guides that lead to it (one, or two that cross there).</summary>
public sealed record TrackingHit(Point2 Point, Point2 From, double Angle, Point2? SecondFrom = null, double? SecondAngle = null)
{
    public bool IsCrossing => SecondFrom is not null;
}

/// <summary>
/// Object snap tracking (D-048): guides run from snap points picked up by hovering (<see cref="SnapMemory.Tracked"/>)
/// along the tracking directions — every polar increment when polar tracking is on, the three isometric axes in
/// isometric drafting, otherwise horizontal and vertical. The pointer locks to a guide within the aperture, and
/// to the crossing of two guides in preference. With polar tracking on, the polar guides from the prompt's
/// previous point also count for crossings.
/// </summary>
public static class ObjectTracker
{
    /// <summary>Upper bound on directions per point (a very small polar increment is thinned to this).</summary>
    public const int MaxDirections = 360;

    private readonly record struct Ray(Point2 Origin, double Angle, Vector2 Direction, double Offset, bool FromTrackedPoint);

    public static IReadOnlyList<double> Directions(DraftingSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.Polar)
        {
            return Fan(settings.PolarIncrementRadians);
        }

        return settings.Isometric
            ? [Isometric.Axis30, Isometric.Axis90, Isometric.Axis150, Isometric.Axis30 + Math.PI, Isometric.Axis90 + Math.PI, Isometric.Axis150 + Math.PI]
            : [0, Math.PI / 2, Math.PI, 3 * Math.PI / 2];
    }

    public static TrackingHit? Find(Point2 raw, IReadOnlyList<Point2> tracked, Point2? anchor, DraftingSettings settings, double aperture)
    {
        ArgumentNullException.ThrowIfNull(tracked);
        ArgumentNullException.ThrowIfNull(settings);
        if (tracked.Count == 0 || !(aperture > 0) || !raw.IsFinite)
        {
            return null;
        }

        var directions = Directions(settings);
        var near = new List<Ray>();
        foreach (var p in tracked)
        {
            Collect(raw, p, directions, aperture, fromTracked: true, near);
        }

        if (settings.Polar && anchor is { } a && !tracked.Contains(a))
        {
            Collect(raw, a, Fan(settings.PolarIncrementRadians), aperture, fromTracked: false, near);
        }

        TrackingHit? best = null;
        var bestDistance = double.PositiveInfinity;
        for (var i = 0; i < near.Count; i++)
        {
            for (var j = i + 1; j < near.Count; j++)
            {
                var r = near[i];
                var s = near[j];
                if (r.Origin == s.Origin || (!r.FromTrackedPoint && !s.FromTrackedPoint))
                {
                    continue;
                }

                var denominator = r.Direction.Cross(s.Direction);
                if (Math.Abs(denominator) < 1e-9)
                {
                    continue; // parallel guides do not cross
                }

                var t = (s.Origin - r.Origin).Cross(s.Direction) / denominator;
                var x = r.Origin + (r.Direction * t);
                var u = (x - s.Origin).Dot(s.Direction);
                var d = x.DistanceTo(raw);
                if (t > 0 && u > 0 && d <= aperture && d < bestDistance)
                {
                    best = new TrackingHit(x, r.Origin, r.Angle, s.Origin, s.Angle);
                    bestDistance = d;
                }
            }
        }

        if (best is not null)
        {
            return best;
        }

        foreach (var r in near)
        {
            if (r.FromTrackedPoint && r.Offset < bestDistance)
            {
                var along = (raw - r.Origin).Dot(r.Direction);
                best = new TrackingHit(r.Origin + (r.Direction * along), r.Origin, r.Angle);
                bestDistance = r.Offset;
            }
        }

        return best;
    }

    private static void Collect(Point2 raw, Point2 origin, IReadOnlyList<double> directions, double aperture, bool fromTracked, List<Ray> into)
    {
        var d = raw - origin;
        if (!(d.Length > aperture))
        {
            return; // on the point itself the direction is not yet shown
        }

        foreach (var angle in directions)
        {
            var dir = Isometric.Direction(angle);
            var along = d.Dot(dir);
            var off = Math.Abs(d.Cross(dir));
            if (along > 0 && off <= aperture)
            {
                into.Add(new Ray(origin, Angles.Normalize(angle), dir, off, fromTracked));
            }
        }
    }

    private static List<double> Fan(double increment)
    {
        var count = (int)Math.Ceiling((Angles.TwoPi / increment) - 1e-9);
        if (count > MaxDirections)
        {
            count = MaxDirections;
            increment = Angles.TwoPi / MaxDirections;
        }

        var list = new List<double>(count);
        for (var k = 0; k < count; k++)
        {
            list.Add(k * increment);
        }

        return list;
    }
}
