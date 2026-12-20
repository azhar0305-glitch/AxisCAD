using System.Text;
using System.Text.Json.Nodes;
using AxisCAD.Geometry;
using AxisCAD.IO.Native;
using AxisCAD.Model;

namespace AxisCAD.IO.Tests;

/// <summary>D-065: RECOVER reads what it can of a damaged drawing and repairs the rest.</summary>
public sealed class RecoverFormatTests
{
    private static readonly LayerId Walls = LayerId.New();

    private static DrawingState Sample()
    {
        var state = DrawingState.CreateEmpty(LengthUnit.Millimeter);
        var line = new LineEntity(EntityId.New(), Walls, new Point2(0, 0), new Point2(100, 0));
        var circle = new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(50, 50), 10);
        var text = new TextEntity(EntityId.New(), LayerId.Zero, new Point2(0, 20), "Kept", 2.5, 0, state.TextStyles[0]);
        return state with
        {
            Layers = state.Layers.Add(new Layer(Walls, "Walls")),
            CurrentLayerId = Walls,
            Entities = state.Entities.Add(line.Id, line).Add(circle.Id, circle).Add(text.Id, text),
            DrawOrder = [line.Id, circle.Id, text.Id],
        };
    }

    private static MemoryStream Stream(JsonNode node) => new(Encoding.UTF8.GetBytes(node.ToJsonString()));

    [Fact]
    public void Recover_keeps_what_it_can_read_and_lists_each_repair()
    {
        var json = JsonNode.Parse(NativeFormat.Serialize(Guid.NewGuid(), Sample()))!;
        var layers = json["layers"]!.AsArray();
        layers.Remove(layers.Single(l => (string?)l!["name"] == "Walls"));  // the line's layer, and the current layer
        var entities = json["entities"]!.AsArray();
        entities.Single(e => (string?)e!["type"] == "circle")!["radius"] = -5;  // an invalid object
        entities.Add(new JsonObject { ["type"] = "teapot", ["id"] = Guid.NewGuid().ToString(), ["layer"] = Guid.Empty.ToString(), ["color"] = (string?)entities[0]!["color"] });  // an unreadable one

        Assert.Throws<NativeFormatException>(() => NativeFormat.Read(Stream(json)));

        var recovered = NativeFormat.Recover(Stream(json));
        var state = recovered.Drawing.State;
        Assert.Null(state.Validate(Tolerance.Default));
        Assert.Equal(LayerId.Zero, state.CurrentLayerId);
        Assert.Equal(LayerId.Zero, state.Entities.Values.OfType<LineEntity>().Single().LayerId);
        Assert.Equal("Kept", state.Entities.Values.OfType<TextEntity>().Single().Content);
        Assert.Empty(state.Entities.Values.OfType<CircleEntity>());
        Assert.Contains(recovered.Problems, p => p.Contains("unknown entity type 'teapot'", StringComparison.Ordinal));
        Assert.Contains(recovered.Problems, p => p.StartsWith("The current layer was missing", StringComparison.Ordinal));
        Assert.Contains(recovered.Problems, p => p.StartsWith("Moved 1 object on a missing layer", StringComparison.Ordinal));
        Assert.Contains(recovered.Problems, p => p.StartsWith("Removed a damaged circle", StringComparison.Ordinal));

        // The recovered drawing saves and opens normally.
        var again = NativeFormat.Read(new MemoryStream(NativeFormat.Serialize(recovered.Drawing.DocumentId, state)));
        Assert.Equal(2, again.State.Entities.Count);
    }

    [Fact]
    public void Recover_fills_in_missing_settings_and_repeated_identifiers()
    {
        var json = JsonNode.Parse(NativeFormat.Serialize(Guid.NewGuid(), Sample()))!;
        json.AsObject().Remove("settings");
        var entities = json["entities"]!.AsArray();
        entities.Add(JsonNode.Parse(entities[0]!.ToJsonString()));  // the same object twice

        var recovered = NativeFormat.Recover(Stream(json));
        Assert.Equal(3, recovered.Drawing.State.Entities.Count);
        Assert.Contains(recovered.Problems, p => p.Contains("repeats another object", StringComparison.Ordinal));
        Assert.Contains(recovered.Problems, p => p.StartsWith("'settings' could not be read", StringComparison.Ordinal));
    }

    [Fact]
    public void Recover_reports_nothing_for_a_sound_drawing_and_refuses_what_is_not_a_drawing()
    {
        var sound = NativeFormat.Recover(new MemoryStream(NativeFormat.Serialize(Guid.NewGuid(), Sample())));
        Assert.Empty(sound.Problems);
        Assert.Equal(3, sound.Drawing.State.Entities.Count);

        Assert.Throws<NativeFormatException>(() => NativeFormat.Recover(new MemoryStream(Encoding.UTF8.GetBytes("{\"format\": \"other\"}"))));
        Assert.Throws<NativeFormatException>(() => NativeFormat.Recover(new MemoryStream(Encoding.UTF8.GetBytes("{ truncated"))));
    }
}
