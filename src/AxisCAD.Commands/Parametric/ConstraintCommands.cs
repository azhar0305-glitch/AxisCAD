using System.Globalization;
using AxisCAD.Geometry;
using AxisCAD.Commands.Input;
using AxisCAD.Model;

namespace AxisCAD.Commands.Parametric;

/// <summary>Turning picks into the parts of objects that constraints refer to (D-054).</summary>
internal static class ConstraintPicks
{
    /// <summary>What a pick has to find.</summary>
    public enum Want
    {
        Point,
        Line,
        Circle,
        Curve,
    }

    /// <summary>The point parts of an object: ends, centre, vertices, a point's location.</summary>
    public static IEnumerable<GeometryRef> PointsOf(Entity e) => e switch
    {
        LineEntity => [new(e.Id, GeometryPart.Start), new(e.Id, GeometryPart.End)],
        CircleEntity => [new(e.Id, GeometryPart.Center)],
        ArcEntity => [new(e.Id, GeometryPart.Start), new(e.Id, GeometryPart.End), new(e.Id, GeometryPart.Center)],
        PolylineEntity p => Enumerable.Range(0, p.Vertices.Length).Select(i => new GeometryRef(e.Id, GeometryPart.Vertex, i)),
        PointEntity => [new(e.Id, GeometryPart.Location)],
        _ => [],
    };

    /// <summary>The part of <paramref name="e"/> a pick at <paramref name="at"/> means, or why there is none.</summary>
    public static GeometryRef? Find(Entity e, Point2 at, Want want, out string? error)
    {
        error = null;
        switch (want)
        {
            case Want.Point:
            {
                var best = PointsOf(e).Select(r => (Ref: r, D: ConstraintGeometry.PointOf(e, r).DistanceTo(at))).OrderBy(x => x.D).FirstOrDefault();
                if (best.Ref == default)
                {
                    error = $"A {e.TypeName} has no points to constrain.";
                    return null;
                }

                return best.Ref;
            }

            default:
            {
                GeometryRef? curve = e switch
                {
                    LineEntity or CircleEntity or ArcEntity => new GeometryRef(e.Id, GeometryPart.Object),
                    PolylineEntity p => NearestSegment(p, at),
                    _ => null,
                };
                if (curve is not { } r)
                {
                    error = $"A {e.TypeName} cannot be constrained this way; pick a line, polyline segment, circle or arc.";
                    return null;
                }

                if (e is PolylineEntity poly && poly.Vertices[r.Index].Bulge != 0)
                {
                    error = "Only straight polyline segments can be constrained.";
                    return null;
                }

                var linear = ConstraintGeometry.IsLinear(e, r);
                if (want == Want.Line && !linear)
                {
                    error = "Pick a line or a straight polyline segment.";
                    return null;
                }

                if (want == Want.Circle && linear)
                {
                    error = "Pick a circle or an arc.";
                    return null;
                }

                return r;
            }
        }
    }

    private static GeometryRef NearestSegment(PolylineEntity p, Point2 at)
    {
        var best = 0;
        var bestDistance = double.PositiveInfinity;
        for (var i = 0; i < p.SegmentCount; i++)
        {
            var a = p.Vertices[i].Position;
            var b = p.Vertices[(i + 1) % p.Vertices.Length].Position;
            var d = DistanceToSegment(a, b, at);
            if (d < bestDistance)
            {
                (best, bestDistance) = (i, d);
            }
        }

        return new GeometryRef(p.Id, GeometryPart.Segment, best);
    }

    internal static double DistanceToSegment(Point2 a, Point2 b, Point2 p)
    {
        var ab = b - a;
        var lengthSquared = ab.Dot(ab);
        var t = lengthSquared <= 0 ? 0 : Math.Clamp((p - a).Dot(ab) / lengthSquared, 0, 1);
        return (a + (ab * t)).DistanceTo(p);
    }

    /// <summary>Adds <paramref name="constraint"/> in one transaction and reports what is left free.</summary>
    public static bool Commit(CommandContext context, Constraint constraint)
    {
        var tolerance = context.Tolerance;
        if (!context.TryCommit($"Add {constraint.Describe().ToLowerInvariant()} constraint", tx => tx.Update(s => ConstraintMaking.Add(s, constraint, tolerance))))
        {
            return false;
        }

        var freedom = ConstraintSolving.FreedomAround(context.State, constraint.Refs[0].Entity);
        var label = constraint.Name is null ? constraint.Describe() : $"{constraint.Describe()} {constraint.Name}";
        context.Info(freedom switch
        {
            0 => $"{label} constraint added. These objects are fully constrained.",
            1 => $"{label} constraint added. 1 degree of freedom is left.",
            { } n => $"{label} constraint added. {n} degrees of freedom are left.",
            _ => $"{label} constraint added.",
        });
        return true;
    }

