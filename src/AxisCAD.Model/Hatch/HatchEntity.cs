using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

public enum HatchPatternKind
{
    Solid,

    /// <summary>Parallel lines at <see cref="HatchPattern.Angle"/>.</summary>
    Lines,

    /// <summary>Two families of parallel lines at right angles.</summary>
    Cross,

    /// <summary>A smooth blend from the hatch's colour to <see cref="HatchPattern.GradientColor"/> (D-050).</summary>
    Gradient,
}

/// <summary>Hatch pattern: kind, line angle (radians), line spacing in drawing units × scale, and the origin lines pass through.</summary>
public sealed record HatchPattern(HatchPatternKind Kind, double Angle, double Spacing, double Scale, Point2 Origin)
{
    public static HatchPattern Solid { get; } = new(HatchPatternKind.Solid, 0, 1, 1, Point2.Origin);

    /// <summary>The second colour of a gradient default: white.</summary>
    public static CadColor DefaultGradientColor => CadColor.FromRgb(255, 255, 255); // computed: Solid and the other statics are built before an initialised field would be

    /// <summary>How a gradient blends (only for <see cref="HatchPatternKind.Gradient"/>); <see cref="Angle"/> sets its direction.</summary>
    public GradientShape Gradient { get; init; }

    /// <summary>The colour a gradient blends to; it starts in the hatch's own colour.</summary>
    public CadColor GradientColor { get; init; } = DefaultGradientColor;

    /// <summary>True for line patterns (they have a spacing and lines to draw).</summary>
    public bool HasLines => Kind is HatchPatternKind.Lines or HatchPatternKind.Cross;

    public double EffectiveSpacing => Spacing * Scale;

    public string Describe() => Kind switch
    {
        HatchPatternKind.Solid => "Solid",
        HatchPatternKind.Lines => "Lines",
        HatchPatternKind.Gradient => "Gradient " + DescribeShape(Gradient),
        _ => "Cross",
    };

    public static string DescribeShape(GradientShape shape) => shape switch
    {
        GradientShape.Cylinder => "cylinder",
        GradientShape.Radial => "radial",
        _ => "linear",
    };
}

/// <summary>
/// One closed hatch boundary: a closed polyline (vertices with bulges) or, when <see cref="Ellipse"/> is set, a full
/// ellipse or circle (ratio 1).
/// </summary>
public sealed record HatchLoop(ImmutableArray<PolylineVertex> Vertices, Ellipse2? Ellipse = null)
{
    public static HatchLoop FromCurve(Ellipse2 e) => new([], e);

    public IReadOnlyList<Curve2> Pieces()
    {
        if (Ellipse is { } e)
        {
            return [Curve2.FromEllipse(e)];
        }

        var list = new List<Curve2>(Vertices.Length);
        for (var i = 0; i < Vertices.Length; i++)
        {
            var a = Vertices[i];
            var b = Vertices[(i + 1) % Vertices.Length];
            list.Add(Arc2.TryFromBulge(a.Position, b.Position, a.Bulge, 1e-12, out var arc)
                ? Curve2.FromArc(arc, a.Position, b.Position)
                : Curve2.Segment(a.Position, b.Position));
        }

        return list;
    }

    public HatchLoop Transform(Transform2 t)
    {
        if (Ellipse is { } e)
        {
            var center = t.Apply(e.Center);
            return this with { Ellipse = e with { Center = center, MajorAxis = t.Apply(e.MajorAxis) } };
        }

        var flip = t.IsMirroring ? -1 : 1;
        return this with { Vertices = [.. Vertices.Select(v => new PolylineVertex(t.Apply(v.Position), v.Bulge * flip))] };
    }

    public bool IsFinite => Ellipse is { } e
        ? e.Center.IsFinite && e.MajorAxis.IsFinite && double.IsFinite(e.Ratio)
        : Vertices.All(v => v.Position.IsFinite && double.IsFinite(v.Bulge));

    public bool Equals(HatchLoop? other) =>
        other is not null && Equals(Ellipse, other.Ellipse) && Vertices.SequenceEqual(other.Vertices);

    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(Ellipse);
        foreach (var v in Vertices)
        {
            h.Add(v);
        }

        return h.ToHashCode();
    }
}

