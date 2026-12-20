using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Draw;

/// <summary>LINE: connected but independent line segments, committed together as one history entry.</summary>
public sealed class LineCommand : VertexChainCommand
{
    public override string Name => "LINE";

    public override void BuildPreview(Point2 cursor, PreviewScene preview)
    {
        var layer = Context.State.CurrentLayerId;
        for (var i = 1; i < Points.Count; i++)
        {
            preview.Entities.Add(new LineEntity(default, layer, Points[i - 1], Points[i]));
        }

        if (Points.Count > 0 && Points[^1].DistanceTo(cursor) > Context.Tolerance.Linear)
        {
            preview.Entities.Add(new LineEntity(default, layer, Points[^1], cursor));
        }
    }

    protected override bool CommitChain(bool closed)
    {
        var layer = Context.State.CurrentLayerId;
        var count = Points.Count;
        return Context.TryCommit(count == 2 && !closed ? "Line" : "Line chain", tx =>
        {
            for (var i = 1; i < count; i++)
            {
                tx.Add(new LineEntity(EntityId.New(), layer, Points[i - 1], Points[i]));
            }

            if (closed)
            {
                tx.Add(new LineEntity(EntityId.New(), layer, Points[^1], Points[0]));
            }
        });
    }
}
