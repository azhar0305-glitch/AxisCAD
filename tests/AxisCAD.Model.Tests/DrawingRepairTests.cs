using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Model.Tests;

/// <summary>D-065: the repairs AUDIT and RECOVER make.</summary>
public sealed class DrawingRepairTests
{
    [Fact]
    public void Repair_rebuilds_the_draw_order_and_drops_a_constraint_on_a_missing_object()
    {
        var state = DrawingState.CreateEmpty(LengthUnit.Millimeter);
        var a = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), new Point2(10, 0));
        var b = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(0, 5), new Point2(10, 5));
        var missing = EntityId.New();
        var broken = state with
        {
            Entities = state.Entities.Add(a.Id, a).Add(b.Id, b),
            DrawOrder = [a.Id, a.Id, missing], // b unlisted, a repeated, one missing
            Constraints = [new Constraint(ConstraintId.New(), ConstraintKind.Horizontal, [new GeometryRef(missing, GeometryPart.Object)])],
        };
        Assert.NotNull(broken.Validate(Tolerance.Default));

        var report = DrawingRepair.Repair(broken, Tolerance.Default);
        Assert.NotNull(report.State);
        Assert.Equal([a.Id, b.Id], report.State!.DrawOrder);
        Assert.Empty(report.State.Constraints);
        Assert.Equal(3, report.Fixes.Count); // draw order, unlisted object, constraint
        Assert.False(DrawingRepair.Repair(report.State, Tolerance.Default).Changed);
    }

    [Fact]
    public void Repair_adds_layer_zero_and_renames_a_repeated_layer_name()
    {
        var state = DrawingState.CreateEmpty(LengthUnit.Millimeter);
        var broken = state with { Layers = [new Layer(LayerId.New(), "A"), new Layer(LayerId.New(), "a")], CurrentLayerId = LayerId.New() };
        var report = DrawingRepair.Repair(broken, Tolerance.Default);
        Assert.Equal(["0", "A", "a (2)"], report.State!.Layers.Select(l => l.Name));
        Assert.Equal(LayerId.Zero, report.State.CurrentLayerId);
    }
}
