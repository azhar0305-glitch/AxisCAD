using System.Text;
using AxisCAD.Geometry;
using AxisCAD.IO.Native;
using AxisCAD.Model;

namespace AxisCAD.IO.Tests;

/// <summary>I-01 for ellipses and elliptical arcs.</summary>
public class EllipseFormatTests
{
    private static DrawingState State()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        using var tx = doc.BeginTransaction("seed");
        tx.Add(EllipseEntity.Create(EntityId.New(), LayerId.Zero, Ellipse2.Full(new Point2(1.25, -3.5), new Vector2(3, 4), 0.4)));
        tx.Add(EllipseEntity.Create(EntityId.New(), LayerId.Zero, new Ellipse2(new Point2(10, 10), new Vector2(0, 2), 0.25, 1.1, -2.3))
            with { Color = CadColor.FromRgb(9, 8, 7) });
        tx.Commit();
        return doc.State;
    }

    [Fact]
    public void Ellipses_round_trip_exactly()
    {
        var state = State();
        var loaded = NativeFormat.Read(new MemoryStream(NativeFormat.Serialize(Guid.NewGuid(), state)));
        Assert.True(loaded.State.ContentEquals(state));
        var list = loaded.State.Entities.Values.OfType<EllipseEntity>().ToList();
        Assert.Equal(2, list.Count);
        Assert.Contains(list, e => e.IsFull);
        Assert.Contains(list, e => !e.IsFull && e.Sweep > 0);
    }

    [Theory]
    [InlineData("\"ratio\":", "\"ratio\":1.5,\"x\":")]   // minor longer than major
    [InlineData("\"ratio\":", "\"ratio\":0,\"x\":")]     // degenerate
    [InlineData("\"sweep\":", "\"sweep\":-1,\"x\":")]    // clockwise sweep is not a stored form
    public void Invalid_ellipses_are_rejected(string find, string replace)
    {
        var json = Encoding.UTF8.GetString(NativeFormat.Serialize(Guid.NewGuid(), State()));
        var index = json.IndexOf(find, StringComparison.Ordinal);
        Assert.True(index >= 0);
        var end = json.IndexOfAny([',', '}'], index + find.Length);
        var tampered = json[..index] + replace + json[(end + 1)..];
        Assert.ThrowsAny<NativeFormatException>(() => NativeFormat.Read(new MemoryStream(Encoding.UTF8.GetBytes(tampered))));
    }
}
