using System.Runtime.CompilerServices;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

public enum DimensionKind
{
    /// <summary>Distance projected on a direction (<see cref="DimensionEntity.Rotation"/>: 0 horizontal, π/2 vertical).</summary>
    Linear,

    /// <summary>True distance between the two points.</summary>
    Aligned,

    /// <summary>Angle at <see cref="DimensionEntity.P3"/> between the lines to P1 and P2, in the sector of the line point.</summary>
    Angular,

    /// <summary>Radius of the circle through P1 about P3.</summary>
    Radius,

    /// <summary>Diameter of the circle through P1 about P3.</summary>
    Diameter,

    /// <summary>Length of the arc about P3 running counterclockwise from P1 to P2.</summary>
    ArcLength,

    /// <summary>
    /// X or Y distance of the feature point P1 from the datum P3, along <see cref="DimensionEntity.Rotation"/>
    /// (0: X datum, π/2: Y datum). <see cref="DimensionEntity.LinePoint"/> is the end of the leader.
    /// </summary>
    Ordinate,
}

/// <summary>Named feature of a source object that a dimension point follows.</summary>
public enum DimFeature
{
    Start,
    End,
    Mid,
    Center,

    /// <summary>Polyline vertex <see cref="DimRef.Index"/>.</summary>
    Vertex,

    /// <summary>Point object location.</summary>
    Node,

    /// <summary>Circle or arc (centre and radius), for radius and diameter dimensions.</summary>
    Curve,

    /// <summary>Straight line, or polyline segment <see cref="DimRef.Index"/>, for angular dimensions.</summary>
    Segment,
}

/// <summary>Associative reference: entity id plus named feature (ARCHITECTURE.md §2).</summary>
public readonly record struct DimRef(EntityId Entity, DimFeature Feature, int Index = 0);

