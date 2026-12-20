using System.Collections.Immutable;
using System.Globalization;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>Stable constraint identifier.</summary>
public readonly record struct ConstraintId(Guid Value)
{
    public static ConstraintId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString("D", CultureInfo.InvariantCulture);
}

/// <summary>What a constraint keeps true (D-054). The first group is geometric, the second dimensional.</summary>
public enum ConstraintKind
{
    /// <summary>Two points at the same place.</summary>
    Coincident,

    /// <summary>A point on a line (its infinite extension), circle or arc.</summary>
    PointOnObject,

    /// <summary>A line, or the line through two points, parallel to the X axis.</summary>
    Horizontal,

    /// <summary>A line, or the line through two points, parallel to the Y axis.</summary>
    Vertical,
    Parallel,
    Perpendicular,

    /// <summary>Two lines on one infinite line.</summary>
    Collinear,

    /// <summary>A line and a circle or arc, or two circles or arcs, touching without crossing.</summary>
    Tangent,

    /// <summary>Circles or arcs with the same centre.</summary>
    Concentric,

    /// <summary>Two lines of the same length, or two circles or arcs of the same radius.</summary>
    Equal,

    /// <summary>A point kept where it is (<see cref="Constraint.Values"/> holds X and Y).</summary>
    Fix,

    /// <summary>The true distance between two points.</summary>
    Distance,

    /// <summary>The X distance between two points.</summary>
    HorizontalDistance,

    /// <summary>The Y distance between two points.</summary>
    VerticalDistance,
    Radius,
    Diameter,

    /// <summary>The angle from the first line to the second, in radians.</summary>
    Angle,
}

/// <summary>Which part of an object a constraint refers to.</summary>
public enum GeometryPart
{
    /// <summary>The whole object: a line, circle or arc.</summary>
    Object,
    Start,
    End,
    Center,

    /// <summary>Polyline vertex <see cref="GeometryRef.Index"/>.</summary>
    Vertex,

    /// <summary>Straight polyline segment <see cref="GeometryRef.Index"/> (from that vertex to the next).</summary>
    Segment,

    /// <summary>A point object's location.</summary>
    Location,
}

/// <summary>A part of an object: a point (start, end, centre, vertex, location) or a curve (object, segment).</summary>
public readonly record struct GeometryRef(EntityId Entity, GeometryPart Part, int Index = 0)
{
    public bool IsPoint => Part is GeometryPart.Start or GeometryPart.End or GeometryPart.Center or GeometryPart.Vertex or GeometryPart.Location;
}

/// <summary>
/// A geometric or dimensional constraint between parts of objects in one space (D-054). Dimensional constraints
/// carry a <see cref="Name"/> (d1, d2, …), a <see cref="Value"/> in drawing units (radians for angles) and the
/// position of their label. <see cref="Sense"/> records which of two equivalent configurations was chosen when the
/// constraint was made (a tangent's side, a horizontal distance's direction), so the geometry does not flip.
/// </summary>
public sealed record Constraint
{
    public const int MaxNameLength = 32;

    public Constraint(ConstraintId id, ConstraintKind kind, ImmutableArray<GeometryRef> refs)
    {
        Id = id;
        Kind = kind;
        Refs = refs.IsDefault ? [] : refs;
    }

    public ConstraintId Id { get; init; }

    public ConstraintKind Kind { get; init; }

    public ImmutableArray<GeometryRef> Refs { get; init; }

    /// <summary>The dimensional value; for <see cref="ConstraintKind.Fix"/> unused (see <see cref="Values"/>).</summary>
    public double Value { get; init; }

    /// <summary>Extra numbers: the fixed X and Y of a <see cref="ConstraintKind.Fix"/>.</summary>
    public ImmutableArray<double> Values { get; init; } = [];

    /// <summary>+1 or −1: the chosen configuration (see the type's summary).</summary>
    public int Sense { get; init; } = 1;

