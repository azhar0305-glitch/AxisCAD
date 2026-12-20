using AxisCAD.Commands.Edit;
using AxisCAD.Commands.Properties;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>D-048: transparency in the inspector, MATCHPROP and the layer table, each one undoable change.</summary>
public class TransparencyCommandTests
{
    [Fact]
    public void The_inspector_sets_and_clears_transparency_and_refuses_values_out_of_range()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var a = new LineEntity(EntityId.New(), LayerId.Zero, Point2.Origin, new Point2(10, 0));
        var b = new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(20, 0), 2);
        using (var tx = doc.BeginTransaction("seed"))
        {
            tx.Add(a);
            tx.Add(b);
            tx.Commit();
        }

        var row = PropertyEditor.Describe(doc.State, [a.Id]).Single(r => r.Key == "transparency");
        Assert.Equal("ByLayer", row.Value);

        Assert.True(PropertyEditor.Apply(doc, [a.Id, b.Id], "transparency", "40%").Success);
        Assert.All(doc.State.Entities.Values, e => Assert.Equal(40, e.Transparency));
        Assert.Equal("Change transparency", doc.UndoDescription);
        Assert.Equal("40%", PropertyEditor.Describe(doc.State, [a.Id, b.Id]).Single(r => r.Key == "transparency").Value);

        Assert.False(PropertyEditor.Apply(doc, [a.Id], "transparency", "95").Success);
        Assert.False(PropertyEditor.Apply(doc, [a.Id], "transparency", "-5").Success);
        Assert.False(PropertyEditor.Apply(doc, [a.Id], "transparency", "12.5").Success);
        Assert.Equal(40, doc.State.Entities[a.Id].Transparency);

        Assert.True(PropertyEditor.Apply(doc, [a.Id], "transparency", "bylayer").Success);
        Assert.Null(doc.State.Entities[a.Id].Transparency);
        doc.Undo();
        Assert.Equal(40, doc.State.Entities[a.Id].Transparency);

        // MATCHPROP carries it with the layer and colour.
        var matched = MatchPropCommand.Match(doc.State.Entities[a.Id] with { Transparency = null }, doc.State.Entities[b.Id]);
        Assert.Equal(40, matched.Transparency);
    }

    [Fact]
    public void Layer_transparency_is_validated_and_undoable()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        Assert.False(LayerEdits.SetTransparency(doc, LayerId.Zero, 91).Success);
        Assert.True(LayerEdits.SetTransparency(doc, LayerId.Zero, 25).Success);
        Assert.Equal(25, doc.State.FindLayer(LayerId.Zero)!.Transparency);
        Assert.Equal("Layer transparency 0", doc.UndoDescription);
        doc.Undo();
        Assert.Equal(0, doc.State.FindLayer(LayerId.Zero)!.Transparency);

        Assert.True(LayerEdits.TryParseTransparency("ByLayer", allowByLayer: true, out var none) && none is null);
        Assert.False(LayerEdits.TryParseTransparency("ByLayer", allowByLayer: false, out _));
        Assert.True(LayerEdits.TryParseTransparency(" 90 % ", allowByLayer: false, out var most) && most == 90);
    }
}
