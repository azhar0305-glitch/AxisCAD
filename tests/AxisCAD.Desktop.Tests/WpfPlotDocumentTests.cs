using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using System.Windows.Documents;
using System.Windows.Xps.Packaging;
using System.Xml.Linq;
using AxisCAD.Desktop.Plotting;
using AxisCAD.Geometry;
using AxisCAD.Model;
using AxisCAD.Plotting;

namespace AxisCAD.Desktop.Tests;

/// <summary>
/// P-01/P-03 for the printer path: the WPF document sent to a print queue is written here to an XPS file instead,
/// and its page size, path coordinates and stroke widths are read back from the XPS markup (no printer needed).
/// </summary>
public sealed partial class WpfPlotDocumentTests
{
    private const double Dip = 96 / 25.4;

    [GeneratedRegex(@"-?\d+(?:\.\d+)?(?:E[-+]?\d+)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Number();

    private static readonly LayerId Walls = new(new Guid("22222222-0000-0000-0000-000000000001"));

    private static DrawingState State(LengthUnit units, params Entity[] entities)
    {
        var s = DrawingState.CreateEmpty(units) with
        {
            Layers = [Layer.CreateZero(), new Layer(Walls, "Walls") { Color = CadColor.FromRgb(200, 30, 30), LineWeightMm = 0.5 }],
        };
        return s with
        {
            Entities = s.Entities.AddRange(entities.Select(e => new KeyValuePair<EntityId, Entity>(e.Id, e))),
            DrawOrder = s.DrawOrder.AddRange(entities.Select(e => e.Id)),
        };
    }

    private static LineEntity Line(double x1, double y1, double x2, double y2, LayerId? layer = null) =>
        new(EntityId.New(), layer ?? LayerId.Zero, new Point2(x1, y1), new Point2(x2, y2));

    private static PageSetup A4Landscape => new(PaperSize.A4, PaperOrientation.Landscape, PaperMargins.Uniform(10), "Color");

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            ExceptionDispatchInfo.Throw(error);
        }
    }

    /// <summary>Writes the document as XPS and returns the first fixed page's markup.</summary>
    private static XElement WriteXps(FixedDocument document)
    {
        var path = Path.Combine(Path.GetTempPath(), $"axiscad-test-{Guid.NewGuid():N}.xps");
        try
        {
            using (var xps = new XpsDocument(path, FileAccess.ReadWrite))
            {
                XpsDocument.CreateXpsDocumentWriter(xps).Write(document);
            }

            using var zip = ZipFile.OpenRead(path);
            var entry = zip.Entries.First(e => e.FullName.EndsWith(".fpage", StringComparison.OrdinalIgnoreCase));
            using var stream = entry.Open();
            var x = XElement.Load(stream);
            if (Environment.GetEnvironmentVariable("AXISCAD_DUMP_XPS") is { Length: > 0 } dump)
            {
                File.WriteAllText(dump, x.ToString());
            }

            return x;
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static IEnumerable<XElement> Paths(XElement page) => page.Descendants().Where(e => e.Name.LocalName == "Path");

    /// <summary>Every coordinate of a path: its abbreviated Data, or its PathGeometry figures and segments.</summary>
    private static double[] Geometry(XElement path)
    {
        if (path.Attribute("Data")?.Value is { } data)
        {
            return Numbers(data);
        }

        return [.. path.Descendants()
            .SelectMany(e => e.Attributes().Where(a => a.Name.LocalName is "StartPoint" or "Points" or "Point" or "Point1" or "Point2" or "Point3"))
            .SelectMany(a => Numbers(a.Value))];
    }

    private static double[] Numbers(string data) =>
        [.. Number().Matches(data).Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture))];

