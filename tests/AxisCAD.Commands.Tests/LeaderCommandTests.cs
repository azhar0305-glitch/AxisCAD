using AxisCAD.Commands.Blocks;
using AxisCAD.Commands.Edit;
using AxisCAD.Commands.Properties;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>D-044 leaders through the command engine: MLEADER, MLEADERADD/REMOVE, MLEADERSTYLE, TEXTEDIT, grips and edits.</summary>
public class LeaderCommandTests
{
    private const double Eps = 1e-9;

    private static (CommandEngine Engine, CadDocument Doc) Create(LengthUnit units = LengthUnit.Millimeter)
    {
        var doc = new CadDocument(units);
        return (new CommandEngine(doc, CommandCatalog.CreateDefault()) { PickRadius = 0.5 }, doc);
    }

    private static void Type(CommandEngine e, params string[] inputs)
    {
        foreach (var i in inputs)
        {
            e.SubmitText(i);
        }
    }

    private static LeaderEntity Single(CadDocument doc) => Assert.Single(doc.State.Entities.Values.OfType<LeaderEntity>());

    [Fact]
    public void Mleader_places_tip_landing_and_a_two_line_note_in_one_undo_step()
    {
        var (e, doc) = Create();
        Type(e, "MLD", "0,0", "20,10", "BEAM B1\\PSEE DETAIL 4");
        var l = Single(doc);
        Assert.Equal(new Point2(0, 0), Assert.Single(l.Lines).Tip);
        Assert.Equal(new Point2(20, 10), l.Landing);
        Assert.Equal("BEAM B1\nSEE DETAIL 4", l.Content);
        Assert.Equal(doc.State.CurrentLeaderStyleId, l.Style.Id);
        Assert.Equal(doc.State.CurrentTextStyleId, l.TextStyle.Id);
        Assert.Equal(2, l.Note!.Layout.Lines.Count);
        Assert.True(e.IsIdle);

        Type(e, "U");
        Assert.Empty(doc.State.Entities);
    }

    [Fact]
    public void Mleader_without_a_note_and_with_a_bad_landing()
    {
        var (e, doc) = Create();
        Type(e, "MLEADER", "5,5", "5,5"); // landing on the tip is refused, the prompt stays
        Assert.Empty(doc.State.Entities);
        Type(e, "15,5");
        e.Enter();
        Assert.Equal(string.Empty, Single(doc).Content);
    }

    [Fact]
    public void Add_and_remove_leader_lines_one_undo_step_each()
    {
        var (e, doc) = Create();
        Type(e, "MLD", "0,0", "20,10", "N1");
        Type(e, "MLEADERADD", "21,10", "0,20", "5,30");
        e.Enter();
        Assert.Equal(3, Single(doc).Lines.Length);
        Type(e, "U");
        Assert.Equal(2, Single(doc).Lines.Length);

        Type(e, "MLR", "21,10", "0,0"); // the first line runs from 0,0 to the landing
        e.Enter();
        var left = Assert.Single(Single(doc).Lines);
        Assert.Equal(new Point2(0, 20), left.Tip);

        Type(e, "MLR", "21,10", "0,20"); // the last line cannot go
        e.Enter();
        Assert.Single(Single(doc).Lines);
    }

    [Fact]
    public void Add_leader_uses_a_selected_leader()
    {
        var (e, doc) = Create();
        Type(e, "MLD", "0,0", "20,10", "N1");
        e.Selection.Add([Single(doc).Id]);
        Type(e, "MLA", "0,-10");
        e.Enter();
        Assert.Equal(2, Single(doc).Lines.Length);
    }

    [Fact]
    public void Mleaderstyle_creates_and_modifies_styles_and_restyles_leaders()
    {
        var (e, doc) = Create();
        Type(e, "MLD", "0,0", "20,10", "N1");
        Type(e, "-MLS", "K", "D", "T", "4", "D", "0");
        e.Enter();
        var standard = doc.State.CurrentLeaderStyle;
        Assert.Equal(LeaderArrow.Dot, standard.Arrow);
        Assert.Equal(4, standard.TextHeight, Eps);
        Assert.Equal(0, standard.LandingLength, Eps);
        Assert.Equal(standard, Single(doc).Style); // existing leader follows

        Type(e, "-MLS", "N", "Detail", "A", "5");
        e.Enter();
        Assert.Equal("Detail", doc.State.CurrentLeaderStyle.Name);
        Assert.Equal(5, doc.State.CurrentLeaderStyle.ArrowSize, Eps);
        Assert.Equal("Standard", Single(doc).Style.Name);

        Type(e, "-MLS", "R", "Other");
        Assert.Equal("Other", doc.State.CurrentLeaderStyle.Name);
        e.Enter();
        Type(e, "-MLS", "C", "standard", "R", "X");
        Assert.Equal("Standard", doc.State.CurrentLeaderStyle.Name); // Standard cannot be renamed
    }

