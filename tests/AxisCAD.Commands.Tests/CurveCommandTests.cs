using AxisCAD.Commands.Draw;
using AxisCAD.Commands.Edit;
using AxisCAD.Commands.Properties;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>ARC, POLYGON and PLINE arc mode (G-02 shapes through the command engine).</summary>
public class CurveCommandTests
{
    private static (CommandEngine Engine, CadDocument Doc) Create()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        return (new CommandEngine(doc, CommandCatalog.CreateDefault()), doc);
    }

    private static void Type(CommandEngine e, params string[] inputs)
    {
        foreach (var i in inputs)
        {
            e.SubmitText(i);
        }
    }

    [Fact]
    public void Three_point_arc_counterclockwise_and_clockwise()
    {
        var (e, doc) = Create();
        Type(e, "ARC", "10,0", "0,10", "-10,0");
        var a = (ArcEntity)doc.State.Entities.Values.Single();
        Assert.Equal(new Point2(0, 0), a.Center);
        Assert.Equal(10, a.Radius, 12);
        Assert.Equal(0, a.StartAngle, 12);
        Assert.Equal(Math.PI, a.Sweep, 12);

        Type(e, "ARC", "10,0", "0,-10", "-10,0"); // through the bottom: clockwise, stored counterclockwise
        var b = doc.State.Entities.Values.OfType<ArcEntity>().Single(x => x.Id != a.Id);
        Assert.Equal(Math.PI, b.StartAngle, 12);
        Assert.Equal(Math.PI, b.Sweep, 12);
        Assert.True(b.MidPoint.DistanceTo(new Point2(0, -10)) < 1e-9);
    }

    [Fact]
    public void Collinear_points_are_rejected_without_model_change()
    {
        var (e, doc) = Create();
        Type(e, "A", "0,0", "5,0", "10,0");
        Assert.Empty(doc.State.Entities);
        Assert.False(e.IsIdle);
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
    }

    [Fact]
    public void Centre_start_end_arc_with_direction_option()
    {
        var (e, doc) = Create();
        Type(e, "ARC", "C", "0,0", "5,0", "0,20"); // end point only sets the angle
        var a = (ArcEntity)doc.State.Entities.Values.Single();
        Assert.Equal(5, a.Radius);
        Assert.Equal(Math.PI / 2, a.Sweep, 12);

        Type(e, "ARC", "C", "0,0", "5,0", "CW", "0,20"); // clockwise: three quarters going the other way
        var b = doc.State.Entities.Values.OfType<ArcEntity>().Single(x => x.Id != a.Id);
        Assert.Equal(3 * Math.PI / 2, b.Sweep, 12);
        Assert.Equal(Math.PI / 2, b.StartAngle, 12);
    }

    [Fact]
    public void Arc_transforms_rotate_mirror_and_reject_nonuniform_scale()
    {
        var arc = ArcEntity.Create(EntityId.New(), LayerId.Zero, new Arc2(new Point2(0, 0), 2, 0, Math.PI / 2));
        var rotated = (ArcEntity)arc.Transform(Transform2.Rotation(Math.PI / 2, Point2.Origin));
        Assert.Equal(Math.PI / 2, rotated.StartAngle, 12);
        var mirrored = (ArcEntity)arc.Transform(Transform2.Mirror(new Point2(0, 0), new Point2(0, 1)));
        // Quarter from 0° to 90° mirrored across the Y axis becomes 90° to 180°.
        Assert.Equal(Math.PI / 2, mirrored.StartAngle, 12);
        Assert.Equal(Math.PI / 2, mirrored.Sweep, 12);
        Assert.Throws<NotSupportedException>(() => arc.Transform(new Transform2(2, 0, 0, 1, 0, 0)));
    }

    [Fact]
    public void Arc_validation_and_bounds()
    {
        var arc = ArcEntity.Create(EntityId.New(), LayerId.Zero, new Arc2(new Point2(0, 0), 1, -0.1, 0.2));
        Assert.Null(arc.Validate(Tolerance.Default));
        Assert.Equal(1, arc.Bounds.MaxX); // passes through 0°
        Assert.NotNull((arc with { Sweep = Angles.TwoPi }).Validate(Tolerance.Default));
        Assert.NotNull((arc with { StartAngle = -1 }).Validate(Tolerance.Default));
    }

    [Fact]
    public void Arc_grips_and_inspector()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var arc = ArcEntity.Create(EntityId.New(), LayerId.Zero, new Arc2(new Point2(0, 0), 10, 0, Math.PI));
        using (var tx = doc.BeginTransaction("seed"))
        {
            tx.Add(arc);
            tx.Commit();
        }

        Assert.Null(Grips.Apply(arc, 1, new Point2(0, 0))); // midpoint onto the chord: collinear
        var moved = (ArcEntity)Grips.Apply(arc, 3, new Point2(1, 1))!;
        Assert.Equal(new Point2(1, 1), moved.Center);

        Assert.True(PropertyEditor.Apply(doc, [arc.Id], "endAngle", "90").Success);
        var a = (ArcEntity)doc.State.Entities[arc.Id];
        Assert.Equal(Math.PI / 2, a.Sweep, 12);
        Assert.False(PropertyEditor.Apply(doc, [arc.Id], "endAngle", "0").Success);
    }

    [Fact]
    public void Polygon_inscribed_typed_radius_has_horizontal_bottom_edge()
    {
        var (e, doc) = Create();
        Type(e, "POL", "6", "0,0", "", "10");
        var pl = (PolylineEntity)doc.State.Entities.Values.Single();
        Assert.True(pl.IsClosed);
        Assert.Equal(6, pl.Vertices.Length);
        Assert.All(pl.Vertices, v => Assert.Equal(10, v.Position.DistanceTo(Point2.Origin), 9));
        var bottom = pl.Vertices.Select(v => v.Position).OrderBy(p => p.Y).Take(2).ToList();
        Assert.Equal(bottom[0].Y, bottom[1].Y, 9);
        Assert.True(pl.SignedArea > 0); // counterclockwise
    }

    [Fact]
    public void Polygon_circumscribed_square_by_point()
    {
        var (e, doc) = Create();
        Type(e, "POLYGON", "4", "0,0", "C", "5,0"); // edge midpoint at (5,0) -> square 10x10
        var pl = (PolylineEntity)doc.State.Entities.Values.Single();
        Assert.Equal(100, pl.SignedArea!.Value, 9);
        Assert.Equal(10, pl.Bounds.Width, 9);
    }

    [Theory]
    [InlineData("2")]
    [InlineData("3.5")]
    [InlineData("2000")]
    public void Polygon_rejects_bad_side_counts(string sides)
    {
        var (e, doc) = Create();
        Type(e, "POLYGON", sides);
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
        Assert.Empty(doc.State.Entities);
    }

    [Fact]
    public void Pline_arc_mode_is_tangent_continuous()
    {
        var (e, doc) = Create();
        // Line east 10, then a tangent arc ending 10 above: a semicircle of radius 5 turning left.
        Type(e, "PL", "0,0", "10,0", "A", "10,10", "L", "0,10", "");
        var pl = (PolylineEntity)doc.State.Entities.Values.Single();
        Assert.Equal(4, pl.Vertices.Length);
        Assert.Equal(0, pl.Vertices[0].Bulge);
        Assert.Equal(1, pl.Vertices[1].Bulge, 12); // semicircle, counterclockwise
        Assert.Equal(0, pl.Vertices[2].Bulge);
        Assert.Equal(20 + (5 * Math.PI), pl.Length, 9);
    }

    [Fact]
    public void Pline_arc_close_and_undo()
    {
        var (e, doc) = Create();
        Type(e, "PL", "0,0", "10,0", "A", "10,10", "U", "10,10", "L", "0,10", "A", "C");
        var pl = (PolylineEntity)doc.State.Entities.Values.Single();
        Assert.True(pl.IsClosed);
        Assert.Equal(4, pl.Vertices.Length);
        Assert.Equal(1, pl.Vertices[1].Bulge, 12);
        Assert.NotEqual(0, pl.Vertices[3].Bulge); // closing segment is an arc
    }

    [Fact]
    public void Pline_arc_rejects_point_straight_behind()
    {
        var (e, doc) = Create();
        Type(e, "PL", "0,0", "10,0", "A", "5,0");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
        Type(e, "");
        var pl = (PolylineEntity)doc.State.Entities.Values.Single();
        Assert.Equal(2, pl.Vertices.Length);
    }

    [Fact]
    public void Three_point_arc_far_from_origin()
    {
        var o = 1e6;
        Assert.True(Arc2.TryFromThreePoints(new Point2(o + 10, o), new Point2(o, o + 10), new Point2(o - 10, o), 1e-9, out var arc));
        Assert.Equal(o, arc.Center.X, 1e-6);
        Assert.Equal(10, arc.Radius, 1e-6);
        Assert.False(Arc2.TryFromThreePoints(new Point2(o, o), new Point2(o + 1, o + 1e-12), new Point2(o + 2, o), 1e-9, out _));
    }

    [Fact]
    public void Polygon_vertices_helper_count()
    {
        Assert.Equal(5, PolygonCommand.Vertices(Point2.Origin, 5, 1, true, 0).Count);
    }
}
