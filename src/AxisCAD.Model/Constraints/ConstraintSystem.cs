using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// The equations of one connected group of constraints over its objects' variables (D-054). Lengths are in drawing
/// units; direction constraints use the sine or cosine of the angle between lines, so they do not depend on length.
/// </summary>
internal sealed class ConstraintSystem
{
    private readonly Dictionary<EntityId, (int Offset, Entity Entity)> _map = [];
    private readonly IReadOnlyList<Constraint> _constraints;

    public ConstraintSystem(DrawingState state, ConstraintGroup group)
    {
        var offset = 0;
        var objects = new List<(EntityId, int, Entity)>();
        foreach (var id in group.Entities)
        {
            var e = state.Entities[id];
            _map[id] = (offset, e);
            objects.Add((id, offset, e));
            offset += ConstraintGeometry.VariableCount(e);
        }

        Objects = objects;
        Values = new double[offset];
        foreach (var (_, o, e) in objects)
        {
            ConstraintGeometry.Read(e, Values.AsSpan(o, ConstraintGeometry.VariableCount(e)));
        }

        _constraints = group.Constraints;
        Equations = _constraints.Sum(c => EquationCount(c.Kind));
        var scale = Values.Length == 0 ? 1 : Values.Max(Math.Abs);
        ResidualTolerance = 1e-9 * Math.Max(1, scale);
    }

    public IReadOnlyList<(EntityId Id, int Offset, Entity Entity)> Objects { get; }

    public double[] Values { get; }

    public int Equations { get; }

    public double ResidualTolerance { get; }

    public static int EquationCount(ConstraintKind kind) => kind is ConstraintKind.Coincident or ConstraintKind.Collinear or ConstraintKind.Concentric or ConstraintKind.Fix ? 2 : 1;

    /// <summary>Why the constraint's references do not suit its kind (a circle given to Parallel, for example), or null.</summary>
    public static string? CheckKinds(DrawingState state, Constraint c)
    {
        Entity? E(int i) => state.Entities.GetValueOrDefault(c.Refs[i].Entity);
        bool Lin(int i) => ConstraintGeometry.IsLinear(E(i), c.Refs[i]);
        bool Circ(int i) => ConstraintGeometry.IsCircular(E(i), c.Refs[i]);
        var ok = c.Kind switch
        {
            ConstraintKind.Coincident or ConstraintKind.Fix or ConstraintKind.Distance or ConstraintKind.HorizontalDistance or ConstraintKind.VerticalDistance => c.Refs.All(r => r.IsPoint),
            ConstraintKind.PointOnObject => c.Refs[0].IsPoint && (Lin(1) || Circ(1)),
            ConstraintKind.Horizontal or ConstraintKind.Vertical => c.Refs.Length == 2 ? c.Refs.All(r => r.IsPoint) : Lin(0),
            ConstraintKind.Parallel or ConstraintKind.Perpendicular or ConstraintKind.Collinear or ConstraintKind.Angle => Lin(0) && Lin(1),
            ConstraintKind.Tangent => (Lin(0) || Circ(0)) && Circ(1) || Circ(0) && Lin(1),
            ConstraintKind.Concentric => Circ(0) && Circ(1),
            ConstraintKind.Equal => Lin(0) && Lin(1) || Circ(0) && Circ(1),
            ConstraintKind.Radius or ConstraintKind.Diameter => Circ(0),
            _ => false,
        };
        return ok ? null : $"A {c.Describe().ToLowerInvariant()} constraint cannot join these objects.";
    }

    public double MaxResidual(double[] x)
    {
        var f = new double[Equations];
        Residuals(x, f);
        return f.Length == 0 ? 0 : f.Max(Math.Abs);
    }

    /// <summary>The objects that change, or null when the equations cannot be met (or give a degenerate object).</summary>
    public List<(EntityId Id, Entity Entity)>? Solve(double[] weights, Tolerance tolerance) => Solve(weights, tolerance, out _);

