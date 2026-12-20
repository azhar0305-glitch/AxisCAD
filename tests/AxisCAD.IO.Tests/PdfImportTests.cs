using System.Collections.Immutable;
using AxisCAD.Geometry;
using AxisCAD.IO.Pdf;
using AxisCAD.Model;
using AxisCAD.Plotting;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace AxisCAD.IO.Tests;

/// <summary>
/// PDF import (D-042). Test pages are written with PdfPig's writer, and with AxisCAD's own plotter for a round
/// trip: a drawing plotted at 1:50 and imported at 1:50 must come back at its real size.
/// </summary>
public sealed class PdfImportTests
{
    /// <summary>Millimetres per PDF point.</summary>
    private const double K = 25.4 / 72;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static byte[] Page(Action<PdfDocumentBuilder, PdfPageBuilder> draw, double width = 595, double height = 842)
    {
        var builder = new PdfDocumentBuilder();
        var page = builder.AddPage(width, height);
        draw(builder, page);
        return builder.Build();
    }

    private static PdfImportResult Import(byte[] pdf, double scale = 1, int page = 1) =>
        PdfImporter.Import(pdf, "test.pdf", new PdfImportOptions { Scale = scale, Page = page }, Ct);

    private static List<T> All<T>(PdfImportResult r) => [.. r.State.ModelEntities.OfType<T>()];

    private static void Near(Point2 expected, Point2 actual, double tolerance = 1e-6) =>
        Assert.True(expected.DistanceTo(actual) <= tolerance, $"expected {expected}, got {actual}");

    [Fact]
    public void Lines_rectangles_and_circles_come_in_at_paper_size()
    {
        var pdf = Page((_, p) =>
        {
            p.DrawLine(new PdfPoint(72, 72), new PdfPoint(144, 72), 1);
            p.DrawRectangle(new PdfPoint(100, 200), 72, 36, 1, false);
            p.DrawCircle(new PdfPoint(300, 400), 144, 1, false);
        });
        var r = Import(pdf);

        Assert.Equal(LengthUnit.Millimeter, r.State.Units);
        var line = Assert.Single(All<LineEntity>(r));
        Near(new Point2(72 * K, 72 * K), line.Start);
        Near(new Point2(144 * K, 72 * K), line.End);
        Assert.Equal(25.4, line.Start.DistanceTo(line.End), 9);
        Assert.Equal("PDF geometry", r.State.FindLayer(line.LayerId)!.Name);
        Assert.Equal(CadColor.ByLayer, line.Color); // black ink takes the layer colour

        var rectangle = Assert.Single(All<PolylineEntity>(r));
        Assert.True(rectangle.IsClosed);
        Assert.Equal(4, rectangle.Vertices.Length);
        Assert.All(rectangle.Vertices, v => Assert.Equal(0, v.Bulge));

        var circle = Assert.Single(All<CircleEntity>(r));
        Assert.Equal(72 * K, circle.Radius, 3);
        Near(new Point2(300 * K, 400 * K), circle.Center, 1e-3);
        Assert.False(r.Report.IsLossy);
    }

    [Fact]
    public void The_scale_multiplies_sizes_on_paper()
    {
        var pdf = Page((_, p) => p.DrawLine(new PdfPoint(0, 10), new PdfPoint(72, 10), 1));
        var line = Assert.Single(All<LineEntity>(Import(pdf, scale: 100)));
        Assert.Equal(2540, line.Start.DistanceTo(line.End), 6);
    }

    [Fact]
    public void Words_on_one_baseline_become_one_text()
    {
        var pdf = Page((b, p) =>
        {
            var font = b.AddStandard14Font(Standard14Font.Helvetica);
            p.AddText("Living room", 12, new PdfPoint(200, 500), font);
            p.AddText("Kitchen", 10, new PdfPoint(200, 300), font);
        });
        var r = Import(pdf);

        var texts = All<TextEntity>(r).OrderByDescending(t => t.Position.Y).ToList();
        Assert.Equal(2, texts.Count);
        Assert.Equal("Living room", texts[0].Content);
        Near(new Point2(200 * K, 500 * K), texts[0].Position, 1e-3);
        Assert.Equal(12 * 0.7 * K, texts[0].Height, 6);
        Assert.Equal(0, texts[0].Rotation, 9);
        Assert.Equal("PDF text", r.State.FindLayer(texts[0].LayerId)!.Name);
        Assert.Equal("Kitchen", texts[1].Content);
        Assert.Contains("Standard text style", r.Report.ToText("x"), StringComparison.Ordinal);
    }

