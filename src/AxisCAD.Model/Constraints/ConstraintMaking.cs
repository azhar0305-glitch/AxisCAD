using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// Making constraints from the drawing as it is (D-054): orienting them to the current geometry, measuring the
/// current value of a dimensional constraint, and adding one with its objects solved in one state change.
/// </summary>
public static class ConstraintMaking
{
    /// <summary>
    /// The drawing with <paramref name="constraint"/> added and the geometry moved to satisfy it, the first object it
    /// names staying where it is. Throws <see cref="TransactionException"/> when it does not fit the objects, cannot be
    /// met, or only repeats what the other constraints already decide.
    /// </summary>
    public static DrawingState Add(DrawingState state, Constraint constraint, Tolerance tolerance)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(constraint);
        ArgumentNullException.ThrowIfNull(tolerance);
        if (Check(state, constraint) is { } error)
        {
            throw new TransactionException(error);
        }

        if (state.Constraints.Count >= DrawingState.MaxConstraints)
        {
            throw new TransactionException($"The drawing already has {DrawingState.MaxConstraints:N0} constraints.");
        }

        var next = state with { Constraints = state.Constraints.Add(constraint) };
        var solved = ConstraintSolving.Enforce(state, next, tolerance, out _);
        if (ConstraintSolving.CheckRedundant(solved, constraint) is { } redundant)
        {
            throw new TransactionException(redundant);
        }

        return solved;
    }

    /// <summary>Why <paramref name="constraint"/> cannot join these objects, or null.</summary>
    public static string? Check(DrawingState state, Constraint constraint)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(constraint);
        if (constraint.ValidateShape() is { } shape)
        {
            return shape;
        }

        foreach (var r in constraint.Refs)
        {
            var entity = state.Entities.GetValueOrDefault(r.Entity);
            if (ConstraintGeometry.CheckRef(entity, r) is { } refError)
            {
                return refError;
            }

            if (state.FindLayer(entity!.LayerId) is { IsLocked: true })
            {
                return "That object is on a locked layer.";
            }
        }

        if (constraint.Refs.Select(r => state.SpaceOf(r.Entity)).Distinct().Count() > 1)
        {
            return "A constraint can only join objects in the same space.";
        }

        if (constraint.Name is not null && state.Constraints.Any(c => c.Id != constraint.Id && string.Equals(c.Name, constraint.Name, StringComparison.OrdinalIgnoreCase)))
        {
            return $"There is already a constraint named {constraint.Name}.";
        }

        return ConstraintSystem.CheckKinds(state, constraint);
    }

    /// <summary>
    /// <paramref name="constraint"/> with the sense that matches the geometry now: the side a tangent touches from, the
    /// turn of an angle, the direction of a horizontal or vertical distance. Adding it then keeps the drawing's shape.
    /// </summary>
    public static Constraint Orient(DrawingState state, Constraint constraint)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(constraint);
        var e = constraint.Refs.Select(r => state.Entities.GetValueOrDefault(r.Entity)).ToArray();
        if (e.Any(x => x is null) || Check(state, constraint with { Name = constraint.IsDimensional ? "x" : null, Value = 1 }) is not null)
        {
            return constraint;
        }

        var r = constraint.Refs;
        double signed;
        switch (constraint.Kind)
        {
            case ConstraintKind.Tangent when ConstraintGeometry.IsLinear(e[0], r[0]) || ConstraintGeometry.IsLinear(e[1], r[1]):
            {
                var (lineIndex, circleIndex) = ConstraintGeometry.IsLinear(e[0], r[0]) ? (0, 1) : (1, 0);
                var (a, b) = LineOf(e[lineIndex]!, r[lineIndex]);
                signed = (b - a).Cross(CircleOf(e[circleIndex]!).Center - a);
                break;
            }

            case ConstraintKind.Tangent:
            {
                var (c1, r1) = CircleOf(e[0]!);
                var (c2, r2) = CircleOf(e[1]!);
                var d = c1.DistanceTo(c2);
                signed = Math.Abs(d - (r1 + r2)) <= Math.Abs(d - Math.Abs(r1 - r2)) ? 1 : -1;
                break;
            }

            case ConstraintKind.Angle:
                signed = SignedAngle(e[0]!, r[0], e[1]!, r[1]);
                break;
            case ConstraintKind.HorizontalDistance:
                signed = ConstraintGeometry.PointOf(e[1]!, r[1]).X - ConstraintGeometry.PointOf(e[0]!, r[0]).X;
                break;
            case ConstraintKind.VerticalDistance:
                signed = ConstraintGeometry.PointOf(e[1]!, r[1]).Y - ConstraintGeometry.PointOf(e[0]!, r[0]).Y;
                break;
            default:
                return constraint;
        }

        return constraint with { Sense = signed < 0 ? -1 : 1 };
    }

    /// <summary>The value a dimensional constraint has in the drawing now (radians for angles), or null.</summary>
    public static double? Measure(DrawingState state, Constraint constraint)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(constraint);
        var e = constraint.Refs.Select(r => state.Entities.GetValueOrDefault(r.Entity)).ToArray();
        if (e.Any(x => x is null) || constraint.Refs.Select((r, i) => ConstraintGeometry.CheckRef(e[i], r)).Any(x => x is not null))
        {
            return null;
        }

        var r = constraint.Refs;
        Point2 P(int i) => ConstraintGeometry.PointOf(e[i]!, r[i]);
        return constraint.Kind switch
        {
            ConstraintKind.Distance when r[0].IsPoint && r[1].IsPoint => P(0).DistanceTo(P(1)),
            ConstraintKind.HorizontalDistance when r[0].IsPoint && r[1].IsPoint => Math.Abs(P(1).X - P(0).X),
            ConstraintKind.VerticalDistance when r[0].IsPoint && r[1].IsPoint => Math.Abs(P(1).Y - P(0).Y),
            ConstraintKind.Radius when ConstraintGeometry.IsCircular(e[0], r[0]) => CircleOf(e[0]!).Radius,
            ConstraintKind.Diameter when ConstraintGeometry.IsCircular(e[0], r[0]) => 2 * CircleOf(e[0]!).Radius,
            ConstraintKind.Angle when ConstraintGeometry.IsLinear(e[0], r[0]) && ConstraintGeometry.IsLinear(e[1], r[1])
                => Math.Abs(SignedAngle(e[0]!, r[0], e[1]!, r[1])),
            _ => null,
        };
    }

    /// <summary>The two ends of a line or straight polyline segment.</summary>
    public static (Point2 A, Point2 B) LineOf(Entity entity, GeometryRef r) => entity switch
    {
        LineEntity l => (l.Start, l.End),
        PolylineEntity p => (p.Vertices[r.Index].Position, p.Vertices[(r.Index + 1) % p.Vertices.Length].Position),
        _ => throw new ArgumentException("Not a line or polyline segment.", nameof(entity)),
    };

    private static (Point2 Center, double Radius) CircleOf(Entity entity) => entity switch
    {
        CircleEntity c => (c.Center, c.Radius),
        ArcEntity a => (a.Center, a.Radius),
        _ => throw new ArgumentException("Not a circle or arc.", nameof(entity)),
    };

    private static double SignedAngle(Entity e0, GeometryRef r0, Entity e1, GeometryRef r1)
    {
        var (a0, b0) = LineOf(e0, r0);
        var (a1, b1) = LineOf(e1, r1);
        var u = b0 - a0;
        var v = b1 - a1;
        return Math.Atan2(u.Cross(v), u.Dot(v));
    }
}
