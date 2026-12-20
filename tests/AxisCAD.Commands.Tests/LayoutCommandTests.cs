using AxisCAD.Commands.Properties;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>Layouts and viewports through the command engine (PRT-02).</summary>
public sealed class LayoutCommandTests
{
    private static (CadDocument Doc, CommandEngine Engine) Run(LengthUnit units, params string[] input)
    {
        var doc = new CadDocument(units);
        var e = new CommandEngine(doc, CommandCatalog.CreateDefault());
        Submit(e, input);
        return (doc, e);
    }

    private static void Submit(CommandEngine e, params string[] input)
    {
        foreach (var t in input)
        {
            e.SubmitText(t);
        }
    }

    private static string LastMessage(CommandEngine e) => e.History[^1].Text;

    [Fact]
    public void Plan_on_a_layout_at_1_to_50_end_to_end()
    {
        // Model: a 5 m wall. Layout: viewport, exact scale, title text, all in paper millimetres.
        var (doc, e) = Run(LengthUnit.Millimeter, "LINE", "0,0", "5000,0", "", "LAYOUT", "N", "Plan");
        var s = doc.State;
        var layout = Assert.Single(s.Layouts);
        Assert.Equal("Plan", layout.Name);
        Assert.Equal(layout.Id, s.ActiveLayoutId);

        Submit(e, "MVIEW", "20,20", "220,120");
        var vp = Assert.IsType<ViewportEntity>(doc.State.Entities[doc.State.ActiveLayout!.PaperOrder.Single()]);
        Assert.Equal(new Bounds2(20, 20, 220, 120), vp.Bounds);
        Assert.Equal(200 / 5000.0, vp.Scale, 15); // fitted to the model extents
        Assert.Contains("1:25", LastMessage(e), StringComparison.Ordinal);

        Submit(e, "VPSCALE", "20,70", "1:50");
        vp = (ViewportEntity)doc.State.Entities[vp.Id];
        Assert.Equal(0.02, vp.Scale, 15);
        Assert.Equal(new Point2(2500, 0), vp.ViewCenter);

        // Coordinates typed on a layout are paper millimetres even in a feet drawing would be (here mm anyway).
        Submit(e, "LINE", "20,10", "220,10", "");
        Assert.Equal(2, doc.State.ActiveLayout!.PaperOrder.Count);
        Assert.Single(doc.State.DrawOrder); // model untouched

        // One undo step per action; undo the scale.
        doc.Undo();
        doc.Undo();
        Assert.Equal(0.04, ((ViewportEntity)doc.State.Entities[vp.Id]).Scale, 15);
    }

    [Fact]
    public void Paper_input_is_millimetres_in_an_imperial_drawing()
    {
        var (doc, e) = Run(LengthUnit.Foot, "LAYOUT", "N", "", "LINE", "0,0", "100,0", "");
        var line = Assert.IsType<LineEntity>(doc.State.OrderedEntities.Single());
        Assert.Equal(new Point2(100, 0), line.End); // 100 mm, not 100 ft
        Assert.Equal(LengthUnit.Millimeter, doc.State.ActiveUnits);
        Assert.Equal("Layout1", doc.State.ActiveLayout!.Name);

        Submit(e, "LAYOUT", "M");
        Assert.Null(doc.State.ActiveLayoutId);
        Submit(e, "LINE", "0,0", "1'6\",0", "");
        Assert.Contains(doc.State.ModelEntities, x => x is LineEntity l && l.End == new Point2(1.5, 0));
    }

    [Fact]
    public void Imperial_viewport_scale_and_fit()
    {
        var (doc, e) = Run(LengthUnit.Foot, "RECTANG", "0,0", "12,14", "LAYOUT", "N", "Sheet", "MVIEW", "F");
        var vp = (ViewportEntity)doc.State.OrderedEntities.Single();
        Assert.Equal(PageSetup.Default.PrintableBounds, vp.Bounds);

        Submit(e, "VPSCALE", $"{vp.Bounds.MinX},{vp.Center.Y}", "1/4\"=1'-0\"");
        vp = (ViewportEntity)doc.State.Entities[vp.Id];
        Assert.Equal(304.8 / 48, vp.Scale, 12);
        Assert.Equal(76.2, 12 * vp.Scale, 9); // 12 ft prints 76.2 mm
        Assert.Equal("1:48", DrawingScale.Describe(vp.Scale, LengthUnit.Foot));
    }

    [Fact]
    public void Locked_viewports_keep_their_view_and_vppan_moves_the_model()
    {
        var (doc, e) = Run(LengthUnit.Millimeter, "LINE", "0,0", "1000,0", "", "LAYOUT", "N", "", "MVIEW", "0,0", "100,100");
        var vp = (ViewportEntity)doc.State.OrderedEntities.Single();
        var before = vp.ViewCenter;

        Submit(e, "VPPAN", "0,50", "10,10", "30,10");
        vp = (ViewportEntity)doc.State.Entities[vp.Id];
        Assert.Equal(before.X - (20 / vp.Scale), vp.ViewCenter.X, 9);
        Assert.Equal(new Point2(50, 50), vp.Center); // frame unchanged

        Submit(e, "VPLOCK", "ON", "0,50", "");
        Assert.True(((ViewportEntity)doc.State.Entities[vp.Id]).IsLocked);
        Submit(e, "VPSCALE", "0,50");
        Assert.Contains("locked", LastMessage(e), StringComparison.Ordinal);
        var result = PropertyEditor.Apply(doc, [vp.Id], "vpScale", "1:10");
        Assert.False(result.Success);

        // The frame can still be moved.
        Submit(e, "MOVE");
        e.Selection.Add([vp.Id]);
        Submit(e, "", "0,0", "5,0");
        Assert.Equal(new Point2(55, 50), ((ViewportEntity)doc.State.Entities[vp.Id]).Center);
    }