    public static Entity? Pick(CommandContext context, Point2 at) =>
        context.PickEntity(at, e => ConstraintGeometry.CanConstrain(e) && context.IsEditable(e));
}

/// <summary>
/// GEOMCONSTRAINT and GCCOINCIDENT, GCHORIZONTAL…: a geometric constraint between picked parts of objects. The first
/// object picked stays where it is; the second moves to meet it.
/// </summary>
public sealed class GeometricConstraintCommand : CadCommand
{
    private static readonly PromptOption[] KindOptions =
    [
        new("H", "Horizontal"), new("V", "Vertical"), new("PE", "Perpendicular"), new("PA", "Parallel"),
        new("T", "Tangent"), new("C", "Coincident"), new("COL", "Collinear"), new("CON", "Concentric"),
        new("E", "Equal"), new("F", "Fix"),
    ];

    private ConstraintKind? _kind;
    private GeometryRef? _first;
    private bool _twoPoints;
    private bool _onObject;

    public GeometricConstraintCommand(ConstraintKind? kind = null)
    {
        if (kind is { } k && (k > ConstraintKind.Fix || k == ConstraintKind.PointOnObject))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        _kind = kind;
    }

    public override string Name => _kind switch
    {
        null => "GEOMCONSTRAINT",
        ConstraintKind.Coincident => "GCCOINCIDENT",
        ConstraintKind.Horizontal => "GCHORIZONTAL",
        ConstraintKind.Vertical => "GCVERTICAL",
        ConstraintKind.Parallel => "GCPARALLEL",
        ConstraintKind.Perpendicular => "GCPERPENDICULAR",
        ConstraintKind.Collinear => "GCCOLLINEAR",
        ConstraintKind.Tangent => "GCTANGENT",
        ConstraintKind.Concentric => "GCCONCENTRIC",
        ConstraintKind.Equal => "GCEQUAL",
        _ => "GCFIX",
    };

    public override Prompt Prompt
    {
        get
        {
            if (_kind is not { } kind)
            {
                return new("Choose a constraint", PromptInput.None, KindOptions);
            }

            var pick = PromptInput.Point | PromptInput.Pick;
            var want = Wanted();
            var what = want switch
            {
                ConstraintPicks.Want.Point => "point (the nearest end, centre or vertex is used)",
                ConstraintPicks.Want.Line => "line or polyline segment",
                ConstraintPicks.Want.Circle => "circle or arc",
                _ => "object",
            };
            if (_first is null)
            {
                return kind is ConstraintKind.Horizontal or ConstraintKind.Vertical && !_twoPoints
                    ? new($"Select a {what}", pick, [new("2", "2Points")])
                    : new($"Select the {(Steps == 1 ? string.Empty : "first ")}{what}", pick, []);
            }

            return kind == ConstraintKind.Coincident && !_onObject
                ? new($"Select the second {what}", pick, [new("O", "Object")])
                : new($"Select the second {what}", pick, []);
        }
    }

    private int Steps => _kind is ConstraintKind.Fix || (_kind is ConstraintKind.Horizontal or ConstraintKind.Vertical && !_twoPoints) ? 1 : 2;

    private ConstraintPicks.Want Wanted() => _kind switch
    {
        ConstraintKind.Coincident => _first is not null && _onObject ? ConstraintPicks.Want.Curve : ConstraintPicks.Want.Point,
        ConstraintKind.Fix => ConstraintPicks.Want.Point,
        ConstraintKind.Horizontal or ConstraintKind.Vertical => _twoPoints ? ConstraintPicks.Want.Point : ConstraintPicks.Want.Line,
        ConstraintKind.Parallel or ConstraintKind.Perpendicular or ConstraintKind.Collinear => ConstraintPicks.Want.Line,
        ConstraintKind.Concentric => ConstraintPicks.Want.Circle,
        _ => ConstraintPicks.Want.Curve,
    };

