using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

public class UnitChangeTests
{
    private static CadDocument RoomInFeet()
    {
        var doc = new CadDocument(LengthUnit.Foot);
        var e = new CommandEngine(doc, CommandCatalog.CreateDefault());
        foreach (var t in new[] { "RECTANG", "0,0", "12,14", "CIRCLE", "6,7", "1.5" })
        {
            e.SubmitText(t);
        }

        return doc;
    }

    [Fact]
    public void Rescale_keeps_physical_size_exactly()
    {
        var doc = RoomInFeet();
        UnitChange.Apply(doc, LengthUnit.Inch, rescale: true);
        Assert.Equal(LengthUnit.Inch, doc.State.Units);
        var room = doc.State.OrderedEntities.OfType<PolylineEntity>().Single();
        Assert.Equal(new Point2(144, 168), room.Vertices[2].Position);
        Assert.Equal(18, doc.State.OrderedEntities.OfType<CircleEntity>().Single().Radius, 1e-12);
        Assert.Equal(6, doc.State.SnapSpacing, 1e-12); // 0.5 ft → 6 in
        Assert.Equal(1, doc.UndoCount - 2); // one history entry for the change
    }

    [Fact]
    public void Reinterpret_keeps_numbers_and_is_undoable()
    {
        var doc = RoomInFeet();
        var before = doc.State;
        UnitChange.Apply(doc, LengthUnit.Meter, rescale: false);
        Assert.Equal(LengthUnit.Meter, doc.State.Units);
        Assert.Equal(new Point2(12, 14), doc.State.OrderedEntities.OfType<PolylineEntity>().Single().Vertices[2].Position);
        doc.Undo();
        Assert.True(doc.State.ContentEquals(before));
    }

    [Fact]
    public void Units_command_sets_empty_drawing_directly_and_asks_when_geometry_exists()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var e = new CommandEngine(doc, CommandCatalog.CreateDefault());
        e.SubmitText("-UNITS");
        e.SubmitText("FT");
        Assert.Equal(LengthUnit.Foot, doc.State.Units);
        Assert.True(e.IsIdle);

        foreach (var t in new[] { "LINE", "0,0", "@12',0", "", "-UNITS", "IN" })
        {
            e.SubmitText(t);
        }

        Assert.Equal("Keep physical size or keep the numbers [Rescale/Reinterpret]:", e.Prompt.Display);
        e.SubmitText("R");
        Assert.Equal(LengthUnit.Inch, doc.State.Units);
        Assert.Equal(144, doc.State.OrderedEntities.OfType<LineEntity>().Single().Length, 1e-12);
    }

    [Fact]
    public void Rescale_includes_objects_on_locked_layers_because_their_physical_size_is_kept()
    {
        var doc = RoomInFeet();
        Assert.True(LayerEdits.SetLocked(doc, LayerId.Zero, true).Success);
        UnitChange.Apply(doc, LengthUnit.Inch, rescale: true);

        Assert.Equal(new Point2(144, 168), doc.State.OrderedEntities.OfType<PolylineEntity>().Single().Vertices[2].Position);
        Assert.Equal(18, doc.State.OrderedEntities.OfType<CircleEntity>().Single().Radius, 1e-12);
        Assert.True(doc.State.FindLayer(LayerId.Zero)!.IsLocked); // the lock itself is kept
        Assert.Null(doc.State.Validate(Tolerance.Default));
        doc.Undo();
        Assert.Equal(LengthUnit.Foot, doc.State.Units);
        Assert.Equal(new Point2(12, 14), doc.State.OrderedEntities.OfType<PolylineEntity>().Single().Vertices[2].Position);
    }

    [Fact]
    public void Rescale_from_unitless_is_refused_without_change()
    {
        var doc = new CadDocument(LengthUnit.Unitless);
        Assert.False(UnitChange.CanRescale(LengthUnit.Unitless, LengthUnit.Meter));
        Assert.Throws<TransactionException>(() => UnitChange.Apply(doc, LengthUnit.Meter, rescale: true));
        Assert.Equal(LengthUnit.Unitless, doc.State.Units);
        Assert.False(doc.HasOpenTransaction);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Untouched_default_dimension_style_takes_the_new_unit_defaults(bool rescale)
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        Assert.True(DimStyleEdits.Create(doc, "Big", doc.State.CurrentDimStyle with { TextHeight = 5 }, out var bigId).Success);
        UnitChange.Apply(doc, LengthUnit.Foot, rescale);

        var standard = doc.State.FindDimStyle(DimStyleId.Standard)!;
        Assert.Equal(DimStyle.CreateStandard(LengthUnit.Foot), standard);
        Assert.Equal(ArrowKind.Tick, standard.Arrow);

        // A modified style keeps the usual rule: numbers kept (reinterpret) or physical size kept (rescale).
        var big = doc.State.FindDimStyle(bigId)!;
        Assert.Equal(rescale ? 5 / 304.8 : 5, big.TextHeight, 1e-12);
        Assert.Null(doc.State.Validate(Tolerance.Default));
    }
}
