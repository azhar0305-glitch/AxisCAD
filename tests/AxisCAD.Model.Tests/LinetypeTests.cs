using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Model.Tests;

/// <summary>LAY-02 linetype patterns and dashing.</summary>
public class LinetypeTests
{
    private static readonly double[] Dashed = [12, -6];

    private static List<Curve2> Dash(IReadOnlyList<Curve2> chain, IReadOnlyList<double> pattern, Bounds2? clip = null, int max = 10_000)
    {
        var output = new List<Curve2>();
        Assert.True(LinetypeDasher.TryDash(chain, pattern, clip, max, output));
        return output;
    }

    [Fact]
    public void Built_in_names_match_ignoring_case_and_unknown_names_draw_continuous()
    {
        Assert.Equal("Dashed", Linetypes.Find("DASHED")!.Name);
        Assert.Equal(18, Linetypes.Find("dashed")!.PeriodMm);
        Assert.Null(Linetypes.Find("ACAD_ISO02W100"));
        Assert.True(Linetypes.Resolve("ACAD_ISO02W100").IsContinuous);
        Assert.True(Linetypes.Resolve(Linetypes.ContinuousName).IsContinuous);
        Assert.All(Linetypes.BuiltIn.Skip(1), p => Assert.True(p.PeriodMm > 0));
    }

    [Theory]
    [InlineData(LengthUnit.Millimeter, 1, 1)]
    [InlineData(LengthUnit.Meter, 1, 0.001)]
    [InlineData(LengthUnit.Inch, 2, 2 / 25.4)]
    [InlineData(LengthUnit.Unitless, 10, 10)]
    public void Patterns_scale_from_millimetres_into_drawing_units(LengthUnit units, double ltscale, double expected) =>
        Assert.Equal(expected, Linetypes.ModelUnitsPerMm(units, ltscale), 12);

    [Fact]
    public void Line_of_100_is_split_into_dashes_of_12_with_gaps_of_6()
    {
        var pieces = Dash([Curve2.Segment(new Point2(0, 0), new Point2(100, 0))], Dashed);

        // 0–12, 18–30, 36–48, 54–66, 72–84, 90–100 (the last dash is cut by the end).
        Assert.Equal(6, pieces.Count);
        Assert.All(pieces.Take(5), p => Assert.Equal(12, p.Length, 9));
        Assert.Equal(18, pieces[1].Start.X, 9);
        Assert.Equal(10, pieces[5].Length, 9);
        Assert.Equal(100, pieces[5].End.X, 9);
    }

    [Fact]
    public void Pattern_continues_round_a_polyline_corner()
    {
        // 10 along X then up: the first dash (12) turns the corner, 10 + 2.
        var pieces = Dash([Curve2.Segment(new Point2(0, 0), new Point2(10, 0)), Curve2.Segment(new Point2(10, 0), new Point2(10, 30))], Dashed);
        Assert.Equal(10, pieces[0].Length, 9);
        Assert.Equal(2, pieces[1].Length, 9);
        Assert.Equal(new Point2(10, 2), pieces[1].End);
        Assert.Equal(8, pieces[2].Start.Y, 9); // gap 2–8 on the second segment
    }

    [Fact]
    public void Dots_are_zero_length_pieces()
    {
        var pieces = Dash([Curve2.Segment(new Point2(0, 0), new Point2(30, 0))], [12, -6, 0, -6]);

        // Dash 0–12, dot 18, dash 24–30.
        Assert.Equal(3, pieces.Count);
        Assert.Equal(new Point2(18, 0), pieces[1].Start);
        Assert.Equal(pieces[1].Start, pieces[1].End);
        Assert.Equal(6, pieces[2].Length, 9);
    }

    [Fact]
    public void Arcs_and_circles_are_dashed_by_arc_length()
    {
        var r = 18 / Math.PI; // circumference 36: two full periods
        var pieces = Dash([Curve2.Circle(new Point2(5, 5), r)], Dashed);
        Assert.Equal(2, pieces.Count);
        Assert.All(pieces, p => Assert.Equal(CurveKind.Arc, p.Kind));
        Assert.All(pieces, p => Assert.Equal(12, p.Length, 9));
    }

    [Fact]
    public void Ellipse_dashes_have_the_pattern_length_measured_along_the_curve()
    {
        var e = new Ellipse2(new Point2(0, 0), new Vector2(100, 0), 0.4, 0, Angles.TwoPi);
        var pieces = Dash([Curve2.FromEllipse(e)], Dashed);
        Assert.All(pieces.Take(pieces.Count - 1), p => Assert.Equal(12, p.Length, 2));
        Assert.Equal(Math.Ceiling(e.Length / 18), pieces.Count, 0);
    }

    [Fact]
    public void Clipping_skips_hidden_dashes_but_keeps_the_phase()
    {
        var line = Curve2.Segment(new Point2(0, 0), new Point2(1e6, 0));
        var pieces = Dash([line], Dashed, new Bounds2(500_000, -1, 500_045, 1));

        // 500000 = 27777 × 18 + 14: the window starts in a gap (12–18), next dash at 500004.
        Assert.Equal(3, pieces.Count);
        Assert.Equal(500_004, pieces[0].Start.X, 6);
        Assert.Equal(500_022, pieces[1].Start.X, 6);
        Assert.Equal(500_045, pieces[2].End.X, 6); // cut at the clip edge
    }

    [Fact]
    public void Too_many_pieces_or_a_zero_period_fail_without_output()
    {
        var output = new List<Curve2> { Curve2.Segment(new Point2(0, 0), new Point2(1, 0)) };
        Assert.False(LinetypeDasher.TryDash([Curve2.Segment(new Point2(0, 0), new Point2(1e6, 0))], Dashed, null, 1000, output));
        Assert.Single(output);
        Assert.False(LinetypeDasher.TryDash([Curve2.Segment(new Point2(0, 0), new Point2(10, 0))], [0, 0], null, 1000, output));
        Assert.Single(output);
    }

    [Fact]
    public void Linetype_scale_is_validated()
    {
        var state = DrawingState.CreateEmpty(LengthUnit.Millimeter);
        Assert.Null(state.Validate(Tolerance.Default));
        Assert.NotNull((state with { LinetypeScale = 0 }).Validate(Tolerance.Default));
        Assert.NotNull((state with { LinetypeScale = double.NaN }).Validate(Tolerance.Default));
        Assert.Null((state with { LinetypeScale = 0.25 }).Validate(Tolerance.Default));
    }
}