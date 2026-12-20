using AxisCAD.Geometry;

namespace AxisCAD.Model.Tests;

/// <summary>ANN-01: stroke-font layout, alignment, text entity geometry, transforms and style references.</summary>
public class TextTests
{
    private const double Eps = 1e-9;
    private static readonly TextStyle Standard = TextStyle.CreateStandard();

    private static TextEntity Text(string content, double height = 6, double rotation = 0, TextHAlign h = TextHAlign.Left, TextVAlign v = TextVAlign.Baseline) =>
        new(EntityId.New(), LayerId.Zero, new Point2(10, 20), content, height, rotation, Standard) { HAlign = h, VAlign = v };

    [Fact]
    public void Font_covers_printable_ascii_and_cad_symbols()
    {
        for (var c = ' '; c <= '~'; c++)
        {
            Assert.True(StrokeFont.Contains(c), $"missing glyph for '{c}'");
        }

        foreach (var c in "°±×Ø⌀")
        {
            Assert.True(StrokeFont.Contains(c));
        }

        Assert.False(StrokeFont.Contains('ހ')); // Thaana: not claimed (D-022)
    }

    [Fact]
    public void Glyphs_stay_within_the_design_grid()
    {
        for (var c = '!'; c <= '~'; c++)
        {
            var g = StrokeFont.Find(c)!;
            foreach (var p in g.Strokes.SelectMany(s => s))
            {
                Assert.InRange(p.X, -0.5, g.Width + 0.5);
                Assert.InRange(p.Y, -2.1, 7);
            }
        }
    }

    [Fact]
    public void Cap_height_maps_to_text_height()
    {
        var layout = TextLayout.Create("H", 2.5, 1, 0, 0, TextHAlign.Left, TextVAlign.Baseline);
        var ys = layout.Strokes.SelectMany(s => s).Select(p => p.Y).ToList();
        Assert.Equal(0, ys.Min(), Eps);
        Assert.Equal(2.5, ys.Max(), Eps);
        Assert.Equal(2.5, layout.Box.MaxY, Eps);
        Assert.Equal(-2.5 / 3, layout.Box.MinY, Eps); // descender is a third of the cap height
    }

    [Fact]
    public void Width_factor_scales_x_only()
    {
        var normal = TextLayout.Create("HH", 6, 1, 0, 0, TextHAlign.Left, TextVAlign.Baseline);
        var wide = TextLayout.Create("HH", 6, 2, 0, 0, TextHAlign.Left, TextVAlign.Baseline);
        Assert.Equal(normal.Box.Width * 2, wide.Box.Width, Eps);
        Assert.Equal(normal.Box.Height, wide.Box.Height, Eps);
        Assert.Equal(4 + 1.4 + 4, normal.Box.Width, Eps); // two 4-unit glyphs and one gap at height 6
    }

    [Theory]
    [InlineData(TextHAlign.Left, TextVAlign.Baseline, 0, 0)]
    [InlineData(TextHAlign.Center, TextVAlign.Middle, -0.5, -0.5)]
    [InlineData(TextHAlign.Right, TextVAlign.Top, -1, -1)]
    public void Alignment_places_the_frame(TextHAlign h, TextVAlign v, double fx, double fy)
    {
        var layout = TextLayout.Create("HI", 6, 1, 0, 0, h, v);
        Assert.Equal(fx * layout.Box.Width, layout.Box.MinX, Eps);
        Assert.Equal(fy * 6, layout.Box.MaxY - 6, Eps); // cap top relative to the insertion point
    }

    [Fact]
    public void Multiline_and_wrapping()
    {
        var two = TextLayout.Create("A\nB", 6, 1, 0, 0, TextHAlign.Left, TextVAlign.Top);
        Assert.Equal(2, two.Lines.Count);
        Assert.Equal(-6 - 10 - 2, two.Box.MinY, Eps); // second baseline 10 below the first, then the descender

        var wrapped = TextLayout.Create("LOT 1 LOT 2 LOT 3", 6, 1, 0, 30, TextHAlign.Left, TextVAlign.Top);
        Assert.True(wrapped.Lines.Count > 1);
        Assert.All(wrapped.Lines, l => Assert.True(TextLayout.MeasureFontUnits(l) <= 30 || !l.Contains(' ', StringComparison.Ordinal)));
        Assert.Equal("LOT 1 LOT 2 LOT 3", string.Join(" ", wrapped.Lines));
    }