    public override void OnOption(string keyword)
    {
        if (_kind is null)
        {
            _kind = keyword switch
            {
                "H" => ConstraintKind.Horizontal,
                "V" => ConstraintKind.Vertical,
                "PE" => ConstraintKind.Perpendicular,
                "PA" => ConstraintKind.Parallel,
                "T" => ConstraintKind.Tangent,
                "C" => ConstraintKind.Coincident,
                "COL" => ConstraintKind.Collinear,
                "CON" => ConstraintKind.Concentric,
                "E" => ConstraintKind.Equal,
                _ => ConstraintKind.Fix,
            };
            return;
        }

        if (keyword == "2")
        {
            _twoPoints = true;
        }
        else if (keyword == "O")
        {
            _onObject = true;
        }
    }

    public override void OnPoint(Point2 point)
    {
        if (_kind is not { } kind)
        {
            Context.Error("Choose a constraint first.");
            return;
        }

        if (ConstraintPicks.Pick(Context, point) is not { } entity)
        {
            Context.Error("No object that can be constrained there (lines, polylines, circles, arcs and points can).");
            return;
        }

        if (ConstraintPicks.Find(entity, point, Wanted(), out var error) is not { } part)
        {
            Context.Error(error!);
            return;
        }

        if (_first is null && Steps == 2)
        {
            _first = part;
            return;
        }

        var constraint = kind switch
        {
            ConstraintKind.Fix => new Constraint(ConstraintId.New(), kind, [part])
            {
                Values = [ConstraintGeometry.PointOf(entity, part).X, ConstraintGeometry.PointOf(entity, part).Y],
            },
            _ when _first is null => new Constraint(ConstraintId.New(), kind, [part]),
            ConstraintKind.Coincident when _onObject => new Constraint(ConstraintId.New(), ConstraintKind.PointOnObject, [_first.Value, part]),
            _ => new Constraint(ConstraintId.New(), kind, [_first.Value, part]),
        };
        ConstraintPicks.Commit(Context, ConstraintMaking.Orient(Context.State, constraint));
        Finish();
    }

    public override void OnEnter()
    {
        Context.Info("No constraint added.");
        Finish();
    }
}

/// <summary>
/// DIMCONSTRAINT and DCALIGNED, DCHORIZONTAL, DCVERTICAL, DCRADIUS, DCDIAMETER, DCANGULAR: a named distance, radius or
/// angle the geometry keeps. The value starts as the current measurement; PARAMETERS changes it later.
/// </summary>
public sealed class DimensionalConstraintCommand : CadCommand
{
    private static readonly PromptOption[] KindOptions =
    [
        new("AL", "Aligned"), new("H", "Horizontal"), new("V", "Vertical"),
        new("R", "Radius"), new("D", "Diameter"), new("AN", "Angular"),
    ];

    private readonly List<GeometryRef> _refs = [];
    private ConstraintKind? _kind;
    private Point2? _location;
    private Constraint? _pending;

    public DimensionalConstraintCommand(ConstraintKind? kind = null)
    {
        if (kind is { } k && k < ConstraintKind.Distance)
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        _kind = kind;
    }

    public override string Name => _kind switch
    {
        null => "DIMCONSTRAINT",
        ConstraintKind.Distance => "DCALIGNED",
        ConstraintKind.HorizontalDistance => "DCHORIZONTAL",
        ConstraintKind.VerticalDistance => "DCVERTICAL",
        ConstraintKind.Radius => "DCRADIUS",
        ConstraintKind.Diameter => "DCDIAMETER",
        _ => "DCANGULAR",
    };

    private int Needed => _kind is ConstraintKind.Radius or ConstraintKind.Diameter ? 1 : 2;

    private bool IsAngle => _kind == ConstraintKind.Angle;

    public override Prompt Prompt
    {
        get
        {
            if (_kind is null)
            {
                return new("Choose a dimensional constraint", PromptInput.None, KindOptions);
            }

            var pick = PromptInput.Point | PromptInput.Pick;
            if (_refs.Count < Needed)
            {
                return _kind switch
                {
                    ConstraintKind.Radius or ConstraintKind.Diameter => new("Select a circle or arc", pick, []),
                    ConstraintKind.Angle => new($"Select the {(_refs.Count == 0 ? "first" : "second")} line or polyline segment", pick, []),
                    _ when _refs.Count == 0 => new("Select the first point (the nearest end, centre or vertex is used)", pick, [new("O", "Object")]),
                    _ => new("Select the second point", pick, []),
                };
            }

            if (_location is null)
            {
                return new("Place the label", PromptInput.Point, []);
            }

            var current = _pending!.Value;
            var shown = IsAngle
                ? LengthFormatter.FormatAngle(current, 4)
                : Context.Formatter.Format(current);
            return new($"{_pending.Name} = {shown}; type a value or Enter to keep it", PromptInput.Scalar | PromptInput.Enter, [],
                Scalar: IsAngle ? ScalarKind.Angle : ScalarKind.Length);
        }
    }

