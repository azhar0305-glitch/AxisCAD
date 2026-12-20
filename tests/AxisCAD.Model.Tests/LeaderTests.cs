using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Model.Tests;

/// <summary>D-044: leader geometry, note placement, validation, transforms, explode and style tables.</summary>
public class LeaderTests
{
    private const double Eps = 1e-9;
    private static readonly Tolerance Tol = Tolerance.Default;
    private static readonly LeaderStyle Standard = LeaderStyle.CreateStandard(LengthUnit.Millimeter);

    private static LeaderEntity Leader(Point2 tip, Point2 landing, string note = "NOTE") =>
        new(EntityId.New(), LayerId.Zero, [new LeaderLine([tip])], landing, note, 0, Standard, TextStyle.CreateStandard());

    [Fact]
    public void The_note_sits_beyond_the_landing_on_the_side_away_from_the_tip()
    {
        var right = Leader(new Point2(0, 0), new Point2(10, 5));
        Assert.Equal(1, right.Side);
        Assert.Equal(new Point2(15, 5), right.LandingEnd); // landing 5 mm
        var note = right.Note!;
        Assert.Equal(TextHAlign.Left, note.HAlign);
        Assert.Equal(TextVAlign.Middle, note.VAlign);
        Assert.Equal(15 + Standard.TextGap, note.Position.X, Eps);
        Assert.Equal(Standard.TextHeight, note.Height, Eps);

        var left = Leader(new Point2(0, 0), new Point2(-10, 5));
        Assert.Equal(-1, left.Side);
        Assert.Equal(new Point2(-15, 5), left.LandingEnd);
        Assert.Equal(TextHAlign.Right, left.Note!.HAlign);

        // The note is part of the leader: picking it or windowing it finds the leader.
        Assert.Equal(0, right.DistanceTo(note.Position + new Vector2(1, 0)), Eps);
        Assert.True(right.Bounds.Contains(note.Bounds));
        Assert.True(right.Crosses(Bounds2.FromCenter(new Point2(5, 2.5), 0.1, 0.1), Tol));
    }

    [Fact]
    public void Validation_allows_an_empty_note_but_not_a_tip_on_its_landing()
    {
        Assert.Null(Leader(new Point2(0, 0), new Point2(10, 5), string.Empty).Validate(Tol));
        Assert.Null(Leader(new Point2(0, 0), new Point2(10, 5), string.Empty).Note);
        Assert.NotNull(Leader(new Point2(3, 3), new Point2(3, 3)).Validate(Tol));
        Assert.NotNull(Leader(new Point2(0, 0), new Point2(10, 5), "\nA").Validate(Tol));
        Assert.NotNull(Leader(new Point2(0, 0), new Point2(10, 5), "A\tB").Validate(Tol));
        Assert.NotNull((Leader(new Point2(0, 0), new Point2(10, 5)) with { Lines = [] }).Validate(Tol));
        Assert.NotNull((Leader(new Point2(0, 0), new Point2(10, 5)) with { Style = Standard with { ArrowSize = 0 } }).Validate(Tol));
    }

    [Fact]
    public void Equal_leaders_compare_equal_point_by_point()
    {
        var a = Leader(new Point2(0, 0), new Point2(10, 5));
        var b = a with { Lines = [new LeaderLine([new Point2(0, 0)])] };
        Assert.Equal(a, b);
        Assert.NotEqual(a, b with { Lines = [new LeaderLine([new Point2(0, 1)])] });
    }

