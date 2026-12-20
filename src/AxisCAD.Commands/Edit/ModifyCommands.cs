using System.Globalization;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>
/// Base for commands that repeatedly pick objects and apply one transaction per pick (OFFSET, TRIM, EXTEND).
/// The Undo option reverses this command's most recent change; Enter or Esc ends the command and keeps
/// what was already applied (each pick is a finished operation).
/// </summary>
public abstract class RepeatingPickCommand : CadCommand
{
    protected static readonly PromptOption UndoOption = new("U", "Undo");

    protected int Applied { get; private set; }

    protected IReadOnlyList<PromptOption> UndoOptions => Applied > 0 ? [UndoOption] : [];

    public override void OnOption(string keyword)
    {
        if (keyword == UndoOption.Keyword && Applied > 0)
        {
            if (Context.Document.Undo())
            {
                Applied--;
                Context.Info("Last change undone.");
                Context.Selection.Reconcile(Context.State);
            }

            return;
        }

        base.OnOption(keyword);
    }

    protected bool Commit(string description, Action<Transaction> edit)
    {
        if (!Context.TryCommit(description, edit))
        {
            return false;
        }

        Applied++;
        Context.Selection.Reconcile(Context.State);
        return true;
    }

    protected string Pickable(Entity? e, out bool ok)
    {
        ok = false;
        if (e is null)
        {
            return "No object there. Pick on an object's line.";
        }

        if (!Context.IsEditable(e))
        {
            return "That object is on a locked layer.";
        }

        ok = true;
        return string.Empty;
    }
}

/// <summary>OFFSET: distance, then repeatedly: pick an object, pick the side. Creates a new object each time.</summary>
public sealed class OffsetCommand : RepeatingPickCommand
{
    private bool _distanceSet;
    private Entity? _source;

    public override string Name => "OFFSET";

    private double? Distance => Context.Drafting.OffsetDistance;

    public override Prompt Prompt
    {
        get
        {
            if (!_distanceSet)
            {
                var current = Distance is { } d ? $" <{Context.Formatter.Format(d)}>" : string.Empty;
                return new Prompt("Specify offset distance" + current, PromptInput.Scalar | PromptInput.Point | (Distance is null ? 0 : PromptInput.Enter), []);
            }

            return _source is null
                ? new Prompt("Select object to offset, Enter to finish", PromptInput.Point | PromptInput.Pick | PromptInput.Enter, UndoOptions)
                : new Prompt("Specify point on side to offset", PromptInput.Point, []);
        }
    }

    private Point2? _distanceFirst;

    public override void OnScalar(double value)
    {
        if (!_distanceSet)
        {
            SetDistance(value);
            return;
        }

        base.OnScalar(value);
    }

    public override void OnPoint(Point2 point)
    {
        if (!_distanceSet)
        {
            // Distance by two points.
            if (_distanceFirst is not { } first)
            {
                _distanceFirst = point;
                return;
            }

            SetDistance(first.DistanceTo(point));
            return;
        }

        if (_source is null)
        {
            var e = Context.PickEntity(point);
            var message = Pickable(e, out var ok);
            if (!ok)
            {
                Context.Error(message);
                return;
            }

            if (e is PointEntity)
            {
                Context.Error("A point cannot be offset.");
                return;
            }

            _source = e;
            return;
        }

        var result = ModifyGeometry.Offset(_source, Distance!.Value, point, Context.Tolerance, out var error);
        if (result is null)
        {
            Context.Error(error!);
            return;
        }

        if (Commit("Offset", tx => tx.Add(result)))
        {
            _source = null;
        }
    }

    public override void OnEnter()
    {
        if (!_distanceSet && Distance is not null)
        {
            _distanceSet = true;
            return;
        }

        if (_source is not null)
        {
            _source = null; // back to object selection
            return;
        }

        Finish();
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (!_distanceSet && _distanceFirst is { } f)
        {
            preview.Guides.Add((f, cursor));
        }

        if (_source is not null && ModifyGeometry.Offset(_source, Distance!.Value, cursor, Context.Tolerance, out _) is { } p)
        {
            preview.Entities.Add(p);
        }
    }

    private void SetDistance(double value)
    {
        if (!(value > Context.Tolerance.Linear) || !double.IsFinite(value))
        {
            Context.Error("Offset distance must be greater than zero.");
            _distanceFirst = null;
            return;
        }

        Context.Drafting.OffsetDistance = value;
        _distanceSet = true;
    }
}

