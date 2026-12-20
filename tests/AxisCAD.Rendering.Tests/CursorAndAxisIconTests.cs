using System.Collections.Immutable;
using AxisCAD.Model;
using AxisCAD.Rendering;
using SkiaSharp;

namespace AxisCAD.Rendering.Tests;

/// <summary>Crosshair size and colour, and the X/Y axis icon (D-060).</summary>
public sealed class CursorAndAxisIconTests
{
    private static readonly SKColor Amber = new(0xFF, 0xB0, 0x00);

    private static SKBitmap Render(ViewTransform view, ScreenPoint? cursor, int sizePercent = 100, RenderTheme? theme = null, bool axisIcon = false)
    {
        var info = new SKImageInfo((int)view.Width, (int)view.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        using var renderer = new SceneRenderer();
        renderer.Render(surface.Canvas, new RenderFrame
        {
            View = view,
            DpiScale = 1,
            State = DrawingState.CreateEmpty(LengthUnit.Millimeter),
            Theme = theme ?? RenderTheme.Dark with { Crosshair = Amber },
            ShowGrid = false,
            ShowAxes = false,
            Cursor = cursor,
            CrosshairSizePercent = sizePercent,
            ShowAxisIcon = axisIcon,
        });
        using var image = surface.Snapshot();
        return SKBitmap.FromImage(image);
    }

    private static bool IsAmber(SKColor c) => c.Red > 200 && c.Green is > 140 and < 210 && c.Blue < 60;

    [Fact]
    public void Arm_is_the_percentage_of_the_larger_side_and_full_size_has_no_arm()
    {
        var view = new ViewTransform(0, 0, 1, 1600, 1000);
        Assert.Equal(80, SceneRenderer.CrosshairArm(view, 5));
        Assert.Equal(1584, SceneRenderer.CrosshairArm(view, 99)!.Value, 9);
        Assert.Null(SceneRenderer.CrosshairArm(view, 100));
    }

    [Fact]
    public void Short_crosshair_stops_at_its_arm_length_in_the_chosen_colour()
    {
        var view = new ViewTransform(0, 0, 1, 400, 200);
        using var bmp = Render(view, new ScreenPoint(200, 100), sizePercent: 10); // arms of 40 DIPs
        Assert.True(IsAmber(bmp.GetPixel(230, 100)), "inside the arm");
        Assert.False(IsAmber(bmp.GetPixel(250, 100)), "beyond the arm");
        Assert.True(IsAmber(bmp.GetPixel(200, 70)));
        Assert.False(IsAmber(bmp.GetPixel(200, 10)));
    }

    [Fact]
    public void Full_crosshair_reaches_the_edges()
    {
        var view = new ViewTransform(0, 0, 1, 400, 200);
        using var bmp = Render(view, new ScreenPoint(200, 100));
        Assert.True(IsAmber(bmp.GetPixel(2, 100)));
        Assert.True(IsAmber(bmp.GetPixel(397, 100)));
        Assert.True(IsAmber(bmp.GetPixel(200, 2)));
    }

    [Fact]
    public void Axis_icon_sits_on_the_origin_when_it_fits_and_in_the_corner_otherwise()
    {
        var centred = new ViewTransform(0, 0, 1, 400, 300);
        var (corner, atOrigin) = SceneRenderer.AxisIconPlacement(centred);
        Assert.True(atOrigin);
        Assert.Equal(new ScreenPoint(200, 150), corner);

        var away = new ViewTransform(1000, 1000, 1, 400, 300); // origin far off the lower left
        (corner, atOrigin) = SceneRenderer.AxisIconPlacement(away);
        Assert.False(atOrigin);
        Assert.Equal(new ScreenPoint(16, 284), corner);

        var nearEdge = new ViewTransform(195, 0, 1, 400, 300); // origin 5 DIPs from the left edge
        Assert.False(SceneRenderer.AxisIconPlacement(nearEdge).AtOrigin);
    }

    [Fact]
    public void Axis_icon_draws_x_to_the_right_and_y_upwards_over_the_axis_lines()
    {
        var view = new ViewTransform(0, 0, 1, 400, 300);
        var theme = RenderTheme.Dark;
        using var bmp = Render(view, null, theme: theme, axisIcon: true);
        static bool Near(SKColor a, SKColor b) => Math.Abs(a.Red - b.Red) < 40 && Math.Abs(a.Green - b.Green) < 40 && Math.Abs(a.Blue - b.Blue) < 40;
        Assert.True(Near(bmp.GetPixel(225, 150), theme.Foreground), "X arm right of the origin");
        Assert.True(Near(bmp.GetPixel(200, 125), theme.Foreground), "Y arm above the origin");
        Assert.False(Near(bmp.GetPixel(175, 150), theme.Foreground), "nothing left of the origin");
        Assert.False(Near(bmp.GetPixel(200, 175), theme.Foreground), "nothing below the origin");

        using var off = Render(view, null, theme: theme, axisIcon: false);
        Assert.Equal(theme.Background, off.GetPixel(225, 150));
    }
}