    [Fact]
    public void Colours_are_kept_and_fills_become_solid_hatches()
    {
        var pdf = Page((_, p) =>
        {
            p.SetStrokeColor(0, 0, 255);
            p.DrawLine(new PdfPoint(10, 10), new PdfPoint(100, 10), 1);
            p.ResetColor();
            p.SetTextAndFillColor(200, 30, 30);
            p.DrawRectangle(new PdfPoint(100, 100), 50, 50, 1, true);
            p.SetTextAndFillColor(255, 255, 255);
            p.DrawRectangle(new PdfPoint(0, 0), 595, 842, 1, true);
        });
        var r = Import(pdf);

        Assert.Contains(All<LineEntity>(r), l => l.Color == CadColor.FromRgb(0, 0, 255));
        var hatch = Assert.Single(All<HatchEntity>(r));
        Assert.Equal(HatchPatternKind.Solid, hatch.Pattern.Kind);
        Assert.Equal(CadColor.FromRgb(200, 30, 30), hatch.Color);
        Assert.Equal("PDF fills", r.State.FindLayer(hatch.LayerId)!.Name);
        Assert.Equal(new Bounds2(100 * K, 100 * K, 150 * K, 150 * K), hatch.Bounds, new BoundsComparer(1e-6));
        Assert.Contains("white fill", r.Report.ToText("x"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, 10, 10, 50, 10)]
    [InlineData(90, 10, 190, 10, 150)]
    [InlineData(180, 190, 90, 150, 90)]
    [InlineData(270, 90, 10, 90, 50)]
    public void A_rotated_page_comes_in_as_it_is_shown(int rotation, double x0, double y0, double x1, double y1)
    {
        // A 200 x 100 pt page turned clockwise: (10,10)-(50,10) on the page shows at these points (lower-left origin).
        var pdf = Page((_, p) =>
        {
            p.SetRotation(new PageRotationDegrees(rotation));
            p.DrawLine(new PdfPoint(10, 10), new PdfPoint(50, 10), 1);
        }, width: 200, height: 100);
        var line = Assert.Single(All<LineEntity>(Import(pdf)));
        Near(new Point2(x0 * K, y0 * K), line.Start);
        Near(new Point2(x1 * K, y1 * K), line.End);
    }

    /// <summary>A one-page PDF around a raw content stream (A4, points), for paths PdfPig's writer cannot make.</summary>
    private static byte[] RawPage(string content)
    {
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
        };
        var sb = new System.Text.StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(sb.Length);
            sb.Append(System.Globalization.CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        var xref = sb.Length;
        sb.Append(System.Globalization.CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets)
        {
            sb.Append(System.Globalization.CultureInfo.InvariantCulture, $"{o:D10} 00000 n \n");
        }

        sb.Append(System.Globalization.CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return System.Text.Encoding.ASCII.GetBytes(sb.ToString());
    }

    /// <summary>Shapes found in a real CAD PDF (2026-12-18): arrowheads in one fill, lines drawn there and back, dots.</summary>
    [Fact]
    public void Touching_fills_lines_drawn_there_and_back_and_dots_all_come_in()
    {
        var pdf = RawPage(string.Join('\n',
            "1 0 0 rg 10 10 m 50 10 l 30 40 l h 50 10 m 90 10 l 70 40 l h f", // two filled triangles touching at (50,10)
            "0 G 1 w 100 100 m 200 100 l h S",                                  // a closed path that goes there and back
            "1 J 2 w 300 300 m 300 300 l S"));                                  // a zero-length round-capped stroke: a dot
        var r = Import(pdf);

        var fills = All<HatchEntity>(r);
        Assert.Equal(2, fills.Count);
        Assert.All(fills, h => Assert.Equal(CadColor.FromRgb(255, 0, 0), h.Color));
        var line = Assert.Single(All<LineEntity>(r));
        Assert.Equal(100 * K, line.Start.DistanceTo(line.End), 9);
        var dot = Assert.Single(All<PointEntity>(r));
        Near(new Point2(300 * K, 300 * K), dot.Location);
        Assert.Equal(0, r.Report.SkippedCount);
    }

    [Fact]
    public void A_drawing_plotted_at_1_to_50_comes_back_at_real_size()
    {
        var drawing = DrawingState.CreateEmpty(LengthUnit.Millimeter);
        Entity[] source =
        [
            new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Point2(5000, 0)),
            new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(2500, 1000), 500),
            ArcEntity.Create(EntityId.New(), LayerId.Zero, new Arc2(new Point2(0, 2000), 1000, 0, Math.PI / 2)),
        ];
        drawing = drawing with
        {
            Entities = source.ToDictionary(e => e.Id, e => e).ToImmutableDictionary(),
            DrawOrder = [.. source.Select(e => e.Id)],
        };
        var page = new PageSetup(PaperSize.A4, PaperOrientation.Landscape, PaperMargins.Uniform(10), "Color");
        var plan = PlotPlanner.Create(drawing, new PlotSettings { Page = page, Area = PlotArea.Extents, PaperPerUnit = 1.0 / 50 }, PlotProfile.ColorProfile);
        var pdf = PdfPlotWriter.Write([plan], Ct);

        var r = Import(pdf, scale: 50);
        var line = Assert.Single(All<LineEntity>(r));
        var circle = Assert.Single(All<CircleEntity>(r));
        var arc = Assert.Single(All<ArcEntity>(r));

        Assert.Equal(5000, line.Start.DistanceTo(line.End), 3);
        Assert.Equal(500, circle.Radius, 3);
        Assert.Equal(1000, arc.Radius, 3);
        Assert.Equal(Math.PI / 2, arc.Sweep, 6);
        var origin = line.Start.X < line.End.X ? line.Start : line.End;
        Near(new Point2(origin.X + 2500, origin.Y + 1000), circle.Center, 1e-3);
        Near(new Point2(origin.X, origin.Y + 2000), arc.Center, 1e-3);
    }