    public List<(EntityId Id, Entity Entity)>? Solve(double[] weights, Tolerance tolerance, out double[] values)
    {
        values = Values;
        SolverResult result;
        try
        {
            result = NonlinearSolver.Solve(Values, weights, Equations, Residuals, ResidualTolerance);
        }
        catch (InvalidOperationException ex)
        {
            throw new TransactionException(ex.Message, ex);
        }

        if (!result.Converged)
        {
            return null;
        }

        values = result.Values;

        var changed = new List<(EntityId, Entity)>();
        foreach (var (id, offset, entity) in Objects)
        {
            var count = ConstraintGeometry.VariableCount(entity);
            var same = true;
            for (var k = 0; k < count && same; k++)
            {
                same = result.Values[offset + k].Equals(Values[offset + k]);
            }

            if (same)
            {
                continue;
            }

            if (ConstraintGeometry.Write(entity, result.Values.AsSpan(offset, count), tolerance) is not { } next)
            {
                return null;
            }

            changed.Add((id, next));
        }

        return changed;
    }

    public int Rank()
    {
        var free = Enumerable.Range(0, Values.Length).ToArray();
        try
        {
            return NonlinearSolver.Rank(Values, free, Equations, Residuals);
        }
        catch (InvalidOperationException ex)
        {
            throw new TransactionException(ex.Message, ex);
        }
    }

    /// <summary>The constraint with the largest residual at the current values (for error messages).</summary>
    public Constraint? WorstConstraint(ConstraintGroup group)
    {
        var f = new double[Equations];
        Residuals(Values, f);
        var (row, worst, best) = (0, (Constraint?)null, 0.0);
        foreach (var c in group.Constraints)
        {
            for (var k = 0; k < EquationCount(c.Kind); k++, row++)
            {
                if (Math.Abs(f[row]) > best)
                {
                    (worst, best) = (c, Math.Abs(f[row]));
                }
            }
        }

        return worst;
    }

    public void Residuals(double[] x, double[] f)
    {
        var row = 0;
        foreach (var c in _constraints)
        {
            row = Evaluate(c, x, f, row);
        }
    }

    private int Evaluate(Constraint c, double[] x, double[] f, int row)
    {
        var r = c.Refs;
        switch (c.Kind)
        {
            case ConstraintKind.Coincident:
            {
                var d = P(r[1], x) - P(r[0], x);
                f[row++] = d.X;
                f[row++] = d.Y;
                break;
            }

            case ConstraintKind.PointOnObject:
            {
                var p = P(r[0], x);
                if (IsLinear(r[1]))
                {
                    var (a, b) = L(r[1], x);
                    f[row++] = SignedDistance(a, b, p);
                }
                else
                {
                    var (center, radius) = C(r[1], x);
                    f[row++] = p.DistanceTo(center) - radius;
                }

                break;
            }

            case ConstraintKind.Horizontal or ConstraintKind.Vertical:
            {
                var (a, b) = r.Length == 2 ? (P(r[0], x), P(r[1], x)) : L(r[0], x);
                f[row++] = c.Kind == ConstraintKind.Horizontal ? b.Y - a.Y : b.X - a.X;
                break;
            }

            case ConstraintKind.Parallel or ConstraintKind.Perpendicular:
            {
                var u = Dir(r[0], x);
                var v = Dir(r[1], x);
                var len = Math.Max(u.Length * v.Length, 1e-300);
                f[row++] = (c.Kind == ConstraintKind.Parallel ? u.Cross(v) : u.Dot(v)) / len;
                break;
            }

            case ConstraintKind.Collinear:
            {
                var (a, b) = L(r[0], x);
                var (p, q) = L(r[1], x);
                f[row++] = SignedDistance(a, b, p);
                f[row++] = SignedDistance(a, b, q);
                break;
            }

            case ConstraintKind.Tangent:
            {
                if (IsLinear(r[0]) || IsLinear(r[1]))
                {
                    var (lineRef, circleRef) = IsLinear(r[0]) ? (r[0], r[1]) : (r[1], r[0]);
                    var (a, b) = L(lineRef, x);
                    var (center, radius) = C(circleRef, x);
                    f[row++] = (c.Sense * SignedDistance(a, b, center)) - radius;
                }
                else
                {
                    var (c1, r1) = C(r[0], x);
                    var (c2, r2) = C(r[1], x);
                    var d = c1.DistanceTo(c2);
                    f[row++] = c.Sense > 0 ? d - (r1 + r2) : d - Math.Abs(r1 - r2);
                }

                break;
            }

            case ConstraintKind.Concentric:
            {
                var d = C(r[1], x).Center - C(r[0], x).Center;
                f[row++] = d.X;
                f[row++] = d.Y;
                break;
            }

            case ConstraintKind.Equal:
                f[row++] = IsLinear(r[0]) ? Dir(r[0], x).Length - Dir(r[1], x).Length : C(r[0], x).Radius - C(r[1], x).Radius;
                break;
            case ConstraintKind.Fix:
            {
                var p = P(r[0], x);
                f[row++] = p.X - c.Values[0];
                f[row++] = p.Y - c.Values[1];
                break;
            }

            case ConstraintKind.Distance:
                f[row++] = P(r[0], x).DistanceTo(P(r[1], x)) - c.Value;
                break;
            case ConstraintKind.HorizontalDistance:
                f[row++] = (c.Sense * (P(r[1], x).X - P(r[0], x).X)) - c.Value;
                break;
            case ConstraintKind.VerticalDistance:
                f[row++] = (c.Sense * (P(r[1], x).Y - P(r[0], x).Y)) - c.Value;
                break;
            case ConstraintKind.Radius:
                f[row++] = C(r[0], x).Radius - c.Value;
                break;
            case ConstraintKind.Diameter:
                f[row++] = (2 * C(r[0], x).Radius) - c.Value;
                break;
            case ConstraintKind.Angle:
            {
                var u = Dir(r[0], x);
                var v = Dir(r[1], x);
                f[row++] = Angles.NormalizeSigned(Math.Atan2(u.Cross(v), u.Dot(v)) - (c.Sense * c.Value));
                break;
            }

            default:
                throw new InvalidOperationException($"Unknown constraint kind {c.Kind}.");
        }

        return row;
    }