    [Fact]
    public void Textedit_changes_or_clears_a_leader_note()
    {
        var (e, doc) = Create();
        Type(e, "MLD", "0,0", "20,10", "OLD");
        Type(e, "ED", "0,0", "NEW\\PLINE 2");
        Assert.Equal("NEW\nLINE 2", Single(doc).Content);
        e.Selection.Add([Single(doc).Id]);
        Type(e, "TEXTEDIT");
        Assert.Equal("NEW\nLINE 2", e.Prompt.InitialText);
        e.Enter(); // Enter keeps the note
        Assert.Equal("NEW\nLINE 2", Single(doc).Content);

        // The inspector can empty it: the leader stays, without a note.
        Assert.True(PropertyEditor.Apply(doc, [Single(doc).Id], "content", "").Success);
        Assert.Equal(string.Empty, Single(doc).Content);
    }

    [Fact]
    public void Grips_move_the_landing_with_the_note_or_one_tip()
    {
        var (e, doc) = Create();
        Type(e, "MLD", "0,0", "20,10", "N1");
        var l = Single(doc);
        Assert.Equal([l.Landing, l.Lines[0].Tip], Grips.For(l));
        var moved = (LeaderEntity)Grips.Apply(l, 0, new Point2(-20, 10))!;
        Assert.Equal(-1, moved.Side); // dragged past the tip: the note flips side
        var tip = (LeaderEntity)Grips.Apply(l, 1, new Point2(3, -3))!;
        Assert.Equal(new Point2(3, -3), tip.Lines[0].Tip);
        Assert.Equal(l.Landing, tip.Landing);
    }

    [Fact]
    public void Inspector_explode_stretch_and_match_properties()
    {
        var (e, doc) = Create();
        Type(e, "MLD", "0,0", "20,10", "N1");
        var id = Single(doc).Id;
        var rows = PropertyEditor.Describe(doc.State, [id]);
        Assert.Contains(rows, r => r.Key == "leaderStyle" && r.Value == "Standard");
        Assert.True(PropertyEditor.Apply(doc, [id], "content", "A\\PB").Success);
        Assert.Equal("A\nB", Single(doc).Content);
        Assert.True(PropertyEditor.Apply(doc, [id], "landing", "30,10").Success);
        Assert.Equal(new Point2(30, 10), Single(doc).Landing);
        Assert.False(PropertyEditor.Apply(doc, [id], "leaderStyle", "Nope").Success);

        // Stretch with a window around the tip only: the tip moves, the landing stays.
        var stretched = RestructureGeometry.Stretch(Single(doc), Bounds2.FromCenter(Point2.Origin, 1, 1), new Vector2(0, -5));
        Assert.Equal(new Point2(0, -5), ((LeaderEntity)stretched!).Lines[0].Tip);
        Assert.Equal(new Point2(30, 10), ((LeaderEntity)stretched).Landing);

        Assert.True(LeaderStyleEdits.Create(doc, "Big", doc.State.CurrentLeaderStyle with { TextHeight = 7 }, out _).Success);
        Type(e, "MLD", "0,50", "20,60", "N2");
        var big = doc.State.Entities.Values.OfType<LeaderEntity>().Single(x => x.Content == "N2");
        var matched = (LeaderEntity)MatchPropCommand.Match(Single2(doc, id), big);
        Assert.Equal("Big", matched.Style.Name);

        e.Selection.Add([id]);
        Type(e, "EXPLODE");
        Assert.DoesNotContain(doc.State.Entities.Values, x => x.Id == id);
        Assert.Contains(doc.State.Entities.Values, x => x is TextEntity { Content: "A\nB" });
    }

    private static LeaderEntity Single2(CadDocument doc, EntityId id) => (LeaderEntity)doc.State.Entities[id];

    [Fact]
    public void Units_change_and_inserted_drawings_carry_leader_styles()
    {
        var (e, doc) = Create(LengthUnit.Millimeter);
        Type(e, "MLD", "0,0", "20,10", "N1");
        var source = doc.State;

        // A drawing in metres receives the leader: sizes are converted and the style is added by name.
        var target = new CadDocument(LengthUnit.Meter);
        Assert.True(LeaderStyleEdits.Modify(target, target.State.CurrentLeaderStyle with { TextHeight = 0.3 }).Success);
        var incoming = new IncomingBlock("Note", source, redefineExisting: false) { KeepAsBlock = false };
        var (merged, definition) = incoming.Merge(target.State);
        var placed = Assert.Single(definition.Entities.OfType<LeaderEntity>());
        Assert.Equal(0.3, placed.Style.TextHeight, Eps); // the target's own Standard wins
        Assert.Equal(0.02, placed.Landing.X, Eps);
        Assert.Null(merged.Validate(Tolerance.Default));

        // Changing units with rescale scales leader geometry; an untouched default style takes the new defaults.
        UnitChange.Apply(doc, LengthUnit.Meter, rescale: true);
        var l = Single(doc);
        Assert.Equal(0.02, l.Landing.X, Eps);
        Assert.Equal(LeaderStyle.CreateStandard(LengthUnit.Meter).TextHeight, l.Style.TextHeight, Eps);
    }
}
