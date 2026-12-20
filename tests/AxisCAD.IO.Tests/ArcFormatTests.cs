using System.Text;
using AxisCAD.Geometry;
using AxisCAD.IO.Native;
using AxisCAD.Model;

namespace AxisCAD.IO.Tests;

/// <summary>I-01 for the arc entity and layer flags added in Milestone 2.</summary>
public class ArcFormatTests
{
    private static DrawingState StateWithArcAndLayers()
    {
        var doc = new CadDocument(LengthUnit.Inch);
        LayerEdits.Create(doc, "Walls", out var walls, makeCurrent: true);
        LayerEdits.SetColor(doc, walls, CadColor.FromRgb(10, 20, 30));
        LayerEdits.Create(doc, "Frozen", out var frozen);
        LayerEdits.SetFrozen(doc, frozen, true);
        using var tx = doc.BeginTransaction("seed");
        tx.Add(ArcEntity.Create(EntityId.New(), walls, new Arc2(new Point2(1.1, 2.2), 3.3, 0.7, -1.9)) with { Color = CadColor.FromRgb(1, 2, 3) });
        tx.Commit();
        return doc.State;
    }

    [Fact]
    public void Arc_and_layer_flags_round_trip_exactly()
    {
        var state = StateWithArcAndLayers();
        var loaded = NativeFormat.Read(new MemoryStream(NativeFormat.Serialize(Guid.NewGuid(), state)));
        Assert.True(loaded.State.ContentEquals(state));
        var arc = loaded.State.Entities.Values.OfType<ArcEntity>().Single();
        Assert.True(arc.Sweep > 0);
    }

    [Theory]
    [InlineData("\"sweep\":", "\"sweep\":7,\"x\":", "")]          // sweep beyond 360 degrees
    [InlineData("\"radius\":", "\"radius\":-1,\"x\":", "")]       // negative radius
    public void Invalid_arcs_are_rejected(string find, string replace, string fragment)
    {
        var json = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), StateWithArcAndLayers()));
        var index = json.IndexOf(find, StringComparison.Ordinal);
        Assert.True(index >= 0);
        var end = json.IndexOfAny([',', '}'], index + find.Length);
        var tampered = json[..index] + replace + json[(end + 1)..];
        var ex = Assert.ThrowsAny<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(tampered))));
        Assert.Contains(fragment, ex.Message, StringComparison.Ordinal);
    }
}
