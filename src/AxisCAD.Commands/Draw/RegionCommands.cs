using System.Collections.Immutable;
using System.Globalization;
using AxisCAD.Commands.Edit;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Draw;

/// <summary>The curves BOUNDARY and HATCH's internal point search for enclosed areas (D-049).</summary>
public static class BoundarySet
{
    /// <summary>
    /// Curves of the displayed objects in the current space that can bound an area: lines, arcs, circles, ellipses,
    /// polylines, splines, regions, wipeout frames and the contents of block references. Text, dimensions, leaders,
    /// tables, hatches and construction lines are not boundaries.
    /// </summary>
    public static IReadOnlyList<Curve2> Curves(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var list = new List<Curve2>();
        foreach (var e in SpatialIndex.For(state).Entities)
        {
            if (state.FindLayer(e.LayerId) is not { IsDisplayed: true })
            {
                continue;
            }

            switch (e)
            {
                case LineEntity or ArcEntity or CircleEntity or EllipseEntity or PolylineEntity or SplineEntity or RegionEntity or InsertEntity:
                case WipeoutEntity { ShowFrame: true }:
                    list.AddRange(e.Curves());
                    break;
            }
        }

        return list;
    }

    /// <summary>The arrangement of <see cref="Curves"/>, or null with the reason when there are too many objects.</summary>
    public static CurveArrangement? Arrange(DrawingState state, Tolerance tolerance, out string? error)
    {
        try
        {
            error = null;
            return CurveArrangement.Build(Curves(state), tolerance.Linear);
        }
        catch (InvalidOperationException ex)
        {
            error = ex.Message;
            return null;
        }
    }
}

/// <summary>
/// REGION (D-049): turns closed objects (circles, ellipses, closed polylines and splines) and closed chains of lines,
/// arcs, elliptical arcs, open polylines and splines that meet end to end into regions, one per loop. The objects
/// used are erased in the same step; objects that do not close a loop are left as they are.
/// </summary>
public sealed class RegionCommand : SelectionEditCommand
{
    public override string Name => "REGION";

    protected override Prompt StepPrompt => new("Creating regions", PromptInput.None, []);

    protected override void OnSelected()
    {
        var (loops, unused, rejected) = RegionLoops.Find(Sources, Context.Tolerance);
        if (loops.Count == 0)
        {
            Context.Error(rejected ?? "No closed loops found. Regions need closed objects or objects that meet end to end.");
            Finish();
            return;
        }

        var regions = loops.Select(l => new RegionEntity(EntityId.New(), l.Sources[0].LayerId, [RegionLoop.From(l.Loop)]) { Color = l.Sources[0].Color }).ToList();
        if (regions.Select(r => r.Validate(Context.Tolerance)).FirstOrDefault(e => e is not null) is { } invalid)
        {
            Context.Error(invalid);
            Finish();
            return;
        }

        if (Context.TryCommit("Region", tx =>
            {
                foreach (var source in loops.SelectMany(l => l.Sources))
                {
                    tx.Remove(source.Id);
                }

                foreach (var r in regions)
                {
                    tx.Add(r);
                }
            }))
        {
            Context.Selection.Clear();
            var message = string.Create(CultureInfo.InvariantCulture, $"{regions.Count} region{(regions.Count == 1 ? string.Empty : "s")} created.");
            if (unused > 0)
            {
                message += string.Create(CultureInfo.InvariantCulture, $" {unused} object{(unused == 1 ? " was" : "s were")} not part of a closed loop.");
            }

            if (rejected is not null)
            {
                message += " " + rejected;
            }

            Context.Info(message);
        }

        Finish();
    }
}