/// <summary>
/// Hatch (ANN-03): a region bounded by closed, simple, non-crossing loops (inner loops are holes, even-odd) filled
/// solid or with parallel lines. When <see cref="Boundaries"/> lists the source objects, the hatch follows them; if a
/// source is erased or stops being a valid closed boundary, the hatch becomes <see cref="IsDetached"/> and keeps its
/// last loops.
/// </summary>
public sealed record HatchEntity(EntityId Id, LayerId LayerId, ImmutableArray<HatchLoop> Loops, HatchPattern Pattern) : Entity(Id, LayerId)
{
    /// <summary>Upper bound on pattern lines per hatch; denser patterns are refused (they would read as solid).</summary>
    public const int MaxPatternLines = 20_000;

    public const int MaxLoops = 1_000;

    private static readonly ConditionalWeakTable<HatchEntity, HatchGraphics> Cache = new();

    /// <summary>Source objects of the loops, in loop order (empty when not associative).</summary>
    public ImmutableArray<EntityId> Boundaries { get; init; } = [];

    public bool IsDetached { get; init; }

    public bool IsAssociative => !IsDetached && !Boundaries.IsDefaultOrEmpty;

    public override string TypeName => "Hatch";

    internal HatchGraphics Graphics => Cache.GetValue(this, static h => new HatchGraphics(h));

    /// <summary>Enclosed area: outer loops minus holes (even-odd nesting).</summary>
    public double Area => Graphics.Area;

    public override Bounds2 Bounds => Graphics.Bounds;

    public override string? Validate(Tolerance tolerance)
    {
        if (Loops.IsDefaultOrEmpty)
        {
            return "A hatch needs at least one boundary.";
        }

        if (Loops.Length > MaxLoops)
        {
            return $"A hatch can have at most {MaxLoops} boundaries.";
        }

        if (Loops.Any(l => !l.IsFinite) || !Pattern.Origin.IsFinite || !double.IsFinite(Pattern.Angle))
        {
            return "Hatch geometry is not finite.";
        }

        if (!Enum.IsDefined(Pattern.Kind) || !Enum.IsDefined(Pattern.Gradient))
        {
            return "Unknown hatch pattern.";
        }

        if (Pattern.Kind == HatchPatternKind.Gradient && Pattern.GradientColor.Kind != CadColorKind.Rgb)
        {
            return "A gradient's second colour must be an explicit colour.";
        }

        if (Pattern.HasLines && (!(Pattern.Spacing > 0) || !(Pattern.Scale > 0) || !double.IsFinite(Pattern.EffectiveSpacing)))
        {
            return "Hatch spacing and scale must be greater than zero.";
        }

        if (!Boundaries.IsDefault && Boundaries.Length > 0 && Boundaries.Length != Loops.Length)
        {
            return "Hatch boundary references do not match its loops.";
        }

        return HatchGeometry.Check(Loops, Pattern, tolerance);
    }

    public override string? ValidateReferences(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return IsAssociative && Boundaries.Any(id => !state.Entities.ContainsKey(id))
            ? "An associative hatch refers to a boundary object that does not exist."
            : null;
    }

    public override Entity RemapReferences(IReadOnlyDictionary<EntityId, EntityId> map)
    {
        ArgumentNullException.ThrowIfNull(map);
        return IsAssociative && Boundaries.Any(map.ContainsKey)
            ? this with { Boundaries = [.. Boundaries.Select(b => map.TryGetValue(b, out var n) ? n : b)] }
            : this;
    }

    public override double DistanceTo(Point2 p) => Graphics.DistanceTo(p);

    public override bool Crosses(Bounds2 window, Tolerance tolerance) => Graphics.Crosses(window, tolerance);

    public override Entity Transform(Transform2 transform)
    {
        if (!transform.TryGetUniformScale(1e-12, out var s))
        {
            throw new NotSupportedException("A hatch can only be transformed by uniform scale, rotation, mirror or move.");
        }

        var dir = transform.Apply(new Vector2(Math.Cos(Pattern.Angle), Math.Sin(Pattern.Angle)));
        return this with
        {
            Loops = [.. Loops.Select(l => l.Transform(transform))],
            Pattern = Pattern with { Origin = transform.Apply(Pattern.Origin), Angle = Angles.Normalize(dir.Angle), Spacing = Pattern.Spacing * s },
        };
    }

    public override IEnumerable<Curve2> Curves() => Loops.SelectMany(l => l.Pieces());

    public override IEnumerable<DisplayPart> Display() => Graphics.Parts(Color, LayerId);

    public bool Equals(HatchEntity? other) =>
        other is not null && base.Equals(other) && Pattern == other.Pattern && IsDetached == other.IsDetached
        && Loops.SequenceEqual(other.Loops) && Boundaries.SequenceEqual(other.Boundaries);

    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(base.GetHashCode());
        h.Add(Pattern);
        h.Add(Loops.Length);
        return h.ToHashCode();
    }
}
