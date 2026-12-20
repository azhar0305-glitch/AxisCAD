using System.Collections.Immutable;
using AxisCAD.Geometry;
using AxisCAD.Model;
using AxisCAD.Rendering;
using SkiaSharp;

namespace AxisCAD.Rendering.Tests;

/// <summary>Paper space on screen: white sheet, model shown only inside viewport frames, at the viewport scale.</summary>
public class LayoutRenderingTests
{
    [Fact]
    public void Layout_shows_the_sheet_and_clips_model_to_the_viewport()
    {
        // Model: a horizontal line from x −10000 to 10000 at y 0 (mm). Viewport: 100 × 50 mm at (100, 100), 1:100, view centre origin.
        var model = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(-10000, 0), new Point2(10000, 0));
        var vp = new ViewportEntity(EntityId.New(), LayerId.Zero, new Point2(100, 100), 100, 50, Point2.Origin, 0.01);
        var page = new PageSetup(PaperSize.A4, PaperOrientation.Landscape, PaperMargins.Uniform(10), "Color");
        var layout = new Layout(LayoutId.New(), "Sheet", page, [vp.Id]);
        var state = DrawingState.CreateEmpty(LengthUnit.Millimeter) with
        {
            Entities = ImmutableDictionary<EntityId, Entity>.Empty.Add(model.Id, model).Add(vp.Id, vp),
            DrawOrder = [model.Id],
            Layouts = [layout],
            ActiveLayoutId = layout.Id,
        };
        Assert.Null(state.Validate(Tolerance.Default));

        // 1 DIP per paper mm, view centred on the sheet, 320 × 240 DIPs.
        var info = new SKImageInfo(320, 240, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        using var renderer = new SceneRenderer();
        renderer.Render(surface.Canvas, new RenderFrame
        {
            View = new ViewTransform(148.5, 105, 1, 320, 240),
            DpiScale = 1,
            State = state,
            Theme = RenderTheme.Dark,
        });
        using var image = surface.Snapshot();
        using var bmp = SKBitmap.FromImage(image);

        // Paper y = 100 (the model line through the viewport) is screen row 120 − (100 − 105) = 125.
        // Screen x = 160 + (paper x − 148.5); viewport spans paper x 50..150 → screen 61.5..161.5.
        // A hairline exactly on a pixel boundary covers rows 124 and 125 partly, so look at both.
        bool Ink(int x) => bmp.GetPixel(x, 124).Red < 220 || bmp.GetPixel(x, 125).Red < 220;
        Assert.True(Ink(100));                                  // inside the viewport: model line drawn
        Assert.False(Ink(200));                                 // on the sheet, outside the viewport: clipped
        Assert.Equal(SKColors.White, bmp.GetPixel(200, 125));   // white paper
        Assert.Equal(RenderTheme.Dark.Background, bmp.GetPixel(2, 2)); // outside the sheet
        Assert.Equal(2, renderer.LastDrawnEntityCount); // model line + viewport frame
    }
}