/// <summary>Finds the closed loops REGION makes regions of.</summary>
public static class RegionLoops
{
    /// <summary>The loops found with the objects each is made of, the number of objects in no loop, and why a loop was refused (if one was).</summary>
    public static (IReadOnlyList<(Loop2 Loop, IReadOnlyList<Entity> Sources)> Loops, int Unused, string? Rejected) Find(IEnumerable<Entity> objects, Tolerance tolerance)
    {
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(tolerance);
        var tol = tolerance.Linear;
        var loops = new List<(Loop2, IReadOnlyList<Entity>)>();
        var open = new List<(Entity Entity, List<Curve2> Curves)>();
        var unused = 0;
        string? rejected = null;

        void Accept(List<Curve2> pieces, IReadOnlyList<Entity> sources)
        {
            var loop = Loop2.TryCreate(pieces, tol, out _);
            if (loop is null || !(loop.Area > tol * tol))
            {
                unused += sources.Count;
                return;
            }

            if (loop.FindSelfIntersection(tol) is not null)
            {
                unused += sources.Count;
                rejected = "A loop that crosses itself was left out.";
                return;
            }

            loops.Add((loop, sources));
        }

        foreach (var e in objects)
        {
            switch (e)
            {
                case CircleEntity or EllipseEntity { IsFull: true } or PolylineEntity { IsClosed: true }:
                    Accept([.. e.Curves()], [e]);
                    break;
                case SplineEntity { IsClosed: true } s:
                    var pts = s.Curves().ToList();
                    Accept(pts, [e]);
                    break;
                case LineEntity or ArcEntity or EllipseEntity or PolylineEntity or SplineEntity:
                    var curves = e.Curves().ToList();
                    if (curves.Count > 0)
                    {
                        open.Add((e, curves));
                    }

                    break;
                default:
                    unused++;
                    break;
            }
        }

        // Chains: objects are edges between their end points; a loop is a set of objects whose ends all meet in pairs.
        var nodes = new List<Point2>();
        int Node(Point2 p)
        {
            for (var i = 0; i < nodes.Count; i++)
            {
                if (nodes[i].DistanceTo(p) <= tol)
                {
                    return i;
                }
            }

            nodes.Add(p);
            return nodes.Count - 1;
        }

        var ends = open.Select(o => (A: Node(o.Curves[0].Start), B: Node(o.Curves[^1].End))).ToArray();
        var degree = new int[nodes.Count];
        foreach (var (a, b) in ends)
        {
            degree[a]++;
            degree[b]++;
        }

        var used = new bool[open.Count];
        for (var start = 0; start < open.Count; start++)
        {
            if (used[start])
            {
                continue;
            }

            if (degree[ends[start].A] != 2 || degree[ends[start].B] != 2)
            {
                used[start] = true;
                unused++;
                continue;
            }

            var pieces = new List<Curve2>();
            var sources = new List<Entity>();
            var cur = start;
            var at = ends[start].A;
            var closed = false;
            while (true)
            {
                used[cur] = true;
                sources.Add(open[cur].Entity);
                var forward = ends[cur].A == at;
                pieces.AddRange(forward ? open[cur].Curves : open[cur].Curves.AsEnumerable().Reverse().Select(c => c.Reversed()));
                at = forward ? ends[cur].B : ends[cur].A;
                if (at == ends[start].A)
                {
                    closed = true;
                    break;
                }

                if (degree[at] != 2)
                {
                    break;
                }

                var next = Enumerable.Range(0, open.Count).FirstOrDefault(i => !used[i] && (ends[i].A == at || ends[i].B == at), -1);
                if (next < 0)
                {
                    break;
                }

                cur = next;
            }

            if (closed)
            {
                Accept(pieces, sources);
            }
            else
            {
                unused += sources.Count;
            }
        }

        return (loops, unused, rejected);
    }
}

/// <summary>UNION and INTERSECT (D-049): combine two or more selected regions into the first one; the others are erased.</summary>
public sealed class RegionCombineCommand(AreaOperation operation) : SelectionEditCommand
{
    public override string Name => operation == AreaOperation.Union ? "UNION" : "INTERSECT";

    protected override Prompt StepPrompt => new("Combining regions", PromptInput.None, []);

    protected override void OnSelected()
    {
        var regions = Sources.OfType<RegionEntity>().ToList();
        if (regions.Count < 2)
        {
            Context.Error("Select at least two regions.");
            Finish();
            return;
        }

        var verb = operation == AreaOperation.Union ? "Union" : "Intersect";
        if (RegionOps.Combine(Context, regions, [], operation, verb))
        {
            var others = Sources.Count - regions.Count;
            if (others > 0)
            {
                Context.Info(string.Create(CultureInfo.InvariantCulture, $"{others} object{(others == 1 ? " is" : "s are")} not a region and {(others == 1 ? "was" : "were")} left out."));
            }
        }

        Finish();
    }
}

