using AxisCAD.Geometry;

namespace AxisCAD.Model.Tests;

/// <summary>ANN-03 model rules: region area with holes, boundary validation, clipped pattern lines, associativity.</summary>
public class HatchTests
{
    private const double Eps = 1e-6;
    private static readonly Tolerance Tol = Tolerance.Default;

    private static PolylineEntity Rect(double x0, double y0, double x1, double y1) =>
        new(EntityId.New(), LayerId.Zero, [new(new Point2(x0, y0)), new(new Point2(x1, y0)), new(new Point2(x1, y1)), new(new Point2(x0, y1))], true);

    private static HatchLoop Loop(Entity e) => HatchGeometry.LoopFrom(e, out _)!;

    private static HatchPattern Lines(double angle, double spacing) => new(HatchPatternKind.Lines, angle, spacing, 1, Point2.Origin);

    [Fact]
    public void Area_subtracts_islands_and_counts_nested_islands_again()
    {
        var outer = Rect(0, 0, 10, 10);
        var hole = new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(5, 5), 3);
        var inner = Rect(4, 4, 6, 6);
        var h = new HatchEntity(EntityId.New(), LayerId.Zero, [Loop(outer), Loop(hole), Loop(inner)], HatchPattern.Solid);
        Assert.Null(h.Validate(Tol));
        Assert.Equal(100 - (Math.PI * 9) + 4, h.Area, Eps);
        Assert.Equal(0, h.DistanceTo(new Point2(1, 1)));
        Assert.True(h.DistanceTo(new Point2(5, 7)) > 0); // inside the hole
        Assert.Equal(0, h.DistanceTo(new Point2(5, 5)));  // inside the island in the hole
    }

    [Fact]
    public void Bulged_and_elliptical_boundaries_have_exact_area()
    {
        // A 2×2 square with a semicircular bulge on its right side (radius 1).
        var pl = new PolylineEntity(EntityId.New(), LayerId.Zero,
            [new(new Point2(0, 0)), new(new Point2(2, 0), 1), new(new Point2(2, 2)), new(new Point2(0, 2))], true);
        var h1 = new HatchEntity(EntityId.New(), LayerId.Zero, [Loop(pl)], HatchPattern.Solid);
        Assert.Null(h1.Validate(Tol));
        Assert.Equal(4 + (Math.PI / 2), h1.Area, Eps);
        var el = new EllipseEntity(EntityId.New(), LayerId.Zero, new Point2(3, 1), new Vector2(4, 0), 0.5, 1.0, Angles.TwoPi);
        var h2 = new HatchEntity(EntityId.New(), LayerId.Zero, [Loop(el)], HatchPattern.Solid);
        Assert.Equal(Math.PI * 4 * 2, h2.Area, Eps);
    }

    [Fact]
    public void Invalid_boundaries_are_refused()
    {
        var bowtie = new PolylineEntity(EntityId.New(), LayerId.Zero,
            [new(new Point2(0, 0)), new(new Point2(4, 4)), new(new Point2(4, 0)), new(new Point2(0, 4))], true);
        Assert.Contains("crosses itself", new HatchEntity(EntityId.New(), LayerId.Zero, [Loop(bowtie)], HatchPattern.Solid).Validate(Tol), StringComparison.Ordinal);

        var crossing = new HatchEntity(EntityId.New(), LayerId.Zero, [Loop(Rect(0, 0, 4, 4)), Loop(Rect(2, 2, 6, 6))], HatchPattern.Solid);
        Assert.Contains("cross or touch", crossing.Validate(Tol), StringComparison.Ordinal);

        var touching = new HatchEntity(EntityId.New(), LayerId.Zero, [Loop(Rect(0, 0, 4, 4)), Loop(Rect(0, 1, 2, 2))], HatchPattern.Solid);
        Assert.Contains("cross or touch", touching.Validate(Tol), StringComparison.Ordinal);

        Assert.Null(HatchGeometry.LoopFrom(new PolylineEntity(EntityId.New(), LayerId.Zero, [new(new Point2(0, 0)), new(new Point2(1, 0)), new(new Point2(1, 1))], false), out var open));
        Assert.Contains("open polyline", open, StringComparison.Ordinal);
        Assert.Null(HatchGeometry.LoopFrom(new LineEntity(EntityId.New(), LayerId.Zero, Point2.Origin, new Point2(1, 0)), out _));

        var dense = new HatchEntity(EntityId.New(), LayerId.Zero, [Loop(Rect(0, 0, 1000, 1000))], Lines(0, 0.01));
        Assert.Contains("spacing is too small", dense.Validate(Tol), StringComparison.Ordinal);
    }

    [Fact]
    public void Pattern_lines_are_clipped_to_the_region_and_skip_islands()
    {
        var h = new HatchEntity(EntityId.New(), LayerId.Zero, [Loop(Rect(0, 0, 10, 10)), Loop(Rect(3.5, 3.5, 6.5, 6.5))], Lines(0, 1));
        var all = h.Display().OfType<StrokePart>().Select(p => p.Points).ToList();
        Assert.All(all, l => Assert.All(l, p => Assert.InRange(p.X, -Eps, 10 + Eps)));

        // Interior horizontal lines y = 1..9; y = 4, 5 and 6 are split by the island (lines on the edges are not counted).
        var lines = all.Where(l => l[0].Y is > Eps and < 10 - Eps).ToList();
        Assert.Equal(9 + 3, lines.Count);
        var at5 = lines.Where(l => Math.Abs(l[0].Y - 5) < Eps).OrderBy(l => Math.Min(l[0].X, l[1].X)).ToList();
        Assert.Equal(2, at5.Count);
        Assert.Equal(3.5, Math.Max(at5[0][0].X, at5[0][1].X), Eps);
        Assert.Equal(6.5, Math.Min(at5[1][0].X, at5[1][1].X), Eps);
        var total = lines.Sum(l => l[0].DistanceTo(l[1]));
        Assert.Equal((9 * 10) - (3 * 3), total, Eps);
    }

    [Fact]
    public void Lines_through_a_vertex_of_a_diamond_stay_inside()
    {
        var diamond = new PolylineEntity(EntityId.New(), LayerId.Zero,
            [new(new Point2(0, -5)), new(new Point2(5, 0)), new(new Point2(0, 5)), new(new Point2(-5, 0))], true);
        var h = new HatchEntity(EntityId.New(), LayerId.Zero, [Loop(diamond)], Lines(0, 1));
        var lines = h.Display().OfType<StrokePart>().Select(p => p.Points).ToList();
        Assert.NotEmpty(lines);
        foreach (var l in lines)
        {
            foreach (var p in l)
            {
                Assert.True(Math.Abs(p.X) + Math.Abs(p.Y) <= 5 + Eps, $"{p} is outside");
            }
        }

        // The line y = 0 passes through the left and right vertices and spans the full width.
        Assert.Contains(lines, l => Math.Abs(l[0].Y) < Eps && Math.Abs(l[0].DistanceTo(l[1]) - 10) < Eps);
    }

    [Fact]
    public void Cross_pattern_adds_the_perpendicular_family()
    {
        var single = new HatchEntity(EntityId.New(), LayerId.Zero, [Loop(Rect(0, 0, 10, 10))], Lines(0, 2.5));
        var cross = single with { Pattern = single.Pattern with { Kind = HatchPatternKind.Cross } };
        Assert.Equal(2 * single.Display().Count(), cross.Display().Count());
        Assert.Single(single with { Pattern = HatchPattern.Solid } is var s ? s.Display().OfType<FillPart>() : []);
    }

    [Fact]
    public void Associative_hatch_follows_its_boundary_and_detaches_when_it_is_erased()
    {
        var doc = new CadDocument(LengthUnit.Meter);
        var outer = Rect(0, 0, 10, 10);
        var hole = new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(5, 5), 2);
        var hatch = new HatchEntity(EntityId.New(), LayerId.Zero, [Loop(outer), Loop(hole)], HatchPattern.Solid) { Boundaries = [outer.Id, hole.Id] };
        using (var tx = doc.BeginTransaction("seed"))
        {
            tx.Add(outer);
            tx.Add(hole);
            tx.Add(hatch);
            tx.Commit();
        }

        using (var tx = doc.BeginTransaction("grow"))
        {
            tx.Replace(hole with { Radius = 3 });
            tx.Commit();
        }

        var h = (HatchEntity)doc.State.Entities[hatch.Id];
        Assert.True(h.IsAssociative);
        Assert.Equal(100 - (Math.PI * 9), h.Area, Eps);

        // An edit that would make the region invalid (island crossing the outer boundary) detaches instead of failing.
        using (var tx = doc.BeginTransaction("too big"))
        {
            tx.Replace(hole with { Radius = 6 });
            tx.Commit();
        }

        h = (HatchEntity)doc.State.Entities[hatch.Id];
        Assert.True(h.IsDetached);
        Assert.Equal(100 - (Math.PI * 9), h.Area, Eps);

        Assert.True(doc.Undo());
        Assert.True(((HatchEntity)doc.State.Entities[hatch.Id]).IsAssociative);

        using (var tx = doc.BeginTransaction("erase"))
        {
            tx.Remove(outer.Id);
            tx.Commit();
        }

        Assert.True(((HatchEntity)doc.State.Entities[hatch.Id]).IsDetached);
    }

    [Fact]
    public void Moving_the_hatch_alone_detaches_it_and_moving_both_keeps_it()
    {
        var doc = new CadDocument(LengthUnit.Meter);
        var outer = Rect(0, 0, 10, 10);
        var hatch = new HatchEntity(EntityId.New(), LayerId.Zero, [Loop(outer)], Lines(0, 1)) { Boundaries = [outer.Id] };
        using (var tx = doc.BeginTransaction("seed"))
        {
            tx.Add(outer);
            tx.Add(hatch);
            tx.Commit();
        }

        var move = Transform2.Translation(new Vector2(20, 0));
        using (var tx = doc.BeginTransaction("both"))
        {
            tx.Replace(outer.Transform(move));
            tx.Replace(hatch.Transform(move));
            tx.Commit();
        }

        var h = (HatchEntity)doc.State.Entities[hatch.Id];
        Assert.True(h.IsAssociative);
        Assert.Equal(new Point2(20, 0), h.Pattern.Origin);

        using (var tx = doc.BeginTransaction("alone"))
        {
            tx.Replace(h.Transform(move));
            tx.Commit();
        }

        Assert.True(((HatchEntity)doc.State.Entities[hatch.Id]).IsDetached);
    }

    [Fact]
    public void Transform_scales_spacing_and_turns_the_angle()
    {
        var h = new HatchEntity(EntityId.New(), LayerId.Zero, [Loop(Rect(0, 0, 10, 10))], Lines(0, 1));
        var t = (HatchEntity)h.Transform(Transform2.Scaling(2, Point2.Origin).Then(Transform2.Rotation(Math.PI / 2, Point2.Origin)));
        Assert.Equal(2, t.Pattern.Spacing, Eps);
        Assert.Equal(Math.PI / 2, t.Pattern.Angle, Eps);
        Assert.Equal(400, t.Area, Eps);
        Assert.Throws<NotSupportedException>(() => h.Transform(new Transform2(2, 0, 0, 1, 0, 0)));
    }
}
