using AxisCAD.Geometry;

namespace AxisCAD.Commands.Viewing;

/// <summary>
/// PAN: base point and second point (or a typed @dx,dy), and the view moves so the drawing follows that
/// displacement. Never changes the model; ZOOM Previous restores the view. The canvas also pans by dragging with
/// the middle mouse button.
/// </summary>
public sealed class PanCommand : CadCommand
{
    private Point2? _base;

    public override string Name => "PAN";

    public override Prompt Prompt => _base is { } b
        ? new Prompt("Specify second point", PromptInput.Point, [], b)
        : new Prompt("Specify base point", PromptInput.Point, []);

    public override void Start()
    {
        if (Context.View is null)
        {
            Context.Error("No view is available.");
            Finish();
        }
    }

    public override void OnPoint(Point2 point)
    {
        if (_base is not { } b)
        {
            _base = point;
            return;
        }

        var delta = point - b;
        if (delta.Length <= Context.Tolerance.Linear)
        {
            Context.Info("The points are the same: the view did not move.");
        }
        else
        {
            Context.View!.Pan(delta);
        }

        Finish();
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_base is { } b)
        {
            preview.Guides.Add((b, cursor));
        }
    }
}