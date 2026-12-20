using System.IO.Compression;
using System.Text;
using AxisCAD.Geometry;
using AxisCAD.Model;
using AxisCAD.Plotting;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using static AxisCAD.Plotting.Tests.Fixtures;

namespace AxisCAD.Plotting.Tests;

/// <summary>PDF output checked with an independent reader (PdfPig), not with the writer's own code.</summary>
public sealed class PdfOutputTests
{
    private const double Pt = 72 / 25.4;

    private static byte[] Pdf(params PlotPlan[] plans) => PdfPlotWriter.Write(plans, TestContext.Current.CancellationToken);

    /// <summary>Straight segments of all stroked paths on page 1, in points as the reader reports them.</summary>
    private static List<(PdfPoint A, PdfPoint B, double Width)> Lines(byte[] pdf, int page = 1)
    {
        using var doc = PdfDocument.Open(pdf);
        var result = new List<(PdfPoint, PdfPoint, double)>();
        foreach (var path in doc.GetPage(page).Paths)
        {
            if (!path.IsStroked)
            {
                continue;
            }

            foreach (var sub in path)
            {
                foreach (var cmd in sub.Commands)
                {
                    if (cmd is PdfSubpath.Line l)
                    {
                        result.Add((l.From, l.To, path.LineWidth));
                    }
                }
            }
        }

        return result;
    }