    [Fact]
    public void Transforms_move_points_and_keep_the_note_readable()
    {
        var l = Leader(new Point2(0, 0), new Point2(10, 5)).WithLine(new LeaderLine([new Point2(0, 10), new Point2(5, 8)]));
        var moved = (LeaderEntity)l.Transform(Transform2.Translation(new Vector2(1, 2)));
        Assert.Equal(new Point2(11, 7), moved.Landing);
        Assert.Equal(new Point2(6, 10), moved.Lines[1].Points[1]);

        var turned = (LeaderEntity)l.Transform(Transform2.Rotation(Math.PI / 2, Point2.Origin));
        Assert.Equal(Math.PI / 2, turned.Rotation, Eps);
        Assert.True(turned.Landing.DistanceTo(new Point2(-5, 10)) < Eps);

        // Mirrored left to right: the note moves to the other side but still reads left to right.
        var mirrored = (LeaderEntity)l.Transform(Transform2.Mirror(new Point2(0, 0), new Point2(0, 1)));
        Assert.Equal(0, Angles.Normalize(mirrored.Rotation), Eps);
        Assert.Equal(-1, mirrored.Side);
        Assert.Equal(TextHAlign.Right, mirrored.Note!.HAlign);

        Assert.Throws<NotSupportedException>(() => l.Transform(new Transform2(2, 0, 0, 1, 0, 0)));
    }

    [Fact]
    public void Explode_gives_lines_a_solid_arrow_and_the_note()
    {
        var l = Leader(new Point2(0, 0), new Point2(10, 5), "A\nB");
        var parts = l.Explode();
        Assert.Equal(2, parts.OfType<LineEntity>().Count()); // leader line and landing
        var arrow = Assert.Single(parts.OfType<HatchEntity>());
        Assert.Equal(HatchPatternKind.Solid, arrow.Pattern.Kind);
        var text = Assert.Single(parts.OfType<TextEntity>());
        Assert.Equal("A\nB", text.Content);
        Assert.NotEqual(l.Id, text.Id);
        Assert.All(parts, p => Assert.Null(p.Validate(Tol)));

        var open = (l with { Style = Standard with { Arrow = LeaderArrow.Open } }).Explode();
        Assert.Equal(4, open.OfType<LineEntity>().Count());
        Assert.Empty(open.OfType<HatchEntity>());
        var none = (l with { Style = Standard with { Arrow = LeaderArrow.None, LandingLength = 0 } }).Explode();
        Assert.Single(none.OfType<LineEntity>());
    }

    [Fact]
    public void Adding_and_removing_lines_never_leaves_a_leader_without_one()
    {
        var l = Leader(new Point2(0, 0), new Point2(10, 5)).WithLine(new LeaderLine([new Point2(0, 10)]));
        Assert.Equal(2, l.Lines.Length);
        Assert.Equal((1, 0.0), l.NearestLine(new Point2(0, 10)));
        var one = l.WithoutLine(0)!;
        Assert.Equal(new Point2(0, 10), Assert.Single(one.Lines).Tip);
        Assert.Null(one.WithoutLine(0));
    }

    [Fact]
    public void Style_edits_restyle_leaders_and_the_drawing_checks_embedded_styles()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var leader = Leader(new Point2(0, 0), new Point2(10, 5));
        using (var tx = doc.BeginTransaction("seed"))
        {
            tx.Add(leader);
            tx.Commit();
        }

        Assert.True(LeaderStyleEdits.Modify(doc, doc.State.CurrentLeaderStyle with { TextHeight = 5 }).Success);
        Assert.Equal(5, ((LeaderEntity)doc.State.Entities[leader.Id]).Style.TextHeight);

        Assert.True(TextStyleEdits.Modify(doc, doc.State.CurrentTextStyle with { WidthFactor = 0.8 }).Success);
        Assert.Equal(0.8, ((LeaderEntity)doc.State.Entities[leader.Id]).TextStyle.WidthFactor);

        Assert.True(LeaderStyleEdits.Create(doc, "Big", doc.State.CurrentLeaderStyle with { ArrowSize = 4 }, out var big).Success);
        Assert.Equal(big, doc.State.CurrentLeaderStyleId);
        Assert.False(LeaderStyleEdits.Create(doc, "big", doc.State.CurrentLeaderStyle, out _).Success);

        var stale = doc.State with { Entities = doc.State.Entities.SetItem(leader.Id, leader) }; // old embedded style
        Assert.Contains("does not match leader style", stale.Validate(Tol), StringComparison.Ordinal);
    }
}