    public override void OnOption(string keyword)
    {
        if (_kind is null)
        {
            _kind = keyword switch
            {
                "AL" => ConstraintKind.Distance,
                "H" => ConstraintKind.HorizontalDistance,
                "V" => ConstraintKind.VerticalDistance,
                "R" => ConstraintKind.Radius,
                "D" => ConstraintKind.Diameter,
                _ => ConstraintKind.Angle,
            };
            return;
        }

        if (keyword == "O")
        {
            _refs.Clear();
            _objectMode = true;
        }
    }

    private bool _objectMode;

    public override void OnPoint(Point2 point)
    {
        if (_kind is not { } kind)
        {
            Context.Error("Choose a dimensional constraint first.");
            return;
        }

        if (_refs.Count >= Needed)
        {
            _location ??= point;
            Prepare(kind);
            return;
        }

        if (ConstraintPicks.Pick(Context, point) is not { } entity)
        {
            Context.Error("No object that can be constrained there (lines, polylines, circles, arcs and points can).");
            return;
        }

        var want = kind switch
        {
            ConstraintKind.Radius or ConstraintKind.Diameter => ConstraintPicks.Want.Circle,
            ConstraintKind.Angle => ConstraintPicks.Want.Line,
            _ when _objectMode => ConstraintPicks.Want.Line,
            _ => ConstraintPicks.Want.Point,
        };
        if (ConstraintPicks.Find(entity, point, want, out var error) is not { } part)
        {
            Context.Error(error!);
            return;
        }

        if (_objectMode)
        {
            // Both ends of the picked line or segment.
            _refs.AddRange(entity is PolylineEntity p
                ? [new GeometryRef(p.Id, GeometryPart.Vertex, part.Index), new GeometryRef(p.Id, GeometryPart.Vertex, (part.Index + 1) % p.Vertices.Length)]
                : [new GeometryRef(entity.Id, GeometryPart.Start), new GeometryRef(entity.Id, GeometryPart.End)]);
            return;
        }

        _refs.Add(part);
    }

    private void Prepare(ConstraintKind kind)
    {
        var draft = ConstraintMaking.Orient(Context.State, new Constraint(ConstraintId.New(), kind, [.. _refs])
        {
            Name = ConstraintSolving.NextName(Context.State),
            Location = _location!.Value,
            Value = 1,
        });
        if (ConstraintMaking.Measure(Context.State, draft) is not { } value)
        {
            Context.Error("These parts cannot be measured.");
            Finish();
            return;
        }

        _pending = draft with { Value = value };
        if (ConstraintMaking.Check(Context.State, _pending) is { } error)
        {
            Context.Error(error);
            Finish();
        }
    }

    public override void OnScalar(double value)
    {
        if (_pending is null)
        {
            Context.Error("A value is not expected here.");
            return;
        }

        Add(_pending with { Value = value }); // angles arrive in radians
    }

    public override void OnEnter()
    {
        if (_pending is null)
        {
            Context.Info("No constraint added.");
            Finish();
            return;
        }

        Add(_pending);
    }

    private void Add(Constraint constraint)
    {
        if (constraint.ValidateShape() is { } error)
        {
            Context.Error(error);
            return;
        }

        ConstraintPicks.Commit(Context, constraint);
        Finish();
    }
}

/// <summary>DELCONSTRAINT: removes every constraint of the selected objects; the objects stay where they are.</summary>
public sealed class DeleteConstraintsCommand : CadCommand
{
    public override string Name => "DELCONSTRAINT";

    public override Prompt Prompt => new("Select objects, Enter to remove their constraints", PromptInput.Selection | PromptInput.Enter, [new("A", "All")]);

    public override void Start()
    {
        if (Context.Selection.Count > 0)
        {
            Remove(Context.Selection.Items.ToHashSet());
        }
    }