/// <summary>
/// Dimension (ANN-02). Definition points: linear/aligned use P1, P2 (extension origins); angular uses P3 (vertex)
/// and P1, P2 (on each line); radius/diameter use P3 (centre) and P1 (on the curve); arc length uses P3 (centre)
/// and P1, P2 (arc ends, counterclockwise); ordinate uses P1 (feature) and P3 (datum). <see cref="LinePoint"/> places
/// the dimension line, arc or text. The value is always measured from these points, so it cannot disagree with what
/// is drawn. <see cref="Ref1"/>/<see cref="Ref2"/> make it follow source objects; when a source is lost the
/// dimension becomes <see cref="IsDetached"/> and keeps its last geometry. The style is embedded (D-023).
/// </summary>
public sealed record DimensionEntity(EntityId Id, LayerId LayerId, DimensionKind Kind, Point2 P1, Point2 P2, Point2 P3, Point2 LinePoint, DimStyle Style, LengthUnit Units)
    : Entity(Id, LayerId)
{
    public const int MaxOverrideLength = 256;

    /// <summary>
    /// Multiplies the style's sizes (text, arrows, gaps) on top of its own scale: the annotation scale for a dimension
    /// in an annotative style (D-048), otherwise 1.
    /// </summary>
    public double SizeFactor { get; init; } = 1;
    public const string ValuePlaceholder = "<>";

    private static readonly ConditionalWeakTable<DimensionEntity, DimensionGraphics> GraphicsCache = new();

    /// <summary>Linear dimensions: direction of measurement in radians.</summary>
    public double Rotation { get; init; }

    /// <summary>Replacement text; <c>&lt;&gt;</c> inserts the measured value. Null shows the value.</summary>
    public string? Override { get; init; }

    public DimRef? Ref1 { get; init; }

    public DimRef? Ref2 { get; init; }

    /// <summary>True when a source object was erased or changed so that it no longer has the referenced feature.</summary>
    public bool IsDetached { get; init; }

    /// <summary>Where the extension and dimension lines are drawn with a gap (DIMBREAK, D-067); null for none.</summary>
    public DimBreaks? Breaks { get; init; }

    /// <summary>The extension and dimension lines as drawn without breaks: what DIMBREAK looks for crossings on.</summary>
    public IReadOnlyList<(Point2 Start, Point2 End)> BreakableLines => Graphics.BreakableLines;

    public bool IsAssociative => !IsDetached && (Ref1 is not null || Ref2 is not null);

    public override string TypeName => Kind switch
    {
        DimensionKind.Linear => "Linear dimension",
        DimensionKind.Aligned => "Aligned dimension",
        DimensionKind.Angular => "Angular dimension",
        DimensionKind.Radius => "Radius dimension",
        DimensionKind.ArcLength => "Arc length dimension",
        DimensionKind.Ordinate => "Ordinate dimension",
        _ => "Diameter dimension",
    };

    /// <summary>Linear and ordinate dimensions: unit vector of the measured direction.</summary>
    public Vector2 Direction => new(Math.Cos(Rotation), Math.Sin(Rotation));

    /// <summary>Arc length dimensions: counterclockwise sweep from P1 to P2 about P3, in [0, 2π).</summary>
    public double ArcSweep => Angles.Normalize((P2 - P3).Angle - (P1 - P3).Angle);

    /// <summary>The measured value: a length in drawing units, or radians for angular dimensions.</summary>
    public double Measurement => Kind switch
    {
        DimensionKind.Linear => Math.Abs((P2 - P1).Dot(Direction)),
        DimensionKind.Aligned => P1.DistanceTo(P2),
        DimensionKind.Angular => AngularSector().Sweep,
        DimensionKind.Radius => P1.DistanceTo(P3),
        DimensionKind.ArcLength => P1.DistanceTo(P3) * ArcSweep,
        DimensionKind.Ordinate => Math.Abs((P1 - P3).Dot(Direction)),
        _ => 2 * P1.DistanceTo(P3),
    };

    /// <summary>The measured value formatted with the style, with the radius/diameter prefix.</summary>
    public string MeasuredText => Kind switch
    {
        DimensionKind.Angular => Style.FormatAngle(Measurement),
        DimensionKind.Radius => "R" + Style.FormatLength(Measurement, Units),
        DimensionKind.Diameter => "⌀" + Style.FormatLength(Measurement, Units),
        DimensionKind.ArcLength => "⌒" + Style.FormatLength(Measurement, Units),
        _ => Style.FormatLength(Measurement, Units),
    };

    /// <summary>The text shown: the override with <c>&lt;&gt;</c> replaced, or the measured text.</summary>
    public string DisplayText => Override is { Length: > 0 } o ? o.Replace(ValuePlaceholder, MeasuredText, StringComparison.Ordinal) : MeasuredText;

    internal DimensionGraphics Graphics => GraphicsCache.GetValue(this, static d => DimensionGraphics.Build(d));

    public override Bounds2 Bounds => Graphics.Bounds;

    /// <summary>
    /// The sector measured by an angular dimension: start direction and counterclockwise sweep between two of the
    /// four rays (±P1, ±P2 from the vertex) that contains the direction of <see cref="LinePoint"/>.
    /// </summary>
    public (double Start, double Sweep, Vector2 StartRay, Vector2 EndRay) AngularSector()
    {
        var r1 = P1 - P3;
        var r2 = P2 - P3;
        var rays = new[] { r1, r2, -r1, -r2 };
        var order = rays.Select((r, i) => (Angle: Angles.Normalize(r.Angle), Index: i)).OrderBy(x => x.Angle).ToArray();
        var w = LinePoint - P3;
        var wa = w.LengthSquared > 0 ? Angles.Normalize(w.Angle) : Angles.Normalize(((r1 / Math.Max(r1.Length, 1e-300)) + (r2 / Math.Max(r2.Length, 1e-300))).Angle);
        for (var k = 0; k < 4; k++)
        {
            var a = order[k];
            var b = order[(k + 1) % 4];
            var sweep = Angles.Normalize(b.Angle - a.Angle);
            if (Angles.Normalize(wa - a.Angle) <= sweep)
            {
                return (a.Angle, sweep, rays[a.Index], rays[b.Index]);
            }
        }

        return (order[0].Angle, Angles.Normalize(order[1].Angle - order[0].Angle), rays[order[0].Index], rays[order[1].Index]);
    }

    public override string? Validate(Tolerance tolerance)
    {
        if ((CheckFinite(P1, "Dimension point") ?? CheckFinite(P2, "Dimension point") ?? CheckFinite(P3, "Dimension point")
            ?? CheckFinite(LinePoint, "Dimension line point")) is { } e)
        {
            return e;
        }

        if (!Enum.IsDefined(Kind) || !Enum.IsDefined(Units))
        {
            return "Unknown dimension kind or units.";
        }

        if (!double.IsFinite(Rotation))
        {
            return "Dimension rotation is not finite.";
        }

        if (Breaks?.Validate() is { } breakError)
        {
            return breakError;
        }

        if (Override is { } o && (o.Length > MaxOverrideLength || o.Any(char.IsControl)))
        {
            return "Dimension text override is too long or contains control characters.";
        }

        if (Kind is DimensionKind.Radius or DimensionKind.Diameter && P1.DistanceTo(P3) <= tolerance.Linear)
        {
            return "A radius or diameter dimension needs a radius greater than zero.";
        }

        if (Kind == DimensionKind.ArcLength && (P1.DistanceTo(P3) <= tolerance.Linear
            || Math.Abs(P2.DistanceTo(P3) - P1.DistanceTo(P3)) > Math.Max(tolerance.Linear, 1e-9 * P1.DistanceTo(P3))
            || P1.DistanceTo(P3) * ArcSweep <= tolerance.Linear))
        {
            return "An arc length dimension needs two different points on one arc about its centre.";
        }

        if (Kind == DimensionKind.Angular && (P1.DistanceTo(P3) <= tolerance.Linear || P2.DistanceTo(P3) <= tolerance.Linear))
        {
            return "An angular dimension needs points away from its vertex.";
        }

        if (!double.IsFinite(SizeFactor) || !(SizeFactor > 0))
        {
            return "A dimension's size factor must be positive.";
        }

        return Style.Validate();
    }

    public override Entity RemapReferences(IReadOnlyDictionary<EntityId, EntityId> map)
    {
        ArgumentNullException.ThrowIfNull(map);
        DimRef? M(DimRef? r) => r is { } v && map.TryGetValue(v.Entity, out var n) ? v with { Entity = n } : r;
        var next = this with { Ref1 = M(Ref1), Ref2 = M(Ref2) };
        return next.Ref1 == Ref1 && next.Ref2 == Ref2 ? this : next;
    }

    public override string? ValidateReferences(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var table = state.FindDimStyle(Style.Id);
        if (table is null)
        {
            return "Dimension uses a dimension style that does not exist.";
        }

        if (!table.Equals(Style))
        {
            return $"Dimension does not match dimension style '{table.Name}'.";
        }

        if (Units != state.ActiveUnits)
        {
            return state.IsPaperSpace ? "A dimension on a layout must measure millimetres." : "Dimension units differ from the drawing units.";
        }

        if (IsAssociative && !RefsResolve(state))
        {
            return "An associative dimension refers to an object or feature that does not exist.";
        }

        return null;
    }

    private bool RefsResolve(DrawingState state)
    {
        bool Ok(DimRef? r) => r is not { } v || v.Feature switch
        {
            DimFeature.Curve => Associativity.ResolveCurve(state, v) is not null,
            DimFeature.Segment => Associativity.ResolveSegment(state, v) is not null,
            _ => Associativity.ResolvePoint(state, v) is not null,
        };

        return Ok(Ref1) && Ok(Ref2);
    }

    public override double DistanceTo(Point2 p) => Graphics.DistanceTo(p);

    public override bool Crosses(Bounds2 window, Tolerance tolerance) => Graphics.Crosses(window);

    public override Entity Transform(Transform2 transform)
    {
        if (!transform.TryGetUniformScale(1e-12, out _))
        {
            throw new NotSupportedException("A dimension can only be transformed by uniform scale, rotation, mirror or move.");
        }

        var u = transform.Apply(Direction);
        var swap = Kind == DimensionKind.ArcLength && transform.IsMirroring; // keep the arc counterclockwise from P1 to P2
        return this with
        {
            P1 = transform.Apply(swap ? P2 : P1),
            P2 = transform.Apply(swap ? P1 : P2),
            P3 = transform.Apply(P3),
            LinePoint = transform.Apply(LinePoint),
            Rotation = Kind is DimensionKind.Linear or DimensionKind.Ordinate ? u.Angle : Rotation,
            Breaks = Breaks?.Transform(transform),
        };
    }

    public override IEnumerable<Curve2> Curves() => [];

    public override IEnumerable<DisplayPart> Display() => Graphics.Parts(Color, LayerId);
}