    [Fact]
    public void Five_metres_at_1_to_50_is_100_mm_on_the_printed_page()
    {
        RunSta(() =>
        {
            var state = State(LengthUnit.Millimeter, Line(0, 0, 5000, 0));
            var plan = PlotPlanner.Create(state, new PlotSettings { Page = A4Landscape, PaperPerUnit = DrawingScale.FromRatio(50, LengthUnit.Millimeter) }, PlotProfile.ColorProfile);
            var document = WpfPlotTarget.CreateDocument([plan]);
            var page = (FixedPage)document.Pages[0].Child;
            Assert.Equal(297 * Dip, page.Width, 9);
            Assert.Equal(210 * Dip, page.Height, 9);

            var markup = WriteXps(document);
            Assert.Equal(297 * Dip, double.Parse(markup.Attribute("Width")!.Value, CultureInfo.InvariantCulture), 2);
            Assert.Equal(210 * Dip, double.Parse(markup.Attribute("Height")!.Value, CultureInfo.InvariantCulture), 2);

            // The line is a vector path from (98.5, 105) mm to (198.5, 105) mm, measured from the top-left corner.
            var stroked = Paths(markup).Where(p => p.Attribute("Stroke") is not null).ToList();
            var line = Assert.Single(stroked);
            var n = Geometry(line);
            var points = n.Chunk(2).Select(c => (X: c[0] / Dip, Y: c[1] / Dip)).ToList();
            var minX = points.Min(p => p.X);
            var maxX = points.Max(p => p.X);
            Assert.Equal(100, maxX - minX, 2); // 0.01 mm
            Assert.Equal(148.5 - 50, minX, 2);
            Assert.All(points, p => Assert.Equal(105, p.Y, 2));
            Assert.Equal(PlotProfile.StandardLineweightMm * Dip, double.Parse(line.Attribute("StrokeThickness")!.Value, CultureInfo.InvariantCulture), 2);
            Assert.DoesNotContain(markup.Descendants(), e => e.Name.LocalName is "ImageBrush" or "Glyphs"); // vectors only, no raster
        });
    }

    [Fact]
    public void Imperial_12_feet_at_1_to_48_is_76_2_mm()
    {
        RunSta(() =>
        {
            var state = State(LengthUnit.Foot, Line(0, 0, 12, 0));
            var plan = PlotPlanner.Create(state, new PlotSettings { Page = A4Landscape, PaperPerUnit = DrawingScale.FromRatio(48, LengthUnit.Foot) }, PlotProfile.ColorProfile);
            var markup = WriteXps(WpfPlotTarget.CreateDocument([plan]));
            var line = Assert.Single(Paths(markup), p => p.Attribute("Stroke") is not null);
            var xs = Geometry(line).Where((_, i) => i % 2 == 0).Select(x => x / Dip).ToList();
            Assert.Equal(76.2, xs.Max() - xs.Min(), 2);
        });
    }

