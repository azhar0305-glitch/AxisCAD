using System.Collections.Immutable;
using AxisCAD.Commands.Inquiry;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>D-057: what a screen reader is told about the drawing's objects.</summary>
public sealed class ObjectDescriptionsTests
{
    private static readonly Layer Walls = new(LayerId.New(), "Walls");

    private static (DrawingState State, LineEntity Wall, CircleEntity Tree, CircleEntity Pond) Site()
    {
        var empty = DrawingState.CreateEmpty(LengthUnit.Millimeter);
        var wall = new LineEntity(EntityId.New(), Walls.Id, Point2.Origin, new Point2(100, 0));
        var tree = new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(5, 5), 1);
        var pond = new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(50, 50), 10);
        Entity[] entities = [wall, tree, pond];
        var state = empty with
        {
            Layers = empty.Layers.Add(Walls),
            Entities = entities.ToImmutableDictionary(x => x.Id, x => x),
            DrawOrder = [.. entities.Select(x => x.Id)],
        };
        return (state, wall, tree, pond);
    }

    [Fact]
    public void An_object_is_described_by_type_layer_and_its_main_values()
    {
        var (state, wall, _, _) = Site();

        var text = ObjectDescriptions.Describe(state, wall);

        Assert.StartsWith("Line, layer Walls. ", text, StringComparison.Ordinal);
        Assert.Contains("Start ", text, StringComparison.Ordinal);
        Assert.Contains("End ", text, StringComparison.Ordinal);
        Assert.Contains("Length 100", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ByLayer", text, StringComparison.Ordinal); // by-layer colour and transparency say nothing
        Assert.DoesNotContain("..", text, StringComparison.Ordinal);
        Assert.EndsWith(".", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_circle_gives_its_centre_and_radius()
    {
        var (state, _, _, pond) = Site();

        var text = ObjectDescriptions.Describe(state, pond);

        Assert.StartsWith("Circle, layer 0. ", text, StringComparison.Ordinal);
        Assert.Contains("Centre ", text, StringComparison.Ordinal);
        Assert.Contains("Radius 10", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_summary_names_the_space_counts_and_selection()
    {
        var (state, _, _, _) = Site();

        Assert.Equal("Model space. 3 objects, 2 in view. Nothing selected.", ObjectDescriptions.Summary(state, inView: 2, listed: 2, selected: 0));
        Assert.Equal(
            "Model space. 3 objects, 3 in view. The first 1 in view are listed; zoom in to list the others. 2 selected.",
            ObjectDescriptions.Summary(state, inView: 3, listed: 1, selected: 2));
        Assert.Equal("Model space. No objects. Nothing selected.", ObjectDescriptions.Summary(DrawingState.CreateEmpty(LengthUnit.Millimeter), 0, 0, 0));
    }

    [Fact]
    public void A_selection_is_one_description_or_a_count_by_type()
    {
        var (state, wall, tree, pond) = Site();

        Assert.Equal("Nothing selected.", ObjectDescriptions.Selection(state, []));
        Assert.Equal("Selected: " + ObjectDescriptions.Describe(state, wall), ObjectDescriptions.Selection(state, [wall.Id]));
        Assert.Equal("3 selected: Circle 2, Line 1.", ObjectDescriptions.Selection(state, [wall.Id, tree.Id, pond.Id]));
        Assert.Equal("Nothing selected.", ObjectDescriptions.Selection(state, [EntityId.New()])); // erased meanwhile
    }

    [Theory]
    [InlineData("start", true)]
    [InlineData("center", true)]
    [InlineData("vertex3", true)]
    [InlineData("vertexCount", false)]
    [InlineData("length", false)]
    [InlineData("snap", false)]
    [InlineData("ltscale", false)]
    public void Only_point_rows_offer_relative_point_input(string key, bool point) =>
        Assert.Equal(point, Properties.PropertyEditor.IsPoint(key));
}
