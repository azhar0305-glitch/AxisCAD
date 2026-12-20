using System.Text;
using AxisCAD.Geometry;
using AxisCAD.Model;
using AxisCAD.Plotting;
using static AxisCAD.Plotting.Tests.Fixtures;

namespace AxisCAD.Plotting.Tests;

public sealed class ProfileAndScaleTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "axiscad-profiles-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Theory]
    [InlineData("1:50", LengthUnit.Millimeter, 0.02)]
    [InlineData("1/50", LengthUnit.Millimeter, 0.02)]
    [InlineData("50", LengthUnit.Millimeter, 0.02)]
    [InlineData("2:1", LengthUnit.Millimeter, 2)]
    [InlineData("1:100", LengthUnit.Meter, 10)]
    [InlineData("1/4\"=1'-0\"", LengthUnit.Foot, 304.8 / 48)]
    [InlineData("1/4\" = 1'", LengthUnit.Inch, 25.4 / 48)]
    [InlineData("3\"=1'", LengthUnit.Foot, 304.8 / 4)]
    [InlineData("1-1/2\"=1'-0\"", LengthUnit.Foot, 304.8 / 8)]
    public void Scales_parse_to_paper_mm_per_unit(string text, LengthUnit units, double expected)
    {
        Assert.True(DrawingScale.TryParse(text, units, out var v, out var error), error);
        Assert.Equal(expected, v, 12);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0:5")]
    [InlineData("1:-5")]
    [InlineData("1\"=")]
    public void Bad_scales_are_rejected_with_a_message(string text)
    {
        Assert.False(DrawingScale.TryParse(text, LengthUnit.Millimeter, out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void Scale_descriptions()
    {
        Assert.Equal("1:50", DrawingScale.Describe(0.02, LengthUnit.Millimeter));
        Assert.Equal("1:48", DrawingScale.Describe(304.8 / 48, LengthUnit.Foot));
        Assert.Equal("5:1", DrawingScale.Describe(5, LengthUnit.Millimeter));
        Assert.Equal("1:72.2022", DrawingScale.Describe(277 / 20000.0, LengthUnit.Millimeter));
    }

    [Fact]
    public void Profiles_round_trip_through_their_json_files()
    {
        var store = new PlotProfileStore(_dir);
        var profile = new PlotProfile("Office mono", PlotColorMode.Monochrome)
        {
            PrintLineweights = false,
            DefaultLineweightMm = 0.18,
            Pens = [new PenOverride("#FF0000", new PlotColor(10, 20, 30), 0.35), new PenOverride(PenOverride.ForegroundKey, null, 0.13)],
        };
        store.Save(profile);

        var listed = store.List();
        Assert.Equal(["Color", "Grayscale", "Monochrome", "Office mono"], listed.Select(p => p.Name));
        Assert.Equal(profile, listed[3]);
        Assert.Equal(profile, store.Find("office MONO"));
        Assert.True(File.Exists(Path.Combine(_dir, "Office mono.axplot.json")));

        store.Delete("Office mono");
        Assert.Equal(3, store.List().Length);
    }

    [Fact]
    public void Built_in_profiles_are_protected_and_bad_files_are_reported_not_used()
    {
        var store = new PlotProfileStore(_dir);
        Assert.Throws<PlotProfileException>(() => store.Save(PlotProfile.GrayscaleProfile with { IsBuiltIn = false }));
        Assert.Throws<PlotProfileException>(() => store.Delete("Monochrome"));
        Assert.Throws<PlotProfileException>(() => store.Save(new PlotProfile("Bad", PlotColorMode.Color) { DefaultLineweightMm = -1 }));

        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "broken.axplot.json"), "{ not json", Encoding.UTF8);
        File.WriteAllText(Path.Combine(_dir, "future.axplot.json"), "{\"format\":\"AxisCAD.PlotProfile\",\"schemaVersion\":99}", Encoding.UTF8);
        var problems = new List<string>();
        Assert.Equal(3, store.List(problems).Length);
        Assert.Equal(2, problems.Count);
        Assert.Contains(problems, p => p.Contains("newer", StringComparison.Ordinal));
    }

    [Fact]
    public void Pen_table_rows_are_validated()
    {
        Assert.NotNull(new PenOverride("red", PlotColor.Black, null).Validate());
        Assert.NotNull(new PenOverride("#FF0000", null, null).Validate());
        Assert.NotNull(new PenOverride("#FF0000", null, 11).Validate());
        var dup = new PlotProfile("Dup", PlotColorMode.Color) { Pens = [new PenOverride("#FF0000", null, 1), new PenOverride("#ff0000", null, 2)] };
        Assert.Contains("twice", dup.Validate(), StringComparison.Ordinal);
    }

    [Fact]
    public void Layout_plan_draws_paper_at_1_to_1_and_viewports_at_their_scale()
    {
        var s = With(Empty(LengthUnit.Millimeter), Line(0, 0, 5000, 0), Line(0, 100, 5000, 100, NoPlot));
        var vp = new ViewportEntity(EntityId.New(), NoPlot, new Point2(148.5, 105), 200, 100, new Point2(2500, 0), DrawingScale.FromRatio(50, LengthUnit.Millimeter));
        var title = Line(10, 10, 287, 10, Walls);
        s = WithLayout(s, "Sheet", A4Landscape, vp, title);
        Valid(s);
        var layout = s.Layouts[0];
        var plan = PlotPlanner.Create(s, new PlotSettings { Page = layout.Page, Area = PlotArea.Layout, Layout = layout.Id }, PlotProfile.ColorProfile);

        Assert.Equal("1:1 (layout)", plan.ScaleText);
        Assert.Empty(plan.Warnings);
        var target = new RecordingTarget();
        PlotRenderer.Render(plan, target, TestContext.Current.CancellationToken);

        // Model line: 100 mm inside the viewport clip. The viewport frame is on a non-plotting layer, so it is not drawn.
        var model = target.Strokes.First();
        Assert.Equal(new Bounds2(48.5, 55, 248.5, 155), model.Clip);
        Assert.Equal(100, PolyLength(model.Figures.Single()), 9);
        Assert.Equal(98.5, model.Figures.Single().Start.X, 9);

        // Title line at 1:1 with the Walls weight.
        var paper = target.Strokes.Last();
        Assert.Equal(277, PolyLength(paper.Figures.Single()), 9);
        Assert.Equal(0.5, paper.Width);
        Assert.Equal(2, target.Strokes.Count);
    }

    [Fact]
    public void Layout_content_outside_the_margins_is_reported()
    {
        var s = WithLayout(Empty(LengthUnit.Millimeter), "Sheet", A4Landscape, Line(0, 0, 297, 0));
        var layout = s.Layouts[0];
        var plan = PlotPlanner.Create(s, new PlotSettings { Page = layout.Page, Area = PlotArea.Layout, Layout = layout.Id }, PlotProfile.ColorProfile);
        Assert.Contains("outside the printable area", Assert.Single(plan.Warnings), StringComparison.Ordinal);
    }
}
