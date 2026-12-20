using AxisCAD.Geometry;

namespace AxisCAD.Model.Tests;

/// <summary>ANN-02: measurement, drawn geometry, associativity (follow, detach, undo) and style cascade.</summary>
public class DimensionTests
{
    private const double Eps = 1e-9;

    private static CadDocument Doc() => new(LengthUnit.Meter);

    private static T Add<T>(CadDocument doc, T e) where T : Entity
    {
        using var tx = doc.BeginTransaction("add");
        tx.Add(e);
        tx.Commit();
        return e;
    }

    private static DimensionEntity Dim(CadDocument doc, DimensionKind kind, Point2 p1, Point2 p2, Point2 p3, Point2 line) =>
        new(EntityId.New(), LayerId.Zero, kind, p1, p2, p3, line, doc.State.CurrentDimStyle, doc.State.Units);

    [Fact]
    public void Linear_aligned_radius_diameter_measure_their_points()
    {
        var doc = Doc();
        var a = new Point2(0, 0);
        var b = new Point2(30, 20);
        Assert.Equal(30, (Dim(doc, DimensionKind.Linear, a, b, a, new Point2(0, -5)) with { Rotation = 0 }).Measurement, Eps);
        Assert.Equal(20, (Dim(doc, DimensionKind.Linear, a, b, a, new Point2(-5, 0)) with { Rotation = Math.PI / 2 }).Measurement, Eps);
        Assert.Equal(Math.Sqrt(1300), Dim(doc, DimensionKind.Aligned, a, b, a, new Point2(0, 5)).Measurement, Eps);
        Assert.Equal(5, Dim(doc, DimensionKind.Radius, new Point2(13, 4), default, new Point2(10, 0), new Point2(20, 0)).Measurement, Eps);
        var dia = Dim(doc, DimensionKind.Diameter, new Point2(13, 4), default, new Point2(10, 0), new Point2(20, 0));
        Assert.Equal(10, dia.Measurement, Eps);
        Assert.Equal("⌀10.00", dia.MeasuredText);
        Assert.Equal("30.00", (Dim(doc, DimensionKind.Linear, a, b, a, new Point2(0, -5)) with { Rotation = 0 }).DisplayText);
    }

    [Theory]
    [InlineData(5, 1, 45)]     // between the two rays
    [InlineData(-5, 1, 135)]   // between -x and the 45° line
    [InlineData(-5, -1, 45)]   // opposite sector
    [InlineData(1, -5, 135)]
    public void Angular_measures_the_sector_of_the_arc_location(double lx, double ly, double expectedDegrees)
    {
        var doc = Doc();
        var d = Dim(doc, DimensionKind.Angular, new Point2(10, 0), new Point2(10, 10), Point2.Origin, new Point2(lx, ly));
        Assert.Equal(expectedDegrees, Angles.RadiansToDegrees(d.Measurement), 1e-9);
    }

    [Fact]
    public void Override_text_replaces_or_wraps_the_value()
    {
        var doc = Doc();
        var d = Dim(doc, DimensionKind.Aligned, Point2.Origin, new Point2(6, 0), Point2.Origin, new Point2(3, 1));
        Assert.Equal("6.00", d.DisplayText);
        Assert.Equal("FRONTAGE 6.00 m", (d with { Override = "FRONTAGE <> m" }).DisplayText);
        Assert.Equal("TYP.", (d with { Override = "TYP." }).DisplayText);
    }

    [Fact]
    public void Drawn_geometry_has_extension_lines_arrows_and_text_near_the_line()
    {
        var doc = Doc();
        var d = Dim(doc, DimensionKind.Aligned, Point2.Origin, new Point2(6, 0), Point2.Origin, new Point2(3, 2));
        var parts = d.Display().ToList();
        Assert.Equal(2, parts.OfType<FillPart>().Count()); // closed arrows
        Assert.True(parts.OfType<StrokePart>().Count() > 3);
        Assert.Equal(0, d.DistanceTo(new Point2(1, 2)), 1e-9);  // on the dimension line
        Assert.True(d.DistanceTo(new Point2(3, -5)) > 4);
        Assert.True(d.Bounds.Contains(new Point2(3, 2.3)));       // text sits above the line
        Assert.True(d.Crosses(new Bounds2(2.9, 1.9, 3.1, 2.1), Tolerance.Default));
        Assert.True(d.IsInside(d.Bounds.Inflate(0.01)));
    }

    [Fact]
    public void Dimension_follows_its_line_and_undo_restores_both()
    {
        var doc = Doc();
        var line = Add(doc, new LineEntity(EntityId.New(), LayerId.Zero, Point2.Origin, new Point2(6, 0)));
        var d = Add(doc, Dim(doc, DimensionKind.Aligned, line.Start, line.End, line.Start, new Point2(3, 1)) with
        {
            Ref1 = new DimRef(line.Id, DimFeature.Start),
            Ref2 = new DimRef(line.Id, DimFeature.End),
        });
        var undo = doc.UndoCount;
        using (var tx = doc.BeginTransaction("lengthen"))
        {
            tx.Replace(line with { End = new Point2(10, 0) });
            tx.Commit();
        }

        var after = (DimensionEntity)doc.State.Entities[d.Id];
        Assert.Equal(10, after.Measurement, Eps);
        Assert.Equal(1, after.LinePoint.Y, Eps); // same offset from the line
        Assert.True(after.IsAssociative);
        Assert.Equal(undo + 1, doc.UndoCount);
        Assert.True(doc.Undo());
        Assert.Equal(6, ((DimensionEntity)doc.State.Entities[d.Id]).Measurement, Eps);
    }

