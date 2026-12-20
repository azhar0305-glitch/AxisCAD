using AxisCAD.Commands.Edit;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>MATCHPROP, DRAWORDER, SELECTALL and QSELECT (M6 core gaps).</summary>
public class OrganizeCommandTests
{
    private static (CadDocument Doc, CommandEngine Engine, LayerId Walls, LayerId Locked) Setup()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        LayerEdits.Create(doc, "Walls", out var walls);
        LayerEdits.Create(doc, "Locked", out var locked);
        var e = new CommandEngine(doc, CommandCatalog.CreateDefault()) { PickRadius = 0.5 };
        return (doc, e, walls, locked);
    }

    private static T Add<T>(CadDocument doc, T entity)
        where T : Entity
    {
        using var tx = doc.BeginTransaction("seed");
        tx.Add(entity);
        tx.Commit();
        return entity;
    }

    private static LineEntity Line(LayerId layer, double y) => new(EntityId.New(), layer, new Point2(0, y), new Point2(10, y));

    [Fact]
    public void Matchprop_copies_layer_and_colour_to_selected_objects_in_one_undo_step()
    {
        var (doc, e, walls, _) = Setup();
        var source = Add(doc, Line(walls, 0) with { Color = CadColor.FromRgb(10, 20, 30) });
        var a = Add(doc, Line(LayerId.Zero, 5));
        var b = Add(doc, new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(30, 30), 2));
        var before = doc.State;

        e.SubmitText("MA");
        e.SubmitText("5,0"); // pick the source
        e.Selection.Add([a.Id, b.Id, source.Id]);
        e.Enter();

        Assert.True(e.IsIdle);
        foreach (var id in new[] { a.Id, b.Id })
        {
            Assert.Equal(walls, doc.State.Entities[id].LayerId);
            Assert.Equal(CadColor.FromRgb(10, 20, 30), doc.State.Entities[id].Color);
        }

        Assert.Single(doc.State.Entities.Values.OfType<CircleEntity>());
        Assert.True(doc.Undo());
        Assert.True(before.ContentEquals(doc.State));
    }

    [Fact]
    public void Matchprop_copies_text_style_and_height_between_texts()
    {
        var s = TextStyle.CreateStandard();
        var source = new TextEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), "A", 5, 0, s);
        var target = new TextEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), "B", 2, 0, s with { WidthFactor = 0.8 });
        var matched = Assert.IsType<TextEntity>(MatchPropCommand.Match(target, source));
        Assert.Equal(5, matched.Height);
        Assert.Equal(s, matched.Style);
        Assert.Equal("B", matched.Content);
    }

    [Fact]
    public void Draworder_moves_objects_to_front_and_back_keeping_relative_order()
    {
        var (doc, e, walls, _) = Setup();
        var l1 = Add(doc, Line(walls, 1));
        var l2 = Add(doc, Line(walls, 2));
        var l3 = Add(doc, Line(walls, 3));
        var l4 = Add(doc, Line(walls, 4));

        e.Selection.Add([l3.Id, l1.Id]);
        e.SubmitText("DR");
        e.SubmitText("F");
        Assert.Equal([l2.Id, l4.Id, l1.Id, l3.Id], doc.State.DrawOrder);

        e.Selection.Clear(); // the reordered objects stay selected
        e.Selection.Add([l4.Id]);
        e.SubmitText("DRAWORDER");
        e.SubmitText("B");
        Assert.Equal([l4.Id, l2.Id, l1.Id, l3.Id], doc.State.DrawOrder);
        Assert.Null(doc.State.Validate(Tolerance.Default));

        Assert.True(doc.Undo());
        Assert.Equal([l2.Id, l4.Id, l1.Id, l3.Id], doc.State.DrawOrder);
    }

    [Fact]
    public void Draworder_refuses_objects_on_locked_layers()
    {
        var (doc, _, _, locked) = Setup();
        var l1 = Add(doc, Line(locked, 1));
        Add(doc, Line(LayerId.Zero, 2));
        LayerEdits.SetLocked(doc, locked, true);
        using var tx = doc.BeginTransaction("reorder");
        Assert.Throws<TransactionException>(() => tx.Reorder([l1.Id], toFront: true));
    }

    [Fact]
    public void Selectall_and_qselect_pick_only_editable_objects_of_the_current_space()
    {
        var (doc, e, walls, locked) = Setup();
        var l1 = Add(doc, Line(walls, 1));
        var l2 = Add(doc, Line(LayerId.Zero, 2) with { Color = CadColor.FromRgb(255, 0, 0) });
        var c = Add(doc, new CircleEntity(EntityId.New(), walls, new Point2(0, 0), 3));
        Add(doc, Line(locked, 3));
        LayerEdits.SetLocked(doc, locked, true);

        e.SubmitText("SELECTALL");
        Assert.True(e.IsIdle);
        Assert.Equal([l1.Id, l2.Id, c.Id], e.Selection.Items);

        e.SubmitText("QSELECT");
        e.SubmitText("Line");
        e.SubmitText("walls");
        e.Enter();
        Assert.Equal([l1.Id], e.Selection.Items);

        e.SubmitText("QSELECT");
        e.Enter(); // any type
        e.Enter(); // any layer
        e.SubmitText("#FF0000");
        Assert.Equal([l2.Id], e.Selection.Items);

        e.SubmitText("QSELECT");
        e.SubmitText("Circle");
        e.SubmitText("NoSuchLayer");
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.Contains("no layer", StringComparison.Ordinal));
        e.Enter();
        e.Enter();
        Assert.Equal([c.Id], e.Selection.Items);
        Assert.False(doc.CanRedo);
    }
}