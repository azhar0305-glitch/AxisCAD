using System.Collections.Immutable;
using AxisCAD.Geometry;
using AxisCAD.Model;
using AxisCAD.Rendering;
using SkiaSharp;

namespace AxisCAD.Rendering.Tests;

/// <summary>D-046: a wipeout hides what is drawn before it, and draw order decides.</summary>
public class WipeoutRenderingTests
{
    private static int LitPixels(params Entity[] entities)
    {
        var state = DrawingState.CreateEmpty(LengthUnit.Millimeter) with
        {
            Entities = entities.ToImmutableDictionary(e => e.Id),
            DrawOrder = entities.Select(e => e.Id).ToImmutableList(),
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
            Selected = ImmutableHashSet<EntityId>.Empty,
        });
        using var image = surface.Snapshot();
        using var bmp = SKBitmap.FromImage(image);
        var background = RenderTheme.Dark.Background;
        var lit = 0;
        for (var x = 0; x < 100; x++)
        {
            if (bmp.GetPixel(x, 50).Red - background.Red > 40)
            {
                lit++;
            }
        }

        return lit;
    }

    [Fact]
    public void A_wipeout_hides_a_line_drawn_before_it_but_not_one_drawn_after()
    {
        var line = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(-40, 0), new Point2(40, 0));
        var wipe = new WipeoutEntity(EntityId.New(), LayerId.Zero, [new(-10, -10), new(10, -10), new(10, 10), new(-10, 10)]) { ShowFrame = false };
        var full = LitPixels(line);
        var hidden = LitPixels(line, wipe);
        var onTop = LitPixels(wipe, line);
        Assert.InRange(full, 75, 85);
        Assert.InRange(full - hidden, 18, 22); // 20 units of the line are covered
        Assert.Equal(full, onTop);
    }
}