    public override void OnOption(string keyword) => Remove(null);

    public override void OnEnter() => Remove(Context.Selection.Items.ToHashSet());

    private void Remove(HashSet<EntityId>? ids)
    {
        var state = Context.State;
        var doomed = state.Constraints.Where(c => ids is null || c.Refs.Any(r => ids.Contains(r.Entity))).Select(c => c.Id).ToHashSet();
        if (doomed.Count == 0)
        {
            Context.Info(ids is { Count: 0 } ? "Nothing selected." : "No constraints to remove.");
            Finish();
            return;
        }

        if (Context.TryCommit("Delete constraints", tx => tx.Update(s => s with { Constraints = s.Constraints.RemoveAll(c => doomed.Contains(c.Id)) })))
        {
            Context.Info(doomed.Count == 1 ? "1 constraint removed." : $"{doomed.Count} constraints removed.");
        }

        Finish();
    }
}

/// <summary>PARAMETERS: lists the dimensional constraints, and sets one by "name=value" or renames one.</summary>
public sealed class ParametersCommand : CadCommand
{
    private string? _renaming;
    private bool _rename;

    public override string Name => "PARAMETERS";

    public override Prompt Prompt => _rename
        ? new(_renaming is null ? "Name of the constraint to rename" : $"New name for {_renaming}", PromptInput.Text, [])
        : new("Type name=value to change a constraint, or Enter to finish", PromptInput.Text | PromptInput.Enter, [new("L", "List"), new("R", "Rename")]);

    public override void Start() => List();

    public override void OnOption(string keyword)
    {
        if (keyword == "L")
        {
            List();
        }
        else
        {
            _rename = true;
        }
    }

    public override void OnText(string text)
    {
        if (_rename)
        {
            Rename(text.Trim());
            return;
        }

        var at = text.IndexOf('=', StringComparison.Ordinal);
        if (at <= 0)
        {
            Context.Error("Type name=value, for example d1=250.");
            return;
        }

        var name = text[..at].Trim();
        var c = Find(name);
        if (c is null)
        {
            Context.Error($"There is no constraint named {name}. Type L to list them.");
            return;
        }

        var parsed = c.Kind == ConstraintKind.Angle
            ? InputParser.ParseAngleDegrees(text[(at + 1)..])
            : InputParser.ParseLength(text[(at + 1)..], Context.Units);
        if (!parsed.Success)
        {
            Context.Error(parsed.Error!);
            return;
        }

        var changed = c with { Value = parsed.Value }; // angles are parsed from degrees into radians
        if (changed.ValidateShape() is { } error)
        {
            Context.Error(error);
            return;
        }

        if (Context.TryCommit($"Set {c.Name}", tx => tx.Update(s => s with { Constraints = s.Constraints.Replace(c, changed) })))
        {
            Context.Info($"{c.Name} = {Format(changed)}.");
        }
    }

    public override void OnEnter()
    {
        if (_rename)
        {
            _rename = false;
            _renaming = null;
            return;
        }

        Finish();
    }

    private void Rename(string text)
    {
        if (_renaming is null)
        {
            if (Find(text) is null)
            {
                Context.Error($"There is no constraint named {text}.");
                return;
            }

            _renaming = text;
            return;
        }

        var c = Find(_renaming)!;
        var renamed = c with { Name = text };
        if (ConstraintMaking.Check(Context.State, renamed) is { } error)
        {
            Context.Error(error);
            return;
        }

        if (Context.TryCommit("Rename constraint", tx => tx.Update(s => s with { Constraints = s.Constraints.Replace(c, renamed) })))
        {
            Context.Info($"{c.Name} renamed to {text}.");
        }

        _rename = false;
        _renaming = null;
    }

    private Constraint? Find(string name) =>
        Context.State.Constraints.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    private void List()
    {
        var named = Context.State.Constraints.Where(c => c.Name is not null).OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var geometric = Context.State.Constraints.Count - named.Count;
        if (named.Count == 0)
        {
            Context.Info($"No dimensional constraints. {geometric} geometric constraint{(geometric == 1 ? string.Empty : "s")}.");
            return;
        }

        foreach (var c in named)
        {
            Context.Info($"  {c.Name} = {Format(c)}   ({c.Describe().ToLowerInvariant()})");
        }

        Context.Info($"{named.Count} dimensional and {geometric} geometric constraint{(geometric == 1 ? string.Empty : "s")}.");
    }