    /// <summary>The parameter name of a dimensional constraint.</summary>
    public string? Name { get; init; }

    /// <summary>Where a dimensional constraint's label sits.</summary>
    public Point2 Location { get; init; }

    public bool IsDimensional => Kind >= ConstraintKind.Distance;

    public IEnumerable<EntityId> Entities => Refs.Select(r => r.Entity).Distinct();

    /// <summary>A short name for messages and lists.</summary>
    public string Describe() => Kind switch
    {
        ConstraintKind.PointOnObject => "Coincident (point on object)",
        ConstraintKind.HorizontalDistance => "Horizontal distance",
        ConstraintKind.VerticalDistance => "Vertical distance",
        _ => Kind.ToString(),
    };

    public bool Equals(Constraint? other) =>
        other is not null && Id == other.Id && Kind == other.Kind && Refs.SequenceEqual(other.Refs) && Value.Equals(other.Value)
        && Values.SequenceEqual(other.Values) && Sense == other.Sense && Name == other.Name && Location == other.Location;

    public override int GetHashCode() => HashCode.Combine(Id, Kind, Refs.Length, Value, Name);

    /// <summary>Shape checks that do not need the drawing; null when valid.</summary>
    public string? ValidateShape()
    {
        if (!Enum.IsDefined(Kind))
        {
            return "Unknown constraint kind.";
        }

        var (count, points) = Kind switch
        {
            ConstraintKind.Coincident => (2, true),
            ConstraintKind.Fix => (1, true),
            ConstraintKind.Distance or ConstraintKind.HorizontalDistance or ConstraintKind.VerticalDistance => (2, true),
            ConstraintKind.Horizontal or ConstraintKind.Vertical => (Refs.Length == 2 ? 2 : 1, Refs.Length == 2),
            ConstraintKind.Radius or ConstraintKind.Diameter => (1, false),
            _ => (2, false),
        };
        if (Refs.Length != count)
        {
            return $"A {Describe()} constraint needs {count} reference{(count == 1 ? string.Empty : "s")}.";
        }

        if (Kind == ConstraintKind.PointOnObject ? !Refs[0].IsPoint || Refs[1].IsPoint : Refs.Any(r => r.IsPoint != points))
        {
            return $"A {Describe()} constraint refers to the wrong kind of geometry.";
        }

        if (Refs.Any(r => r.Index < 0))
        {
            return "A constraint refers to a negative vertex or segment number.";
        }

        if (Kind == ConstraintKind.Fix && (Values.Length != 2 || !Values.All(double.IsFinite)))
        {
            return "A fixed point needs its X and Y.";
        }

        if (Sense is not (1 or -1))
        {
            return "A constraint's sense must be +1 or -1.";
        }

        if (IsDimensional)
        {
            if (!double.IsFinite(Value) || !double.IsFinite(Location.X) || !double.IsFinite(Location.Y))
            {
                return "A dimensional constraint has a value or label position that is not a number.";
            }

            if (Kind != ConstraintKind.Angle && Value < 0)
            {
                return "A distance, radius or diameter constraint cannot be negative.";
            }

            if (Kind is ConstraintKind.Distance or ConstraintKind.Radius or ConstraintKind.Diameter && Value <= 0)
            {
                return "A distance, radius or diameter constraint must be greater than zero.";
            }

            if (string.IsNullOrWhiteSpace(Name) || Name.Length > MaxNameLength || !IsValidName(Name))
            {
                return "A dimensional constraint needs a name of letters, digits and underscores, starting with a letter (up to 32 characters).";
            }
        }
        else if (Name is not null)
        {
            return "Only dimensional constraints have names.";
        }

        if (Refs.Select(r => r.Entity).Distinct().Count() == 1 && Refs.Length == 2 && Refs[0] == Refs[1])
        {
            return "A constraint cannot refer to the same part twice.";
        }

        return null;
    }

    public static bool IsValidName(string name) =>
        name.Length > 0 && char.IsAsciiLetter(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
}
