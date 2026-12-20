using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>
/// PEDIT: pick a polyline, then repeat options until Enter: Close, Open, Insert vertex (at a picked point on a
/// segment; an arc segment splits into two arcs), Delete vertex (the nearest picked vertex; its neighbours are
/// joined straight), Straighten (all segments straight). Each change is its own undoable step.
/// </summary>
public sealed class PeditCommand : CadCommand
{
    private static readonly PromptOption Close = new("C", "Close");
    private static readonly PromptOption Open = new("O", "Open");
    private static readonly PromptOption Insert = new("I", "Insert vertex");
    private static readonly PromptOption Delete = new("D", "Delete vertex");
    private static readonly PromptOption Straighten = new("S", "Straighten");

    private EntityId? _target;
    private PromptOption? _pending;

    public override string Name => "PEDIT";

    private PolylineEntity? Target => _target is { } id ? Context.State.Entities.GetValueOrDefault(id) as PolylineEntity : null;

    public override Prompt Prompt
    {
        get
        {
            if (Target is not { } pl)
            {
                return new Prompt("Select polyline", PromptInput.Point | PromptInput.Pick, []);
            }

            if (_pending == Insert)
            {
                return new Prompt("Specify point on the polyline for the new vertex", PromptInput.Point, []);
            }

            if (_pending == Delete)
            {
                return new Prompt("Select vertex to delete", PromptInput.Point | PromptInput.Pick, []);
            }

            return new Prompt($"Polyline with {pl.Vertices.Length} vertices, {(pl.IsClosed ? "closed" : "open")}. Enter an option",
                PromptInput.Enter, [pl.IsClosed ? Open : Close, Insert, Delete, Straighten]);
        }
    }

    public override void Start()
    {
        if (Context.Selection.Count == 1 && Context.State.Entities.GetValueOrDefault(Context.Selection.Items[0]) is PolylineEntity pl
            && Context.IsEditable(pl))
        {
            _target = pl.Id;
        }
    }

    public override void OnPoint(Point2 point)
    {
        if (_target is null || Target is null)
        {
            if (Context.PickEntity(point, e => e is PolylineEntity) is not PolylineEntity picked)
            {
                Context.Error("That is not a polyline. (EXPLODE splits polylines; JOIN makes them from lines and arcs.)");
                return;
            }

            if (!Context.IsEditable(picked))
            {
                Context.Error("The polyline is on a locked layer.");
                return;
            }

            _target = picked.Id;
            return;
        }

        var pl = Target;
        if (_pending == Insert)
        {
            var segment = PolylineEdits.NearestSegment(pl, point);
            Apply("Insert vertex", PolylineEdits.InsertVertex(pl, segment, point, Context.Tolerance), "Vertex inserted.",
                "A vertex cannot go there: it would make a zero-length segment.");
            return;
        }

        if (_pending == Delete)
        {
            var index = PolylineEdits.NearestVertex(pl, point, Math.Max(Context.PickRadius, Context.Tolerance.Linear));
            if (index < 0)
            {
                Context.Error("No vertex there.");
                return;
            }

            Apply("Delete vertex", PolylineEdits.RemoveVertex(pl, index, Context.Tolerance), "Vertex deleted.",
                "That vertex cannot be deleted: the polyline would have too few vertices or a zero-length segment.");
            return;
        }

        base.OnPoint(point);
    }

    public override void OnOption(string keyword)
    {
        if (Target is not { } pl || _pending is not null)
        {
            base.OnOption(keyword);
            return;
        }

        switch (keyword)
        {
            case "C" when !pl.IsClosed:
                Apply("Close polyline", pl.Vertices.Length >= 3 || pl.Vertices.Any(v => v.Bulge != 0) ? pl with { IsClosed = true } : null,
                    "Polyline closed.", "A polyline of two straight segments cannot be closed.");
                break;
            case "O" when pl.IsClosed:
                Apply("Open polyline", pl with { IsClosed = false }, "Polyline opened.", "The polyline cannot be opened.");
                break;
            case "I":
            case "D":
                _pending = keyword == "I" ? Insert : Delete;
                break;
            case "S":
                Apply("Straighten polyline", PolylineEdits.Straighten(pl), "All segments are straight.", "The polyline cannot be straightened.");
                break;
            default:
                base.OnOption(keyword);
                break;
        }
    }

    public override void OnEnter()
    {
        if (_pending is not null)
        {
            _pending = null; // back to the options
            return;
        }

        Finish();
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_pending == Insert && Target is { } pl)
        {
            var segment = PolylineEdits.NearestSegment(pl, cursor);
            if (PolylineEdits.InsertVertex(pl, segment, cursor, Context.Tolerance) is { } next)
            {
                preview.Entities.Add(next);
            }
        }
    }

    private void Apply(string description, PolylineEntity? edited, string done, string failure)
    {
        _pending = null;
        if (edited is null || edited.Validate(Context.Tolerance) is not null)
        {
            Context.Error(failure);
            return;
        }

        if (Context.TryCommit(description, tx => tx.Replace(edited)))
        {
            Context.Info(done);
        }
    }
}