    [Fact]
    public void Pen_weights_colours_and_grayscale_reach_the_print_job()
    {
        RunSta(() =>
        {
            var state = State(LengthUnit.Millimeter, Line(0, 0, 100, 0, Walls), Line(0, 50, 100, 50));
            var settings = new PlotSettings { Page = A4Landscape, PaperPerUnit = 1 };
            var color = WriteXps(WpfPlotTarget.CreateDocument([PlotPlanner.Create(state, settings, PlotProfile.ColorProfile)]));
            var strokes = Paths(color).Where(p => p.Attribute("Stroke") is not null).ToList();
            Assert.Contains(strokes, p => p.Attribute("Stroke")!.Value.EndsWith("C81E1E", StringComparison.OrdinalIgnoreCase)
                && Math.Abs(double.Parse(p.Attribute("StrokeThickness")!.Value, CultureInfo.InvariantCulture) - (0.5 * Dip)) < 0.01);

            var hairline = PlotProfile.ColorProfile with { Name = "Hair", IsBuiltIn = false, PrintLineweights = false, DefaultLineweightMm = 0 };
            var gray = WriteXps(WpfPlotTarget.CreateDocument([PlotPlanner.Create(state, settings, PlotProfile.GrayscaleProfile)]));
            var red = new PlotColor(200, 30, 30).Luminance;
            Assert.Contains(Paths(gray), p => p.Attribute("Stroke")?.Value.EndsWith(red.ToString("X2", CultureInfo.InvariantCulture) + red.ToString("X2", CultureInfo.InvariantCulture) + red.ToString("X2", CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase) == true);

            var thin = WriteXps(WpfPlotTarget.CreateDocument([PlotPlanner.Create(state, settings, hairline)]));
            Assert.All(Paths(thin).Where(p => p.Attribute("Stroke") is not null),
                p => Assert.Equal(WpfPlotTarget.HairlineMm * Dip, double.Parse(p.Attribute("StrokeThickness")!.Value, CultureInfo.InvariantCulture), 2));
        });
    }

    [Fact]
    public void Layout_viewport_is_clipped_and_every_plan_is_one_page()
    {
        RunSta(() =>
        {
            var state = State(LengthUnit.Millimeter, Line(-10000, 0, 10000, 0));
            var vp = new ViewportEntity(EntityId.New(), LayerId.Zero, new Point2(148.5, 105), 100, 60, new Point2(0, 0), 1.0 / 50);
            var layout = new Layout(LayoutId.New(), "Sheet", A4Landscape, [vp.Id]);
            state = state with { Layouts = state.Layouts.Add(layout), Entities = state.Entities.Add(vp.Id, vp) };
            var layoutPlan = PlotPlanner.Create(state, new PlotSettings { Page = A4Landscape, Area = PlotArea.Layout, Layout = layout.Id }, PlotProfile.ColorProfile);
            var portrait = PlotPlanner.Create(state, new PlotSettings { Page = A4Landscape with { Orientation = PaperOrientation.Portrait } }, PlotProfile.ColorProfile);
            var document = WpfPlotTarget.CreateDocument([layoutPlan, portrait]);
            Assert.Equal(2, document.Pages.Count);
            Assert.Equal(210 * Dip, ((FixedPage)document.Pages[1].Child).Width, 9);

            var markup = WriteXps(WpfPlotTarget.CreateDocument([layoutPlan]));
            // The viewport's frame (100 × 60 mm around the page centre) clips the model line; the printable area does not.
            var clips = markup.Descendants().Select(e => e.Attribute("Clip")?.Value).OfType<string>()
                .Select(v => Numbers(v).Chunk(2).Select(p => (X: p[0] / Dip, Y: p[1] / Dip)).ToList()).ToList();
            var c = Assert.Single(clips.Where(c => Math.Abs(c.Min(p => p.X) - 98.5) < 0.01).Select(c => (IEnumerable<(double X, double Y)>)c).Distinct(new ClipComparer())).ToList();
            Assert.Equal(98.5, c.Min(p => p.X), 2);
            Assert.Equal(198.5, c.Max(p => p.X), 2);
            Assert.Equal(75, c.Min(p => p.Y), 2);
            Assert.Equal(135, c.Max(p => p.Y), 2);
        });
    }

    private sealed class ClipComparer : IEqualityComparer<IEnumerable<(double X, double Y)>>
    {
        public bool Equals(IEnumerable<(double X, double Y)>? a, IEnumerable<(double X, double Y)>? b) => a!.SequenceEqual(b!);

        public int GetHashCode(IEnumerable<(double X, double Y)> obj) => obj.Count();
    }

    [Fact]
    public void Cancellation_stops_building_the_document()
    {
        RunSta(() =>
        {
            var lines = Enumerable.Range(0, 2000).Select(i => (Entity)Line(0, i, 100, i)).ToArray();
            var plan = PlotPlanner.Create(State(LengthUnit.Millimeter, lines), new PlotSettings { Page = A4Landscape }, PlotProfile.ColorProfile);
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => WpfPlotTarget.CreateDocument([plan], cancel.Token));
        });
    }
}
