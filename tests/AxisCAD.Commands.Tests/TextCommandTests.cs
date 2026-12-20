using AxisCAD.Commands.Properties;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>ANN-01: TEXT, MTEXT, TEXTEDIT, STYLE and text in the inspector, grips, STRETCH and snaps.</summary>
public class TextCommandTests
{
    private const double Eps = 1e-9;

    private static (CommandEngine Engine, CadDocument Doc) Create(LengthUnit units = LengthUnit.Millimeter)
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

    private static List<TextEntity> Texts(CadDocument doc) =>
        [.. doc.State.OrderedEntities.OfType<TextEntity>()];

    [Fact]
    public void Text_places_lines_in_one_transaction()
    {
        var (e, doc) = Create();
        var undo = doc.UndoCount;
        Type(e, "T", "10,20", "5", "0", "FIRST FLOOR", "Scale 1:100", "");
        Assert.True(e.IsIdle);
        var texts = Texts(doc);
        Assert.Equal(2, texts.Count);
        Assert.Equal("FIRST FLOOR", texts[0].Content);
        Assert.Equal(new Point2(10, 20), texts[0].Position);
        Assert.Equal(5, texts[0].Height, Eps);
        Assert.Equal(20 - (5 * 10.0 / 6), texts[1].Position.Y, Eps); // next line one line spacing below
        Assert.Equal(undo + 1, doc.UndoCount);
        Assert.True(doc.Undo());
        Assert.Empty(Texts(doc));
    }

    [Fact]
    public void Text_justify_rotation_and_default_height()
    {
        var (e, doc) = Create();
        Type(e, "TEXT", "J", "MC", "0,0", "", "90", "A", "");
        var t = Assert.Single(Texts(doc));
        Assert.Equal(TextHAlign.Center, t.HAlign);
        Assert.Equal(TextVAlign.Middle, t.VAlign);
        Assert.Equal(2.5, t.Height, Eps);              // millimetre default
        Assert.Equal(Math.PI / 2, t.Rotation, Eps);
        Type(e, "TEXT", "0,10", "", "", "B", "");       // Enter reuses the height entered last (the default here)
        Assert.Equal(2.5, Texts(doc)[1].Height, Eps);
    }

    [Fact]
    public void Text_rejects_bad_height_and_escape_discards_lines()
    {
        var (e, doc) = Create();
        Type(e, "TEXT", "0,0", "0");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
        Type(e, "-1");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
        Type(e, "3", "0", "staged line");
        Assert.True(e.Cancel());
        Assert.Empty(doc.State.Entities);
    }

    [Fact]
    public void Missing_characters_are_reported()
    {
        var (e, doc) = Create();
        Type(e, "TEXT", "0,0", "3", "0", "Aހށ", "");
        Assert.Single(Texts(doc));
        Assert.Contains(e.History, m => m.Text.Contains("2 characters are not in the AxisCAD Simplex font", StringComparison.Ordinal));
    }

    [Fact]
    public void Mtext_wraps_to_box_width_with_top_left_attachment()
    {
        var (e, doc) = Create(LengthUnit.Meter);
        Type(e, "MT", "0,10", "H", "0.5", "6,0", "LOT 1 AREA 60.00 m²\\PFRONTAGE 6.00 m");
        Assert.True(e.IsIdle);
        var t = Assert.Single(Texts(doc));
        Assert.Equal(new Point2(0, 10), t.Position);
        Assert.Equal(6, t.WrapWidth, Eps);
        Assert.Equal(TextVAlign.Top, t.VAlign);
        Assert.Equal("LOT 1 AREA 60.00 m²\nFRONTAGE 6.00 m", t.Content);
        Assert.True(t.Layout.Lines.Count >= 2);
        Assert.Equal("Multiline text", t.TypeName);
        Assert.True(t.Layout.Box.Width <= 6 + Eps || t.Layout.Lines.Any(l => !l.Contains(' ', StringComparison.Ordinal)));
    }

