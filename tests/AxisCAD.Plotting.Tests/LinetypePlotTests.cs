using AxisCAD.Geometry;
using AxisCAD.Model;
using AxisCAD.Plotting;
using static AxisCAD.Plotting.Tests.Fixtures;

namespace AxisCAD.Plotting.Tests;

/// <summary>LAY-02 dash patterns on plots: model plots use drawing units, viewports size dashes on paper.</summary>
public sealed class LinetypePlotTests
{
    private static readonly LayerId Dashed = new(new Guid("11111111-0000-0000-0000-0000000000d1"));

    private static DrawingState WithDashedLayer(LengthUnit units, double ltscale = 1) => Empty(units) with
    {
        Layers = Empty(units).Layers.Add(new Layer(Dashed, "Centre") { Linetype = "Dashed" }),
        LinetypeScale = ltscale,
    };

    private static List<PlotFigure> Figures(PlotPlan plan)
    {
        var target = new RecordingTarget();
        PlotRenderer.Render(plan, target, TestContext.Current.CancellationToken);
        return [.. target.AllFigures];
    }

    [Fact]
    public void Model_plot_at_1_to_1_draws_12_mm_dashes_with_6_mm_gaps()
    {
        var s = With(WithDashedLayer(LengthUnit.Millimeter), Line(0, 0, 100, 0, Dashed));
        Valid(s);
        var figures = Figures(PlotPlanner.Create(s, ModelPlot(A4Landscape, 1), PlotProfile.ColorProfile));
        Assert.Equal(6, figures.Count);
        Assert.All(figures.Take(5), f => Assert.Equal(12, PolyLength(f), 6));
        Assert.Equal(18, figures[1].Start.X - figures[0].Start.X, 6);
    }

    [Fact]
    public void Linetype_scale_multiplies_the_pattern()
    {
        var s = With(WithDashedLayer(LengthUnit.Millimeter, ltscale: 2), Line(0, 0, 100, 0, Dashed));
        var figures = Figures(PlotPlanner.Create(s, ModelPlot(A4Landscape, 1), PlotProfile.ColorProfile));
        Assert.Equal(3, figures.Count); // 0–24, 36–60, 72–96
        Assert.All(figures, f => Assert.Equal(24, PolyLength(f), 6));
    }

    [Fact]
    public void Viewport_at_1_to_50_draws_dashes_of_12_paper_millimetres()
    {
        var model = With(WithDashedLayer(LengthUnit.Millimeter), Line(0, 0, 5000, 0, Dashed));
        var vp = new ViewportEntity(EntityId.New(), LayerId.Zero, new Point2(148.5, 105), 120, 60, new Point2(2500, 0), 1 / 50.0);
        var s = WithLayout(model, "Sheet", A4Landscape, vp);
        Valid(s);
        var layout = s.Layouts[0];
        var figures = Figures(PlotPlanner.Create(s, new PlotSettings { Page = layout.Page, Area = PlotArea.Layout, Layout = layout.Id }, PlotProfile.ColorProfile));

        // The 100 mm line on paper: dashes of 12 mm (whole ones), not 0.24 mm.
        var dashes = figures.Where(f => f.Start.Y is > 104 and < 106).ToList();
        Assert.InRange(dashes.Count, 5, 7);
        Assert.Contains(dashes, f => Math.Abs(PolyLength(f) - 12) < 1e-6);
        Assert.All(dashes, f => Assert.True(PolyLength(f) <= 12 + 1e-6));
    }

    [Fact]
    public void Pattern_too_small_on_paper_plots_continuous()
    {
        // 18 mm pattern at 1:100 is 0.18 mm on paper: plotted as one solid line.
        var s = With(WithDashedLayer(LengthUnit.Millimeter), Line(0, 0, 10_000, 0, Dashed));
        var figures = Figures(PlotPlanner.Create(s, ModelPlot(A4Landscape, 0.01), PlotProfile.ColorProfile));
        var f = Assert.Single(figures);
        Assert.Equal(100, PolyLength(f), 6);
    }
}