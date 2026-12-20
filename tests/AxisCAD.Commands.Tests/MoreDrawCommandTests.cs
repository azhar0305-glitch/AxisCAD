using AxisCAD.Commands.Edit;
using AxisCAD.Commands.Input;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>D-046 through the command engine: SPLINE, DONUT, REVCLOUD, WIPEOUT and LENGTHEN, with grips, stretch and explode.</summary>
public class MoreDrawCommandTests
{
    private const double Eps = 1e-9;

    private static (CommandEngine Engine, CadDocument Doc) Create(params Entity[] seed)
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        if (seed.Length > 0)
        {
            using var tx = doc.BeginTransaction("seed");
            foreach (var s in seed)
            {
                tx.Add(s);
            }

            tx.Commit();
        }

        return (new CommandEngine(doc, CommandCatalog.CreateDefault()) { PickRadius = 0.5 }, doc);
    }

    private static void Type(CommandEngine e, params string[] inputs)
    {
        foreach (var i in inputs)
        {
            e.SubmitText(i);
        }
    }

    private static T Single<T>(CadDocument doc) => Assert.Single(doc.State.Entities.Values.OfType<T>());

    [Fact]
    public void Spline_through_points_with_undo_and_close()
    {
        var (e, doc) = Create();
        Type(e, "SPL", "0,0", "10,10", "99,99", "U", "20,0", "30,10");
        e.Enter();
        var s = Single<SplineEntity>(doc);
        Assert.Equal([new Point2(0, 0), new Point2(10, 10), new Point2(20, 0), new Point2(30, 10)], s.FitPoints);
        Type(e, "U");
        Assert.Empty(doc.State.Entities);

        Type(e, "SPLINE", "0,0", "10,0", "10,10", "C");
        Assert.True(Single<SplineEntity>(doc).IsClosed);
        Assert.True(e.IsIdle);
    }

    [Fact]
    public void Spline_by_control_vertices()
    {
        var (e, doc) = Create();
        Type(e, "SPL", "M", "CV", "0,0", "10,10", "20,0", "30,10");
        e.Enter();
        var s = Single<SplineEntity>(doc);
        Assert.Empty(s.FitPoints);
        Assert.Equal(4, s.ControlPoints.Length);
        Assert.Equal(new Point2(30, 10), s.EndPoint);
    }

    [Fact]
    public void Spline_grips_stretch_explode_and_snaps()
    {
        var s = SplineFit.ThroughPoints(EntityId.New(), LayerId.Zero, [new(0, 0), new(10, 10), new(20, 0)], closed: false)!;
        Assert.Equal(3, Grips.For(s).Count);
        var moved = (SplineEntity)Grips.Apply(s, 1, new Point2(10, 20))!;
        Assert.Equal(new Point2(10, 20), moved.FitPoints[1]);
        Assert.True(moved.DistanceTo(new Point2(10, 20)) < 1e-9);

        var cv = SplineFit.FromControlVertices(EntityId.New(), LayerId.Zero, [new(0, 0), new(10, 10), new(20, 0), new(30, 10)], closed: true)!;
        Assert.Equal(4, Grips.For(cv).Count); // the periodic copies share grips
        var cvMoved = (SplineEntity)Grips.Apply(cv, 0, new Point2(-5, 0))!;
        Assert.True(cvMoved.IsClosed);
        Assert.Equal(new Point2(-5, 0), cvMoved.ControlPoints[^cv.Degree]);

        var stretched = (SplineEntity)RestructureGeometry.Stretch(s, Bounds2.FromPoints(new(15, -1), new(25, 1)), new Vector2(5, 0))!;
        Assert.Equal(new Point2(25, 0), stretched.EndPoint);

        var pieces = RestructureGeometry.Explode(s)!;
        var pl = Assert.IsType<PolylineEntity>(Assert.Single(pieces));
        Assert.Equal(s.Points.Count, pl.Vertices.Length);

        var (e, doc) = Create(s);
        var snap = ObjectSnapper.Find(doc.State, new Point2(20.2, 0.1), 1, ObjectSnapModes.Endpoint | ObjectSnapModes.Midpoint, null, Tolerance.Default);
        Assert.Equal(new Point2(20, 0), snap!.Value.Point);
        Assert.Null(ObjectSnapper.Find(doc.State, s.Points[3], 0.01, ObjectSnapModes.Endpoint, null, Tolerance.Default)); // no endpoints along the curve
    }

    [Fact]
    public void Donut_makes_solid_rings_until_enter()
    {
        var (e, doc) = Create();
        Type(e, "DO", "4", "10", "0,0", "20,0");
        e.Enter();
        var rings = doc.State.Entities.Values.OfType<HatchEntity>().ToList();
        Assert.Equal(2, rings.Count);
        Assert.All(rings, h => Assert.Equal(HatchPatternKind.Solid, h.Pattern.Kind));
        Assert.Equal(Math.PI * (25 - 4), rings[0].Area, 1e-6);
        Type(e, "U");
        Assert.Single(doc.State.Entities); // one undo step each

        Type(e, "DONUT", "0", "6", "50,50");
        e.Enter();
        Assert.Contains(doc.State.Entities.Values.OfType<HatchEntity>(), h => Math.Abs(h.Area - (9 * Math.PI)) < 1e-6);

        Type(e, "DO", "10", "5"); // outside must exceed inside
        Assert.False(e.IsIdle);
    }

    [Fact]
    public void Revcloud_bulges_outward_around_a_rectangle_and_replaces_an_object()
    {
        var (e, doc) = Create();
        Type(e, "REVCLOUD", "A", "2", "0,0", "10,6");
        var cloud = Single<PolylineEntity>(doc);
        Assert.True(cloud.IsClosed);
        Assert.Equal(16, cloud.Vertices.Length); // 5 + 3 + 5 + 3 chords of 2
        Assert.True(Math.Abs(cloud.SignedArea!.Value) > 60); // the arcs add area outside the rectangle
        Assert.All(cloud.Vertices, v => Assert.True(v.Bulge > 0));

        var circle = new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(50, 50), 10);
        var (e2, doc2) = Create(circle);
        Type(e2, "REVCLOUD", "O", "60,50");
        var replaced = Assert.IsType<PolylineEntity>(Assert.Single(doc2.State.Entities.Values));
        Assert.Equal(circle.Id, replaced.Id);
        Assert.True(Math.Abs(replaced.SignedArea!.Value) > Math.PI * 100);
        Type(e2, "U");
        Assert.IsType<CircleEntity>(Assert.Single(doc2.State.Entities.Values));
    }

    [Fact]
    public void Wipeout_from_points_from_a_polyline_and_frames()
    {
        var (e, doc) = Create();
        Type(e, "WIPEOUT", "0,0", "10,0", "10,5");
        e.Enter();
        var w = Single<WipeoutEntity>(doc);
        Assert.Equal(3, w.Vertices.Length);
        Assert.True(w.ShowFrame);

        Type(e, "WIPEOUT", "F", "OFF");
        Assert.False(Single<WipeoutEntity>(doc).ShowFrame);

        var pl = new PolylineEntity(EntityId.New(), LayerId.Zero, [new(new Point2(20, 0)), new(new Point2(30, 0)), new(new Point2(30, 5))], isClosed: true);
        var (e2, doc2) = Create(pl);
        Type(e2, "WIPEOUT", "P", "25,0", "Y");
        Assert.IsType<WipeoutEntity>(Assert.Single(doc2.State.Entities.Values)); // the polyline is erased in the same step
        Type(e2, "U");
        Assert.IsType<PolylineEntity>(Assert.Single(doc2.State.Entities.Values));
    }

    [Fact]
    public void Lengthen_by_delta_percent_total_and_dynamic()
    {
        var line = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Point2(10, 0));
        var arc = new ArcEntity(EntityId.New(), LayerId.Zero, new Point2(0, 50), 10, 0, Math.PI / 2);
        var pl = new PolylineEntity(EntityId.New(), LayerId.Zero, [new(new Point2(0, 100)), new(new Point2(10, 100), 1), new(new Point2(20, 100))], isClosed: false);
        var (e, doc) = Create(line, arc, pl);
        LineEntity L() => (LineEntity)doc.State.Entities[line.Id];

        Type(e, "LEN", "9,0"); // measure only
        Assert.Equal(line, L());
        Type(e, "DE", "5", "9,0");
        Assert.Equal(new Point2(15, 0), L().End);
        Type(e, "1,0"); // the start end
        Assert.Equal(new Point2(-5, 0), L().Start);
        e.Enter();

        Type(e, "LENGTHEN", "P", "50", "0,60");
        Assert.Equal(Math.PI / 4, ((ArcEntity)doc.State.Entities[arc.Id]).Sweep, Eps);
        Assert.Equal(0, ((ArcEntity)doc.State.Entities[arc.Id]).StartAngle, Eps); // the end nearer the pick moved
        e.Enter();

        // Total on the polyline: its end arc (a semicircle of radius 5) keeps its radius.
        var before = ((PolylineEntity)doc.State.Entities[pl.Id]).Length;
        Type(e, "LEN", "T", (before + 2).ToString(System.Globalization.CultureInfo.InvariantCulture), "20,100");
        Assert.Equal(before + 2, ((PolylineEntity)doc.State.Entities[pl.Id]).Length, 1e-9);
        e.Enter();

        Type(e, "LEN", "DY", "15,0", "30,3");
        Assert.Equal(new Point2(30, 0), L().End);
        e.Enter();

        Type(e, "LEN", "DE", "-100", "14,0"); // would remove the whole line
        Assert.Equal(new Point2(30, 0), L().End);
    }
}