    [Fact]
    public void P01_E_five_metres_at_1_to_50_measures_100_mm_in_the_pdf()
    {
        var s = With(Empty(LengthUnit.Millimeter), Line(0, 0, 5000, 0));
        var pdf = Pdf(PlotPlanner.Create(s, ModelPlot(A4Landscape, DrawingScale.FromRatio(50, LengthUnit.Millimeter)), PlotProfile.ColorProfile));

        using (var doc = PdfDocument.Open(pdf))
        {
            Assert.Equal(1, doc.NumberOfPages);
            var page = doc.GetPage(1);
            Assert.Equal(297 * Pt, page.Width, 4);
            Assert.Equal(210 * Pt, page.Height, 4);
        }

        var (a, b, _) = Assert.Single(Lines(pdf));
        var lengthMm = Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2)) / Pt;
        Assert.Equal(100, lengthMm, 6);
    }

    [Fact]
    public void P01_twelve_feet_at_1_to_48_measures_76_2_mm_in_the_pdf()
    {
        var s = With(Empty(LengthUnit.Foot), Line(0, 0, 12, 0));
        var pdf = Pdf(PlotPlanner.Create(s, ModelPlot(A4Landscape with { Orientation = PaperOrientation.Portrait }, DrawingScale.FromRatio(48, LengthUnit.Foot)), PlotProfile.ColorProfile));
        var (a, b, _) = Assert.Single(Lines(pdf));
        Assert.Equal(76.2, (b.X - a.X) / Pt, 6);
    }

    [Fact]
    public void P03_stroke_widths_and_colours_are_physical()
    {
        var s = With(Empty(LengthUnit.Millimeter), Line(0, 0, 10, 0), Line(0, 1, 10, 1, Walls));
        var pdf = Pdf(PlotPlanner.Create(s, ModelPlot(A4Landscape, 1), PlotProfile.ColorProfile));
        using var doc = PdfDocument.Open(pdf);
        var paths = doc.GetPage(1).Paths.Where(p => p.IsStroked).ToList();
        Assert.Equal(2, paths.Count);

        // The reader reports widths in the content's own (millimetre) space; with the page matrix that is 0.25 / 0.5 mm.
        Assert.Equal([0.25, 0.5], paths.Select(p => Math.Round(p.LineWidth, 6)));
        var (r, g, b) = paths[1].StrokeColor!.ToRGBValues();
        Assert.Equal((200 / 255.0, 30 / 255.0, 30 / 255.0), (r, g, b), new Tolerant(1e-3));
    }

    [Fact]
    public void P03_curves_are_written_as_bezier_curves_not_pixels()
    {
        var s = With(Empty(LengthUnit.Millimeter), new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), 20));
        var pdf = Pdf(PlotPlanner.Create(s, ModelPlot(A4Landscape, 1), PlotProfile.ColorProfile));
        using var doc = PdfDocument.Open(pdf);
        var page = doc.GetPage(1);
        Assert.Empty(page.GetImages());
        var curves = page.Paths.SelectMany(p => p).SelectMany(sp => sp.Commands).OfType<PdfSubpath.CubicBezierCurve>().ToList();
        Assert.Equal(8, curves.Count);

        // End points lie on the 20 mm circle centred on the page (148.5, 105) mm.
        foreach (var c in curves)
        {
            var d = Math.Sqrt(Math.Pow((c.EndPoint.X / Pt) - 148.5, 2) + Math.Pow((c.EndPoint.Y / Pt) - 105, 2));
            Assert.Equal(20, d, 5);
        }
    }

    [Fact]
    public void Text_plots_as_vector_stroke_paths_including_unicode_symbols()
    {
        var style = TextStyle.CreateStandard();
        var text = new TextEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), "Ø 25 ±0.5° Ω", 5, 0, style);
        var s = With(Empty(LengthUnit.Millimeter), text);
        var pdf = Pdf(PlotPlanner.Create(s, ModelPlot(A4Landscape, 1), PlotProfile.ColorProfile));
        using var doc = PdfDocument.Open(pdf);
        var page = doc.GetPage(1);
        Assert.Empty(page.Letters); // no font text: glyphs are paths
        Assert.True(page.Paths.Sum(p => p.Count) > 10);
    }

    [Fact]
    public void Multiple_layouts_write_one_page_each_with_their_own_size()
    {
        var s = With(Empty(LengthUnit.Millimeter), Line(0, 0, 100, 100));
        var a3 = new PageSetup(PaperSize.A3, PaperOrientation.Landscape, PaperMargins.Uniform(10), "Color");
        var a4 = new PageSetup(PaperSize.A4, PaperOrientation.Portrait, PaperMargins.Uniform(10), "Color");
        s = WithLayout(s, "Sheet A3", a3, Line(20, 20, 400, 20));
        s = WithLayout(s, "Sheet A4", a4, Line(20, 20, 190, 20));
        Valid(s);
        var plans = s.Layouts.Select(l => PlotPlanner.Create(s, new PlotSettings { Page = l.Page, Area = PlotArea.Layout, Layout = l.Id }, PlotProfile.ColorProfile)).ToArray();
        var pdf = Pdf(plans);

        using var doc = PdfDocument.Open(pdf);
        Assert.Equal(2, doc.NumberOfPages);
        Assert.Equal((420 * Pt, 297 * Pt), (doc.GetPage(1).Width, doc.GetPage(1).Height), new Tolerant(1e-3));
        Assert.Equal((210 * Pt, 297 * Pt), (doc.GetPage(2).Width, doc.GetPage(2).Height), new Tolerant(1e-3));
        Assert.Equal(380, (Lines(pdf, 1).Single().B.X - Lines(pdf, 1).Single().A.X) / Pt, 6);
    }

    [Fact]
    public void Viewport_content_is_clipped_to_the_viewport_in_the_pdf()
    {
        // Model line 0..10000 mm; viewport 100 × 50 mm at 1:50 centred on (2500, 0) shows model x 0..5000.
        var s = With(Empty(LengthUnit.Millimeter), Line(0, 0, 10000, 0));
        var vp = new ViewportEntity(EntityId.New(), LayerId.Zero, new Point2(150, 100), 100, 50, new Point2(2500, 0), 1 / 50.0);
        s = WithLayout(s, "Plan", Fixtures.A4Landscape, vp);
        Valid(s);
        var layout = s.Layouts[0];
        var pdf = Pdf(PlotPlanner.Create(s, new PlotSettings { Page = layout.Page, Area = PlotArea.Layout, Layout = layout.Id }, PlotProfile.ColorProfile));

        // The content stream clips to the viewport rectangle (100, 75, 100 × 50 mm) before drawing the 200 mm line.
        var content = ContentStream(pdf);
        Assert.Contains("100 75 100 50 re W n", content, StringComparison.Ordinal);
        using var doc = PdfDocument.Open(pdf);
        var clips = doc.GetPage(1).Paths.Where(p => p.IsClipping).ToList();
        Assert.Contains(clips, c => Math.Abs(c.GetBoundingRectangle()!.Value.Width - (100 * Pt)) < 1e-3);
        var line = Lines(pdf).OrderByDescending(l => l.B.X - l.A.X).First();
        Assert.Equal(200, (line.B.X - line.A.X) / Pt, 6); // full geometry; the clip limits what prints
        Assert.Equal(100, line.A.X / Pt, 6);              // model x 0 → paper 150 + (0 − 2500) / 50 = 100
    }

    [Fact]
    public void Output_is_deterministic_and_well_formed()
    {
        var s = With(Empty(LengthUnit.Millimeter), Line(0, 0, 10, 10));
        var plan = PlotPlanner.Create(s, ModelPlot(A4Landscape, 1), PlotProfile.ColorProfile);
        var a = Pdf(plan);
        var b = Pdf(plan);
        Assert.Equal(a, b);
        var text = Encoding.ASCII.GetString(a);
        Assert.StartsWith("%PDF-1.4", text, StringComparison.Ordinal);
        Assert.EndsWith("%%EOF\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("CreationDate", text, StringComparison.Ordinal);
    }

    /// <summary>Decompressed content stream of the (single) page.</summary>
    private static string ContentStream(byte[] pdf)
    {
        var text = Encoding.Latin1.GetString(pdf);
        var start = text.IndexOf("stream\n", StringComparison.Ordinal) + "stream\n".Length;
        var end = text.IndexOf("\nendstream", start, StringComparison.Ordinal);
        using var z = new ZLibStream(new MemoryStream(pdf, start, end - start), CompressionMode.Decompress);
        using var reader = new StreamReader(z, Encoding.ASCII);
        return reader.ReadToEnd();
    }

    private sealed class Tolerant(double tolerance) : IEqualityComparer<(double, double, double)>, IEqualityComparer<(double, double)>
    {
        public bool Equals((double, double, double) x, (double, double, double) y) =>
            Math.Abs(x.Item1 - y.Item1) <= tolerance && Math.Abs(x.Item2 - y.Item2) <= tolerance && Math.Abs(x.Item3 - y.Item3) <= tolerance;

        public int GetHashCode((double, double, double) obj) => 0;

        public bool Equals((double, double) x, (double, double) y) => Math.Abs(x.Item1 - y.Item1) <= tolerance && Math.Abs(x.Item2 - y.Item2) <= tolerance;

        public int GetHashCode((double, double) obj) => 0;
    }
}