    [Fact]
    public void Mtext_prompt_requests_the_paragraph_editor()
    {
        var (e, _) = Create();
        Type(e, "MTEXT", "0,0", "50,-20");
        Assert.True(e.Prompt.Has(PromptInput.Text | PromptInput.Paragraph));
    }

    [Fact]
    public void Textedit_replaces_content_and_keeps_identity()
    {
        var (e, doc) = Create();
        Type(e, "TEXT", "0,0", "10", "0", "OLD", "");
        var t = Assert.Single(Texts(doc));
        Type(e, "ED", "1,1");
        Assert.Equal("OLD", e.Prompt.InitialText);
        Type(e, "NEW");
        var edited = Assert.Single(Texts(doc));
        Assert.Equal(t.Id, edited.Id);
        Assert.Equal("NEW", edited.Content);
        Type(e, "ED", "500,500");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
    }

    [Fact]
    public void Style_command_creates_modifies_and_restyles()
    {
        var (e, doc) = Create();
        Type(e, "TEXT", "0,0", "10", "0", "ABC", "");
        Type(e, "-ST", "N", "Narrow", "W", "0.5", "");
        Assert.True(e.IsIdle);
        Assert.Equal("Narrow", doc.State.CurrentTextStyle.Name);
        Assert.Equal(0.5, doc.State.CurrentTextStyle.WidthFactor);
        Assert.Equal(1, Assert.Single(Texts(doc)).Style.WidthFactor); // existing text keeps Standard

        Type(e, "-ST", "C", "Standard", "W", "0.75", "");
        Assert.Equal(0.75, Assert.Single(Texts(doc)).Style.WidthFactor);   // restyled
        Type(e, "-ST", "R", "Other");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);          // Standard keeps its name
        Type(e, "", "W", "500");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);          // width factor out of range
        e.Cancel();

        Type(e, "-ST", "H", "4", "");                                         // fixed height: TEXT skips the height prompt
        Type(e, "TEXT", "0,50", "0", "FIXED", "");
        Assert.Equal(4, Texts(doc)[1].Height, Eps);
    }

    [Fact]
    public void Inspector_edits_text_properties()
    {
        var (e, doc) = Create();
        Type(e, "TEXT", "0,0", "10", "0", "ABC", "");
        var id = Assert.Single(Texts(doc)).Id;
        var rows = PropertyEditor.Describe(doc.State, [id]);
        Assert.Contains(rows, r => r.Key == "content" && r.Value == "ABC");
        Assert.True(PropertyEditor.Apply(doc, [id], "height", "20").Success);
        Assert.True(PropertyEditor.Apply(doc, [id], "rotation", "45").Success);
        Assert.True(PropertyEditor.Apply(doc, [id], "justify", "TR").Success);
        Assert.True(PropertyEditor.Apply(doc, [id], "content", "XYZ").Success);
        Assert.False(PropertyEditor.Apply(doc, [id], "textStyle", "Missing").Success);
        Assert.False(PropertyEditor.Apply(doc, [id], "height", "0").Success);
        var t = Assert.Single(Texts(doc));
        Assert.Equal(20, t.Height, Eps);
        Assert.Equal(Math.PI / 4, t.Rotation, Eps);
        Assert.Equal((TextHAlign.Right, TextVAlign.Top), (t.HAlign, t.VAlign));
        Assert.Equal("XYZ", t.Content);
    }

    [Fact]
    public void Text_moves_copies_and_is_selected_by_window()
    {
        var (e, doc) = Create();
        Type(e, "TEXT", "0,0", "10", "0", "ABC", "");
        var id = Assert.Single(Texts(doc)).Id;
        e.Selection.Add(SelectionSet.WindowSelect(doc.State, new Bounds2(-5, -5, 50, 15), crossing: false, Tolerance.Default));
        Assert.Contains(id, e.Selection.Items);
        Type(e, "M", "0,0", "@100,0");
        Assert.Equal(new Point2(100, 0), Assert.Single(Texts(doc)).Position);
        Type(e, "S", "95,-5", "105,5", "0,0", "@0,10"); // STRETCH with the alignment point inside the window
        Assert.Equal(new Point2(100, 10), Assert.Single(Texts(doc)).Position);
    }
}
