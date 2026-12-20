using AxisCAD.Rendering;
using SkiaSharp;

namespace AxisCAD.Rendering.Tests;

public class GridSpacingTests
{
    [Theory]
    [InlineData(1.0, 10.0, 10.0)]   // 1 DIP per unit, need 10 DIPs -> 10 units
    [InlineData(1.0, 11.0, 20.0)]
    [InlineData(1.0, 21.0, 50.0)]
    [InlineData(1.0, 51.0, 100.0)]
    [InlineData(100.0, 12.0, 0.2)]  // zoomed in: 0.12 units -> 0.2
    [InlineData(0.001, 10.0, 10000.0)]
    public void Chooses_one_two_five_series(double dipsPerUnit, double minDips, double expected) =>
        Assert.Equal(expected, GridSpacing.Choose(dipsPerUnit, minDips), expected * 1e-12);

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Rejects_invalid_scale(double scale) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => GridSpacing.Choose(scale, 10));

    [Fact]
    public void Native_skia_assets_load_and_render_offscreen()
    {
        // Validates that libSkiaSharp native assets resolve on this platform (Milestone 0 gate).
        var info = new SKImageInfo(8, 8, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        Assert.NotNull(surface);
        surface.Canvas.Clear(new SKColor(0x10, 0x16, 0x1D));
        using var image = surface.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        Assert.Equal(new SKColor(0x10, 0x16, 0x1D), bitmap.GetPixel(4, 4));
    }
}
