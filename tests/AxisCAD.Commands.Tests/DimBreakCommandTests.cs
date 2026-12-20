using AxisCAD.Commands.Annotate;
using AxisCAD.Geometry;
using AxisCAD.IO.Native;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>D-067: DIMBREAK.</summary>
public sealed class DimBreakCommandTests
{
    private static (CommandEngine Engine, CadDocument Doc) Drawing()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        return (new CommandEngine(doc, CommandCatalog.CreateDefault()), doc);
    }

    private static void Type(CommandEngine e, params string[] inputs)
    {
        foreach (var i in inputs)
        {
            e.SubmitText(i);
        }
    }

    private static DimensionEntity Dim(CadDocument doc) => doc.State.ModelEntities.OfType<DimensionEntity>().Single();

    /// <summary>Horizontal drawn segments on y = 20 (the dimension line), as x ranges.</summary>
    private static List<(double From, double To)> DimensionLine(DimensionEntity d) =>
        [.. d.Display().OfType<StrokePart>().Where(s => s.Points.Count == 2 && Math.Abs(s.Points[0].Y - 20) < 1e-9 && Math.Abs(s.Points[1].Y - 20) < 1e-9)
            .Select(s => (Math.Min(s.Points[0].X, s.Points[1].X), Math.Max(s.Points[0].X, s.Points[1].X)))];

    [Fact]
    public void Dimbreak_leaves_a_gap_where_an_object_crosses_and_remove_takes_it_away()
    {
        var (e, doc) = Drawing();
        Type(e, "DLI", "0,0", "100,0", "50,20");
        Type(e, "LINE", "50,-10", "50,40", "");
        Type(e, "LINE", "-20,30", "120,30", "");  // crosses both extension lines above the dimension line
        var before = DimensionLine(Dim(doc));
        Assert.Contains(before, r => r.From < 50 && r.To > 50);

        e.Selection.Add([Dim(doc).Id]);
        var undo = doc.UndoCount;
        Type(e, "DIMBREAK", "");
        Assert.True(e.IsIdle);
        Assert.Equal(undo + 1, doc.UndoCount);
        var dim = Dim(doc);
        Assert.Equal(1, dim.Breaks!.Points.Count(p => p.DistanceTo(new Point2(50, 20)) < 1e-9));
        Assert.Contains(e.History, m => m.Text.StartsWith("Broke 1 dimension at", StringComparison.Ordinal));
        var gap = dim.Style.ArrowSize * dim.Style.Scale * dim.SizeFactor;
        var after = DimensionLine(dim);
        Assert.DoesNotContain(after, r => r.From < 50 + (gap / 2) - 1e-9 && r.To > 50 - (gap / 2) + 1e-9);
        Assert.Contains(after, r => Math.Abs(r.To - (50 - (gap / 2))) < 1e-9);

        // The breaks move with the dimension and are saved (schema 14).
        e.Selection.Add([dim.Id]);
        Type(e, "MOVE", "0,0", "0,100");
        Assert.Contains(Dim(doc).Breaks!.Points, p => p.DistanceTo(new Point2(50, 120)) < 1e-9);
        var loaded = NativeFormat.Read(new MemoryStream(NativeFormat.Serialize(Guid.NewGuid(), doc.State))).State;
        Assert.Equal(Dim(doc).Breaks, loaded.Entities.Values.OfType<DimensionEntity>().Single().Breaks);
        Assert.Equal(NativeFormat.GroupSchemaVersion, NativeFormat.SchemaVersionFor(doc.State));
        doc.Undo();

        e.Selection.Add([Dim(doc).Id]);
        Type(e, "DIMBREAK", "R");
        Assert.Null(Dim(doc).Breaks);
        Assert.Equal(before, DimensionLine(Dim(doc)));
    }

    [Fact]
    public void Dimbreak_needs_a_dimension_and_reports_when_nothing_crosses()
    {
        var (e, doc) = Drawing();
        Type(e, "LINE", "0,0", "10,0", "");
        e.Selection.Add(doc.State.Entities.Keys);
        Type(e, "DIMBREAK");
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text == "No dimensions were selected.");

        Type(e, "DLI", "0,50", "100,50", "50,70");
        e.Selection.Add([Dim(doc).Id]);
        Type(e, "DIMBREAK", "A");
        Assert.Contains(e.History, m => m.Text == "No other objects cross the selected dimensions.");
        Assert.Null(Dim(doc).Breaks);
        Assert.Empty(DimBreakCommand.Crossings(doc.State, Dim(doc), 1e-9));
    }
}
