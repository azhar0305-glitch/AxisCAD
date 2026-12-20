using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Draw;

/// <summary>
/// XLINE (infinite construction line) and RAY (from a start point). XLINE: a point then through points, or a fixed
/// direction (Horizontal, Vertical, Angle) then points it passes through. RAY: start point then through points.
/// Each line is its own undo step; Enter finishes.
/// </summary>
public sealed class ConstructionLineCommand : CadCommand
{
    private static readonly PromptOption Horizontal = new("H", "Horizontal");
    private static readonly PromptOption Vertical = new("V", "Vertical");
    private static readonly PromptOption Angle = new("A", "Angle");

    private readonly bool _ray;
    private Point2? _base;
    private Vector2? _direction;
    private bool _awaitingAngle;
    private int _created;

    public ConstructionLineCommand(bool ray) => _ray = ray;

    public override string Name => _ray ? "RAY" : "XLINE";

    public override Prompt Prompt
    {
        get
        {
            if (_awaitingAngle)
            {
                return new Prompt("Angle of the construction lines (degrees)", PromptInput.Scalar, [], null, ScalarKind.Angle);
            }

            if (_direction is not null)
            {
                return new Prompt("Specify point the line passes through, Enter to finish", PromptInput.Point | PromptInput.Enter, []);
            }

            if (_base is { } b)
            {
                return new Prompt("Specify through point, Enter to finish", PromptInput.Point | PromptInput.Enter, [], b);
            }

            return _ray
                ? new Prompt("Specify start point", PromptInput.Point, [])
                : new Prompt("Specify a point", PromptInput.Point, [Horizontal, Vertical, Angle]);
        }
    }

    public override void OnOption(string keyword)
    {
        if (_ray || _base is not null || _direction is not null || _awaitingAngle)
        {
            base.OnOption(keyword);
            return;
        }

        switch (keyword)
        {
            case "H":
                _direction = Vector2.UnitX;
                break;
            case "V":
                _direction = Vector2.UnitY;
                break;
            default:
                _awaitingAngle = true;
                break;
        }
    }

    public override void OnScalar(double value)
    {
        if (!_awaitingAngle)
        {
            base.OnScalar(value);
            return;
        }

        if (!double.IsFinite(value))
        {
            Context.Error("Enter an angle in degrees.");
            return;
        }

        _direction = Vector2.FromPolar(1, value); // the engine parses degrees and passes radians
        _awaitingAngle = false;
    }

    public override void OnPoint(Point2 point)
    {
        if (_direction is { } d)
        {
            Commit(new ConstructionLineEntity(EntityId.New(), Context.State.CurrentLayerId, point, d, IsRay: false));
            return;
        }

        if (_base is not { } b)
        {
            _base = point;
            return;
        }

        if (ConstructionLineEntity.Through(EntityId.New(), Context.State.CurrentLayerId, b, point, _ray, Context.Tolerance.Linear) is not { } line)
        {
            Context.Error("The through point is the same as the first point.");
            return;
        }

        Commit(line);
        Context.LastPoint = b; // later through points are relative to the base point
    }

    public override void OnEnter()
    {
        if (_created == 0)
        {
            Context.Info("No construction line created.");
        }

        Finish();
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        var layer = Context.State.CurrentLayerId;
        if (_direction is { } d)
        {
            preview.Entities.Add(new ConstructionLineEntity(default, layer, cursor, d, IsRay: false));
        }
        else if (_base is { } b && ConstructionLineEntity.Through(default, layer, b, cursor, _ray, Context.Tolerance.Linear) is { } line)
        {
            preview.Entities.Add(line);
        }
    }

    private void Commit(ConstructionLineEntity line)
    {
        if (Context.TryCommit(_ray ? "Ray" : "Construction line", tx => tx.Add(line)))
        {
            _created++;
        }
    }
}