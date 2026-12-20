using AxisCAD.Commands.Input;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>Milestone 1 gate: draw a 12 ft × 14 ft room by coordinate entry and measure its endpoints.</summary>
public class AcceptanceScenarioTests
{
    [Fact]
    public void Room_12_by_14_feet_in_an_inch_drawing_with_line_chain()
    {
        var doc = new CadDocument(LengthUnit.Inch);
        var e = new CommandEngine(doc, CommandCatalog.CreateDefault());
        foreach (var input in new[] { "LINE", "0,0", "@12'<0", "@14'<90", "@12'<180", "C" })
        {
            e.SubmitText(input);
        }

        var lines = doc.State.OrderedEntities.Cast<LineEntity>().ToList();
        Assert.Equal(4, lines.Count);
        var tol = 1e-9; // inches
        AssertPoint(new Point2(0, 0), lines[0].Start, tol);
        AssertPoint(new Point2(144, 0), lines[0].End, tol);
        AssertPoint(new Point2(144, 168), lines[1].End, tol);
        AssertPoint(new Point2(0, 168), lines[2].End, tol);
        AssertPoint(new Point2(0, 0), lines[3].End, tol);

        var f = LengthFormatter.For(LengthUnit.Inch);
        Assert.Equal("12'-0\"", f.Format(lines[0].Length));
        Assert.Equal("14'-0\"", f.Format(lines[1].Length));
        Assert.Equal(1, doc.UndoCount);
    }

    [Fact]
    public void Room_12_by_14_feet_in_a_feet_drawing_with_rectang()
    {
        var doc = new CadDocument(LengthUnit.Foot);
        var e = new CommandEngine(doc, CommandCatalog.CreateDefault());
        foreach (var input in new[] { "RECTANG", "0,0", "@12',14'" })
        {
            e.SubmitText(input);
        }

        var room = Assert.IsType<PolylineEntity>(Assert.Single(doc.State.Entities).Value);
        Assert.Equal(
            [new Point2(0, 0), new Point2(12, 0), new Point2(12, 14), new Point2(0, 14)],
            room.Vertices.Select(v => v.Position).ToArray());
        Assert.Equal(52, room.Length, 1e-12); // perimeter in feet
        Assert.Equal(15849.6, UnitConversion.Convert(room.Length, LengthUnit.Foot, LengthUnit.Millimeter), 1e-9);
    }

    private static void AssertPoint(Point2 expected, Point2 actual, double tol)
    {
        Assert.Equal(expected.X, actual.X, tol);
        Assert.Equal(expected.Y, actual.Y, tol);
    }
}