    [Fact]
    public void Viewport_commands_need_a_layout_and_viewports_cannot_be_rotated()
    {
        var (doc, e) = Run(LengthUnit.Millimeter, "MVIEW");
        Assert.Contains("works on a layout", LastMessage(e), StringComparison.Ordinal);
        Assert.True(e.IsIdle);

        Submit(e, "LAYOUT", "N", "", "MVIEW", "0,0", "50,50");
        var vp = doc.State.OrderedEntities.Single();
        e.Selection.Add([vp.Id]);
        Submit(e, "ROTATE", "0,0", "30");
        Assert.Contains("cannot be rotated", LastMessage(e), StringComparison.Ordinal);
        Assert.Equal(vp, doc.State.Entities[vp.Id]);
    }

    [Fact]
    public void Layout_rename_delete_and_list()
    {
        var (doc, e) = Run(LengthUnit.Millimeter, "LAYOUT", "N", "A", "LINE", "0,0", "10,0", "", "LAYOUT", "N", "B");
        Submit(e, "LAYOUT", "R", "A", "Ground");
        Assert.Equal(["Ground", "B"], doc.State.Layouts.Select(l => l.Name));
        Submit(e, "LAYOUT", "N", "ground");
        Assert.Contains("already exists", LastMessage(e), StringComparison.Ordinal);
        e.Cancel();

        Submit(e, "LAYOUT", "L");
        Assert.Contains("Ground: A3 landscape, 1 object(s)", LastMessage(e), StringComparison.Ordinal);
        e.Cancel();

        Submit(e, "LAYOUT", "D", "Ground");
        Assert.Equal(["B"], doc.State.Layouts.Select(l => l.Name));
        Assert.Empty(doc.State.Entities);
        doc.Undo();
        Assert.Equal(2, doc.State.Layouts.Count);
        Assert.Single(doc.State.Entities);
    }

    [Fact]
    public void Viewport_properties_are_editable_in_paper_and_model_units()
    {
        var (doc, e) = Run(LengthUnit.Meter, "LINE", "0,0", "20,10", "", "LAYOUT", "N", "", "MVIEW", "10,10", "110,60");
        var vp = (ViewportEntity)doc.State.OrderedEntities.Single();
        var rows = PropertyEditor.Describe(doc.State, [vp.Id]);
        Assert.Equal("Viewport", rows.Single(r => r.Label == "Type").Value);
        Assert.Equal("1:200", rows.Single(r => r.Key == "vpScale").Value); // 100 mm shows 20 m

        Assert.True(PropertyEditor.Apply(doc, [vp.Id], "vpScale", "1:100").Success);
        Assert.True(PropertyEditor.Apply(doc, [vp.Id], "vpViewCenter", "5,5").Success);
        Assert.True(PropertyEditor.Apply(doc, [vp.Id], "vpWidth", "150").Success);
        vp = (ViewportEntity)doc.State.Entities[vp.Id];
        Assert.Equal((10, new Point2(5, 5), 150), (vp.Scale, vp.ViewCenter, vp.Width));
        Assert.False(PropertyEditor.Apply(doc, [vp.Id], "vpScale", "1:0").Success);
    }

    [Fact]
    public void Unit_rescale_keeps_paper_and_viewport_physical_scale()
    {
        var (doc, e) = Run(LengthUnit.Meter, "LINE", "0,0", "5,0", "", "LAYOUT", "N", "", "MVIEW", "0,0", "100,50",
            "VPSCALE", "0,25", "1:50", "DIMLINEAR", "0,60", "100,60", "50,70", "LAYOUT", "M");
        var paperBefore = doc.State.Layouts[0].PaperOrder.Select(id => doc.State.Entities[id]).ToList();
        var vpBefore = paperBefore.OfType<ViewportEntity>().Single();

        UnitChange.Apply(doc, LengthUnit.Millimeter, rescale: true);
        var s = doc.State;
        Assert.Null(s.Validate(doc.Tolerance));
        var vp = (ViewportEntity)s.Entities[vpBefore.Id];
        Assert.Equal(0.02, vp.Scale, 15);                     // still 1:50
        Assert.Equal(vpBefore.ViewCenter.X * 1000, vp.ViewCenter.X, 9);
        Assert.Equal(vpBefore.Center, vp.Center);             // paper untouched
        var dim = s.Layouts[0].PaperOrder.Select(id => s.Entities[id]).OfType<DimensionEntity>().Single();
        Assert.Equal(LengthUnit.Millimeter, dim.Units);
        Assert.Equal(5000, ((LineEntity)s.ModelEntities.Single()).End.X, 9);
    }

    [Fact]
    public void Selection_does_not_leak_between_spaces()
    {
        var (doc, e) = Run(LengthUnit.Millimeter, "LINE", "0,0", "10,0", "", "LAYOUT", "N", "");
        var model = doc.State.ModelEntities.Single();
        e.Selection.Add([model.Id]);
        e.Selection.Reconcile(doc.State);
        Assert.Equal(0, e.Selection.Count);
        Assert.Null(SelectionSet.HitTest(doc.State, new Point2(5, 0), 1));
    }
}