    [Fact]
    public void Erasing_the_source_detaches_without_changing_the_measurement()
    {
        var doc = Doc();
        var line = Add(doc, new LineEntity(EntityId.New(), LayerId.Zero, Point2.Origin, new Point2(6, 0)));
        var d = Add(doc, Dim(doc, DimensionKind.Aligned, line.Start, line.End, line.Start, new Point2(3, 1)) with
        {
            Ref1 = new DimRef(line.Id, DimFeature.Start),
            Ref2 = new DimRef(line.Id, DimFeature.End),
        });
        using (var tx = doc.BeginTransaction("erase"))
        {
            tx.Remove(line.Id);
            tx.Commit();
        }

        var after = (DimensionEntity)doc.State.Entities[d.Id];
        Assert.True(after.IsDetached);
        Assert.False(after.IsAssociative);
        Assert.Equal(6, after.Measurement, Eps);
        Assert.True(doc.Undo());
        Assert.True(((DimensionEntity)doc.State.Entities[d.Id]).IsAssociative);
    }

    [Fact]
    public void Radius_dimension_follows_circle_and_angular_follows_rotated_line()
    {
        var doc = Doc();
        var circle = Add(doc, new CircleEntity(EntityId.New(), LayerId.Zero, Point2.Origin, 2));
        var r = Add(doc, Dim(doc, DimensionKind.Radius, new Point2(2, 0), new Point2(2, 0), Point2.Origin, new Point2(1, 0))
            with { Ref1 = new DimRef(circle.Id, DimFeature.Curve) });
        var l1 = Add(doc, new LineEntity(EntityId.New(), LayerId.Zero, Point2.Origin, new Point2(10, 0)));
        var l2 = Add(doc, new LineEntity(EntityId.New(), LayerId.Zero, Point2.Origin, new Point2(10, 10)));
        var ang = Add(doc, Dim(doc, DimensionKind.Angular, new Point2(10, 0), new Point2(10, 10), Point2.Origin, new Point2(5, 1)) with
        {
            Ref1 = new DimRef(l1.Id, DimFeature.Segment),
            Ref2 = new DimRef(l2.Id, DimFeature.Segment),
        });
        using (var tx = doc.BeginTransaction("edit"))
        {
            tx.Replace(circle with { Radius = 3, Center = new Point2(1, 1) });
            tx.Replace(l2 with { End = new Point2(0, 10) }); // now 90°
            tx.Commit();
        }

        var rr = (DimensionEntity)doc.State.Entities[r.Id];
        Assert.Equal(3, rr.Measurement, Eps);
        Assert.Equal(new Point2(1, 1), rr.P3);
        Assert.Equal(90, Angles.RadiansToDegrees(((DimensionEntity)doc.State.Entities[ang.Id]).Measurement), 1e-9);

        using (var tx = doc.BeginTransaction("parallel"))
        {
            tx.Replace(l2 with { Start = new Point2(0, 5), End = new Point2(10, 5) });
            tx.Commit();
        }

        Assert.True(((DimensionEntity)doc.State.Entities[ang.Id]).IsDetached); // parallel lines have no vertex
    }

    [Fact]
    public void Style_change_updates_dimensions_and_validation_rejects_stale_styles()
    {
        var doc = Doc();
        var d = Add(doc, Dim(doc, DimensionKind.Aligned, Point2.Origin, new Point2(6, 0), Point2.Origin, new Point2(3, 1)));
        Assert.True(DimStyleEdits.Modify(doc, doc.State.CurrentDimStyle with { Precision = 3 }).Success);
        Assert.Equal("6.000", ((DimensionEntity)doc.State.Entities[d.Id]).DisplayText);
        using var tx = doc.BeginTransaction("stale");
        tx.Add(d with { Id = EntityId.New(), Style = d.Style with { Precision = 1 } });
        Assert.Throws<TransactionException>(tx.Commit);
    }

    [Fact]
    public void Imperial_dimensions_use_feet_and_inches()
    {
        var doc = new CadDocument(LengthUnit.Inch);
        var d = Dim(doc, DimensionKind.Aligned, Point2.Origin, new Point2(150.5, 0), Point2.Origin, new Point2(0, 12));
        Assert.Equal("12'-6 1/2\"", d.DisplayText);
        Assert.Equal(ArrowKind.Tick, d.Style.Arrow);
    }

    [Fact]
    public void Finding_point_features_for_associativity()
    {
        var doc = Doc();
        var pl = Add(doc, new PolylineEntity(EntityId.New(), LayerId.Zero,
            [new(new Point2(0, 0)), new(new Point2(6, 0)), new(new Point2(6, 10))], false));
        var r = Associativity.FindPointFeature(doc.State, new Point2(6, 0), 1e-7);
        Assert.Equal(new DimRef(pl.Id, DimFeature.Vertex, 1), r);
        Assert.Null(Associativity.FindPointFeature(doc.State, new Point2(3, 3), 1e-7));
    }
}
