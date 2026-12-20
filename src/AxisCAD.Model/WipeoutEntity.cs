using System.Collections.Immutable;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// A wipeout (D-046): a straight-sided polygon that hides the objects drawn before it, on screen and in plots.
/// Draw order decides what it covers. The frame is shown and plotted when <see cref="ShowFrame"/> is true.
/// </summary>
public sealed record WipeoutEntity : Entity
{
    public const int MaxVertices = 10_000;

    public WipeoutEntity(EntityId id, LayerId layerId, ImmutableArray<Point2> vertices)
        : base(id, layerId)
    {
        Vertices = vertices.IsDefault ? [] : vertices;
    }

    /// <summary>The polygon's corners, without repeating the first.</summary>
    public ImmutableArray<Point2> Vertices { get; init; }

    public bool ShowFrame { get; init; } = true;

    public override string TypeName => "Wipeout";

    public override Bounds2 Bounds => Vertices.Aggregate(Bounds2.Empty, (b, p) => b.Include(p));

    public Loop2? Loop => Loop2.TryFromPoints([.. Vertices], 0, out _);

    public double Area => Loop?.Area ?? 0;

    public override string? Validate(Tolerance tolerance)
    {
        if (Vertices.Length < 3 || Vertices.Length > MaxVertices)
        {
            return $"A wipeout needs 3–{MaxVertices} corners.";
        }

        foreach (var p in Vertices)
        {
            if (CheckFinite(p, "Wipeout corner") is { } e)
            {
                return e;
            }
        }

        var loop = Loop2.TryFromPoints([.. Vertices], tolerance.Linear, out var error);
        if (loop is null)
        {
            return error ?? "A wipeout's corners do not make a closed area.";
        }

        if (loop.Area <= tolerance.Linear * tolerance.Linear)
        {
            return "A wipeout must enclose an area.";
        }

        return loop.FindSelfIntersection(tolerance.Linear) is { } x
            ? $"A wipeout's outline crosses itself near ({x.X:0.###}, {x.Y:0.###})."
            : null;
    }

    public override double DistanceTo(Point2 p) => Curves().Min(c => c.DistanceTo(p));

    public override bool Crosses(Bounds2 window, Tolerance tolerance) =>
        Curves().Any(c => Intersections.SegmentIntersectsBounds(c.Start, c.End, window));

    public override Entity Transform(Transform2 transform) => this with { Vertices = [.. Vertices.Select(transform.Apply)] };

    public override IEnumerable<Curve2> Curves()
    {
        for (var i = 0; i < Vertices.Length; i++)
        {
            var a = Vertices[i];
            var b = Vertices[(i + 1) % Vertices.Length];
            if (a != b)
            {
                yield return Curve2.Segment(a, b);
            }
        }
    }

    public override IEnumerable<DisplayPart> Display()
    {
        if (Loop is { } loop)
        {
            yield return new MaskPart(loop, LayerId);
        }

        if (ShowFrame)
        {
            foreach (var c in Curves())
            {
                yield return new CurvePart(c, Color, LayerId);
            }
        }
    }

    public bool Equals(WipeoutEntity? other) =>
        other is not null && base.Equals(other) && Vertices.SequenceEqual(other.Vertices) && ShowFrame == other.ShowFrame;

    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Vertices.Length, ShowFrame);
}
