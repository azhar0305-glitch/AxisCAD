using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>D-049/D-050 through the command engine: REGION, UNION, SUBTRACT, INTERSECT, BOUNDARY, HATCH internal points among crossing lines, GRADIENT.</summary>
public class RegionCommandTests
{
    private const double Eps = 1e-6;

    private static (CommandEngine Engine, CadDocument Doc) Create()
    {
        var doc = new CadDocument(LengthUnit.Meter);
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

    private static LineEntity Line(double x0, double y0, double x1, double y1) => new(EntityId.New(), LayerId.Zero, new Point2(x0, y0), new Point2(x1, y1));

    private static IReadOnlyList<RegionEntity> Regions(CadDocument doc) => [.. doc.State.Entities.Values.OfType<RegionEntity>()];

    private static RegionEntity MakeRegion(CommandEngine e, CadDocument doc, Entity source)
    {
        Seed(doc, source);
        var before = Regions(doc).Select(r => r.Id).ToHashSet();
        e.Selection.Add([source.Id]);
        Type(e, "REGION");
        return Regions(doc).Single(r => !before.Contains(r.Id));
    }

    [Fact]
    public void Region_from_a_rectangle_and_from_lines_meeting_end_to_end()
    {
        var (e, doc) = Create();
        var rect = Seed(doc, Rect(0, 0, 10, 5));
        var a = Seed(doc, Line(20, 0, 26, 0));
        var b = Seed(doc, Line(26, 0, 20, 8));
        var c = Seed(doc, Line(20, 8, 20, 0));
        var loose = Seed(doc, Line(40, 0, 45, 0));
        e.Selection.Add([rect.Id, a.Id, b.Id, c.Id, loose.Id]);
        Type(e, "REG");

        var regions = Regions(doc);
        Assert.Equal(2, regions.Count);
        Assert.Contains(regions, r => Math.Abs(r.Area - 50) < Eps);
        Assert.Contains(regions, r => Math.Abs(r.Area - 24) < Eps);
        Assert.False(doc.State.Entities.ContainsKey(rect.Id));
        Assert.False(doc.State.Entities.ContainsKey(a.Id));
        Assert.True(doc.State.Entities.ContainsKey(loose.Id)); // not part of a loop: left alone
        Assert.True(e.IsIdle);

        // One undo step brings the sources back.
        Assert.True(doc.Undo());
        Assert.Empty(Regions(doc));
        Assert.True(doc.State.Entities.ContainsKey(rect.Id));
    }

    [Fact]
    public void Region_refuses_open_objects()
    {
        var (e, doc) = Create();
        var line = Seed(doc, Line(0, 0, 5, 5));
        e.Selection.Add([line.Id]);
        Type(e, "REGION");
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error);
        Assert.Empty(Regions(doc));
    }

