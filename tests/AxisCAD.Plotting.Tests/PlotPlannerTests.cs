using AxisCAD.Geometry;
using AxisCAD.Model;
using AxisCAD.Plotting;
using static AxisCAD.Plotting.Tests.Fixtures;

namespace AxisCAD.Plotting.Tests;

public sealed class PlotPlannerTests
{
    private static RecordingTarget Render(PlotPlan plan)
    {
        var target = new RecordingTarget();
        PlotRenderer.Render(plan, target, TestContext.Current.CancellationToken);
        return target;
    }

    [Fact]
    public void P01_five_metres_at_1_to_50_is_100_mm_on_paper()
    {
        var s = With(Empty(LengthUnit.Millimeter), Line(0, 0, 5000, 0));
        var plan = PlotPlanner.Create(s, ModelPlot(A4Landscape, DrawingScale.FromRatio(50, LengthUnit.Millimeter)), PlotProfile.ColorProfile);

        Assert.False(plan.IsFit);
        Assert.Equal("1:50", plan.ScaleText);
        Assert.Equal(50, plan.ScaleDenominator!.Value, 12);
        Assert.Empty(plan.Warnings);
        var figure = Assert.Single(Render(plan).AllFigures);
        Assert.Equal(100, PolyLength(figure), 9);

        // Centred in the printable area of A4 landscape (10 mm margins): centre (148.5, 105).
        Assert.Equal(148.5 - 50, figure.Start.X, 9);
        Assert.Equal(105, figure.Start.Y, 9);
    }

    [Fact]
    public void P01_twelve_feet_at_1_to_48_is_76_2_mm_on_paper()
    {
        var s = With(Empty(LengthUnit.Foot), Line(0, 0, 0, 12));
        Assert.True(DrawingScale.TryParse("1/4\"=1'-0\"", LengthUnit.Foot, out var paperPerUnit, out _));
        var plan = PlotPlanner.Create(s, ModelPlot(A4Landscape, paperPerUnit), PlotProfile.ColorProfile);

        Assert.Equal("1:48", plan.ScaleText);
        Assert.Equal(76.2, PolyLength(Assert.Single(Render(plan).AllFigures)), 9);
    }

    [Fact]
    public void Fit_uses_the_largest_scale_and_reports_the_denominator()
    {
        // 20 m × 10 m into A4 landscape printable 277 × 190 mm: width limits, 277/20000 mm per mm.
        var s = With(Empty(LengthUnit.Millimeter), Line(0, 0, 20000, 10000));
        var plan = PlotPlanner.Create(s, ModelPlot(A4Landscape, null), PlotProfile.ColorProfile);

        Assert.True(plan.IsFit);
        Assert.Equal(20000 / 277.0, plan.ScaleDenominator!.Value, 9);
        Assert.StartsWith("Fit (1:72.2022", plan.ScaleText, StringComparison.Ordinal);
        var f = Assert.Single(Render(plan).AllFigures);
        Assert.Equal(10, f.Start.X, 9);
        Assert.Equal(287, f.Segments[0].End.X, 9);
        Assert.Empty(plan.Warnings);
    }

    [Fact]
    public void Exact_scale_that_does_not_fit_is_cut_off_with_a_warning_never_shrunk()
    {
        var s = With(Empty(LengthUnit.Millimeter), Line(0, 0, 20000, 0));
        var plan = PlotPlanner.Create(s, ModelPlot(A4Landscape, DrawingScale.FromRatio(50, LengthUnit.Millimeter)), PlotProfile.ColorProfile);

        Assert.Equal(50, plan.ScaleDenominator!.Value, 12);
        var warning = Assert.Single(plan.Warnings);
        Assert.Contains("400 × 0 mm", warning, StringComparison.Ordinal);
        Assert.Contains("cut off", warning, StringComparison.Ordinal);
        var target = Render(plan);
        var stroke = Assert.Single(target.Strokes);
        Assert.Equal(400, PolyLength(stroke.Figures[0]), 9); // geometry keeps its exact size...
        Assert.Equal(new Bounds2(10, 10, 287, 200), stroke.Clip); // ...and the printable area clips it
    }

    [Theory]
    [InlineData("A4", PaperOrientation.Portrait, 210, 297)]
    [InlineData("A4", PaperOrientation.Landscape, 297, 210)]
    [InlineData("A3", PaperOrientation.Landscape, 420, 297)]
    [InlineData("A2", PaperOrientation.Portrait, 420, 594)]
    [InlineData("A1", PaperOrientation.Landscape, 841, 594)]
    [InlineData("A0", PaperOrientation.Portrait, 841, 1189)]
    [InlineData("Letter", PaperOrientation.Portrait, 215.9, 279.4)]
    [InlineData("Legal", PaperOrientation.Landscape, 355.6, 215.9)]
    public void P02_page_sizes_and_orientation(string paper, PaperOrientation orientation, double w, double h)
    {
        var page = new PageSetup(PaperSize.FindStandard(paper)!, orientation, PaperMargins.Uniform(5), "Color");
        var s = With(Empty(LengthUnit.Millimeter), Line(0, 0, 10, 10));
        var plan = PlotPlanner.Create(s, ModelPlot(page, 1), PlotProfile.ColorProfile);

        Assert.Equal(w, plan.PageWidthMm, 9);
        Assert.Equal(h, plan.PageHeightMm, 9);
        Assert.Equal(5, plan.Printable.MinX);
        Assert.Equal(5, plan.Printable.MinY);
        Assert.Equal(w - 5, plan.Printable.MaxX, 9);
        Assert.Equal(h - 5, plan.Printable.MaxY, 9);
        var rendered = Render(plan).Pages.Single();
        Assert.Equal(w, rendered.W, 9);
        Assert.Equal(h, rendered.H, 9);
    }

