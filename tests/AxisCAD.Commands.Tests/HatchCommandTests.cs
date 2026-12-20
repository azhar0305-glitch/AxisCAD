using AxisCAD.Commands.Annotate;
using AxisCAD.Commands.Properties;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>ANN-03 through the command engine: HATCH by selection and by internal point, options, inspector, copy.</summary>
public class HatchCommandTests
{
    private const double Eps = 1e-6;

    private static (CommandEngine Engine, CadDocument Doc) Create(LengthUnit units = LengthUnit.Meter)
    {
        var doc = new CadDocument(units);
        return (new CommandEngine(doc, CommandCatalog.CreateDefault()) { PickRadius = 0.25 }, doc);
    }

    private static void Type(CommandEngine e, params string[] inputs)
    {
        foreach (var i in inputs)
        {
            e.SubmitText(i);
        }
    }

    private static T Seed<T>(CadDocument doc, T entity) where T : Entity
    {
        using var tx = doc.BeginTransaction("seed");
        tx.Add(entity);
        tx.Commit();
        return entity;
    }

    private static PolylineEntity Rect(double x0, double y0, double x1, double y1) =>
        new(EntityId.New(), LayerId.Zero, [new(new Point2(x0, y0)), new(new Point2(x1, y0)), new(new Point2(x1, y1)), new(new Point2(x0, y1))], true);

    private static HatchEntity Single(CadDocument doc) => Assert.Single(doc.State.Entities.Values.OfType<HatchEntity>());

    [Fact]
    public void Hatch_selected_objects_with_options_in_one_undo_step()
    {
        var (e, doc) = Create();
        var outer = Seed(doc, Rect(0, 0, 30, 20));
        var hole = Seed(doc, new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(15, 10), 5));
        Type(e, "H", "P", "C", "A", "30", "S", "0.5");
        e.Selection.Add([outer.Id, hole.Id]);
        Type(e, "");
        var h = Single(doc);
        Assert.Equal(HatchPatternKind.Cross, h.Pattern.Kind);
        Assert.Equal(Math.PI / 6, h.Pattern.Angle, Eps);
        Assert.Equal(0.5, h.Pattern.Spacing, Eps);
        Assert.Equal(600 - (Math.PI * 25), h.Area, Eps);
        Assert.Equal([outer.Id, hole.Id], h.Boundaries);
        Assert.True(e.IsIdle);

