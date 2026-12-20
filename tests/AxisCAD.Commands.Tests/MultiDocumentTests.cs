using AxisCAD.Commands.Input;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>
/// DOC-01 / UI-04 core contract behind drawing tabs: each open drawing has its own document, undo history, command
/// engine and selection; the desktop shares only the command registry and the drafting aids between them.
/// </summary>
public class MultiDocumentTests
{
    [Fact]
    public void Two_open_drawings_keep_separate_commands_selection_and_undo()
    {
        var registry = CommandCatalog.CreateDefault();
        var drafting = new DraftingSettings();
        var a = new CommandEngine(new CadDocument(LengthUnit.Millimeter), registry, new SelectionSet()) { Drafting = drafting };
        var b = new CommandEngine(new CadDocument(LengthUnit.Foot), registry, new SelectionSet()) { Drafting = drafting };

        a.SubmitText("LINE");
        a.SubmitText("0,0");
        Assert.False(a.IsIdle);
        Assert.True(b.IsIdle); // a command in one drawing is not active in the other

        b.SubmitText("C");
        b.SubmitText("0,0");
        b.SubmitText("2");
        a.SubmitText("100,0");
        a.SubmitText("");

        Assert.IsType<LineEntity>(Assert.Single(a.Document.State.Entities.Values));
        Assert.IsType<CircleEntity>(Assert.Single(b.Document.State.Entities.Values));

        var line = a.Document.State.Entities.Keys.Single();
        a.Selection.Add([line]);
        Assert.Equal(0, b.Selection.Count);

        // Undo in one drawing leaves the other alone; a cancelled command commits nothing anywhere.
        a.SubmitText("MOVE");
        Assert.True(a.Cancel());
        Assert.True(b.Document.Undo());
        Assert.Empty(b.Document.State.Entities);
        Assert.Single(a.Document.State.Entities);
        Assert.True(a.Document.CanUndo);
        Assert.False(b.Document.CanUndo);
    }
}
