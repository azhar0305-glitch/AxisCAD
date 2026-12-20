using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// How constrainable objects map to solver variables (D-054): a line is its two ends (4 numbers), a circle its
/// centre and radius (3), an arc its centre, radius, start and end angle (5), a polyline its vertices (2 each, bulges
/// kept), a point its location (2). Everything else cannot be constrained.
/// </summary>
public static class ConstraintGeometry
{
    /// <summary>The number of solver variables of an object, 0 when it cannot be constrained.</summary>
    public static int VariableCount(Entity entity) => entity switch
    {
        LineEntity => 4,
        CircleEntity => 3,
        ArcEntity => 5,
        PolylineEntity p => 2 * p.Vertices.Length,
        PointEntity => 2,
        _ => 0,
    };

    public static bool CanConstrain(Entity entity) => VariableCount(entity) > 0;

    /// <summary>Writes the object's variables into <paramref name="into"/>.</summary>
    public static void Read(Entity entity, Span<double> into)
    {
        switch (entity)
        {
            case LineEntity l:
                (into[0], into[1], into[2], into[3]) = (l.Start.X, l.Start.Y, l.End.X, l.End.Y);
                break;
            case CircleEntity c:
                (into[0], into[1], into[2]) = (c.Center.X, c.Center.Y, c.Radius);
                break;
            case ArcEntity a:
                (into[0], into[1], into[2], into[3], into[4]) = (a.Center.X, a.Center.Y, a.Radius, a.StartAngle, a.StartAngle + a.Sweep);
                break;
            case PolylineEntity p:
                for (var i = 0; i < p.Vertices.Length; i++)
                {
                    (into[2 * i], into[(2 * i) + 1]) = (p.Vertices[i].Position.X, p.Vertices[i].Position.Y);
                }

                break;
            case PointEntity pt:
                (into[0], into[1]) = (pt.Location.X, pt.Location.Y);
                break;
            default:
                throw new ArgumentException($"A {entity.TypeName} cannot be constrained.", nameof(entity));
        }
    }

    /// <summary>The object with its variables replaced, or null when the result is degenerate (zero length or radius).</summary>
    public static Entity? Write(Entity entity, ReadOnlySpan<double> v, Tolerance tolerance)
    {
        ArgumentNullException.ThrowIfNull(tolerance);
        foreach (var value in v)
        {
            if (!double.IsFinite(value))
            {
                return null;
            }
        }

        switch (entity)
        {
            case LineEntity l:
                var line = l with { Start = new Point2(v[0], v[1]), End = new Point2(v[2], v[3]) };
                return line.Start.DistanceTo(line.End) > tolerance.Linear ? line : null;
            case CircleEntity c:
                return v[2] > tolerance.Linear ? c with { Center = new Point2(v[0], v[1]), Radius = v[2] } : null;
            case ArcEntity a:
                var sweep = v[4] - v[3];
                sweep -= Angles.TwoPi * Math.Floor(sweep / Angles.TwoPi);
                if (!(v[2] > tolerance.Linear) || sweep * v[2] <= tolerance.Linear || sweep >= Angles.TwoPi - tolerance.Angular)
                {
                    return null;
                }

                return a with { Center = new Point2(v[0], v[1]), Radius = v[2], StartAngle = Angles.Normalize(v[3]), Sweep = sweep };
            case PolylineEntity p:
                var vertices = p.Vertices.ToBuilder();
                for (var i = 0; i < vertices.Count; i++)
                {
                    vertices[i] = vertices[i] with { Position = new Point2(v[2 * i], v[(2 * i) + 1]) };
                }

                var poly = p with { Vertices = vertices.MoveToImmutable() };
                return poly.Validate(tolerance) is null ? poly : null;
            case PointEntity pt:
                return pt with { Location = new Point2(v[0], v[1]) };
            default:
                return null;
        }
    }

    /// <summary>Why the part cannot be referred to, or null when it can.</summary>
    public static string? CheckRef(Entity? entity, GeometryRef r) => entity switch
    {
        null => "A constraint refers to an object that does not exist.",
        LineEntity => r.Part is GeometryPart.Object or GeometryPart.Start or GeometryPart.End ? null : Wrong(entity, r),
        CircleEntity => r.Part is GeometryPart.Object or GeometryPart.Center ? null : Wrong(entity, r),
        ArcEntity => r.Part is GeometryPart.Object or GeometryPart.Center or GeometryPart.Start or GeometryPart.End ? null : Wrong(entity, r),
        PointEntity => r.Part == GeometryPart.Location ? null : Wrong(entity, r),
        PolylineEntity p => r.Part switch
        {
            GeometryPart.Vertex when r.Index < p.Vertices.Length => null,
            GeometryPart.Segment when r.Index < p.SegmentCount && p.Vertices[r.Index].Bulge == 0 => null,
            GeometryPart.Segment when r.Index < p.SegmentCount => "Only straight polyline segments can be constrained.",
            _ => Wrong(entity, r),
        },
        _ => $"A {entity.TypeName} cannot be constrained.",
    };

    private static string Wrong(Entity e, GeometryRef r) => $"A {e.TypeName} has no {r.Part.ToString().ToLowerInvariant()}{(r.Part is GeometryPart.Vertex or GeometryPart.Segment ? " " + r.Index : string.Empty)} to constrain.";

    /// <summary>True for a reference that behaves as a line (a line, or a straight polyline segment).</summary>
    public static bool IsLinear(Entity? e, GeometryRef r) => e is LineEntity && r.Part == GeometryPart.Object || e is PolylineEntity && r.Part == GeometryPart.Segment;

    /// <summary>True for a reference that behaves as a circle (a circle or an arc).</summary>
    public static bool IsCircular(Entity? e, GeometryRef r) => e is CircleEntity or ArcEntity && r.Part == GeometryPart.Object;

    /// <summary>The current position of a point reference.</summary>
    public static Point2 PointOf(Entity entity, GeometryRef r) => entity switch
    {
        LineEntity l => r.Part == GeometryPart.End ? l.End : l.Start,
        CircleEntity c => c.Center,
        ArcEntity a => r.Part switch
        {
            GeometryPart.Start => a.Arc.StartPoint,
            GeometryPart.End => a.Arc.EndPoint,
            _ => a.Center,
        },
        PolylineEntity p => p.Vertices[r.Index].Position,
        PointEntity pt => pt.Location,
        _ => throw new ArgumentException("Not a constrainable point.", nameof(entity)),
    };

    /// <summary>A point on a curve reference to anchor its constraint marker: a line's middle, a circle's top.</summary>
    public static Point2 AnchorOf(Entity entity, GeometryRef r) => r.IsPoint ? PointOf(entity, r) : entity switch
    {
        LineEntity l => l.MidPoint,
        CircleEntity c => new Point2(c.Center.X, c.Center.Y + c.Radius),
        ArcEntity a => a.Arc.MidPoint,
        PolylineEntity p => Point2.Lerp(p.Vertices[r.Index].Position, p.Vertices[(r.Index + 1) % p.Vertices.Length].Position, 0.5),
        _ => entity.Bounds.Center,
    };
}