/// <summary>SUBTRACT (D-049): regions to subtract from (combined into the first), then the regions to take away (erased).</summary>
public sealed class SubtractCommand : CadCommand
{
    private List<RegionEntity>? _from;

    public override string Name => "SUBTRACT";

    public override Prompt Prompt => _from is null
        ? new Prompt("Select regions to subtract from, Enter when done", PromptInput.Selection | PromptInput.Enter, [])
        : new Prompt(string.Create(CultureInfo.InvariantCulture, $"Select regions to subtract ({_from.Count} to subtract from), Enter when done"), PromptInput.Selection | PromptInput.Enter, []);

    public override void Start()
    {
        if (Context.Selection.Count > 0)
        {
            OnEnter();
        }
    }

    public override void OnEnter()
    {
        var picked = Context.Selection.Items
            .Select(id => Context.State.Entities.GetValueOrDefault(id))
            .OfType<RegionEntity>()
            .Where(Context.IsEditable)
            .ToList();
        if (_from is null)
        {
            if (picked.Count == 0)
            {
                Context.Info("No regions selected.");
                Finish();
                return;
            }

            _from = picked;
            Context.Selection.Clear();
            return;
        }

        var take = picked.Where(r => !_from.Any(f => f.Id == r.Id)).ToList();
        if (take.Count == 0)
        {
            Context.Info("No regions to subtract. Nothing changed.");
            Finish();
            return;
        }

        RegionOps.Combine(Context, _from, take, AreaOperation.Subtract, "Subtract");
        Finish();
    }
}

/// <summary>Shared commit of UNION, INTERSECT and SUBTRACT.</summary>
internal static class RegionOps
{
    /// <summary>
    /// Replaces the first of <paramref name="keep"/> with the result and erases the rest of <paramref name="keep"/> and all
    /// of <paramref name="remove"/>. For subtraction the regions kept are first merged. Returns true when committed.
    /// </summary>
    public static bool Combine(CommandContext context, IReadOnlyList<RegionEntity> keep, IReadOnlyList<RegionEntity> remove, AreaOperation operation, string verb)
    {
        IReadOnlyList<Loop2> result;
        try
        {
            var tol = context.Tolerance.Linear;
            if (operation == AreaOperation.Subtract)
            {
                var from = keep.Count == 1 ? keep[0].Boundaries : CurveArrangement.Combine([.. keep.Select(r => r.Boundaries)], AreaOperation.Union, tol);
                result = CurveArrangement.Combine([from, .. remove.Select(r => r.Boundaries)], AreaOperation.Subtract, tol);
            }
            else
            {
                result = CurveArrangement.Combine([.. keep.Select(r => r.Boundaries)], operation, tol);
            }
        }
        catch (InvalidOperationException ex)
        {
            context.Error(ex.Message);
            return false;
        }

        if (result.Count == 0)
        {
            context.Error(operation == AreaOperation.Intersect ? "The regions do not overlap. Nothing changed." : "Nothing would be left. Nothing changed.");
            return false;
        }

        var target = keep[0] with { Loops = [.. result.Select(RegionLoop.From)] };
        if (target.Validate(context.Tolerance) is { } error)
        {
            context.Error(error);
            return false;
        }

        if (!context.TryCommit(verb, tx =>
            {
                tx.Replace(target);
                foreach (var r in keep.Skip(1).Concat(remove))
                {
                    tx.Remove(r.Id);
                }
            }))
        {
            return false;
        }

        context.Selection.Clear();
        context.Info($"{verb}: region area {context.Formatter.FormatArea(target.Area)}.");
        return true;
    }
}

/// <summary>
/// BOUNDARY (D-049): pick points inside areas enclosed by any objects (lines that cross, arcs, circles, polylines and
/// so on); each area's outline becomes a closed polyline, or a region. Islands inside the area are outlined too unless
/// island detection is off. Areas with elliptical edges become regions, since a polyline cannot hold them.
/// </summary>
public sealed class BoundaryCommand : CadCommand
{
    private static readonly PromptOption TypeOption = new("O", "Object type");
    private static readonly PromptOption IslandOption = new("I", "Islands");
    private static readonly PromptOption PolylineOption = new("P", "Polyline");
    private static readonly PromptOption RegionOption = new("R", "Region");
    private static readonly PromptOption YesOption = new("Y", "Yes");
    private static readonly PromptOption NoOption = new("N", "No");

