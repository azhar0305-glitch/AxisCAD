using AxisCAD.Geometry;
using AxisCAD.Model;
using AxisCAD.Plotting;
using static AxisCAD.Plotting.Tests.Fixtures;

namespace AxisCAD.Plotting.Tests;

/// <summary>D-046: a wipeout plots as a paper-white fill after what it covers, and its frame only when shown.</summary>
public sealed class WipeoutPlotTests
{
    [Fact]
    public void Wipeout_fills_with_paper_white_in_draw_order_and_hides_its_frame_when_asked()
    {
        var wipe = new WipeoutEntity(EntityId.New(), Walls, [new(20, 20), new(60, 20), new(60, 40), new(20, 40)]) { ShowFrame = false };
        var s = With(Empty(LengthUnit.Millimeter), Line(0, 30, 100, 30), wipe);
        var plan = PlotPlanner.Create(s, ModelPlot(A4Landscape, 1), PlotProfile.ColorProfile);
        var target = new RecordingTarget();
        PlotRenderer.Render(plan, target, TestContext.Current.CancellationToken);

        var fill = Assert.Single(target.Fills);
        Assert.Equal(PlotColor.White, fill.Color); // white even though the layer is red
        Assert.Single(target.AllFigures); // only the line: no frame

        var framed = With(Empty(LengthUnit.Millimeter), wipe with { ShowFrame = true });
        var target2 = new RecordingTarget();
        PlotRenderer.Render(PlotPlanner.Create(framed, ModelPlot(A4Landscape, 1), PlotProfile.ColorProfile), target2, TestContext.Current.CancellationToken);
        Assert.Equal(4, target2.AllFigures.Count());
    }
}
