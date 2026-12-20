using AxisCAD.Geometry;

namespace AxisCAD.Commands.Viewing;

/// <summary>ZOOM: window corners, a scale factor, Extents or Previous. Never changes the model.</summary>
public sealed class ZoomCommand : CadCommand
{
    private static readonly PromptOption Extents = new("E", "Extents");
    private static readonly PromptOption Previous = new("P", "Previous");
    private Point2? _corner;

    public override string Name => "ZOOM";

    public override Prompt Prompt => _corner is { } c
        ? new Prompt("Specify opposite corner", PromptInput.Point, [], c)
        : new Prompt("Specify window corner or zoom factor", PromptInput.Point | PromptInput.Scalar, [Extents, Previous], null, ScalarKind.Number);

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
        if (_corner is not { } c)
        {
            _corner = point;
            return;
        }

        if (Math.Abs(point.X - c.X) <= Context.Tolerance.Linear || Math.Abs(point.Y - c.Y) <= Context.Tolerance.Linear)
        {
            Context.Error("The zoom window has no area.");
            return;
        }

        Context.View!.ZoomWindow(c, point);
        Finish();
    }

    public override void OnScalar(double value)
    {
        if (!(value > 0))
        {
            Context.Error("Zoom factor must be greater than zero.");
            return;
        }

        Context.View!.ZoomFactor(value);
        Finish();
    }

    public override void OnOption(string keyword)
    {
        if (keyword == Extents.Keyword)
        {
            Context.View!.ZoomExtents();
        }
        else if (!Context.View!.ZoomPrevious())
        {
            Context.Info("No previous view.");
        }

        Finish();
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_corner is { } c)
        {
            var b = Bounds2.FromPoints(c, cursor);
            var k = b.Corners().ToArray();
            for (var i = 0; i < 4; i++)
            {
                preview.Guides.Add((k[i], k[(i + 1) % 4]));
            }
        }
    }
}
