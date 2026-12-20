using System.Collections.Immutable;
using AxisCAD.Geometry;
using AxisCAD.Model;
using AxisCAD.Rendering;
using SkiaSharp;

namespace AxisCAD.Rendering.Tests;

/// <summary>D-048: transparency (the object's own, else its layer's) lowers the drawn opacity; locked layers fade further.</summary>
public class TransparencyRenderingTests
{
    [Fact]
    public void Opacity_comes_from_the_object_then_its_layer_and_combines_with_the_locked_fade()
    {
        var plain = Layer.CreateZero();
        Assert.Equal(255, SceneRenderer.Faded(SKColors.Red, plain, null).Alpha);
        Assert.Equal(128, SceneRenderer.Faded(SKColors.Red, plain, 50).Alpha);
        Assert.Equal(26, SceneRenderer.Faded(SKColors.Red, plain, 90).Alpha);

        var glass = plain with { Transparency = 60 };
        Assert.Equal(102, SceneRenderer.Faded(SKColors.Red, glass, null).Alpha);
        Assert.Equal(255, SceneRenderer.Faded(SKColors.Red, glass, 0).Alpha); // an explicit 0 is opaque on any layer

        var locked = plain with { IsLocked = true };
        Assert.Equal(SceneRenderer.LockedLayerAlpha, SceneRenderer.Faded(SKColors.Red, locked, null).Alpha);
        Assert.Equal(64, SceneRenderer.Faded(SKColors.Red, locked, 50).Alpha);
    }

    [Fact]
    public void A_transparent_line_is_drawn_fainter_than_an_opaque_one()
    {
        var opaque = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(-40, 0), new Point2(40, 0));
        var faint = opaque with { Id = EntityId.New(), Transparency = 80 };
        Assert.True(Brightest(faint) < Brightest(opaque) - 60);
    }

    private static int Brightest(Entity entity)
    {
        var state = DrawingState.CreateEmpty(LengthUnit.Millimeter) with
        {
            Entities = ImmutableDictionary<EntityId, Entity>.Empty.Add(entity.Id, entity),
            DrawOrder = [entity.Id],
        };
        var info = new SKImageInfo(100, 100, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        using var renderer = new SceneRenderer();
        renderer.Render(surface.Canvas, new RenderFrame
        {
            View = new ViewTransform(0, 0, 1, 100, 100),
            DpiScale = 1,
            State = state,
            Theme = RenderTheme.Dark,
            ShowGrid = false,
            ShowAxes = false,
        });
        using var image = surface.Snapshot();
        using var bmp = SKBitmap.FromImage(image);
        var max = 0;
        for (var y = 48; y <= 52; y++)
        {
            for (var x = 20; x < 80; x++)
            {
                max = Math.Max(max, bmp.GetPixel(x, y).Red);
            }
        }

        return max;
    }
}