/// <summary>
/// TRIM / EXTEND: select boundary edges (Enter with none selected uses every displayed object), then
/// repeatedly pick objects: TRIM removes the picked part between crossings; EXTEND lengthens the nearer
/// end to the next boundary. Boundaries may be on locked layers; picked objects must be editable.
/// Hovering shows the part that would be removed (TRIM) or the extended object (EXTEND).
/// </summary>
public sealed class TrimExtendCommand(bool extend) : RepeatingPickCommand
{
    private IReadOnlyList<EntityId>? _boundaries; // null = not chosen yet; empty = all objects

    public override string Name => extend ? "EXTEND" : "TRIM";

    public override Prompt Prompt => _boundaries is null
        ? new Prompt("Select boundary edges, Enter for all objects", PromptInput.Selection | PromptInput.Enter, [])
        : new Prompt(extend ? "Select object to extend, Enter to finish" : "Select object to trim, Enter to finish",
            PromptInput.Point | PromptInput.Pick | PromptInput.Enter, UndoOptions);

    public override void Start()
    {
        if (Context.Selection.Count > 0)
        {
            TakeBoundaries();
        }
    }

    public override void OnEnter()
    {
        if (_boundaries is null)
        {
            TakeBoundaries();
            return;
        }

        Finish();
    }

    public override void OnPoint(Point2 point)
    {
        if (_boundaries is null)
        {
            base.OnPoint(point);
            return;
        }

        var target = Context.PickEntity(point);
        var message = Pickable(target, out var ok);
        if (!ok)
        {
            Context.Error(message);
            return;
        }

        if (extend)
        {
            var result = ModifyGeometry.Extend(target!, point, Boundaries(target!), Context.Tolerance, out var error);
            if (result is null)
            {
                Context.Error(error!);
                return;
            }

            Commit("Extend", tx => tx.Replace(result));
            return;
        }

        var trim = ModifyGeometry.Trim(target!, point, Boundaries(target!), Context.Tolerance, out var trimError);
        if (trim is null)
        {
            Context.Error(trimError!);
            return;
        }

        Commit("Trim", tx =>
        {
            tx.Replace(trim.Kept[0]);
            foreach (var extra in trim.Kept.Skip(1))
            {
                tx.Add(extra);
            }
        });
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_boundaries is null || Context.PickEntity(cursor) is not { } target || !Context.IsEditable(target))
        {
            return;
        }

        if (extend)
        {
            if (ModifyGeometry.Extend(target, cursor, Boundaries(target), Context.Tolerance, out _) is { } e)
            {
                preview.Entities.Add(e);
            }
        }
        else if (ModifyGeometry.Trim(target, cursor, Boundaries(target), Context.Tolerance, out _) is { } t)
        {
            preview.Entities.Add(t.Removed);
        }
    }

    private IEnumerable<Curve2> Boundaries(Entity target)
    {
        var state = Context.State;
        IEnumerable<Entity> source = _boundaries is { Count: > 0 } ids
            ? ids.Select(id => state.Entities.GetValueOrDefault(id)).OfType<Entity>()
            : state.Entities.Values.Where(e => state.FindLayer(e.LayerId) is { IsDisplayed: true });
        return source.Where(e => e.Id != target.Id).SelectMany(e => e.Curves());
    }

    private void TakeBoundaries()
    {
        _boundaries = Context.Selection.Items.ToList();
        Context.Info(_boundaries.Count == 0 ? "All objects are boundary edges." : $"{_boundaries.Count} boundary edge(s) selected.");
        Context.Selection.Clear();
    }
}

/// <summary>
/// FILLET (rounded corner, radius ≥ 0) and CHAMFER (bevel by two distances) between two lines, or between
/// two adjacent straight segments of one polyline. Pick each object on the part to keep. Trim/No trim
/// controls whether the objects are trimmed or extended to the new corner. Other combinations are refused.
/// </summary>
public sealed class CornerCommand(bool chamfer) : CadCommand
{
    private static readonly PromptOption RadiusOption = new("R", "Radius");
    private static readonly PromptOption DistanceOption = new("D", "Distance");
    private static readonly PromptOption TrimOption = new("T", "Trim");
    private static readonly PromptOption NoTrimOption = new("N", "NoTrim");

    private enum Step
    {
        First,
        Size1,
        Size2,
        Second,
    }

    private Step _step = Step.First;
    private Entity? _first;
    private Point2 _firstPick;

