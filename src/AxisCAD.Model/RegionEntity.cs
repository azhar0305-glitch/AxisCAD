using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>One closed boundary of a region: pieces joined end to start, or a single circle or full ellipse.</summary>
public sealed record RegionLoop(ImmutableArray<Curve2> Pieces)
{
    public static RegionLoop From(Loop2 loop)
    {
        ArgumentNullException.ThrowIfNull(loop);
        return new RegionLoop([.. loop.Pieces]);
    }

    public bool Equals(RegionLoop? other) => other is not null && Pieces.SequenceEqual(other.Pieces);

    public override int GetHashCode()
    {
        var h = new HashCode();
        foreach (var p in Pieces)
        {
            h.Add(p);
        }

        return h.ToHashCode();
    }
}

/// <summary>
/// A region (D-049): a flat area bounded by closed loops of lines, arcs and elliptical arcs, read even-odd (a loop
/// inside another is a hole). Made by REGION from closed objects and changed by UNION, SUBTRACT and INTERSECT. It is
/// drawn as its boundary; its area and perimeter are shown in Properties.
/// </summary>
public sealed record RegionEntity : Entity
{
    public const int MaxLoops = 1_000;

    public const int MaxPieces = 100_000;

    private static readonly ConditionalWeakTable<RegionEntity, Measures> Cache = new();

    public RegionEntity(EntityId id, LayerId layerId, ImmutableArray<RegionLoop> loops)
        : base(id, layerId)
    {
        Loops = loops.IsDefault ? [] : loops;
    }

    public ImmutableArray<RegionLoop> Loops { get; init; }

    public override string TypeName => "Region";

    /// <summary>The loops as geometry (loops that do not close are left out; <see cref="Validate"/> refuses them).</summary>
    public IReadOnlyList<Loop2> Boundaries => Cache.GetValue(this, static r => new Measures(r)).Loops;

    /// <summary>Enclosed area: loops at even depth add, loops at odd depth (holes) subtract.</summary>
    public double Area => Cache.GetValue(this, static r => new Measures(r)).Area;

    public double Perimeter => Boundaries.Sum(l => l.Perimeter);

    public override Bounds2 Bounds => Loops.SelectMany(l => l.Pieces).Aggregate(Bounds2.Empty, (b, p) => b.Union(p.Bounds));

    /// <summary>True when <paramref name="p"/> is inside the area (not in a hole).</summary>
    public bool Contains(Point2 p) => CurveArrangement.InsideEvenOdd(Boundaries, p);

    public override string? Validate(Tolerance tolerance)
    {
        if (Loops.IsDefaultOrEmpty || Loops.Length > MaxLoops)
        {
            return $"A region needs 1–{MaxLoops} boundaries.";
        }

        if (Loops.Sum(l => l.Pieces.IsDefault ? 0 : l.Pieces.Length) > MaxPieces)
        {
            return $"A region can have at most {MaxPieces} boundary pieces.";
        }

        foreach (var l in Loops)
        {
            if (l.Pieces.IsDefaultOrEmpty || l.Pieces.Any(p => !IsFinite(p)))
            {
                return "Region geometry is not finite.";
            }

            var loop = Loop2.TryCreate(l.Pieces, tolerance.Linear * 4, out var error);
            if (loop is null)
            {
                return "Region boundary: " + error;
            }

            if (!(loop.Area > tolerance.Linear * tolerance.Linear))
            {
                return "A region boundary encloses no area.";
            }
        }

        return null;
    }

    private static bool IsFinite(Curve2 c) => c.Start.IsFinite && c.End.IsFinite && c.Kind switch
    {
        CurveKind.Segment => true,
        CurveKind.Ellipse => c.Ellipse.Center.IsFinite && c.Ellipse.MajorAxis.IsFinite && double.IsFinite(c.Ellipse.Ratio) && c.Ellipse.Ratio > 0
            && double.IsFinite(c.Ellipse.StartParam) && double.IsFinite(c.Ellipse.Sweep) && c.Ellipse.Sweep != 0,
        _ => c.Arc.Center.IsFinite && double.IsFinite(c.Arc.Radius) && c.Arc.Radius > 0 && double.IsFinite(c.Arc.StartAngle) && double.IsFinite(c.Arc.Sweep) && c.Arc.Sweep != 0,
    };

    public override double DistanceTo(Point2 p) => Loops.SelectMany(l => l.Pieces).Min(c => c.DistanceTo(p));

    public override bool Crosses(Bounds2 window, Tolerance tolerance) =>
        Loops.SelectMany(l => l.Pieces).Any(c => CurveOps.IntersectsBounds(c, window, tolerance.Linear));

    public override Entity Transform(Transform2 transform)
    {
        if (!transform.TryGetUniformScale(1e-12, out _))
        {
            throw new NotSupportedException("A region can only be transformed by uniform scale, rotation, mirror or move.");
        }

        return this with { Loops = [.. Loops.Select(l => new RegionLoop([.. l.Pieces.Select(p => CurveOps.TransformSimilar(p, transform))]))] };
    }

    public override IEnumerable<Curve2> Curves() => Loops.SelectMany(l => l.Pieces);

    public bool Equals(RegionEntity? other) => other is not null && base.Equals(other) && Loops.SequenceEqual(other.Loops);

    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Loops.Length);

    private sealed class Measures
    {
        public Measures(RegionEntity r)
        {
            Loops = [.. r.Loops.Select(l => Loop2.TryCreate(l.Pieces, Tolerance.Default.Linear * 4, out _)).OfType<Loop2>()];
            foreach (var l in Loops)
            {
                var probe = l.Pieces[0].MidPoint;
                var depth = Loops.Count(o => !ReferenceEquals(o, l) && o.Contains(probe));
                Area += depth % 2 == 0 ? l.Area : -l.Area;
            }
        }

        public List<Loop2> Loops { get; }

        public double Area { get; }
    }
}