    private string Format(Constraint c) => c.Kind == ConstraintKind.Angle ? LengthFormatter.FormatAngle(c.Value, 4) : Context.Formatter.Format(c.Value);
}

/// <summary>CONSTRAINTBAR: shows or hides the constraint markers and labels on screen (they are never plotted).</summary>
public sealed class ConstraintBarCommand : CadCommand
{
    public override string Name => "CONSTRAINTBAR";

    public override Prompt Prompt => new("Constraint markers", PromptInput.Enter, [new("S", "Show"), new("H", "Hide")]);

    public override void OnOption(string keyword)
    {
        Context.Drafting.ShowConstraints = keyword == "S";
        Context.Info(keyword == "S" ? "Constraint markers shown." : "Constraint markers hidden.");
        Finish();
    }

    public override void OnEnter()
    {
        Context.Drafting.ShowConstraints = !Context.Drafting.ShowConstraints;
        Context.Info(Context.Drafting.ShowConstraints ? "Constraint markers shown." : "Constraint markers hidden.");
        Finish();
    }
}

/// <summary>
/// AUTOCONSTRAIN: adds the constraints the selected objects already satisfy: coincident ends, horizontal and vertical
/// lines, and lines tangent to circles and arcs they touch. Ones that would over-constrain are skipped.
/// </summary>
public sealed class AutoConstrainCommand : CadCommand
{
    /// <summary>Most objects one run considers (the solver works on groups of up to a few hundred values).</summary>
    public const int MaxObjects = 150;

    public override string Name => "AUTOCONSTRAIN";

    public override Prompt Prompt => new("Select objects, Enter to constrain them", PromptInput.Selection | PromptInput.Enter, []);

    public override void Start()
    {
        if (Context.Selection.Count > 0)
        {
            Run();
        }
    }

    public override void OnEnter() => Run();

    private void Run()
    {
        var state = Context.State;
        var entities = Context.Selection.Items
            .Select(id => state.Entities.GetValueOrDefault(id))
            .OfType<Entity>()
            .Where(e => ConstraintGeometry.CanConstrain(e) && Context.IsEditable(e))
            .ToList();
        if (entities.Count == 0)
        {
            Context.Info("Nothing selected that can be constrained (lines, polylines, circles, arcs and points can).");
            Finish();
            return;
        }

        if (entities.Count > MaxObjects)
        {
            Context.Error($"Select at most {MaxObjects} objects for AUTOCONSTRAIN.");
            Finish();
            return;
        }

        var candidates = Candidates(state, entities, Math.Max(Context.Tolerance.Linear * 10, Context.PickRadius * 1e-3));
        var added = 0;
        var skipped = 0;
        if (Context.TryCommit("Auto constrain", tx =>
            {
                foreach (var c in candidates)
                {
                    try
                    {
                        var oriented = ConstraintMaking.Orient(tx.Working, c);
                        var next = ConstraintMaking.Add(tx.Working, oriented, Context.Tolerance);
                        tx.Update(_ => next);
                        added++;
                    }
                    catch (TransactionException)
                    {
                        skipped++;
                    }
                }
            }))
        {
            Context.Info(added == 0
                ? "No constraints added: the objects already have them, or none applies."
                : $"{added} constraint{(added == 1 ? string.Empty : "s")} added{(skipped > 0 ? $"; {skipped} skipped (already decided by others)" : string.Empty)}.");
        }

        Finish();
    }