    [Fact]
    public void Missing_characters_use_the_substitute_and_are_counted()
    {
        var layout = TextLayout.Create("AހB", 6, 1, 0, 0, TextHAlign.Left, TextVAlign.Baseline);
        Assert.Equal(1, layout.MissingGlyphs);
        Assert.Equal(1, TextLayout.CountMissing("AހB\nC"));
    }

    [Fact]
    public void Rotated_text_bounds_hit_test_and_window()
    {
        var t = Text("HELLO", 6, Math.PI / 2);
        var frame = t.FrameCorners;
        Assert.Equal(10, frame[0].X - (-t.Layout.Box.MinY), Eps); // descender side lies at +X when rotated 90°
        Assert.Equal(0, t.DistanceTo(new Point2(7, 25)), Eps);   // inside the rotated frame
        Assert.True(t.DistanceTo(new Point2(30, 25)) > 10);
        Assert.True(t.Crosses(new Bounds2(8, 22, 9, 23), Tolerance.Default));    // small window inside the frame
        Assert.False(t.Crosses(new Bounds2(30, 30, 40, 40), Tolerance.Default));
        Assert.True(t.IsInside(t.Bounds.Inflate(0.1)));
    }

    [Fact]
    public void Transform_scales_rotates_and_keeps_mirrored_text_readable()
    {
        var t = Text("AB", 2);
        var scaled = (TextEntity)t.Transform(Transform2.Scaling(3, Point2.Origin));
        Assert.Equal(6, scaled.Height, Eps);
        Assert.Equal(new Point2(30, 60), scaled.Position);

        var rotated = (TextEntity)t.Transform(Transform2.Rotation(Math.PI / 2, Point2.Origin));
        Assert.Equal(Math.PI / 2, rotated.Rotation, Eps);

        var mirrored = (TextEntity)t.Transform(Transform2.Mirror(new Point2(0, 0), new Point2(0, 1)));
        Assert.Equal(-10, mirrored.Position.X, Eps);
        Assert.Equal(0, mirrored.Rotation, Eps); // still reads left to right

        Assert.Throws<NotSupportedException>(() => t.Transform(new Transform2(2, 0, 0, 1, 0, 0)));
    }

    [Fact]
    public void Validation_rejects_bad_text()
    {
        Assert.NotNull(Text("").Validate(Tolerance.Default));
        Assert.NotNull(Text("   ").Validate(Tolerance.Default));
        Assert.NotNull(Text("a\tb").Validate(Tolerance.Default));
        Assert.NotNull(Text("a", 0).Validate(Tolerance.Default));
        Assert.NotNull((Text("a") with { WrapWidth = -1 }).Validate(Tolerance.Default));
        Assert.Null(Text("a\nb").Validate(Tolerance.Default));
        Assert.Equal("a\nb", TextEntity.NormalizeContent("a\r\nb\r\n"));
    }

    [Fact]
    public void Style_reference_must_match_the_table()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var stale = Standard with { WidthFactor = 0.5 };
        using (var tx = doc.BeginTransaction("bad"))
        {
            tx.Add(new TextEntity(EntityId.New(), LayerId.Zero, Point2.Origin, "x", 1, 0, stale));
            Assert.Throws<TransactionException>(tx.Commit);
        }

        var orphan = new TextStyle(TextStyleId.New(), "Ghost");
        using (var tx = doc.BeginTransaction("bad"))
        {
            tx.Add(new TextEntity(EntityId.New(), LayerId.Zero, Point2.Origin, "x", 1, 0, orphan));
            Assert.Throws<TransactionException>(tx.Commit);
        }

        Assert.Empty(doc.State.Entities);
    }

    [Fact]
    public void Modifying_a_style_restyles_text_on_locked_layers_in_one_undo_step()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var layer = new Layer(LayerId.New(), "Notes") { IsLocked = true };
        var text = new TextEntity(EntityId.New(), layer.Id, Point2.Origin, "x", 1, 0, Standard);
        using (var tx = doc.BeginTransaction("seed"))
        {
            tx.Update(s => s with { Layers = s.Layers.Add(layer) });
            tx.Add(text);
            tx.Commit();
        }

        var result = TextStyleEdits.Modify(doc, Standard with { WidthFactor = 0.8 });
        Assert.True(result.Success, result.Message);
        Assert.Equal(0.8, ((TextEntity)doc.State.Entities[text.Id]).Style.WidthFactor);
        Assert.True(doc.Undo());
        Assert.Equal(1, ((TextEntity)doc.State.Entities[text.Id]).Style.WidthFactor);
        Assert.False(TextStyleEdits.Modify(doc, Standard with { Name = "" }).Success);
        Assert.False(TextStyleEdits.Modify(doc, Standard with { FontName = "Arial" }).Success);
    }
}
