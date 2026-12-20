using System.Collections.Immutable;
using AxisCAD.Geometry;
using AxisCAD.Model;
using AxisCAD.Rendering;
using SkiaSharp;

namespace AxisCAD.Rendering.Tests;

/// <summary>C-05/V-01 at the pixel level: the same world geometry lands on the same DIP position at any DPI.</summary>
public class SceneRendererTests
{
    private static DrawingState StateWith(params Entity[] entities) => DrawingState.CreateEmpty(LengthUnit.Millimeter) with
    {
        Entities = entities.ToImmutableDictionary(e => e.Id),
        DrawOrder = entities.Select(e => e.Id).ToImmutableList(),
    };

    private static SKBitmap Render(DrawingState state, float dpi, int dips, ImmutableHashSet<EntityId>? selected = null, bool lineweights = false)
    {
        var px = (int)Math.Round(dips * dpi);
        var info = new SKImageInfo(px, px, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        using var renderer = new SceneRenderer();
        renderer.Render(surface.Canvas, new RenderFrame
        {
            View = new ViewTransform(0, 0, 1, dips, dips), // 1 DIP per unit, origin at centre
            DpiScale = dpi,
            State = state,
            Theme = RenderTheme.Dark,
            ShowGrid = false,
            ShowAxes = false,
            Selected = selected ?? [],
            ShowLineweights = lineweights,
        });
        using var image = surface.Snapshot();
        return SKBitmap.FromImage(image);
    }

    [Theory]
    [InlineData(1.0f)]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    [InlineData(2.0f)]
    public void Vertical_line_lands_on_same_dip_column_at_every_dpi(float dpi)
    {
        // Line at world x = 20 → DIP x = 50 + 20 = 70 on a 100-DIP canvas.
        var line = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(20, -30), new Point2(20, 30));
        using var bmp = Render(StateWith(line), dpi, 100);
        var row = (int)(30 * dpi); // world y = 20, inside the line's extent
        var expectedColumn = (int)Math.Floor(70 * dpi);
        // Antialiasing may split a 1-DIP stroke over two pixels, so detect coverage rather than full colour.
        var background = RenderTheme.Dark.Background;
        var hits = Enumerable.Range(0, bmp.Width).Where(x => bmp.GetPixel(x, row).Red - background.Red > 40).ToList();
        Assert.NotEmpty(hits);
        Assert.All(hits, x => Assert.InRange(x, expectedColumn - 2, expectedColumn + 2));
    }

    [Fact]
    public void Construction_line_with_a_far_base_point_is_drawn_exactly_across_the_view()
    {
        // Through (1e7, 1e7 + 20) at 45°: passes through world (0, 20), i.e. DIP (50, 30) on a 100-DIP canvas.
        var x = new ConstructionLineEntity(EntityId.New(), LayerId.Zero, new Point2(1e7, 1e7 + 20), Vector2.FromPolar(1, Math.PI / 4), IsRay: false);
        using var bmp = Render(StateWith(x), 1, 100);
        var background = RenderTheme.Dark.Background;
        bool Inked(int px, int py) => Enumerable.Range(-1, 3).Any(d => bmp.GetPixel(px + d, py).Red - background.Red > 40);
        Assert.True(Inked(50, 30));
        Assert.True(Inked(10, 70)); // world (-40, -20)
        Assert.True(Inked(78, 2)); // world (28, 48), near the top edge
        Assert.False(Inked(50, 60));
    }