    private static double SignedDistance(Point2 a, Point2 b, Point2 p)
    {
        var d = b - a;
        return d.Cross(p - a) / Math.Max(d.Length, 1e-300);
    }

    private bool IsLinear(GeometryRef r) => ConstraintGeometry.IsLinear(_map[r.Entity].Entity, r);

    private Vector2 Dir(GeometryRef r, double[] x)
    {
        var (a, b) = L(r, x);
        return b - a;
    }

    private Point2 P(GeometryRef r, double[] x)
    {
        var (o, e) = _map[r.Entity];
        return e switch
        {
            LineEntity => r.Part == GeometryPart.End ? new Point2(x[o + 2], x[o + 3]) : new Point2(x[o], x[o + 1]),
            CircleEntity => new Point2(x[o], x[o + 1]),
            ArcEntity => r.Part switch
            {
                GeometryPart.Start => new Point2(x[o] + (x[o + 2] * Math.Cos(x[o + 3])), x[o + 1] + (x[o + 2] * Math.Sin(x[o + 3]))),
                GeometryPart.End => new Point2(x[o] + (x[o + 2] * Math.Cos(x[o + 4])), x[o + 1] + (x[o + 2] * Math.Sin(x[o + 4]))),
                _ => new Point2(x[o], x[o + 1]),
            },
            PolylineEntity => new Point2(x[o + (2 * r.Index)], x[o + (2 * r.Index) + 1]),
            _ => new Point2(x[o], x[o + 1]),
        };
    }

    private (Point2 A, Point2 B) L(GeometryRef r, double[] x)
    {
        var (o, e) = _map[r.Entity];
        if (e is PolylineEntity p)
        {
            var j = (r.Index + 1) % p.Vertices.Length;
            return (new Point2(x[o + (2 * r.Index)], x[o + (2 * r.Index) + 1]), new Point2(x[o + (2 * j)], x[o + (2 * j) + 1]));
        }

        return (new Point2(x[o], x[o + 1]), new Point2(x[o + 2], x[o + 3]));
    }

    private (Point2 Center, double Radius) C(GeometryRef r, double[] x)
    {
        var o = _map[r.Entity].Offset;
        return (new Point2(x[o], x[o + 1]), x[o + 2]);
    }
}