    private readonly List<Entity> _created = [];
    private CurveArrangement? _arrangement;
    private bool _regions;
    private bool _islands = true;
    private Step _step;

    private enum Step
    {
        Pick,
        Type,
        Islands,
    }

    public override string Name => "BOUNDARY";

    public override Prompt Prompt => _step switch
    {
        Step.Type => new Prompt($"Object type <{(_regions ? "Region" : "Polyline")}>", PromptInput.Enter, [PolylineOption, RegionOption]),
        Step.Islands => new Prompt($"Detect islands <{(_islands ? "Yes" : "No")}>", PromptInput.Enter, [YesOption, NoOption]),
        _ => new Prompt(
            _created.Count == 0
                ? $"Pick an internal point ({(_regions ? "regions" : "polylines")}, islands {(_islands ? "on" : "off")})"
                : string.Create(CultureInfo.InvariantCulture, $"Pick another internal point, Enter to finish ({_created.Count} object{(_created.Count == 1 ? string.Empty : "s")})"),
            PromptInput.Point | PromptInput.Pick | PromptInput.Enter, _created.Count == 0 ? [TypeOption, IslandOption] : []),
    };

    public override void OnOption(string keyword)
    {
        switch (_step, keyword)
        {
            case (Step.Pick, "O") when _created.Count == 0:
                _step = Step.Type;
                return;
            case (Step.Pick, "I") when _created.Count == 0:
                _step = Step.Islands;
                return;
            case (Step.Type, "P" or "R"):
                _regions = keyword == "R";
                _step = Step.Pick;
                return;
            case (Step.Islands, "Y" or "N"):
                _islands = keyword == "Y";
                _step = Step.Pick;
                return;
        }

        base.OnOption(keyword);
    }

    public override void OnPoint(Point2 point)
    {
        string? error = null;
        _arrangement ??= BoundarySet.Arrange(Context.State, Context.Tolerance, out error);
        if (_arrangement is null)
        {
            Context.Error(error ?? "The boundary search failed.");
            Finish();
            return;
        }

        if (_arrangement.FaceAt(point) is not { } face)
        {
            Context.Error("No closed boundary found around that point.");
            return;
        }

        var loops = _islands ? face.Loops.ToList() : [face.Outer];
        var layer = Context.State.CurrentLayerId;
        var before = _created.Count;
        if (_regions || loops.Any(l => CurveOps.PolylineVertices(l) is null))
        {
            if (!_regions)
            {
                Context.Info("That area has elliptical edges, which a polyline cannot hold: it was outlined as a region.");
            }

            _created.Add(new RegionEntity(EntityId.New(), layer, [.. loops.Select(RegionLoop.From)]));
        }
        else
        {
            foreach (var l in loops)
            {
                var vertices = CurveOps.PolylineVertices(l)!.Select(v => new PolylineVertex(v.Position, v.Bulge)).ToImmutableArray();
                _created.Add(new PolylineEntity(EntityId.New(), layer, vertices, isClosed: true));
            }
        }

        var added = _created.Count - before;
        Context.Info(string.Create(CultureInfo.InvariantCulture,
            $"Area {Context.Formatter.FormatArea(face.Area)} found{(face.Holes.Count > 0 ? $" with {face.Holes.Count} island{(face.Holes.Count == 1 ? string.Empty : "s")}" : string.Empty)}; {added} object{(added == 1 ? string.Empty : "s")} to create."));
    }

    public override void OnEnter()
    {
        if (_step != Step.Pick)
        {
            _step = Step.Pick;
            return;
        }

        if (_created.Count == 0)
        {
            Context.Info("Nothing created.");
            Finish();
            return;
        }

        if (_created.Select(e => e.Validate(Context.Tolerance)).FirstOrDefault(e => e is not null) is { } invalid)
        {
            Context.Error(invalid);
            Finish();
            return;
        }

        if (Context.TryCommit("Boundary", tx =>
            {
                foreach (var e in _created)
                {
                    tx.Add(e);
                }
            }))
        {
            Context.Info(string.Create(CultureInfo.InvariantCulture, $"{_created.Count} boundary object{(_created.Count == 1 ? string.Empty : "s")} created."));
        }

        Finish();
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        preview.Entities.AddRange(_created);
    }
}
