using System.Collections.Immutable;
using AxisCAD.Geometry;
using AxisCAD.Model;
using AxisCAD.Rendering;
using SkiaSharp;

namespace AxisCAD.Rendering.Tests;

/// <summary>D-050/D-051 on screen: gradient fills blend between their colours; attached pictures are drawn from their files, or as a crossed box when missing.</summary>
public sealed class AttachRenderingTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "axiscad-image-tests-" + Guid.NewGuid().ToString("N"));

    public AttachRenderingTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static SKBitmap Render(ImageCache? images, params Entity[] entities)
    {
        var state = DrawingState.CreateEmpty(LengthUnit.Millimeter) with
        {
            Entities = entities.ToImmutableDictionary(e => e.Id),
            DrawOrder = entities.Select(e => e.Id).ToImmutableList(),
        };
        var info = new SKImageInfo(100, 100, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        using var renderer = new SceneRenderer { Images = images };
        renderer.Render(surface.Canvas, new RenderFrame
        {
            View = new ViewTransform(0, 0, 1, 100, 100),
            DpiScale = 1,
            State = state,
            Theme = RenderTheme.Dark,
            ShowGrid = false,
            ShowAxes = false,
            Selected = ImmutableHashSet<EntityId>.Empty,
        });
        using var image = surface.Snapshot();
        return SKBitmap.FromImage(image);
    }

    /// <summary>A 2 × 2 PNG: red, green on top; blue, white below.</summary>
    private string WritePng(string name)
    {
        using var bitmap = new SKBitmap(2, 2, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        bitmap.SetPixel(0, 0, SKColors.Red);
        bitmap.SetPixel(1, 0, SKColors.Lime);
        bitmap.SetPixel(0, 1, SKColors.Blue);
        bitmap.SetPixel(1, 1, SKColors.White);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    [Fact]
    public void A_linear_gradient_blends_from_the_object_colour_to_the_second_colour()
    {
        var square = new PolylineEntity(EntityId.New(), LayerId.Zero, [new(new Point2(-40, -40)), new(new Point2(40, -40)), new(new Point2(40, 40)), new(new Point2(-40, 40))], true);
        var hatch = new HatchEntity(EntityId.New(), LayerId.Zero, [HatchGeometry.LoopFrom(square, out _)!],
            new HatchPattern(HatchPatternKind.Gradient, 0, 1, 1, Point2.Origin) { GradientColor = CadColor.FromRgb(0, 0, 255) })
        {
            IsDetached = true,
            Color = CadColor.FromRgb(255, 0, 0),
        };
        using var bmp = Render(null, hatch);
        var left = bmp.GetPixel(12, 50);
        var middle = bmp.GetPixel(50, 50);
        var right = bmp.GetPixel(88, 50);
        Assert.True(left.Red > 200 && left.Blue < 60, left.ToString());
        Assert.True(right.Blue > 200 && right.Red < 60, right.ToString());
        Assert.InRange(middle.Red, 90, 165);
        Assert.InRange(middle.Blue, 90, 165);
    }

    [Fact]
    public void A_picture_is_drawn_from_its_file_relative_to_the_drawing_folder()
    {
        WritePng("plan.png");
        using var cache = new ImageCache { BaseDirectory = _folder };
        var image = ImageEntity.Place(EntityId.New(), LayerId.Zero, "plan.png", new Point2(-40, -40), 80, 0, 2, 2) with { ShowFrame = false };
        using var bmp = Render(cache, image);
        Assert.Equal(ImageStatus.Loaded, cache.StatusOf("plan.png"));

        // Screen y runs down: the picture's top row is at the top.
        AssertNear(SKColors.Red, bmp.GetPixel(30, 30));
        AssertNear(SKColors.Lime, bmp.GetPixel(70, 30));
        AssertNear(SKColors.Blue, bmp.GetPixel(30, 70));
        AssertNear(SKColors.White, bmp.GetPixel(70, 70));
    }

    [Fact]
    public void A_missing_picture_shows_a_crossed_box()
    {
        using var cache = new ImageCache { BaseDirectory = _folder };
        var image = ImageEntity.Place(EntityId.New(), LayerId.Zero, "gone.png", new Point2(-40, -40), 80, 0, 2, 2) with { ShowFrame = false };
        using var bmp = Render(cache, image);
        Assert.Equal(ImageStatus.NotFound, cache.StatusOf("gone.png"));
        var background = RenderTheme.Dark.Background;
        Assert.NotEqual(background, bmp.GetPixel(50, 50)); // the diagonals cross at the centre
        Assert.NotEqual(background, bmp.GetPixel(10, 50)); // the left edge
        Assert.Equal(background, bmp.GetPixel(30, 50));    // inside, away from the lines
    }

    [Fact]
    public void Lookup_falls_back_to_the_file_name_in_the_drawing_folder_and_reload_forgets()
    {
        using var cache = new ImageCache { BaseDirectory = _folder };
        Assert.Equal(ImageStatus.NotFound, cache.StatusOf(@"C:\somewhere\else\moved.png"));
        WritePng("moved.png");
        Assert.Equal(ImageStatus.NotFound, cache.StatusOf(@"C:\somewhere\else\moved.png")); // remembered until reloaded
        cache.Invalidate();
        Assert.Equal(ImageStatus.Loaded, cache.StatusOf(@"C:\somewhere\else\moved.png"));

        File.WriteAllText(Path.Combine(_folder, "broken.png"), "not a picture");
        Assert.Equal(ImageStatus.Unreadable, cache.StatusOf("broken.png"));
    }

    [Fact]
    public void The_plot_copy_holds_unpremultiplied_rgba_pixels()
    {
        WritePng("plan.png");
        using var cache = new ImageCache { BaseDirectory = _folder };
        var raster = cache.Raster("plan.png");
        Assert.NotNull(raster);
        Assert.Equal(2, raster.Width);
        Assert.Equal(2, raster.Height);
        Assert.Equal(new byte[] { 255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255 }, raster.Rgba.ToArray());
        Assert.False(raster.HasAlpha);
        Assert.Null(cache.Raster("missing.png"));
    }

    private static void AssertNear(SKColor expected, SKColor actual)
    {
        Assert.True(Math.Abs(expected.Red - actual.Red) < 30 && Math.Abs(expected.Green - actual.Green) < 30 && Math.Abs(expected.Blue - actual.Blue) < 30,
            $"expected {expected}, got {actual}");
    }
}
