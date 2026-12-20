using System.Collections.Immutable;
using AxisCAD.Geometry;
using AxisCAD.Model;
using AxisCAD.Rendering;
using SkiaSharp;

namespace AxisCAD.Rendering.Tests;

/// <summary>D-054 on screen: constraint markers and dimensional constraint labels, drawn only when asked and only on screen.</summary>
public sealed class ConstraintRenderingTests
{
    private static readonly LineEntity A = new(EntityId.New(), LayerId.Zero, new Point2(-30, 0), new Point2(30, 0));
    private static readonly LineEntity B = new(EntityId.New(), LayerId.Zero, new Point2(30, 0), new Point2(30, 30));

    private static DrawingState State()
    {
        Entity[] entities = [A, B];
        return DrawingState.CreateEmpty(LengthUnit.Millimeter) with
        {
            Entities = entities.ToImmutableDictionary(e => e.Id),
            DrawOrder = entities.Select(e => e.Id).ToImmutableList(),
            Constraints =
            [
                new Constraint(ConstraintId.New(), ConstraintKind.Horizontal, [new GeometryRef(A.Id, GeometryPart.Object)]),
                new Constraint(ConstraintId.New(), ConstraintKind.Perpendicular, [new GeometryRef(A.Id, GeometryPart.Object), new GeometryRef(B.Id, GeometryPart.Object)]),
                new Constraint(ConstraintId.New(), ConstraintKind.Distance, [new GeometryRef(A.Id, GeometryPart.Start), new GeometryRef(A.Id, GeometryPart.End)])
                {
                    Name = "d1", Value = 60, Location = new Point2(0, -20),
                },
            ],
        };
    }

    private static RenderFrame Frame(DrawingState state, bool show) => new()
    {
        View = new ViewTransform(0, 0, 1, 100, 100),
        DpiScale = 1,
        State = state,
        Theme = RenderTheme.Dark,
        ShowGrid = false,
        ShowAxes = false,
        Selected = ImmutableHashSet<EntityId>.Empty,
        ShowConstraints = show,
    };

    private static int CountConstraintPixels(DrawingState state, bool show)
    {
        var info = new SKImageInfo(100, 100, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        using var renderer = new SceneRenderer();
        renderer.Render(surface.Canvas, Frame(state, show));
        using var image = surface.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        var target = RenderTheme.Dark.Constraint;
        var count = 0;
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                var c = bitmap.GetPixel(x, y);
                if (Math.Abs(c.Red - target.Red) < 40 && Math.Abs(c.Green - target.Green) < 40 && Math.Abs(c.Blue - target.Blue) < 40)
                {
                    count++;
                }
            }
        }

        return count;
    }

    [Fact]
    public void Markers_sit_beside_the_parts_and_labels_at_their_place()
    {
        var (markers, labels) = ConstraintOverlay.Layout(Frame(State(), show: true));

        // Horizontal at A's middle; perpendicular at A's and B's middles, the one on A beside the horizontal marker.
        Assert.Equal(3, markers.Count);
        var atA = markers.Where(m => Math.Abs(m.Y - 56) < 1e-9 && m.X < 80).OrderBy(m => m.X).ToList();
        Assert.Equal([ConstraintKind.Horizontal, ConstraintKind.Perpendicular], atA.Select(m => m.Kind));
        Assert.Equal(ConstraintOverlay.MarkerSize + 2, atA[1].X - atA[0].X, 9);

        var label = Assert.Single(labels);
        Assert.Equal("d1 = 60", label.Text);
        Assert.Equal(50, label.X, 9);
        Assert.Equal(70, label.Y, 9); // screen Y grows downward
        Assert.Equal(2, label.Targets.Count);
    }

    [Fact]
    public void Constraints_are_drawn_only_when_shown()
    {
        Assert.Equal(0, CountConstraintPixels(State(), show: false));
        var shown = CountConstraintPixels(State(), show: true);
        Assert.True(shown > 100, $"only {shown} pixels in the constraint colour");
    }

    [Fact]
    public void Constraints_on_hidden_layers_are_not_drawn()
    {
        var state = State();
        state = state with { Layers = state.Layers.Select(l => l with { IsVisible = false }).ToImmutableList() };
        var (markers, labels) = ConstraintOverlay.Layout(Frame(state, show: true));
        Assert.Empty(markers);
        Assert.Empty(labels);
    }
}