    [Theory]
    [InlineData(1.0, true)]   // 1 DIP per mm: 18-DIP pattern, dashes visible
    [InlineData(0.1, false)]  // 1.8-DIP pattern: too small to read, drawn solid
    public void Dashed_layer_shows_gaps_only_when_the_pattern_is_large_enough(double scale, bool expectGaps)
    {
        var dashed = new Layer(LayerId.New(), "Hidden lines") { Linetype = "Dashed" };
        var line = new LineEntity(EntityId.New(), dashed.Id, new Point2(-45 / scale, 0), new Point2(45 / scale, 0));
        var state = StateWith(line) with { Layers = [Layer.CreateZero(), dashed] };
        Assert.Null(state.Validate(Tolerance.Default));

        var info = new SKImageInfo(100, 100, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        using var renderer = new SceneRenderer();
        renderer.Render(surface.Canvas, new RenderFrame
        {
            View = new ViewTransform(0, 0, scale, 100, 100),
            DpiScale = 1,
            State = state,
            Theme = RenderTheme.Dark,
            ShowGrid = false,
            ShowAxes = false,
        });
        using var image = surface.Snapshot();
        using var bmp = SKBitmap.FromImage(image);
        var background = RenderTheme.Dark.Background;
        bool Inked(int x) => Enumerable.Range(49, 3).Any(y => bmp.GetPixel(x, y).Red - background.Red > 40);

        // Line from DIP x 5 to 95. With the pattern: ink 5–17, gap 17–23, ink 23–35 …
        var gaps = Enumerable.Range(8, 84).Count(x => !Inked(x));
        if (expectGaps)
        {
            Assert.True(Inked(10));
            Assert.False(Inked(20)); // inside the first gap
            Assert.True(Inked(28));
            Assert.InRange(gaps, 20, 35);
        }
        else
        {
            Assert.Equal(0, gaps);
        }
    }

    [Theory]
    [InlineData(1.0f)]
    [InlineData(1.25f)]
    [InlineData(2.0f)]
    public void Rotated_ellipse_is_drawn_on_its_curve_and_nowhere_near_its_centre(float dpi)
    {
        var e = Ellipse2.Full(Point2.Origin, Vector2.FromPolar(40, 0.5), 0.5);
        var entity = EllipseEntity.Create(EntityId.New(), LayerId.Zero, e);
        using var bmp = Render(StateWith(entity), dpi, 100);
        var background = RenderTheme.Dark.Background;
        bool Inked(double xDip, double yDip)
        {
            var cx = (int)Math.Round(xDip * dpi);
            var cy = (int)Math.Round(yDip * dpi);
            for (var dx = -1; dx <= 1; dx++)
            {
                for (var dy = -1; dy <= 1; dy++)
                {
                    var c = bmp.GetPixel(Math.Clamp(cx + dx, 0, bmp.Width - 1), Math.Clamp(cy + dy, 0, bmp.Height - 1));
                    if (c.Red - background.Red > 40)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        for (var k = 0; k < 24; k++)
        {
            var p = e.PointAtParam(k * Angles.TwoPi / 24);
            Assert.True(Inked(50 + p.X, 50 - p.Y), $"no ink at parameter step {k}");
        }

        Assert.False(Inked(50, 50));
        Assert.False(Inked(50 + (e.MajorAxis.X / 2), 50 - (e.MajorAxis.Y / 2)));
        Assert.False(Inked(50 - (e.MajorAxis.X / 2), 50 + (e.MajorAxis.Y / 2)));
    }

    [Theory]
    [InlineData(1.0f)]
    [InlineData(1.5f)]
    public void Text_strokes_are_drawn_inside_their_frame_only(float dpi)
    {
        // "HI" at height 30 from (-30,-10): ink inside the frame, none outside it.
        var text = new TextEntity(EntityId.New(), LayerId.Zero, new Point2(-30, -10), "HI", 30, 0, TextStyle.CreateStandard());
        using var bmp = Render(StateWith(text), dpi, 100);
        var background = RenderTheme.Dark.Background;
        var frame = text.Layout.Box;
        var inked = 0;
        for (var y = 0; y < bmp.Height; y++)
        {
            for (var x = 0; x < bmp.Width; x++)
            {
                if (bmp.GetPixel(x, y).Red - background.Red <= 40)
                {
                    continue;
                }

                inked++;
                var world = new Point2((x / dpi) - 50, 50 - (y / dpi));
                var local = text.ToLocal(world);
                Assert.True(frame.Inflate(1.5).Contains(local), $"ink outside the text frame at {world}");
            }
        }

        // The H crossbar (world y = -10 + 15) and the I stem (local x ≈ 4·5+1.4·5+0.5·5) are inked.
        Assert.True(inked > 100);
        var cx = (int)((50 - 30 + 10) * dpi);
        var cy = (int)((50 - 5) * dpi);
        Assert.Contains(Enumerable.Range(cy - 1, 3), y => bmp.GetPixel(cx, y).Red - background.Red > 40);
    }

    [Theory]
    [InlineData(1.0f)]
    [InlineData(1.5f)]
    public void Solid_hatch_fills_the_region_and_leaves_the_hole_empty(float dpi)
    {
        // Square (-40..40) with a circular hole of radius 20 at the origin; view spans -50..50.
        var square = new PolylineEntity(EntityId.New(), LayerId.Zero,
            [new(new Point2(-40, -40)), new(new Point2(40, -40)), new(new Point2(40, 40)), new(new Point2(-40, 40))], true);
        var hole = new CircleEntity(EntityId.New(), LayerId.Zero, Point2.Origin, 20);
        var hatch = new HatchEntity(EntityId.New(), LayerId.Zero,
            [HatchGeometry.LoopFrom(square, out _)!, HatchGeometry.LoopFrom(hole, out _)!], HatchPattern.Solid);
        using var bmp = Render(StateWith(hatch), dpi, 100);
        var background = RenderTheme.Dark.Background;
        bool Inked(double wx, double wy) => bmp.GetPixel((int)((wx + 50) * dpi), (int)((50 - wy) * dpi)).Red - background.Red > 40;

        Assert.True(Inked(-30, -30));
        Assert.True(Inked(30, 25));
        Assert.True(Inked(0, 30));
        Assert.False(Inked(0, 0));   // hole
        Assert.False(Inked(10, -5)); // hole
        Assert.False(Inked(-46, 0)); // outside
    }

    [Fact]
    public void Hidden_layer_entities_are_not_drawn_and_selection_uses_selection_colour()
    {
        var hidden = new Layer(LayerId.New(), "Hidden") { IsVisible = false };
        var visible = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(-40, 10), new Point2(40, 10));
        var invisible = new LineEntity(EntityId.New(), hidden.Id, new Point2(-40, -10), new Point2(40, -10));
        var state = StateWith(visible, invisible) with { Layers = [Layer.CreateZero(), hidden] };

        using var bmp = Render(state, 1, 100, [visible.Id]);
        Assert.Contains(Enumerable.Range(10, 80), x => IsNear(bmp.GetPixel(x, 40), RenderTheme.Dark.Selection));
        Assert.DoesNotContain(Enumerable.Range(10, 80), x => IsNear(bmp.GetPixel(x, 60), RenderTheme.Dark.Foreground));
    }

    [Theory]
    [InlineData(1.0f)]
    [InlineData(1.25f)]
    [InlineData(2.0f)]
    public void Lineweights_are_drawn_at_their_physical_width_only_when_shown(float dpi)
    {
        // 2 mm = 7.56 DIPs wide, whatever the zoom; a layer without a weight stays a hairline.
        var heavy = new Layer(LayerId.New(), "Heavy") { LineWeightMm = 2 };
        var line = new LineEntity(EntityId.New(), heavy.Id, new Point2(-40, 0), new Point2(40, 0));
        var thin = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(-40, 30), new Point2(40, 30));
        var state = StateWith(line, thin) with { Layers = [Layer.CreateZero(), heavy] };
        Assert.Null(state.Validate(Tolerance.Default));
        var background = RenderTheme.Dark.Background;

        int InkedRows(SKBitmap bmp, double centreDip)
        {
            var column = (int)(50 * dpi);
            var centre = (int)(centreDip * dpi);
            return Enumerable.Range(centre - (int)(10 * dpi), (int)(20 * dpi))
                .Count(y => bmp.GetPixel(column, y).Red - background.Red > 40);
        }

        using var off = Render(state, dpi, 100);
        using var on = Render(state, dpi, 100, lineweights: true);
        Assert.InRange(InkedRows(off, 50), 1, 2); // world y = 0 is DIP 50
        var expected = 2 * 96 / 25.4 * dpi;
        Assert.InRange(InkedRows(on, 50), expected - 2, expected + 2);
        Assert.InRange(InkedRows(on, 20), 1, 2); // layer 0 has no weight: still a hairline (world y = 30)
    }

    [Theory]
    [InlineData(null, 1.0f, SceneRenderer.ModelStrokeWidth)]
    [InlineData(0.0, 1.0f, SceneRenderer.ModelStrokeWidth)]
    [InlineData(0.13, 1.0f, SceneRenderer.ModelStrokeWidth)] // 0.49 px: thinner than a pixel
    [InlineData(0.13, 2.0f, SceneRenderer.ModelStrokeWidth)] // 0.98 px even at 200 %
    [InlineData(0.2, 2.0f, 0.2 * 96 / 25.4)]                 // 0.76 DIP = 1.51 px at 200 %
    [InlineData(0.5, 1.25f, 0.5 * 96 / 25.4)]
    [InlineData(10.0, 1.0f, SceneRenderer.MaxLineweightDips)]  // capped
    public void Lineweight_width_follows_the_physical_size(double? mm, float dpi, double expectedDips) =>
        Assert.Equal(expectedDips, SceneRenderer.LineweightDips(mm, dpi), 4);

    [Fact]
    public void Off_screen_entities_are_culled()
    {
        var far = new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(1e6, 1e6), 1);
        var near = new CircleEntity(EntityId.New(), LayerId.Zero, Point2.Origin, 10);
        var info = new SKImageInfo(100, 100);
        using var surface = SKSurface.Create(info);
        using var renderer = new SceneRenderer();
        renderer.Render(surface.Canvas, new RenderFrame
        {
            View = new ViewTransform(0, 0, 1, 100, 100),
            DpiScale = 1,
            State = StateWith(far, near),
            Theme = RenderTheme.Light,
        });
        Assert.Equal(1, renderer.LastDrawnEntityCount);
    }

    [Fact]
    public void Renderer_rejects_use_after_dispose()
    {
        var renderer = new SceneRenderer();
        renderer.Dispose();
        renderer.Dispose(); // idempotent
        using var surface = SKSurface.Create(new SKImageInfo(4, 4));
        Assert.Throws<ObjectDisposedException>(() => renderer.Render(surface.Canvas, new RenderFrame
        {
            View = new ViewTransform(0, 0, 1, 4, 4),
            DpiScale = 1,
            State = StateWith(),
            Theme = RenderTheme.Dark,
        }));
    }

    private static bool IsNear(SKColor a, SKColor b) =>
        Math.Abs(a.Red - b.Red) < 40 && Math.Abs(a.Green - b.Green) < 40 && Math.Abs(a.Blue - b.Blue) < 40;
}
