using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Draw;

/// <summary>POINT: places one point entity.</summary>
public sealed class PointCommand : CadCommand
{
    public override string Name => "POINT";

    public override Prompt Prompt => new("Specify a point", PromptInput.Point, []);

    public override void OnPoint(Point2 point)
    {
        var entity = new PointEntity(EntityId.New(), Context.State.CurrentLayerId, point);
        if (Context.TryCommit("Point", tx => tx.Add(entity)))
        {
            Finish();
        }
    }
}
