using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Draw;

/// <summary>CIRCLE: centre, then radius (or Diameter option) as a value or a point.</summary>
public sealed class CircleCommand : CadCommand
{
    private static readonly PromptOption DiameterOption = new("D", "Diameter");
    private Point2? _center;
    private bool _diameter;

    public override string Name => "CIRCLE";

    public override Prompt Prompt => _center is not { } c
        ? new Prompt("Specify centre point", PromptInput.Point, [])
        : _diameter
            ? new Prompt("Specify diameter", PromptInput.Point | PromptInput.Scalar, [], c)
            : new Prompt("Specify radius", PromptInput.Point | PromptInput.Scalar, [DiameterOption], c);

    public override void OnPoint(Point2 point)
    {
        if (_center is not { } c)
        {
            _center = point;
            return;
        }

        var d = c.DistanceTo(point);
        Create(_diameter ? d / 2 : d);
    }

    public override void OnScalar(double value) => Create(_diameter ? value / 2 : value);

    public override void OnOption(string keyword)
    {
        if (_center is not null && keyword == DiameterOption.Keyword)
        {
            _diameter = true;
            return;
        }

        base.OnOption(keyword);
    }

    public override void OnEnter()
    {
        Context.Info("Nothing created.");
        Finish();
    }

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        if (_center is not { } c)
        {
            return;
        }

        var r = c.DistanceTo(cursor) / (_diameter ? 2 : 1);
        if (r > Context.Tolerance.Linear)
        {
            preview.Entities.Add(new CircleEntity(default, Context.State.CurrentLayerId, c, r));
        }

        preview.Guides.Add((c, cursor));
    }

    public override string? DescribeCursor(Point2 cursor) => _center is { } c
        ? (_diameter ? "Diameter " : "Radius ") + Context.Formatter.Format(c.DistanceTo(cursor))
        : null;

    private void Create(double radius)
    {
        if (!(radius > Context.Tolerance.Linear) || !double.IsFinite(radius))
        {
            Context.Error(_diameter ? "Diameter must be greater than zero." : "Radius must be greater than zero.");
            return;
        }

        var entity = new CircleEntity(EntityId.New(), Context.State.CurrentLayerId, _center!.Value, radius);
        if (Context.TryCommit("Circle", tx => tx.Add(entity)))
        {
            Finish();
        }
    }
}
