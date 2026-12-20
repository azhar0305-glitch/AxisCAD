using System.Text;
using AxisCAD.Geometry;
using AxisCAD.IO.Native;
using AxisCAD.Model;

namespace AxisCAD.IO.Tests;

/// <summary>I-01 for hatches: loops (polyline and ellipse), pattern, boundary references and detached state survive save/load.</summary>
public class HatchFormatTests
{
    private static DrawingState State()
    {
        var doc = new CadDocument(LengthUnit.Meter);
        var outer = new PolylineEntity(EntityId.New(), LayerId.Zero,
            [new(new Point2(0, 0)), new(new Point2(30, 0), 0.25), new(new Point2(30, 20)), new(new Point2(0, 20))], true);
        var hole = new EllipseEntity(EntityId.New(), LayerId.Zero, new Point2(15, 10), new Vector2(4, 1), 0.5, 0, Angles.TwoPi);
        using var tx = doc.BeginTransaction("seed");
        tx.Add(outer);
        tx.Add(hole);
        tx.Add(new HatchEntity(EntityId.New(), LayerId.Zero,
            [HatchGeometry.LoopFrom(outer, out _)!, HatchGeometry.LoopFrom(hole, out _)!],
            new HatchPattern(HatchPatternKind.Cross, 0.3, 0.75, 2, new Point2(1, 2)))
        {
            Boundaries = [outer.Id, hole.Id],
        });
        tx.Add(new HatchEntity(EntityId.New(), LayerId.Zero, [HatchGeometry.LoopFrom(new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(50, 0), 3), out _)!],
            HatchPattern.Solid) { IsDetached = true });
        tx.Commit();
        return doc.State;
    }

    [Fact]
    public void Hatches_round_trip()
    {
        var state = State();
        var loaded = NativeFormat.Read(new MemoryStream(NativeFormat.Serialize(Guid.NewGuid(), state))).State;
        Assert.True(loaded.ContentEquals(state));
        var cross = loaded.Entities.Values.OfType<HatchEntity>().Single(h => h.Pattern.Kind == HatchPatternKind.Cross);
        Assert.True(cross.IsAssociative);
        Assert.Equal(1.5, cross.Pattern.EffectiveSpacing, 12);
        Assert.True(loaded.Entities.Values.OfType<HatchEntity>().Single(h => h.Pattern.Kind == HatchPatternKind.Solid).IsDetached);
    }

    [Theory]
    [InlineData("\"kind\": \"cross\"", "\"kind\": \"dots\"")]
    [InlineData("\"spacing\": 0.75", "\"spacing\": 0")]
    [InlineData("\"ratio\": 0.5", "\"ratio\": 0")]
    public void Invalid_hatches_are_rejected(string find, string replace)
    {
        var json = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), State()));
        var index = json.IndexOf(find, StringComparison.Ordinal);
        Assert.True(index >= 0, find);
        var tampered = json[..index] + replace + json[(index + find.Length)..];
        Assert.ThrowsAny<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(tampered))));
    }

    [Fact]
    public void A_boundary_reference_to_a_missing_entity_is_rejected()
    {
        var state = State();
        var outer = state.Entities.Values.OfType<PolylineEntity>().Single();
        var json = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), state));
        var at = json.LastIndexOf(outer.Id.ToString(), StringComparison.Ordinal); // the reference in "boundaries"
        Assert.True(at > json.IndexOf("\"boundaries\"", StringComparison.Ordinal));
        json = json[..at] + Guid.NewGuid() + json[(at + outer.Id.ToString().Length)..];
        Assert.ThrowsAny<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(json))));
    }
}