    [Fact]
    public void Custom_paper_and_offset_place_the_area_exactly()
    {
        var page = new PageSetup(PaperSize.Custom(500, 200), PaperOrientation.Portrait, new PaperMargins(12, 7, 3, 4), "Color");
        Assert.Equal(200, page.PageWidth);
        Assert.Equal(500, page.PageHeight);
        var s = With(Empty(LengthUnit.Meter), Line(2, 3, 4, 3));
        var settings = ModelPlot(page, DrawingScale.FromRatio(100, LengthUnit.Meter)) with { Center = false, Offset = new Vector2(5, 6) };
        var f = Assert.Single(Render(PlotPlanner.Create(s, settings, PlotProfile.ColorProfile)).AllFigures);

        // Lower-left of the area (2, 3) m goes to printable min (12, 7) + offset (5, 6); 2 m at 1:100 = 20 mm.
        Assert.Equal(new Point2(17, 13), f.Start);
        Assert.Equal(37, f.Segments[0].End.X, 9);
    }

    [Theory]
    [InlineData(-1, "zero or positive")]
    [InlineData(101, "less than 10 mm")]
    public void Invalid_margins_are_refused(double margin, string message)
    {
        var page = A4Landscape with { Margins = PaperMargins.Uniform(margin) };
        var s = With(Empty(LengthUnit.Millimeter), Line(0, 0, 1, 1));
        var ex = Assert.Throws<PlotException>(() => PlotPlanner.Create(s, ModelPlot(page, null), PlotProfile.ColorProfile));
        Assert.Contains(message, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Unitless_drawings_need_a_physical_unit_for_a_ratio_but_can_plot_mm_per_unit()
    {
        Assert.Throws<InvalidOperationException>(() => DrawingScale.FromRatio(50, LengthUnit.Unitless));
        Assert.False(DrawingScale.TryParse("1:50", LengthUnit.Unitless, out _, out var error));
        Assert.Contains("unitless", error, StringComparison.Ordinal);

        var s = With(Empty(LengthUnit.Unitless), Line(0, 0, 100, 0));
        var plan = PlotPlanner.Create(s, ModelPlot(A4Landscape, 0.5), PlotProfile.ColorProfile);
        Assert.Equal("1 unit = 0.5 mm", plan.ScaleText);
        Assert.Null(plan.ScaleDenominator);
        Assert.Contains(plan.Warnings, w => w.Contains("unitless", StringComparison.Ordinal));
        Assert.Equal(50, PolyLength(Assert.Single(Render(plan).AllFigures)), 9);
    }

    [Fact]
    public void Empty_model_or_missing_window_is_an_error()
    {
        var s = With(Empty(LengthUnit.Millimeter), Line(0, 0, 10, 0, NoPlot));
        Assert.Contains("nothing", Assert.Throws<PlotException>(() => PlotPlanner.Create(s, ModelPlot(A4Landscape, null), PlotProfile.ColorProfile)).Message, StringComparison.Ordinal);
        var window = new PlotSettings { Page = A4Landscape, Area = PlotArea.Window };
        Assert.Throws<PlotException>(() => PlotPlanner.Create(s, window, PlotProfile.ColorProfile));
    }

    [Fact]
    public void Window_area_is_clipped_to_the_window()
    {
        var s = With(Empty(LengthUnit.Millimeter), Line(-1000, 50, 1000, 50));
        var settings = new PlotSettings { Page = A4Landscape, Area = PlotArea.Window, Window = new Bounds2(0, 0, 100, 100), PaperPerUnit = 1 };
        var stroke = Assert.Single(Render(PlotPlanner.Create(s, settings, PlotProfile.ColorProfile)).Strokes);

        // The 100 mm window is centred: paper x from 98.5 to 198.5.
        Assert.Equal(new Bounds2(98.5, 55, 198.5, 155), stroke.Clip);
    }

    [Fact]
    public void Hidden_frozen_and_non_plotting_layers_are_left_out()
    {
        var s = With(Empty(LengthUnit.Millimeter),
            Line(0, 0, 10, 0), Line(0, 1, 10, 1, Walls), Line(0, 2, 10, 2, NoPlot), Line(0, 3, 10, 3, Hidden), Line(0, 4, 10, 4, Frozen));
        var plan = PlotPlanner.Create(s, ModelPlot(A4Landscape, 1), PlotProfile.ColorProfile);
        var target = new RecordingTarget();
        Assert.Equal(2, PlotRenderer.Render(plan, target, TestContext.Current.CancellationToken));
        Assert.Equal(2, target.AllFigures.Count());
    }

    [Fact]
    public void P03_lineweights_colours_and_profiles()
    {
        var s = With(Empty(LengthUnit.Millimeter), Line(0, 0, 10, 0), Line(0, 1, 10, 1, Walls));
        var color = Render(PlotPlanner.Create(s, ModelPlot(A4Landscape, 1), PlotProfile.ColorProfile));
        Assert.Equal([(PlotColor.Black, 0.25), (new PlotColor(200, 30, 30), 0.5)], color.Strokes.Select(c => (c.Color, c.Width)));

        var gray = Render(PlotPlanner.Create(s, ModelPlot(A4Landscape, 1), PlotProfile.GrayscaleProfile));
        var y = (byte)Math.Round((0.2126 * 200) + (0.7152 * 30) + (0.0722 * 30));
        Assert.Equal(new PlotColor(y, y, y), gray.Strokes[1].Color);

        var mono = Render(PlotPlanner.Create(s, ModelPlot(A4Landscape, 1), PlotProfile.MonochromeProfile));
        Assert.All(mono.Strokes, c => Assert.Equal(PlotColor.Black, c.Color));

        var noWeights = PlotProfile.ColorProfile with { Name = "Thin", IsBuiltIn = false, PrintLineweights = false, DefaultLineweightMm = 0 };
        Assert.All(Render(PlotPlanner.Create(s, ModelPlot(A4Landscape, 1), noWeights)).Strokes, c => Assert.Equal(0, c.Width));

        var pens = new PlotProfile("Pens", PlotColorMode.Color)
        {
            Pens = [new PenOverride("#C81E1E", PlotColor.Black, 0.7), new PenOverride(PenOverride.ForegroundKey, new PlotColor(0, 0, 255), null)],
        };
        Assert.Null(pens.Validate());
        Assert.Equal([(new PlotColor(0, 0, 255), 0.25), (PlotColor.Black, 0.7)], Render(PlotPlanner.Create(s, ModelPlot(A4Landscape, 1), pens)).Strokes.Select(c => (c.Color, c.Width)));
    }

    [Fact]
    public void P03_curves_are_cubic_beziers_on_the_exact_circle()
    {
        var c = new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(100, 50), 40);
        var a = ArcEntity.Create(EntityId.New(), LayerId.Zero, new Arc2(new Point2(0, 0), 10, 0.3, 2.0));
        var s = With(Empty(LengthUnit.Millimeter), c, a);
        var plan = PlotPlanner.Create(s, ModelPlot(A4Landscape, 1) with { Center = false }, PlotProfile.ColorProfile);
        var figures = Render(plan).AllFigures.ToList();
        var t = ((PlotModelView)plan.Items[0]).ModelToPaper;

        var circle = figures[0];
        Assert.True(circle.Closed);
        Assert.Equal(8, circle.Segments.Count);
        Assert.All(circle.Segments, seg => Assert.True(seg.IsCurve));
        var centre = t.Apply(c.Center);
        var from = circle.Start;
        foreach (var seg in circle.Segments)
        {
            // Points of each cubic stay within 5e-6·r of the true circle.
            for (var k = 1; k < 10; k++)
            {
                Assert.InRange(Bezier(from, seg, k / 10.0).DistanceTo(centre) - 40, -40 * 5e-6, 40 * 5e-6);
            }

            from = seg.End;
        }

        Assert.Equal(circle.Start.X, from.X, 9);
        Assert.Equal(circle.Start.Y, from.Y, 9);

        var arc = figures[1];
        Assert.Equal(t.Apply(a.StartPoint), arc.Start);
        Assert.Equal(t.Apply(a.EndPoint), arc.Segments[^1].End);
        Assert.Equal(3, arc.Segments.Count); // 2.0 rad in pieces of at most 45°
    }

    private static Point2 Bezier(Point2 p0, PlotSegment s, double u)
    {
        var v = 1 - u;
        return new Point2(
            (v * v * v * p0.X) + (3 * v * v * u * s.Control1.X) + (3 * v * u * u * s.Control2.X) + (u * u * u * s.End.X),
            (v * v * v * p0.Y) + (3 * v * v * u * s.Control1.Y) + (3 * v * u * u * s.Control2.Y) + (u * u * u * s.End.Y));
    }

    [Fact]
    public void Cancellation_stops_rendering()
    {
        var s = With(Empty(LengthUnit.Millimeter), [.. Enumerable.Range(0, 2000).Select(i => (Entity)Line(0, i, 10, i))]);
        var plan = PlotPlanner.Create(s, ModelPlot(A4Landscape, null), PlotProfile.ColorProfile);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => PlotRenderer.Render(plan, new RecordingTarget(), cts.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => PdfPlotWriter.Write([plan], cts.Token));
    }
}
