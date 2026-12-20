using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Model.Tests;

/// <summary>Construction lines and rays (XLINE/RAY): geometry, no extents, spatial queries.</summary>
public class ConstructionLineTests
{
    private static readonly Tolerance Tol = Tolerance.Default;

    private static ConstructionLineEntity XLine(Point2 b, double angleDeg, bool ray = false) =>
        new(EntityId.New(), LayerId.Zero, b, Vector2.FromPolar(1, Angles.DegreesToRadians(angleDeg)), ray);

    [Fact]
    public void Distance_is_to_the_infinite_line_or_from_behind_a_ray_to_its_start()
    {
        var x = XLine(new Point2(0, 0), 0);
        Assert.Equal(5, x.DistanceTo(new Point2(-1e6, 5)), 9);
        var r = XLine(new Point2(0, 0), 0, ray: true);
        Assert.Equal(5, r.DistanceTo(new Point2(1e6, 5)), 9);
        Assert.Equal(5, r.DistanceTo(new Point2(-3, 4)), 9);
    }

    [Fact]
    public void Clipping_and_crossing_respect_the_ray_start()
    {
        var box = new Bounds2(-10, -10, 10, 10);
        var x = XLine(new Point2(100, 0), 0);
        var (from, to) = x.ClipTo(box)!.Value;
        Assert.Equal(new Point2(-10, 0), from);
        Assert.Equal(new Point2(10, 0), to);
        Assert.True(XLine(new Point2(100, 0), 0, ray: false).Crosses(box, Tol));
        Assert.False(XLine(new Point2(100, 0), 0, ray: true).Crosses(box, Tol)); // points away from the box
        Assert.True(XLine(new Point2(100, 0), 180, ray: true).Crosses(box, Tol));
        Assert.False(XLine(new Point2(0, 50), 0).Crosses(box, Tol));
        Assert.False(x.IsInside(new Bounds2(-1e12, -1e12, 1e12, 1e12)));
    }

    [Fact]
    public void Construction_lines_add_no_extents_but_are_found_by_every_query_they_cross()
    {
        var line = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Point2(10, 10));
        var x = XLine(new Point2(5000, 5000), 45);
        var doc = new CadDocument(LengthUnit.Millimeter);
        using (var tx = doc.BeginTransaction("seed"))
        {
            tx.Add(line);
            tx.Add(x);
            tx.Commit();
        }

        Assert.Equal(new Bounds2(0, 0, 10, 10), doc.State.Extents);
        var index = SpatialIndex.For(doc.State);
        Assert.Equal([line.Id, x.Id], index.Query(new Bounds2(1, 0, 2, 3)).Select(e => e.Id)); // draw order kept
        Assert.Equal([x.Id], index.Query(new Bounds2(-1e7, -1e7 - 1, -1e7 + 1, -1e7 + 1)).Select(e => e.Id));
        Assert.Empty(index.Query(new Bounds2(100, 0, 110, 5)));
    }

    [Fact]
    public void Transform_keeps_a_unit_direction_and_validation_rejects_bad_directions()
    {
        var x = XLine(new Point2(1, 2), 30);
        var t = (ConstructionLineEntity)x.Transform(Transform2.Rotation(Math.PI / 2, Point2.Origin).Then(Transform2.Scaling(3, Point2.Origin)));
        Assert.Equal(1, t.Direction.Length, 12);
        Assert.Equal(Angles.DegreesToRadians(120), t.Direction.Angle, 12);
        Assert.Null(t.Validate(Tol));
        Assert.NotNull((x with { Direction = new Vector2(2, 0) }).Validate(Tol));
        Assert.NotNull((x with { Base = new Point2(double.NaN, 0) }).Validate(Tol));
        Assert.Null(ConstructionLineEntity.Through(EntityId.New(), LayerId.Zero, new Point2(1, 1), new Point2(1, 1), false, Tol.Linear));
    }
}