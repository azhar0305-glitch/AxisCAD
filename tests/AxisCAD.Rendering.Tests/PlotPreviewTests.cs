using AxisCAD.Geometry;
using AxisCAD.Model;
using AxisCAD.Plotting;
using SkiaSharp;

namespace AxisCAD.Rendering.Tests;

/// <summary>The plot dialog's preview draws the plan: page, printable area and plotted ink at paper positions.</summary>
public sealed class PlotPreviewTests
{
    [Fact]
    public void Preview_shows_the_page_and_the_plotted_line_at_its_paper_position()
    {
        var layer = new LayerId(Guid.NewGuid());
        var line = new LineEntity(EntityId.New(), layer, new Point2(0, 0), new Point2(5000, 0));
        var s = DrawingState.CreateEmpty(LengthUnit.Millimeter);
        s = s with
        {
            Layers = [.. s.Layers, new Layer(layer, "Red") { Color = CadColor.FromRgb(220, 0, 0), LineWeightMm = 2 }],
            Entities = s.Entities.Add(line.Id, line),
            DrawOrder = s.DrawOrder.Add(line.Id),
        };
        var page = new PageSetup(PaperSize.A4, PaperOrientation.Landscape, PaperMargins.Uniform(10), "Color");
        var plan = PlotPlanner.Create(s, new PlotSettings { Page = page, PaperPerUnit = 1.0 / 50 }, PlotProfile.ColorProfile);

        using var bitmap = new SKBitmap(632, 452);
        using var canvas = new SKCanvas(bitmap);
        var scale = PlotPreview.Render(canvas, bitmap.Width, bitmap.Height, plan, TestContext.Current.CancellationToken);
        canvas.Flush();

        Assert.Equal(2, scale, 9); // (632 - 32) / 297 and (452 - 32) / 210 → 2 px/mm
        var left = (632 - (297 * 2)) / 2.0;
        var top = (452 - (210 * 2)) / 2.0;

        // Background outside the page, white page inside the margin.
        Assert.Equal(new SKColor(0x6B, 0x6F, 0x76), bitmap.GetPixel(2, 2));
        Assert.Equal(SKColors.White, bitmap.GetPixel((int)(left + 10), (int)(top + 10)));

        // The 100 mm line runs from x = 98.5 to 198.5 mm at y = 105 mm (2 mm wide → 4 px).
        var y = (int)(top + (105 * 2));
        var red = bitmap.GetPixel((int)(left + (148.5 * 2)), y);
        Assert.True(red.Red > 200 && red.Green < 40, $"Expected red ink, got {red}.");
        Assert.True(bitmap.GetPixel((int)(left + (100 * 2)), y).Green < 40);
        Assert.Equal(SKColors.White, bitmap.GetPixel((int)(left + (96 * 2)), y)); // round cap ends 1 mm past the end
        Assert.Equal(SKColors.White, bitmap.GetPixel((int)(left + (201 * 2)), y));
    }
}
