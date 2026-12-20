using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Model.Tests;

/// <summary>D-045: arc length and ordinate dimensions — values, drawing, transforms and associativity.</summary>
public class MoreDimensionTests
{
    private const double Eps = 1e-9;
    private static readonly Tolerance Tol = Tolerance.Default;
    private static readonly DimStyle Style = new(DimStyleId.Standard, "Standard");

    private static DimensionEntity Dim(DimensionKind kind, Point2 p1, Point2 p2, Point2 p3, Point2 line, double rotation = 0) =>
        new(EntityId.New(), LayerId.Zero, kind, p1, p2, p3, line, Style, LengthUnit.Millimeter) { Rotation = rotation };

    [Fact]
    public void Arc_length_measures_the_counterclockwise_arc_and_shows_the_arc_sign()
    {
        var d = Dim(DimensionKind.ArcLength, new Point2(10, 0), new Point2(0, 10), Point2.Origin, new Point2(9, 9));
        Assert.Null(d.Validate(Tol));
        Assert.Equal(5 * Math.PI, d.Measurement, Eps);
        Assert.Equal("⌒15.71", d.MeasuredText);
        Assert.True(StrokeFont.Contains('⌒'));
        Assert.True(d.Bounds.Contains(new Point2(12.7, 0))); // the dimension arc at radius √162 runs past the arc ends
        Assert.Equal(0, d.DistanceTo(new Point2(Math.Sqrt(162), 0) + new Vector2(0, 0.001)), 1e-2);

        // Reversed ends measure the other way round.
        var other = d with { P1 = d.P2, P2 = d.P1 };
        Assert.Equal(15 * Math.PI, other.Measurement, Eps);

        // A mirror keeps the measured arc (the ends swap so it stays counterclockwise).
        var m = (DimensionEntity)d.Transform(Transform2.Mirror(Point2.Origin, new Point2(1, 0)));
        Assert.Equal(d.Measurement, m.Measurement, Eps);
        Assert.Equal(0, m.P1.X, Eps);
        Assert.Equal(-10, m.P1.Y, Eps);
    }

    [Fact]
    public void Arc_length_validation_needs_two_points_on_one_arc()
    {
        Assert.NotNull(Dim(DimensionKind.ArcLength, new Point2(10, 0), new Point2(0, 12), Point2.Origin, new Point2(9, 9)).Validate(Tol));
        Assert.NotNull(Dim(DimensionKind.ArcLength, new Point2(10, 0), new Point2(10, 0), Point2.Origin, new Point2(9, 9)).Validate(Tol));
        Assert.NotNull(Dim(DimensionKind.ArcLength, Point2.Origin, Point2.Origin, Point2.Origin, new Point2(9, 9)).Validate(Tol));
    }

    [Fact]
    public void Ordinate_measures_x_or_y_from_the_datum_with_a_jogged_leader()
    {
        var x = Dim(DimensionKind.Ordinate, new Point2(30, 20), new Point2(30, 20), Point2.Origin, new Point2(35, 40));
        Assert.Null(x.Validate(Tol));
        Assert.Equal(30, x.Measurement, Eps);
        Assert.Equal("30.00", x.MeasuredText);
        Assert.True(x.Bounds.Contains(new Point2(35, 40)));
        Assert.Equal(0, x.DistanceTo(new Point2(30, 24)), Eps); // the first third of the leader runs straight up from the feature

        var y = x with { Rotation = Math.PI / 2, LinePoint = new Point2(-10, 20) };
        Assert.Equal(20, y.Measurement, Eps);
        Assert.Equal(0, y.DistanceTo(new Point2(0, 20)), Eps); // straight leader, no jog

        // From another datum, and after moving everything the value is unchanged.
        Assert.Equal(25, (x with { P3 = new Point2(5, 5) }).Measurement, Eps);
        var moved = (DimensionEntity)x.Transform(Transform2.Translation(new Vector2(3, 4)));
        Assert.Equal(30, moved.Measurement, Eps); // datum moves too
        var turned = (DimensionEntity)x.Transform(Transform2.Rotation(Math.PI / 2, Point2.Origin));
        Assert.Equal(30, turned.Measurement, Eps);
    }

    [Fact]
    public void Arc_length_and_ordinate_follow_their_sources_in_the_same_transaction()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var arc = new ArcEntity(EntityId.New(), LayerId.Zero, Point2.Origin, 10, 0, Math.PI / 2);
        var line = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(30, 20), new Point2(40, 20));
        var arcDim = Dim(DimensionKind.ArcLength, arc.StartPoint, arc.EndPoint, arc.Center, new Point2(9, 9)) with
        {
            Style = doc.State.CurrentDimStyle,
            Ref1 = new DimRef(arc.Id, DimFeature.Curve),
        };
        var ord = Dim(DimensionKind.Ordinate, line.Start, line.Start, Point2.Origin, new Point2(30, 40)) with
        {
            Style = doc.State.CurrentDimStyle,
            Ref1 = new DimRef(line.Id, DimFeature.Start),
        };
        using (var tx = doc.BeginTransaction("seed"))
        {
            tx.Add(arc);
            tx.Add(line);
            tx.Add(arcDim);
            tx.Add(ord);
            tx.Commit();
        }

        using (var tx = doc.BeginTransaction("edit"))
        {
            tx.Replace(arc with { Radius = 20, Sweep = Math.PI });
            tx.Replace(line with { Start = new Point2(50, 20) });
            tx.Commit();
        }

        var a = (DimensionEntity)doc.State.Entities[arcDim.Id];
        Assert.Equal(20 * Math.PI, a.Measurement, Eps);
        Assert.True(a.IsAssociative);
        Assert.Equal(20 + (Math.Sqrt(162) - 10), a.LinePoint.DistanceTo(Point2.Origin), Eps); // keeps its distance from the arc
        var o = (DimensionEntity)doc.State.Entities[ord.Id];
        Assert.Equal(50, o.Measurement, Eps);
        Assert.Equal(new Point2(50, 40), o.LinePoint);

        using (var tx = doc.BeginTransaction("erase"))
        {
            tx.Remove(arc.Id);
            tx.Commit();
        }

        Assert.True(((DimensionEntity)doc.State.Entities[arcDim.Id]).IsDetached);
    }
}
