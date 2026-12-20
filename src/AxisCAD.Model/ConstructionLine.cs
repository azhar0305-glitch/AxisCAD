using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// A construction line (XLINE, infinite both ways) or ray (RAY, infinite from <see cref="Base"/> along
/// <see cref="Direction"/>). <see cref="Direction"/> is a unit vector. Construction lines have no extents: they are
/// left out of zoom extents and plot extents, and the spatial index tests them against each query area (D-032).
/// For snapping and editing they offer a very long segment of <see cref="Reach"/> each way; renderers and plotters
/// clip it to what is shown before converting coordinates.
/// </summary>
public sealed record ConstructionLineEntity(EntityId Id, LayerId LayerId, Point2 Base, Vector2 Direction, bool IsRay) : Entity(Id, LayerId)
{
    /// <summary>Half-length, in drawing units, of the segment offered by <see cref="Curves"/>.</summary>
    public const double Reach = 1e9;

    public override string TypeName => IsRay ? "Ray" : "Construction line";

    public override bool IsUnbounded => true;

    /// <summary>The base point only: a construction line has no finite extents.</summary>
    public override Bounds2 Bounds => Bounds2.FromPoints(Base, Base);

    /// <summary>Through two points (null when they coincide).</summary>
    public static ConstructionLineEntity? Through(EntityId id, LayerId layer, Point2 basePoint, Point2 through, bool isRay, double tolerance) =>
        (through - basePoint).TryNormalize(tolerance, out var u) ? new ConstructionLineEntity(id, layer, basePoint, u, isRay) : null;

    public override string? Validate(Tolerance tolerance)
    {
        if (CheckFinite(Base, IsRay ? "Ray start" : "Construction line point") is { } error)
        {
            return error;
        }

        return Direction.IsFinite && Math.Abs(Direction.Length - 1) <= 1e-9 ? null : "The direction must be a unit vector.";
    }

    public override double DistanceTo(Point2 p)
    {
        var v = p - Base;
        var along = v.Dot(Direction);
        return IsRay && along < 0 ? v.Length : Math.Abs(v.Cross(Direction));
    }

    /// <summary>Never inside a window: it extends beyond any box.</summary>
    public override bool IsInside(Bounds2 window) => false;

    public override bool Crosses(Bounds2 window, Tolerance tolerance) => ClipTo(window) is not null;

    /// <summary>The part of the line inside <paramref name="box"/>, or null when it misses the box.</summary>
    public (Point2 From, Point2 To)? ClipTo(Bounds2 box)
    {
        if (box.IsEmpty)
        {
            return null;
        }

        var t0 = IsRay ? 0 : double.NegativeInfinity;
        var t1 = double.PositiveInfinity;
        if (!Clip(Direction.X, Base.X, box.MinX, box.MaxX, ref t0, ref t1) || !Clip(Direction.Y, Base.Y, box.MinY, box.MaxY, ref t0, ref t1))
        {
            return null;
        }

        return (Base + (Direction * t0), Base + (Direction * t1));
    }

    private static bool Clip(double d, double origin, double min, double max, ref double t0, ref double t1)
    {
        if (d == 0)
        {
            return origin >= min && origin <= max;
        }

        var a = (min - origin) / d;
        var b = (max - origin) / d;
        if (a > b)
        {
            (a, b) = (b, a);
        }

        t0 = Math.Max(t0, a);
        t1 = Math.Min(t1, b);
        return t0 <= t1;
    }

    public override Entity Transform(Transform2 transform)
    {
        var d = transform.Apply(Direction);
        if (!d.TryNormalize(0, out var u))
        {
            throw new NotSupportedException("The transform collapses the construction line.");
        }

        return this with { Base = transform.Apply(Base), Direction = u };
    }

    public override IEnumerable<Curve2> Curves() =>
        [Curve2.Segment(IsRay ? Base : Base - (Direction * Reach), Base + (Direction * Reach))];
}