    public override string Name => chamfer ? "CHAMFER" : "FILLET";

    public override Prompt Prompt
    {
        get
        {
            var d = Context.Drafting;
            var f = Context.Formatter;
            var settings = chamfer
                ? $"distances {f.Format(d.ChamferFirst)}, {f.Format(d.ChamferSecond)}"
                : $"radius {f.Format(d.FilletRadius)}";
            var trim = d.CornerTrim ? "trim" : "no trim";
            return _step switch
            {
                Step.Size1 => new Prompt(chamfer ? $"First chamfer distance <{f.Format(d.ChamferFirst)}>" : $"Fillet radius <{f.Format(d.FilletRadius)}>",
                    PromptInput.Scalar | PromptInput.Enter, []),
                Step.Size2 => new Prompt($"Second chamfer distance <{f.Format(d.ChamferSecond)}>", PromptInput.Scalar | PromptInput.Enter, []),
                Step.Second => new Prompt("Select second object", PromptInput.Point | PromptInput.Pick, []),
                _ => new Prompt($"Select first object ({settings}, {trim})", PromptInput.Point | PromptInput.Pick,
                    [chamfer ? DistanceOption : RadiusOption, d.CornerTrim ? NoTrimOption : TrimOption]),
            };
        }
    }

    public override void OnOption(string keyword)
    {
        if (_step != Step.First)
        {
            base.OnOption(keyword);
            return;
        }

        if (keyword == RadiusOption.Keyword || keyword == DistanceOption.Keyword)
        {
            _step = Step.Size1;
        }
        else if (keyword == TrimOption.Keyword || keyword == NoTrimOption.Keyword)
        {
            Context.Drafting.CornerTrim = keyword == TrimOption.Keyword;
        }
        else
        {
            base.OnOption(keyword);
        }
    }

    public override void OnScalar(double value)
    {
        if (!(value >= 0) || !double.IsFinite(value))
        {
            Context.Error(chamfer ? "Chamfer distances cannot be negative." : "The radius cannot be negative.");
            return;
        }

        var d = Context.Drafting;
        switch (_step)
        {
            case Step.Size1 when chamfer:
                d.ChamferFirst = value;
                d.ChamferSecond = value; // default the second to the first
                _step = Step.Size2;
                break;
            case Step.Size1:
                d.FilletRadius = value;
                _step = Step.First;
                break;
            case Step.Size2:
                d.ChamferSecond = value;
                _step = Step.First;
                break;
            default:
                base.OnScalar(value);
                break;
        }
    }

    public override void OnEnter()
    {
        switch (_step)
        {
            case Step.Size1:
                _step = chamfer ? Step.Size2 : Step.First;
                break;
            case Step.Size2:
                _step = Step.First;
                break;
            default:
                Context.Info("Nothing changed.");
                Finish();
                break;
        }
    }

    public override void OnPoint(Point2 point)
    {
        var e = Context.PickEntity(point);
        if (e is null)
        {
            Context.Error("No object there. Pick a line or a straight polyline segment.");
            return;
        }

        if (!Context.IsEditable(e))
        {
            Context.Error("That object is on a locked layer.");
            return;
        }

        if (e is not (LineEntity or PolylineEntity))
        {
            Context.Error($"{Name} supports lines and straight polyline segments in this version.");
            return;
        }

        if (_step == Step.First)
        {
            _first = e;
            _firstPick = point;
            _step = Step.Second;
            return;
        }

        if (_step == Step.Second)
        {
            Apply(_first!, _firstPick, e, point);
        }
    }

