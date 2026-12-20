using AxisCAD.Geometry;
using AxisCAD.Model;
using AxisCAD.Plotting;
using static AxisCAD.Plotting.Tests.Fixtures;

namespace AxisCAD.Plotting.Tests;

/// <summary>Construction lines plot only where they cross the plotted area, with small paper coordinates.</summary>
public sealed class ConstructionLinePlotTests
{
    [Fact]
    public void Xline_is_clipped_to_the_plot_area_and_ignored_by_extents()
    {
        var x = new ConstructionLineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 50), Vector2.UnitX, IsRay: false);
        var s = With(Empty(LengthUnit.Millimeter), Line(0, 0, 100, 100), x);
        var plan = PlotPlanner.Create(s, ModelPlot(A4Landscape, 1), PlotProfile.ColorProfile);
        var target = new RecordingTarget();
        PlotRenderer.Render(plan, target, TestContext.Current.CancellationToken);

        var figures = target.AllFigures.ToList();
        Assert.Equal(2, figures.Count);
        var page = new Bounds2(0, 0, plan.PageWidthMm, plan.PageHeightMm);
        foreach (var f in figures)
        {
            Assert.True(page.Inflate(1).Contains(f.Start));
            Assert.All(f.Segments, seg => Assert.True(page.Inflate(1).Contains(seg.End)));
        }

        // The 100 mm line sets the plotted area (the construction line does not).
        Assert.Contains(figures, f => Math.Abs(PolyLength(f) - (100 * Math.Sqrt(2))) < 1e-6);
    }
}