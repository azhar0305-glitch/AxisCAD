using System.Collections.Immutable;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// DIMBREAK (D-067): points on a dimension's extension or dimension lines where the line is drawn with a gap one arrow
/// size wide. The points are fixed: they move with the dimension, and a point no longer on a line (after the
/// dimension is changed) is ignored until DIMBREAK is run again.
/// </summary>
public sealed record DimBreaks(ImmutableArray<Point2> Points)
{
    public const int MaxPoints = 1000;

    public bool Equals(DimBreaks? other) => other is not null && Points.SequenceEqual(other.Points);

    public override int GetHashCode() => Points.Length;

    public DimBreaks Transform(Transform2 transform) => new([.. Points.Select(transform.Apply)]);

    public string? Validate() =>
        Points.IsDefaultOrEmpty ? "Dimension breaks need at least one point."
        : Points.Length > MaxPoints ? $"A dimension can have at most {MaxPoints} breaks."
        : Points.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y)) ? "A dimension break point is not finite."
        : null;
}