    private void Apply(Entity a, Point2 pickA, Entity b, Point2 pickB)
    {
        var d = Context.Drafting;
        double? radius = chamfer ? null : d.FilletRadius;
        var tol = Context.Tolerance;

        if (a is PolylineEntity pa && b is PolylineEntity pb && pa.Id == pb.Id)
        {
            ApplyPolyline(pa, pickA, pickB, radius);
            return;
        }

        if (a is not LineEntity la || b is not LineEntity lb)
        {
            Context.Error($"{Name} works on two lines, or on two adjacent segments of the same polyline.");
            Reset();
            return;
        }

        if (la.Id == lb.Id)
        {
            Context.Error("Select two different lines.");
            Reset();
            return;
        }

        var corner = ModifyGeometry.SolveCorner(la.Start, la.End, pickA, lb.Start, lb.End, pickB, radius, d.ChamferFirst, d.ChamferSecond, tol, out var error);
        if (corner is null)
        {
            Context.Error(error!);
            Reset();
            return;
        }

        var newA = Shorten(la, corner.FarA, corner.OnA);
        var newB = Shorten(lb, corner.FarB, corner.OnB);
        if (d.CornerTrim && (newA.Validate(tol) is not null || newB.Validate(tol) is not null))
        {
            Context.Error(chamfer ? "The chamfer would remove a whole line." : "The radius would remove a whole line.");
            Reset();
            return;
        }

        Entity? joint = corner.Arc is { } arc
            ? ArcEntity.Create(EntityId.New(), la.LayerId, arc)
            : corner.OnA.DistanceTo(corner.OnB) > tol.Linear ? new LineEntity(EntityId.New(), la.LayerId, corner.OnA, corner.OnB) : null;

        if (!d.CornerTrim && joint is null)
        {
            Context.Info("Nothing to add without trimming.");
            Finish();
            return;
        }

        if (Context.TryCommit(Name == "FILLET" ? "Fillet" : "Chamfer", tx =>
            {
                if (d.CornerTrim)
                {
                    tx.Replace(newA);
                    tx.Replace(newB);
                }

                if (joint is not null)
                {
                    tx.Add(joint with { Color = la.Color });
                }
            }))
        {
            Finish();
        }
    }

    /// <summary>The line running from its kept end to the corner point, preserving its orientation.</summary>
    private static LineEntity Shorten(LineEntity l, Point2 far, Point2 corner) =>
        l.Start == far ? l with { End = corner } : l with { Start = corner };

    private void ApplyPolyline(PolylineEntity pl, Point2 pickA, Point2 pickB, double? radius)
    {
        var path = CurvePath.From(pl)!;
        var i = Math.Min((int)Math.Floor(path.Project(pickA)), pl.SegmentCount - 1);
        var j = Math.Min((int)Math.Floor(path.Project(pickB)), pl.SegmentCount - 1);
        var n = pl.Vertices.Length;
        int first, second;
        if (j == i + 1 || (pl.IsClosed && i == pl.SegmentCount - 1 && j == 0))
        {
            (first, second) = (i, j);
        }
        else if (i == j + 1 || (pl.IsClosed && j == pl.SegmentCount - 1 && i == 0))
        {
            (first, second) = (j, i);
            (pickA, pickB) = (pickB, pickA);
        }
        else
        {
            Context.Error("Pick two adjacent segments of the polyline.");
            Reset();
            return;
        }

        if (pl.Vertices[first].Bulge != 0 || pl.Vertices[second].Bulge != 0)
        {
            Context.Error($"{Name} on a polyline needs two straight segments.");
            Reset();
            return;
        }

        var shared = second; // vertex index between the two segments
        var a0 = pl.Vertices[first].Position;
        var corner = pl.Vertices[shared].Position;
        var b1 = pl.Vertices[(second + 1) % n].Position;
        var d = Context.Drafting;
        var solved = ModifyGeometry.SolveCorner(a0, corner, a0, corner, b1, b1, radius, d.ChamferFirst, d.ChamferSecond, Context.Tolerance, out var error);
        if (solved is null)
        {
            Context.Error(error!);
            Reset();
            return;
        }

        if (solved.OnA.DistanceTo(solved.OnB) <= Context.Tolerance.Linear)
        {
            Context.Info("The corner is already sharp; nothing changed.");
            Finish();
            return;
        }

        var bulge = solved.Arc is { } arc ? Math.Tan(arc.Sweep / 4) : 0;
        var vertices = pl.Vertices.ToBuilder();
        vertices[shared] = new PolylineVertex(solved.OnB, 0);
        vertices.Insert(shared, new PolylineVertex(solved.OnA, bulge));
        var edited = pl with { Vertices = vertices.ToImmutable() };
        if (edited.Validate(Context.Tolerance) is { } invalid)
        {
            Context.Error((radius is null ? "The chamfer" : "The radius") + " is too large for these segments: " + invalid);
            Reset();
            return;
        }

        if (Context.TryCommit(Name == "FILLET" ? "Fillet" : "Chamfer", tx => tx.Replace(edited)))
        {
            Finish();
        }
    }

    private void Reset()
    {
        _first = null;
        _step = Step.First;
    }

    public override string? DescribeCursor(Point2 cursor) =>
        _step == Step.Second ? "First: " + _first!.TypeName.ToLower(CultureInfo.InvariantCulture) : null;
}