        // The next HATCH remembers the pattern.
        Assert.True(doc.Undo());
        Assert.Empty(doc.State.Entities.Values.OfType<HatchEntity>());
        Type(e, "HATCH");
        e.Selection.Add([outer.Id]);
        Type(e, "");
        Assert.Equal(HatchPatternKind.Cross, Single(doc).Pattern.Kind);
    }

    [Fact]
    public void Internal_point_finds_the_smallest_boundary_and_its_islands()
    {
        var (e, doc) = Create();
        var site = Seed(doc, Rect(0, 0, 30, 20));
        var plot = Seed(doc, Rect(2, 2, 12, 12));
        var well = Seed(doc, new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(7, 7), 1));
        Seed(doc, Rect(40, 0, 50, 10)); // unrelated
        Type(e, "H", "P", "S", "I", "4,4", "");
        var h = Single(doc);
        Assert.Equal([plot.Id, well.Id], h.Boundaries);
        Assert.Equal(100 - Math.PI, h.Area, Eps);
        Assert.Equal(HatchPatternKind.Solid, h.Pattern.Kind);

        // Picking inside the site but outside the plot hatches the site with the plot as an island (and the well inside it again).
        Type(e, "H", "I", "20,15", "");
        var siteHatch = doc.State.Entities.Values.OfType<HatchEntity>().Single(x => x.Boundaries[0] == site.Id);
        Assert.Equal(600 - 100 + Math.PI, siteHatch.Area, Eps);
    }

    [Fact]
    public void Internal_point_outside_every_boundary_reports_and_waits()
    {
        var (e, doc) = Create();
        Seed(doc, Rect(0, 0, 10, 10));
        Type(e, "H", "I", "20,20");
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.Contains("No closed boundary", StringComparison.Ordinal));
        Assert.False(e.IsIdle);
        Type(e, "5,5", "");
        Assert.Equal(100, Single(doc).Area, Eps);
    }

    [Fact]
    public void Selecting_an_open_or_crossing_boundary_is_refused()
    {
        var (e, doc) = Create();
        var line = Seed(doc, new LineEntity(EntityId.New(), LayerId.Zero, Point2.Origin, new Point2(5, 5)));
        Type(e, "H");
        e.Selection.Add([line.Id]);
        Type(e, "");
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.Contains("cannot bound a hatch", StringComparison.Ordinal));
        Assert.Empty(doc.State.Entities.Values.OfType<HatchEntity>());

        var a = Seed(doc, Rect(0, 0, 4, 4));
        var b = Seed(doc, Rect(2, 2, 6, 6));
        Type(e, "H");
        e.Selection.Clear();
        e.Selection.Add([a.Id, b.Id]);
        Type(e, "");
        Assert.Contains(e.History, m => m.Text.Contains("cross or touch", StringComparison.Ordinal));
        Assert.Empty(doc.State.Entities.Values.OfType<HatchEntity>());
    }

    [Fact]
    public void Stretching_the_boundary_updates_the_hatch()
    {
        var (e, doc) = Create();
        var outer = Seed(doc, Rect(0, 0, 10, 10));
        Type(e, "H", "I", "5,5", "");
        Assert.Equal(100, Single(doc).Area, Eps);
        Type(e, "S", "9,-1", "11,11", "0,0", "@5,0"); // crossing window over the right edge
        var h = Single(doc);
        Assert.True(h.IsAssociative);
        Assert.Equal(150, h.Area, Eps);
        Assert.Equal(150, Math.Abs(((PolylineEntity)doc.State.Entities[outer.Id]).SignedArea!.Value), Eps);
    }

    [Fact]
    public void Copying_a_hatch_with_its_boundary_keeps_the_copy_associative()
    {
        var (e, doc) = Create();
        var outer = Seed(doc, Rect(0, 0, 10, 10));
        Type(e, "H", "I", "5,5", "");
        var original = Single(doc);
        Type(e, "CO");
        e.Selection.Add([outer.Id, original.Id]);
        Type(e, "", "0,0", "20,0", "");
        var copy = doc.State.Entities.Values.OfType<HatchEntity>().Single(h => h.Id != original.Id);
        Assert.True(copy.IsAssociative);
        Assert.NotEqual(outer.Id, copy.Boundaries[0]);
        Assert.True(doc.State.Entities.ContainsKey(copy.Boundaries[0]));
        Assert.Equal(new Point2(20, 0), copy.Bounds.Min);
    }

    [Fact]
    public void Inspector_edits_pattern_values()
    {
        var (e, doc) = Create();
        var outer = Seed(doc, Rect(0, 0, 10, 10));
        Type(e, "H", "P", "L", "I", "5,5", "");
        var h = Single(doc);
        var rows = PropertyEditor.Describe(doc.State, [h.Id]);
        Assert.Contains(rows, r => r.Key == "hatchSpacing");
        Assert.Contains(rows, r => r.Label == "Associative" && r.Value == "Yes");
        Assert.True(PropertyEditor.Apply(doc, [h.Id], "hatchSpacing", "2").Success);
        Assert.True(PropertyEditor.Apply(doc, [h.Id], "hatchPattern", "cross").Success);
        Assert.False(PropertyEditor.Apply(doc, [h.Id], "hatchSpacing", "0").Success);
        Assert.False(PropertyEditor.Apply(doc, [h.Id], "hatchPattern", "dots").Success);
        h = Single(doc);
        Assert.Equal(2, h.Pattern.Spacing, Eps);
        Assert.Equal(HatchPatternKind.Cross, h.Pattern.Kind);
        Assert.True(h.IsAssociative);
        Assert.Equal([outer.Id], h.Boundaries);
    }

    [Theory]
    [InlineData(LengthUnit.Millimeter, 2.5)]
    [InlineData(LengthUnit.Foot, 0.5)]
    public void Default_spacing_follows_the_units(LengthUnit units, double spacing)
    {
        var (e, doc) = Create(units);
        Seed(doc, Rect(0, 0, 100, 100));
        Type(e, "H", "I", "50,50", "");
        Assert.Equal(spacing, Single(doc).Pattern.Spacing, Eps);
        Assert.Equal(spacing, HatchCommand.DefaultSpacing(units), Eps);
    }
}
