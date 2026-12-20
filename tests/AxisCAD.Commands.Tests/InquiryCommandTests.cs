using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>PRE-03: ID, DIST, AREA, ANGLE and LIST report model data in drawing units and never change the drawing.</summary>
public class InquiryCommandTests
{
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

    private static PolylineEntity Polyline(bool closed, params (double X, double Y)[] pts) =>
        new(EntityId.New(), LayerId.Zero, [.. pts.Select(p => new PolylineVertex(new Point2(p.X, p.Y)))], closed);

    private static string Last(CommandEngine e) => e.History[^1].Text;

    [Fact]
    public void Id_reports_coordinates_in_drawing_units()
    {
        var (e, doc) = Create();
        var undo = doc.UndoCount;
        Type(e, "ID", "12.5,-3");
        Assert.True(e.IsIdle);
        Assert.Contains("X = 12.5000", Last(e), StringComparison.Ordinal);
        Assert.Contains("Y = -3.0000", Last(e), StringComparison.Ordinal);
        Assert.Equal(undo, doc.UndoCount);
    }

    [Fact]
    public void Dist_reports_distance_angle_and_deltas()
    {
        var (e, _) = Create();
        Type(e, "DI", "0,0", "@3,4");
        var text = Last(e);
        Assert.Contains("Distance = 5.0000", text, StringComparison.Ordinal);
        Assert.Contains("Angle = 53.13°", text, StringComparison.Ordinal);
        Assert.Contains("Delta X = 3.0000", text, StringComparison.Ordinal);
        Assert.Contains("Delta Y = 4.0000", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Dist_in_imperial_uses_feet_and_inches()
    {
        var (e, _) = Create(LengthUnit.Inch);
        Type(e, "DIST", "0,0", "150,0");
        Assert.Contains("Distance = 12'-6\"", Last(e), StringComparison.Ordinal);
    }

    [Fact]
    public void Area_of_points_matches_subdivision_property()
    {
        var (e, doc) = Create();
        var undo = doc.UndoCount;
        Type(e, "AA", "0,0", "30,0", "30,20", "0,20", "");
        Assert.True(e.IsIdle);
        Assert.Contains("Area = 600.0000 m²", Last(e), StringComparison.Ordinal);
        Assert.Contains("Perimeter = 100.0000", Last(e), StringComparison.Ordinal);
        Assert.Equal(undo, doc.UndoCount);
    }

    [Fact]
    public void Area_of_closed_objects()
    {
        var (e, doc) = Create();
        Seed(doc, Polyline(true, (0, 0), (6, 0), (6, 10), (0, 10)));
        Type(e, "AREA", "O", "3,0");
        Assert.Contains("Polyline: Area = 60.0000 m²", Last(e), StringComparison.Ordinal);
        Assert.Contains("Perimeter = 32.0000", Last(e), StringComparison.Ordinal);

        Seed(doc, new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(50, 50), 2));
        Type(e, "AREA", "O", "52,50");
        Assert.Contains($"Area = {Math.PI * 4:F4} m²", Last(e), StringComparison.Ordinal);
    }

    [Fact]
    public void Area_with_arc_segment_polyline_is_exact()
    {
        var (e, doc) = Create();
        // Square 2×2 whose top edge is a semicircle bulging outward: 4 + π/2.
        var pl = new PolylineEntity(EntityId.New(), LayerId.Zero,
            [new(new Point2(0, 0)), new(new Point2(2, 0)), new(new Point2(2, 2), 1), new(new Point2(0, 2))], true);
        Seed(doc, pl);
        Type(e, "AREA", "O", "1,0");
        Assert.Contains($"Area = {4 + (Math.PI / 2):F4} m²", Last(e), StringComparison.Ordinal);
    }

    [Fact]
    public void Area_refuses_open_and_non_enclosing_objects()
    {
        var (e, doc) = Create();
        Seed(doc, Polyline(false, (0, 0), (6, 0), (6, 10), (0, 10)));
        Seed(doc, new LineEntity(EntityId.New(), LayerId.Zero, new Point2(20, 0), new Point2(30, 0)));
        Type(e, "AREA", "O", "3,0");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
        Assert.Contains("open", Last(e), StringComparison.Ordinal);
        Assert.False(e.IsIdle); // may pick another object
        Type(e, "25,0");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
        Assert.Contains("does not enclose", Last(e), StringComparison.Ordinal);
    }

    [Fact]
    public void Area_refuses_self_crossing_boundaries()
    {
        var (e, doc) = Create();
        Type(e, "AREA", "0,0", "2,2", "2,0", "0,2", "");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
        Assert.Contains("ambiguous", Last(e), StringComparison.Ordinal);
        Assert.True(e.IsIdle);

        Seed(doc, Polyline(true, (10, 0), (12, 2), (12, 0), (10, 2)));
        Type(e, "AREA", "O", "12,1");
        Assert.Contains("ambiguous", Last(e), StringComparison.Ordinal);
    }

    [Fact]
    public void Area_with_too_few_points_measures_nothing()
    {
        var (e, _) = Create();
        Type(e, "AREA", "0,0", "1,1", "");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
        Assert.True(e.IsIdle);
    }

    [Fact]
    public void Angle_between_lines_on_picked_side()
    {
        var (e, doc) = Create();
        Seed(doc, new LineEntity(EntityId.New(), LayerId.Zero, new Point2(-10, 0), new Point2(10, 0)));
        Seed(doc, new LineEntity(EntityId.New(), LayerId.Zero, new Point2(-10, -10), new Point2(10, 10)));
        Type(e, "ANGLE", "5,0", "5,5");
        Assert.Contains("Angle = 45.00°", Last(e), StringComparison.Ordinal);
        Assert.Contains("Vertex = 0.0000, 0.0000", Last(e), StringComparison.Ordinal);
        Type(e, "ANGLE", "-5,0", "5,5");
        Assert.Contains("Angle = 135.00°", Last(e), StringComparison.Ordinal);
    }

    [Fact]
    public void Angle_uses_straight_polyline_segments_and_reports_parallel()
    {
        var (e, doc) = Create();
        Seed(doc, Polyline(false, (0, 0), (10, 0), (10, 10)));
        Seed(doc, new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 5), new Point2(8, 5)));
        Type(e, "ANGLE", "5,0", "10,5");
        Assert.Contains("Angle = 90.00°", Last(e), StringComparison.Ordinal);
        Type(e, "ANGLE", "5,0", "4,5");
        Assert.Contains("parallel", Last(e), StringComparison.Ordinal);
        Seed(doc, new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(50, 50), 2));
        Type(e, "ANGLE", "52,50");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
    }

    [Fact]
    public void Angle_vertex_mode()
    {
        var (e, _) = Create();
        Type(e, "ANGLE", "V", "1,1", "2,1", "1,2");
        Assert.Contains("Angle = 90.00°", Last(e), StringComparison.Ordinal);
        Assert.Contains("Counterclockwise from first to second = 90.00°", Last(e), StringComparison.Ordinal);
        Type(e, "ANGLE", "V", "0,0", "0,1", "1,0");
        Assert.Contains("Counterclockwise from first to second = 270.00°", Last(e), StringComparison.Ordinal);
    }

    [Fact]
    public void List_reports_each_selected_object_without_changes()
    {
        var (e, doc) = Create();
        var line = Seed(doc, new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Point2(3, 4)));
        Seed(doc, Polyline(true, (0, 0), (6, 0), (6, 10), (0, 10)));
        var undo = doc.UndoCount;
        e.Selection.Add(doc.State.Entities.Keys);
        var before = e.History.Count;
        Type(e, "LIST");
        Assert.True(e.IsIdle);
        var lines = e.History.Skip(before).Select(m => m.Text).ToList();
        Assert.Contains(lines, t => t.StartsWith("Line", StringComparison.Ordinal) && t.Contains(line.Id.ToString(), StringComparison.Ordinal));
        Assert.Contains(lines, t => t.Contains("Length: 5.0000", StringComparison.Ordinal));
        Assert.Contains(lines, t => t.Contains("Area: 60.0000 m²", StringComparison.Ordinal));
        Assert.Equal(undo, doc.UndoCount);
    }
}
