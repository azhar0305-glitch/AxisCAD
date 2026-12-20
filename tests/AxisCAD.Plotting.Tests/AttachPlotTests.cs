using System.Text;
using AxisCAD.Geometry;
using AxisCAD.Model;
using AxisCAD.Plotting;
using UglyToad.PdfPig;
using static AxisCAD.Plotting.Tests.Fixtures;

namespace AxisCAD.Plotting.Tests;

/// <summary>D-050, D-051, D-053 in plots: gradient fills as PDF shadings, attached pictures as PDF images, and PUBLISH's multi-page PDF.</summary>
public sealed class AttachPlotTests
{
    private static byte[] Pdf(params PlotPlan[] plans) => PdfPlotWriter.Write(plans, TestContext.Current.CancellationToken);

    private static string Text(byte[] pdf) => Encoding.Latin1.GetString(pdf);

    private static HatchEntity Gradient(GradientShape shape) =>
        new(EntityId.New(), LayerId.Zero,
            [HatchGeometry.LoopFrom(new PolylineEntity(EntityId.New(), LayerId.Zero,
                [new(new Point2(0, 0)), new(new Point2(100, 0)), new(new Point2(100, 50)), new(new Point2(0, 50))], true), out _)!],
            new HatchPattern(HatchPatternKind.Gradient, 0, 1, 1, Point2.Origin) { Gradient = shape, GradientColor = CadColor.FromRgb(0, 0, 255) })
        {
            IsDetached = true,
            Color = CadColor.FromRgb(255, 0, 0),
        };

    private static ImageEntity Picture(bool frame = true) =>
        ImageEntity.Place(EntityId.New(), LayerId.Zero, "photo.png", new Point2(0, 0), 100, 0, 2, 1) with { ShowFrame = frame };

    /// <summary>A 2 × 1 picture: one opaque red pixel and one half-transparent green one.</summary>
    private static PlotRaster Raster() => new(2, 1, new byte[] { 255, 0, 0, 255, 0, 255, 0, 128 });

    [Theory]
    [InlineData(GradientShape.Linear, "/ShadingType 2")]
    [InlineData(GradientShape.Cylinder, "/FunctionType 3")]
    [InlineData(GradientShape.Radial, "/ShadingType 3")]
    public void A_gradient_fill_is_a_pdf_shading(GradientShape shape, string expected)
    {
        var s = With(Empty(LengthUnit.Millimeter), Gradient(shape));
        var pdf = Pdf(PlotPlanner.Create(s, ModelPlot(A4Landscape, 1), PlotProfile.ColorProfile));
        var text = Text(pdf);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Contains("/Shading", text, StringComparison.Ordinal);
        Assert.Contains("[1 0 0]", text, StringComparison.Ordinal); // red start
        Assert.Contains("[0 0 1]", text, StringComparison.Ordinal); // blue end

        using var doc = PdfDocument.Open(pdf); // an independent reader accepts it
        Assert.Equal(1, doc.NumberOfPages);
    }

    [Fact]
    public void A_monochrome_profile_prints_both_gradient_colours_black()
    {
        var s = With(Empty(LengthUnit.Millimeter), Gradient(GradientShape.Linear));
        var text = Text(Pdf(PlotPlanner.Create(s, ModelPlot(A4Landscape, 1), PlotProfile.MonochromeProfile)));
        Assert.DoesNotContain("[1 0 0]", text, StringComparison.Ordinal);
        Assert.DoesNotContain("[0 0 1]", text, StringComparison.Ordinal);
    }

    [Fact]
    public void An_attached_picture_is_a_pdf_image_with_its_transparency()
    {
        var s = With(Empty(LengthUnit.Millimeter), Picture());
        var plan = PlotPlanner.Create(s, ModelPlot(A4Landscape, 1), PlotProfile.ColorProfile) with { Images = path => path == "photo.png" ? Raster() : null };
        var pdf = Pdf(plan);
        Assert.Contains("/SMask", Text(pdf), StringComparison.Ordinal);

        using var doc = PdfDocument.Open(pdf);
        var image = Assert.Single(doc.GetPage(1).GetImages());
        Assert.Equal(2, image.WidthInSamples);
        Assert.Equal(1, image.HeightInSamples);
        var pt = 72 / 25.4;
        Assert.Equal(100 * pt, image.BoundingBox.Width, 2);
        Assert.Equal(50 * pt, image.BoundingBox.Height, 2);
    }

    [Fact]
    public void A_missing_picture_prints_as_a_crossed_box()
    {
        var s = With(Empty(LengthUnit.Millimeter), Picture(frame: false));
        var plan = PlotPlanner.Create(s, ModelPlot(A4Landscape, 1), PlotProfile.ColorProfile) with { Images = _ => null };
        var pdf = Pdf(plan);
        using var doc = PdfDocument.Open(pdf);
        var page = doc.GetPage(1);
        Assert.Empty(page.GetImages());
        Assert.Equal(3, page.Paths.Where(p => p.IsStroked).Sum(p => p.Count)); // outline and two diagonals
    }

    [Fact]
    public void Publish_lists_model_then_layouts_and_writes_one_page_each()
    {
        var a3 = new PageSetup(PaperSize.A3, PaperOrientation.Landscape, PaperMargins.Uniform(10), "Color");
        var s = With(Empty(LengthUnit.Millimeter), Line(0, 0, 100, 0));
        s = WithLayout(s, "Plan", A4Landscape, Line(10, 10, 50, 10));
        s = WithLayout(s, "Sections", a3, Line(10, 10, 80, 10));
        var sheets = PublishPlanner.SheetsOf("House", s);
        Assert.Equal(["Model", "Plan", "Sections"], sheets.Select(x => x.SheetName));
        Assert.Equal("House – Plan", sheets[1].Title);

        var plans = sheets.Select(x => PublishPlanner.Plan(x, _ => null, A4Landscape)).ToList();
        var progress = new List<int>();
        var pdf = PublishPlanner.Write(plans, new SyncProgress(progress.Add), TestContext.Current.CancellationToken);
        Assert.Equal([1, 2, 3], progress);

        using var doc = PdfDocument.Open(pdf);
        Assert.Equal(3, doc.NumberOfPages);
        var pt = 72 / 25.4;
        Assert.Equal(297 * pt, doc.GetPage(1).Width, 2);
        Assert.Equal(420 * pt, doc.GetPage(3).Width, 2); // the A3 layout keeps its own page
    }

    [Fact]
    public void Publish_skips_an_empty_model_refuses_nothing_and_stops_when_cancelled()
    {
        var s = WithLayout(Empty(LengthUnit.Millimeter), "Plan", A4Landscape, Line(10, 10, 50, 10));
        Assert.Equal(["Plan"], PublishPlanner.SheetsOf("Empty model", s).Select(x => x.SheetName));
        Assert.Throws<PlotException>(() => PublishPlanner.Write([], null, TestContext.Current.CancellationToken));

        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        var plan = PublishPlanner.Plan(PublishPlanner.SheetsOf("x", s)[0], _ => null, A4Landscape);
        Assert.ThrowsAny<OperationCanceledException>(() => PublishPlanner.Write([plan], null, cancel.Token));
    }

    /// <summary>Reports at once on the calling thread (Progress&lt;T&gt; posts to a synchronisation context).</summary>
    private sealed class SyncProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }
}
