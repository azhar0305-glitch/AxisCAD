using AxisCAD.Commands.Properties;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>D-048: the annotation scale, annotative text, dimension and leader styles, and rescaling as one undo step.</summary>
public class AnnotationScaleTests
{
    private static void Type(CommandEngine e, params string[] inputs)
    {
        foreach (var i in inputs)
        {
            e.SubmitText(i);
        }
    }

    private static (CommandEngine Engine, CadDocument Doc) Create()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        return (new CommandEngine(doc, CommandCatalog.CreateDefault()), doc);
    }

    [Fact]
    public void Annotative_objects_are_drawn_at_paper_size_times_the_scale_and_follow_it_in_one_undo_step()
    {
        var (e, doc) = Create();
        Type(e, "ANNOSCALE", "1:50");
        Assert.Equal(50, doc.State.AnnotationScale);

        // Make the three current styles annotative; the text style gets a fixed paper height of 2.5 mm.
        Type(e, "-STYLE", "H", "2.5", "AN", "");
        Type(e, "-DIMSTYLE", "AN", "");
        Type(e, "-MLEADERSTYLE", "AN", "");
        Assert.True(doc.State.CurrentTextStyle.Annotative && doc.State.CurrentDimStyle.Annotative && doc.State.CurrentLeaderStyle.Annotative);

        Type(e, "TEXT", "0,0", "", "LIVING", "");
        Type(e, "DLI", "0,0", "3000,0", "1500,-500");
        Type(e, "MLD", "0,0", "1000,500", "BEAM");
        var text = doc.State.Entities.Values.OfType<TextEntity>().Single();
        var dim = doc.State.Entities.Values.OfType<DimensionEntity>().Single();
        var leader = doc.State.Entities.Values.OfType<LeaderEntity>().Single();
        Assert.Equal(125, text.Height, 9);
        Assert.Equal(50, dim.SizeFactor);
        Assert.Equal(50, leader.SizeFactor);
        Assert.Equal(doc.State.CurrentLeaderStyle.TextHeight * 50, leader.Note!.Height, 9);

        // A non-annotative object is left alone.
        Type(e, "LINE", "0,1000", "100,1000", "");
        var dimBounds = dim.Bounds;

        Type(e, "ANNOSCALE", "1:100");
        Assert.Equal("Annotation scale 1:100", doc.UndoDescription);
        Assert.Equal(250, ((TextEntity)doc.State.Entities[text.Id]).Height, 9);
        Assert.Equal(text.Position, ((TextEntity)doc.State.Entities[text.Id]).Position);
        Assert.Equal(100, ((DimensionEntity)doc.State.Entities[dim.Id]).SizeFactor);
        Assert.Equal(dim.P2, ((DimensionEntity)doc.State.Entities[dim.Id]).P2); // what is measured does not move
        Assert.True(doc.State.Entities[dim.Id].Bounds.Height > dimBounds.Height);
        Assert.Equal(100, ((LeaderEntity)doc.State.Entities[leader.Id]).SizeFactor);
        Assert.Equal(leader.Landing, ((LeaderEntity)doc.State.Entities[leader.Id]).Landing);

        doc.Undo();
        Assert.Equal(50, doc.State.AnnotationScale);
        Assert.Equal(125, ((TextEntity)doc.State.Entities[text.Id]).Height, 9);
        Assert.Equal(50, ((DimensionEntity)doc.State.Entities[dim.Id]).SizeFactor);
    }

    [Fact]
    public void Turning_a_style_annotative_puts_its_dimensions_at_the_scale_and_back()
    {
        var (e, doc) = Create();
        Type(e, "DLI", "0,0", "30,0", "15,-5");
        Type(e, "ANNOSCALE", "1:20");
        var id = doc.State.Entities.Keys.Single();
        Assert.Equal(1, ((DimensionEntity)doc.State.Entities[id]).SizeFactor); // not annotative yet

        Type(e, "-DIMSTYLE", "AN", "");
        Assert.Equal(20, ((DimensionEntity)doc.State.Entities[id]).SizeFactor);
        Type(e, "-DIMSTYLE", "AN", "");
        Assert.Equal(1, ((DimensionEntity)doc.State.Entities[id]).SizeFactor);
    }

    [Fact]
    public void Scales_parse_as_ratios_or_imperial_equations_and_bad_ones_are_refused()
    {
        Assert.True(AnnotationScaling.TryParse("1:50", LengthUnit.Millimeter, out var a, out _) && a == 50);
        Assert.True(AnnotationScaling.TryParse("1/100", LengthUnit.Millimeter, out var b, out _) && b == 100);
        Assert.True(AnnotationScaling.TryParse("20", LengthUnit.Unitless, out var c, out _) && c == 20);
        Assert.True(AnnotationScaling.TryParse("2:1", LengthUnit.Millimeter, out var d, out _) && d == 0.5);
        Assert.True(AnnotationScaling.TryParse("1/4\"=1'-0\"", LengthUnit.Inch, out var f, out _) && Math.Abs(f - 48) < 1e-9);
        Assert.False(AnnotationScaling.TryParse("1/4\"=1'", LengthUnit.Unitless, out _, out var unitless));
        Assert.Contains("unitless", unitless, StringComparison.OrdinalIgnoreCase);
        Assert.False(AnnotationScaling.TryParse("big", LengthUnit.Millimeter, out _, out _));
        Assert.False(AnnotationScaling.TryParse("0:5", LengthUnit.Millimeter, out _, out _));
        Assert.False(AnnotationScaling.TryParse("1:0", LengthUnit.Millimeter, out _, out _));
        Assert.Equal("1:50", AnnotationScaling.Describe(50));
        Assert.Equal("2:1", AnnotationScaling.Describe(0.5));
        Assert.Equal("1:12.5", AnnotationScaling.Describe(12.5));

        var (e, doc) = Create();
        Type(e, "ANNOSCALE", "nonsense");
        Assert.False(e.IsIdle); // the prompt stays after an error
        e.Cancel();
        Assert.Equal(1, doc.State.AnnotationScale);
    }

    [Fact]
    public void The_inspector_shows_and_sets_the_annotation_scale_and_marks_annotative_objects()
    {
        var (e, doc) = Create();
        Assert.Equal("1:1", PropertyEditor.Describe(doc.State, []).Single(r => r.Key == "annoscale").Value);
        Assert.True(PropertyEditor.Apply(doc, [], "annoscale", "1:25").Success);
        Assert.Equal(25, doc.State.AnnotationScale);
        Assert.False(PropertyEditor.Apply(doc, [], "annoscale", "-3").Success);

        Type(e, "-STYLE", "H", "2", "AN", "");
        Type(e, "TEXT", "0,0", "", "A", "");
        var id = doc.State.Entities.Keys.Single();
        Assert.Contains(PropertyEditor.Describe(doc.State, [id]), r => r.Label == "Annotative" && r.Value.Contains("1:25", StringComparison.Ordinal));
        Assert.Equal(50, ((TextEntity)doc.State.Entities[id]).Height, 9); // 2 mm on paper at 1:25

        // A text style that is not annotative keeps its fixed height as typed.
        Type(e, "-STYLE", "AN", "");
        Type(e, "TEXT", "0,100", "", "B", "");
        Assert.Contains(doc.State.Entities.Values.OfType<TextEntity>(), t => t.Content == "B" && t.Height == 2);
    }
}
