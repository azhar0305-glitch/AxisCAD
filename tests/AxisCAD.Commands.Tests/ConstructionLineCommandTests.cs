using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>XLINE and RAY commands, and how editing commands treat construction lines.</summary>
public class ConstructionLineCommandTests
{
    private static (CadDocument Doc, CommandEngine Engine) Setup()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        return (doc, new CommandEngine(doc, CommandCatalog.CreateDefault()) { PickRadius = 0.5 });
    }

    private static List<ConstructionLineEntity> Lines(CadDocument doc) => [.. doc.State.OrderedEntities.OfType<ConstructionLineEntity>()];

    [Fact]
    public void Xline_through_points_and_fixed_directions_each_one_undo_step()
    {
        var (doc, e) = Setup();
        foreach (var input in new[] { "XL", "0,0", "10,10", "0,10", "", "XLINE", "V", "5,0", "7,0", "", "XLINE", "A", "30", "1,1", "" })
        {
            e.SubmitText(input);
        }

        var lines = Lines(doc);
        Assert.Equal(5, lines.Count);
        Assert.All(lines, l => Assert.False(l.IsRay));
        Assert.Equal(Math.PI / 4, lines[0].Direction.Angle, 12);
        Assert.Equal(Math.PI / 2, lines[1].Direction.Angle, 12);
        Assert.Equal(new Point2(7, 0), lines[3].Base);
        Assert.Equal(Math.PI / 6, lines[4].Direction.Angle, 12);
        Assert.True(doc.Undo());
        Assert.Equal(4, Lines(doc).Count);
    }

    [Fact]
    public void Ray_starts_at_the_first_point()
    {
        var (doc, e) = Setup();
        foreach (var input in new[] { "RAY", "1,1", "1,5", "" })
        {
            e.SubmitText(input);
        }

        var ray = Assert.Single(Lines(doc));
        Assert.True(ray.IsRay);
        Assert.Equal(new Point2(1, 1), ray.Base);
        Assert.Equal("Ray", ray.TypeName);
        Assert.Equal(Bounds2.Empty, doc.State.Extents); // nothing bounded in the drawing
    }

    [Fact]
    public void Offset_copies_a_construction_line_and_trim_refuses_to_cut_it()
    {
        var (doc, e) = Setup();
        foreach (var input in new[] { "XL", "H", "0,0", "", "O", "5", "100,0", "100,1", "" })
        {
            e.SubmitText(input);
        }

        var lines = Lines(doc);
        Assert.Equal(2, lines.Count);
        Assert.Equal(5, lines[1].Base.Y, 12);
        Assert.True(e.IsIdle);

        using (var tx = doc.BeginTransaction("boundary"))
        {
            tx.Add(new LineEntity(EntityId.New(), LayerId.Zero, new Point2(50, -10), new Point2(50, 10)));
            tx.Commit();
        }

        var before = doc.State;
        foreach (var input in new[] { "TR", "", "60,0" })
        {
            e.SubmitText(input);
        }

        e.Cancel();
        Assert.Same(before, doc.State);
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.Contains("construction line cannot be trimmed", StringComparison.Ordinal));
    }
}