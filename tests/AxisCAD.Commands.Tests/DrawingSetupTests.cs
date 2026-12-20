using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>D-062: NEW's drawing setup (units, print scale, paper).</summary>
public sealed class DrawingSetupTests
{
    [Fact]
    public void A3_landscape_at_1_to_50_covers_21_by_14_85_metres_with_annotative_standard_styles()
    {
        Assert.True(DrawingSetup.TryParseScale("1:50", LengthUnit.Millimeter, out var scale, out _));
        var setup = new DrawingSetup(LengthUnit.Millimeter, scale, PaperSize.A3, PaperOrientation.Landscape);
        var area = setup.SheetArea;
        Assert.Equal(21000, area.Width, 1e-9);
        Assert.Equal(14850, area.Height, 1e-9);
        Assert.Equal("A3 landscape at 1:50 covers 21000 × 14850 mm of the drawing.", setup.Describe());

        var doc = setup.Create();
        Assert.Equal(50, doc.State.AnnotationScale);
        Assert.True(doc.State.TextStyles.Single().Annotative);
        Assert.True(doc.State.DimStyles.Single().Annotative);
        Assert.True(doc.State.LeaderStyles.Single().Annotative);
        Assert.False(doc.CanUndo);
        Assert.False(doc.IsDirty);
    }

    [Fact]
    public void Dimensions_in_a_1_to_50_drawing_print_at_their_paper_size()
    {
        Assert.True(DrawingSetup.TryParseScale("1:50", LengthUnit.Millimeter, out var scale, out _));
        var doc = new DrawingSetup(LengthUnit.Millimeter, scale, PaperSize.A3, PaperOrientation.Landscape).Create();
        var e = new CommandEngine(doc, CommandCatalog.CreateDefault());
        foreach (var t in new[] { "DLI", "0,0", "3600,0", "1800,-800" })
        {
            e.SubmitText(t);
        }

        var dim = Assert.Single(doc.State.Entities.Values.OfType<DimensionEntity>());
        Assert.Equal(2.5 * 50, dim.Style.TextHeight * dim.Style.Scale * dim.SizeFactor, 1e-9); // 2.5 mm on paper at 1:50
    }

    [Fact]
    public void Imperial_scales_portrait_paper_and_full_size_drawings()
    {
        Assert.True(DrawingSetup.TryParseScale("1/4\"=1'-0\"", LengthUnit.Foot, out var scale, out _));
        Assert.Equal(48, scale, 1e-9);
        var letter = new DrawingSetup(LengthUnit.Foot, scale, PaperSize.Letter, PaperOrientation.Portrait);
        Assert.Equal(8.5 * 48 / 12, letter.SheetArea.Width, 1e-9); // 34 ft wide
        Assert.Equal(11 * 48 / 12, letter.SheetArea.Height, 1e-9);
        Assert.Contains("1/4\"=1'-0\"", DrawingSetup.ScaleChoices(LengthUnit.Foot));

        var full = DrawingSetup.Default(LengthUnit.Millimeter).Create();
        Assert.Equal(1, full.State.AnnotationScale);
        Assert.False(full.State.TextStyles.Single().Annotative);

        Assert.False(DrawingSetup.TryParseScale("abc", LengthUnit.Millimeter, out _, out var error));
        Assert.NotNull(error);
    }
}