    [Fact]
    public void Union_subtract_and_intersect_combine_regions()
    {
        var (e, doc) = Create();
        var a = MakeRegion(e, doc, Rect(0, 0, 10, 10));
        var b = MakeRegion(e, doc, Rect(5, 5, 15, 15));
        e.Selection.Add([a.Id, b.Id]);
        Type(e, "UNION");
        var union = Assert.Single(Regions(doc));
        Assert.Equal(175, union.Area, Eps);
        Assert.True(doc.Undo());

        e.Selection.Add([a.Id, b.Id]);
        Type(e, "IN");
        Assert.Equal(25, Assert.Single(Regions(doc)).Area, Eps);
        Assert.True(doc.Undo());

        Type(e, "SU");
        e.Selection.Add([a.Id]);
        Type(e, "");
        e.Selection.Add([b.Id]);
        Type(e, "");
        var left = Assert.Single(Regions(doc));
        Assert.Equal(75, left.Area, Eps);
        Assert.Equal(a.Id, left.Id); // the first region is kept and changed

        // A hole: subtracting a circle inside leaves a region with two boundaries.
        var hole = MakeRegion(e, doc, new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(2, 2), 1));
        Type(e, "SUBTRACT");
        e.Selection.Add([a.Id]);
        Type(e, "");
        e.Selection.Add([hole.Id]);
        Type(e, "");
        var holed = Assert.Single(Regions(doc));
        Assert.Equal(2, holed.Boundaries.Count);
        Assert.Equal(75 - Math.PI, holed.Area, 1e-6);
    }

    [Fact]
    public void Intersect_of_separate_regions_changes_nothing()
    {
        var (e, doc) = Create();
        var a = MakeRegion(e, doc, Rect(0, 0, 2, 2));
        var b = MakeRegion(e, doc, Rect(5, 5, 6, 6));
        e.Selection.Add([a.Id, b.Id]);
        Type(e, "INTERSECT");
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.Contains("do not overlap", StringComparison.Ordinal));
        Assert.Equal(2, Regions(doc).Count);
    }

    [Fact]
    public void Explode_turns_a_region_back_into_curves()
    {
        var (e, doc) = Create();
        var r = MakeRegion(e, doc, new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), 2));
        e.Selection.Add([r.Id]);
        Type(e, "X");
        Assert.Empty(Regions(doc));
        Assert.Single(doc.State.Entities.Values.OfType<CircleEntity>());
    }

    [Fact]
    public void Boundary_finds_the_area_enclosed_by_crossing_lines()
    {
        var (e, doc) = Create();
        // A # shape: four lines that cross, enclosing a 4 x 4 square in the middle; none of them is closed.
        Seed(doc, Line(0, 3, 10, 3));
        Seed(doc, Line(0, 7, 10, 7));
        Seed(doc, Line(3, 0, 3, 10));
        Seed(doc, Line(7, 0, 7, 10));
        Type(e, "BO", "5,5", "");
        var outline = Assert.Single(doc.State.Entities.Values.OfType<PolylineEntity>());
        Assert.True(outline.IsClosed);
        Assert.Equal(16, Loop2.TryCreate([.. outline.Curves()], 1e-9, out _)!.Area, Eps);
        Assert.Equal(5, doc.State.Entities.Count); // the lines are kept

        // As a region.
        Type(e, "BOUNDARY", "O", "R", "5,5", "");
        Assert.Equal(16, Assert.Single(Regions(doc)).Area, Eps);

        // Outside everything.
        Type(e, "BO", "20,20");
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.Contains("No closed boundary", StringComparison.Ordinal));
    }

    [Fact]
    public void Hatch_internal_point_among_crossing_lines_is_not_associative()
    {
        var (e, doc) = Create();
        Seed(doc, Line(0, 3, 10, 3));
        Seed(doc, Line(0, 7, 10, 7));
        Seed(doc, Line(3, 0, 3, 10));
        Seed(doc, Line(7, 0, 7, 10));
        Type(e, "H", "P", "S", "I", "5,5", "");
        var h = Assert.Single(doc.State.Entities.Values.OfType<HatchEntity>());
        Assert.Equal(16, h.Area, Eps);
        Assert.False(h.IsAssociative);
    }

    [Fact]
    public void Gradient_fills_with_a_shape_and_a_second_colour()
    {
        var (e, doc) = Create();
        var rect = Seed(doc, Rect(0, 0, 10, 5));
        Type(e, "GD", "P", "GR", "R", "#FF8000");
        e.Selection.Add([rect.Id]);
        Type(e, "");
        var h = Assert.Single(doc.State.Entities.Values.OfType<HatchEntity>());
        Assert.Equal(HatchPatternKind.Gradient, h.Pattern.Kind);
        Assert.Equal(GradientShape.Radial, h.Pattern.Gradient);
        Assert.Equal(CadColor.FromRgb(255, 128, 0), h.Pattern.GradientColor);
        var fill = Assert.Single(h.Display().OfType<FillPart>());
        Assert.NotNull(fill.Gradient);
        Assert.Equal(GradientShape.Radial, fill.Gradient!.Shape);
        Assert.Equal(new Point2(5, 2.5), fill.Gradient.From);
    }

    [Fact]
    public void Gradient_refuses_a_colour_that_is_not_rgb()
    {
        var (e, doc) = Create();
        var rect = Seed(doc, Rect(0, 0, 4, 4));
        Type(e, "GRADIENT", "P", "GR", "L", "ByLayer");
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error);
        Assert.False(e.IsIdle);
        Type(e, "10,20,30");
        e.Selection.Add([rect.Id]);
        Type(e, "");
        var h = Assert.Single(doc.State.Entities.Values.OfType<HatchEntity>());
        Assert.Equal(CadColor.FromRgb(10, 20, 30), h.Pattern.GradientColor);
        Assert.Equal(GradientShape.Linear, h.Pattern.Gradient);
    }
}