    internal static List<Constraint> Candidates(DrawingState state, IReadOnlyList<Entity> entities, double gap)
    {
        var list = new List<Constraint>();
        var existing = state.Constraints;
        bool Has(ConstraintKind kind, GeometryRef a, GeometryRef? b = null) => existing.Any(c => c.Kind == kind
            && (c.Refs.Length == 1 ? b is null && c.Refs[0] == a
                : b is { } bb && (c.Refs[0] == a && c.Refs[1] == bb || c.Refs[0] == bb && c.Refs[1] == a)));
        Constraint Make(ConstraintKind kind, params GeometryRef[] refs) => new(ConstraintId.New(), kind, [.. refs]);

        // Coincident ends of different objects: each end joins the first earlier end at the same place.
        var ends = entities.SelectMany(e => EndsOf(e).Select(r => (Ref: r, At: ConstraintGeometry.PointOf(e, r)))).ToList();
        for (var i = 0; i < ends.Count; i++)
        {
            for (var j = 0; j < i; j++)
            {
                if (ends[j].Ref.Entity != ends[i].Ref.Entity && ends[j].At.DistanceTo(ends[i].At) <= gap)
                {
                    if (!Has(ConstraintKind.Coincident, ends[j].Ref, ends[i].Ref))
                    {
                        list.Add(Make(ConstraintKind.Coincident, ends[j].Ref, ends[i].Ref));
                    }

                    break;
                }
            }
        }

        // Horizontal and vertical lines and straight segments.
        var lines = entities.SelectMany(LinesOf).ToList();
        foreach (var (e, r) in lines)
        {
            var (a, b) = ConstraintMaking.LineOf(e, r);
            var length = a.DistanceTo(b);
            if (length <= gap)
            {
                continue;
            }

            if (Math.Abs(b.Y - a.Y) <= gap && !Has(ConstraintKind.Horizontal, r))
            {
                list.Add(Make(ConstraintKind.Horizontal, r));
            }
            else if (Math.Abs(b.X - a.X) <= gap && !Has(ConstraintKind.Vertical, r))
            {
                list.Add(Make(ConstraintKind.Vertical, r));
            }
        }

        // Lines touching a circle or arc without crossing it.
        foreach (var circle in entities.Where(e => e is CircleEntity or ArcEntity))
        {
            var (center, radius) = circle is CircleEntity c ? (c.Center, c.Radius) : (((ArcEntity)circle).Center, ((ArcEntity)circle).Radius);
            var circleRef = new GeometryRef(circle.Id, GeometryPart.Object);
            foreach (var (e, r) in lines)
            {
                var (a, b) = ConstraintMaking.LineOf(e, r);
                if (Math.Abs(ConstraintPicks.DistanceToSegment(a, b, center) - radius) <= gap
                    && Math.Abs(InfiniteDistance(a, b, center) - radius) <= gap
                    && !Has(ConstraintKind.Tangent, r, circleRef))
                {
                    list.Add(Make(ConstraintKind.Tangent, r, circleRef));
                }
            }
        }

        return list;
    }

    private static double InfiniteDistance(Point2 a, Point2 b, Point2 p)
    {
        var d = b - a;
        return Math.Abs(d.Cross(p - a)) / Math.Max(d.Length, 1e-300);
    }

    private static IEnumerable<GeometryRef> EndsOf(Entity e) => e switch
    {
        LineEntity or ArcEntity => [new(e.Id, GeometryPart.Start), new(e.Id, GeometryPart.End)],
        PolylineEntity { IsClosed: false } p => [new(e.Id, GeometryPart.Vertex, 0), new(e.Id, GeometryPart.Vertex, p.Vertices.Length - 1)],
        PolylineEntity p => Enumerable.Range(0, p.Vertices.Length).Select(i => new GeometryRef(e.Id, GeometryPart.Vertex, i)),
        PointEntity => [new(e.Id, GeometryPart.Location)],
        _ => [],
    };

    private static IEnumerable<(Entity Entity, GeometryRef Ref)> LinesOf(Entity e) => e switch
    {
        LineEntity => [(e, new GeometryRef(e.Id, GeometryPart.Object))],
        PolylineEntity p => Enumerable.Range(0, p.SegmentCount).Where(i => p.Vertices[i].Bulge == 0).Select(i => (e, new GeometryRef(e.Id, GeometryPart.Segment, i))),
        _ => [],
    };
}

/// <summary>The constraints of an object as lines for LIST and the inspector.</summary>
public static class ConstraintText
{
    public static IEnumerable<string> Describe(DrawingState state, EntityId entity, Func<double, string> formatLength)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(formatLength);
        foreach (var c in ConstraintSolving.On(state, entity))
        {
            var value = c.Name is null
                ? string.Empty
                : " " + c.Name + " = " + (c.Kind == ConstraintKind.Angle ? LengthFormatter.FormatAngle(c.Value, 4) : formatLength(c.Value));
            var others = c.Entities.Count(id => id != entity);
            yield return $"{c.Describe()}{value}{(others > 0 ? string.Create(CultureInfo.InvariantCulture, $" (with {others} other object{(others == 1 ? string.Empty : "s")})") : string.Empty)}";
        }
    }
}