    [Fact]
    public void Unreadable_or_empty_input_is_refused_with_a_reason()
    {
        Assert.Contains("not a PDF", Assert.Throws<PdfImportException>(() => Import("hello"u8.ToArray())).Message, StringComparison.Ordinal);
        var blank = Page((_, _) => { });
        Assert.Contains("no lines or text", Assert.Throws<PdfImportException>(() => Import(blank)).Message, StringComparison.Ordinal);
        Assert.Contains("does not exist", Assert.Throws<PdfImportException>(() => Import(blank, page: 2)).Message, StringComparison.Ordinal);
        Assert.Throws<PdfImportException>(() => Import(blank, scale: 0));
        Assert.Throws<PdfImportException>(() => PdfImporter.Import(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".pdf"), null, Ct));
    }

    [Fact]
    public void Cancellation_stops_the_import()
    {
        var pdf = Page((_, p) => p.DrawLine(new PdfPoint(0, 0), new PdfPoint(10, 10), 1));
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => PdfImporter.Import(pdf, "x.pdf", null, cancel.Token));
    }

    [Fact]
    public void The_report_states_page_and_scale_and_the_object_limit_holds()
    {
        var pdf = Page((_, p) =>
        {
            for (var i = 0; i < 10; i++)
            {
                p.DrawLine(new PdfPoint(10, 10 + (i * 10)), new PdfPoint(100, 10 + (i * 10)), 1);
            }
        });
        var r = PdfImporter.Import(pdf, "plan.pdf", new PdfImportOptions { Scale = 100, MaxEntities = 4 }, Ct);
        Assert.Equal(4, r.State.DrawOrder.Count);
        var text = r.Report.ToText("PDF import report");
        Assert.Contains("Page: 1 of 1", text, StringComparison.Ordinal);
        Assert.Contains("Scale: 1:100", text, StringComparison.Ordinal);
        Assert.Contains("Left out 6 × path", text, StringComparison.Ordinal);
        var path = Path.Combine(Path.GetTempPath(), $"axiscad-pdf-{Guid.NewGuid():N}.pdf");
        File.WriteAllBytes(path, pdf);
        try
        {
            Assert.Equal(1, PdfImporter.CountPages(path));
            Assert.Equal(4, PdfImporter.Import(path, new PdfImportOptions { MaxEntities = 4 }, Ct).State.DrawOrder.Count);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class BoundsComparer(double tolerance) : IEqualityComparer<Bounds2>
    {
        public bool Equals(Bounds2 a, Bounds2 b) =>
            Math.Abs(a.MinX - b.MinX) <= tolerance && Math.Abs(a.MinY - b.MinY) <= tolerance
            && Math.Abs(a.MaxX - b.MaxX) <= tolerance && Math.Abs(a.MaxY - b.MaxY) <= tolerance;

        public int GetHashCode(Bounds2 obj) => 0;
    }
}
