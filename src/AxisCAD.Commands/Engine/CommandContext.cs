using AxisCAD.Commands.Input;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands;

/// <summary>Services available to a running command. Scoped to one engine (one document).</summary>
public sealed class CommandContext
{
    private readonly CommandEngine _engine;

    internal CommandContext(CommandEngine engine) => _engine = engine;

    public CadDocument Document => _engine.Document;
    public SelectionSet Selection => _engine.Selection;
    public IViewController? View => _engine.View;
    public Edit.IObjectClipboard? Clipboard => _engine.Clipboard;

    public Blocks.IDrawingFileWriter? FileWriter => _engine.FileWriter;

    public Edit.LayerIsolation? LayerIsolation
    {
        get => _engine.LayerIsolation;
        set => _engine.LayerIsolation = value;
    }

    public Edit.ErasedObjects? LastErased
    {
        get => _engine.LastErased;
        set => _engine.LastErased = value;
    }
    public DrawingState State => Document.State;
    /// <summary>Units of the active space: drawing units in model space, millimetres on a layout.</summary>
    public LengthUnit Units => State.ActiveUnits;
    public Tolerance Tolerance => Document.Tolerance;
    public LengthFormatter Formatter => LengthFormatter.For(State, Units);
    public DraftingSettings Drafting => _engine.Drafting;

    /// <summary>Object pick reach in drawing units.</summary>
    public double PickRadius => _engine.PickRadius;

    /// <summary>The nearest displayed object within the pick radius that satisfies <paramref name="filter"/>.</summary>
    public Entity? PickEntity(Point2 point, Func<Entity, bool>? filter = null)
    {
        var state = State;
        var r = PickRadius;
        var probe = Bounds2.FromCenter(point, r, r);
        Entity? best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var e in SpatialIndex.For(state).Query(probe.Inflate(r)))
        {
            if (state.FindLayer(e.LayerId) is not { IsDisplayed: true } || (filter is not null && !filter(e)))
            {
                continue;
            }

            var d = e.DistanceTo(point);
            if (d <= r && d <= bestDistance)
            {
                best = e;
                bestDistance = d;
            }
        }

        return best;
    }

    /// <summary>True when the entity's layer is displayed and unlocked (it may be changed).</summary>
    public bool IsEditable(Entity entity) => SelectionSet.IsSelectable(State, entity);

    /// <summary>Last accepted point within the current command (base for @ input).</summary>
    public Point2? LastPoint
    {
        get => _engine.LastPoint;
        set => _engine.LastPoint = value;
    }

    public void Info(string message) => _engine.Post(CommandMessageKind.Info, message);

    public void Error(string message)
    {
        _engine.ErrorRaised = true;
        _engine.Post(CommandMessageKind.Error, message);
    }

    /// <summary>Runs <paramref name="edit"/> in one transaction. On failure reports the reason and leaves the document unchanged.</summary>
    public bool TryCommit(string description, Action<Transaction> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        try
        {
            using var tx = Document.BeginTransaction(description);
            edit(tx);
            tx.Commit();
            return true;
        }
        catch (TransactionException ex)
        {
            Error(ex.Message);
            return false;
        }
        catch (NotSupportedException ex)
        {
            Error(ex.Message);
            return false;
        }
    }
}
