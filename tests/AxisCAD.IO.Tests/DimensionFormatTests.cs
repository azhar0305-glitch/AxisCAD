using System.Text;
using AxisCAD.Geometry;
using AxisCAD.IO.Native;
using AxisCAD.Model;

namespace AxisCAD.IO.Tests;

/// <summary>I-01 for dimension styles and dimensions: references, overrides and detached state survive save/load.</summary>
public class DimensionFormatTests
{
    private static (DrawingState State, EntityId Line) State()
    {
        var doc = new CadDocument(LengthUnit.Meter);
        Assert.True(DimStyleEdits.Create(doc, "Site", doc.State.CurrentDimStyle with { Precision = 1, Arrow = ArrowKind.Tick, Scale = 2 }, out _).Success);
        var line = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Point2(30, 0));
        using var tx = doc.BeginTransaction("seed");
        tx.Add(line);
        tx.Add(new DimensionEntity(EntityId.New(), LayerId.Zero, DimensionKind.Linear, line.Start, line.End, line.Start, new Point2(15, -2),
            doc.State.CurrentDimStyle, doc.State.Units)
        {
            Ref1 = new DimRef(line.Id, DimFeature.Start),
            Ref2 = new DimRef(line.Id, DimFeature.End),
            Override = "<> FRONTAGE",
        });
        tx.Add(new DimensionEntity(EntityId.New(), LayerId.Zero, DimensionKind.Angular, new Point2(1, 0), new Point2(0, 1), Point2.Origin, new Point2(1, 1),
            doc.State.FindDimStyle(DimStyleId.Standard)!, doc.State.Units) { IsDetached = true });
        tx.Commit();
        return (doc.State, line.Id);
    }

    [Fact]
    public void Dimensions_round_trip_with_references()
    {
        var (state, lineId) = State();
        var loaded = NativeFormat.Read(new MemoryStream(NativeFormat.Serialize(Guid.NewGuid(), state))).State;
        Assert.True(loaded.ContentEquals(state));
        var linear = loaded.Entities.Values.OfType<DimensionEntity>().Single(d => d.Kind == DimensionKind.Linear);
        Assert.Equal(new DimRef(lineId, DimFeature.End), linear.Ref2);
        Assert.Equal("30.0 FRONTAGE", linear.DisplayText);
        Assert.True(loaded.Entities.Values.OfType<DimensionEntity>().Single(d => d.Kind == DimensionKind.Angular).IsDetached);
    }

    [Theory]
    [InlineData("\"kind\": \"linear\"", "\"kind\": \"ordinate\"")]
    [InlineData("\"feature\": \"end\"", "\"feature\": \"quadrant\"")]
    [InlineData("\"arrow\": \"tick\"", "\"arrow\": \"dot\"")]
    [InlineData("\"precision\": 1", "\"precision\": 12")]
    public void Invalid_dimensions_are_rejected(string find, string replace)
    {
        var json = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), State().State));
        var index = json.IndexOf(find, StringComparison.Ordinal);
        Assert.True(index >= 0, find);
        var tampered = json[..index] + replace + json[(index + find.Length)..];
        Assert.ThrowsAny<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(tampered))));
    }

    [Fact]
    public void A_reference_to_a_missing_entity_is_rejected()
    {
        var (state, lineId) = State();
        var json = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), state));
        var tampered = json.Replace($"\"entity\": \"{lineId}\"", $"\"entity\": \"{Guid.NewGuid():D}\"", StringComparison.Ordinal);
        Assert.NotEqual(json, tampered);
        Assert.ThrowsAny<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(tampered))));
    }
}
