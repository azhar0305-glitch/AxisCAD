using AxisCAD.Commands.Properties;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>M-01 layer rules, inspector editing and the LAYER command.</summary>
public class LayerAndPropertyTests
{
    private static CadDocument Doc(LengthUnit units = LengthUnit.Millimeter) => new(units);

    private static LineEntity AddLine(CadDocument doc, LayerId layer, double x2 = 10)
    {
        var line = new LineEntity(EntityId.New(), layer, new Point2(0, 0), new Point2(x2, 0));
        using var tx = doc.BeginTransaction("seed");
        tx.Add(line);
        tx.Commit();
        return line;
    }

    [Theory]
    [InlineData("94,103,175", 94, 103, 175)]
    [InlineData(" 0 , 255 ,7 ", 0, 255, 7)]
    [InlineData("#5E67AF", 94, 103, 175)]
    public void Colours_parse_as_hex_or_r_g_b(string text, byte r, byte g, byte b)
    {
        Assert.True(PropertyEditor.TryParseColor(text, out var color));
        Assert.Equal(CadColor.FromRgb(r, g, b), color);
        Assert.Equal(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{r},{g},{b}"), PropertyEditor.DisplayColor(color));
    }

    [Theory]
    [InlineData("256,0,0")]
    [InlineData("-1,0,0")]
    [InlineData("1,2")]
    [InlineData("1,2,3,4")]
    [InlineData("1.5,2,3")]
    [InlineData("+1,2,3")]
    public void Bad_r_g_b_colours_are_refused(string text) => Assert.False(PropertyEditor.TryParseColor(text, out _));

    [Fact]
    public void Inspector_accepts_an_r_g_b_colour()
    {
        var doc = Doc();
        var line = AddLine(doc, doc.State.CurrentLayerId);
        var result = PropertyEditor.Apply(doc, [line.Id], "color", "94,103,175");
        Assert.True(result.Success, result.Message);
        Assert.Equal(CadColor.FromRgb(94, 103, 175), doc.State.Entities[line.Id].Color);
    }

    [Fact]
    public void Create_rename_and_names_are_case_insensitive_unique()
    {
        var doc = Doc();
        Assert.True(LayerEdits.Create(doc, " Walls ", out var walls).Success);
        Assert.Equal("Walls", doc.State.FindLayer(walls)!.Name); // trimmed
        Assert.False(LayerEdits.Create(doc, "WALLS", out _).Success);
        Assert.False(LayerEdits.Create(doc, "bad/name", out _).Success);
        Assert.False(LayerEdits.Create(doc, "", out _).Success);

        Assert.True(LayerEdits.Create(doc, "Doors", out var doors).Success);
        Assert.False(LayerEdits.Rename(doc, doors, "walls").Success);
        Assert.True(LayerEdits.Rename(doc, doors, "Openings").Success);
        Assert.Equal("Openings", doc.State.FindLayer(doors)!.Name);
        Assert.False(LayerEdits.Rename(doc, LayerId.Zero, "Base").Success);
    }

    [Fact]
    public void Current_layer_cannot_be_frozen_or_deleted_and_frozen_cannot_become_current()
    {
        var doc = Doc();
        LayerEdits.Create(doc, "A", out var a, makeCurrent: true);
        Assert.Equal(a, doc.State.CurrentLayerId);
        Assert.False(LayerEdits.SetFrozen(doc, a, true).Success);
        Assert.False(LayerEdits.Delete(doc, a).Success);

        Assert.True(LayerEdits.SetCurrent(doc, LayerId.Zero).Success);
        Assert.True(LayerEdits.SetFrozen(doc, a, true).Success);
        Assert.False(LayerEdits.SetCurrent(doc, a).Success);
        Assert.Equal(LayerId.Zero, doc.State.CurrentLayerId);
    }

    [Fact]
    public void Layer_with_objects_cannot_be_deleted_and_layer_0_is_permanent()
    {
        var doc = Doc();
        LayerEdits.Create(doc, "A", out var a);
        AddLine(doc, a);
        var r = LayerEdits.Delete(doc, a);
        Assert.False(r.Success);
        Assert.Contains("1 object", r.Message, StringComparison.Ordinal);
        Assert.False(LayerEdits.Delete(doc, LayerId.Zero).Success);

        LayerEdits.Create(doc, "Empty", out var empty);
        Assert.True(LayerEdits.Delete(doc, empty).Success);
        Assert.Null(doc.State.FindLayer(empty));
    }

    [Fact]
    public void Layer_edits_are_undoable_one_step_each()
    {
        var doc = Doc();
        LayerEdits.Create(doc, "A", out var a);
        LayerEdits.SetLocked(doc, a, true);
        LayerEdits.SetColor(doc, a, CadColor.FromRgb(255, 0, 0));
        Assert.Equal(3, doc.UndoCount);
        doc.Undo();
        Assert.Equal(CadColor.Foreground, doc.State.FindLayer(a)!.Color);
        doc.Undo();
        Assert.False(doc.State.FindLayer(a)!.IsLocked);
        doc.Undo();
        Assert.Null(doc.State.FindLayer(a));
    }

    [Fact]
    public void Layer_colour_rejects_bylayer()
    {
        var doc = Doc();
        Assert.False(LayerEdits.SetColor(doc, LayerId.Zero, CadColor.ByLayer).Success);
    }

    [Fact]
    public void Hidden_and_frozen_layers_drop_objects_from_selection_but_locked_remains_visible()
    {
        var doc = Doc();
        LayerEdits.Create(doc, "A", out var a);
        var line = AddLine(doc, a);
        Assert.True(SelectionSet.IsSelectable(doc.State, line));
        LayerEdits.SetLocked(doc, a, true);
        Assert.False(SelectionSet.IsSelectable(doc.State, line));
        Assert.True(doc.State.FindLayer(a)!.IsDisplayed);
        LayerEdits.SetLocked(doc, a, false);
        LayerEdits.SetVisible(doc, a, false);
        Assert.False(SelectionSet.IsSelectable(doc.State, line));
    }

    [Fact]
    public void Inspector_moves_selection_to_another_layer_and_colour_in_one_step_each()
    {
        var doc = Doc();
        LayerEdits.Create(doc, "Walls", out var walls);
        var l1 = AddLine(doc, LayerId.Zero);
        var l2 = AddLine(doc, LayerId.Zero, 20);
        var undo = doc.UndoCount;

        Assert.True(PropertyEditor.Apply(doc, [l1.Id, l2.Id], "layer", "walls").Success);
        Assert.All(doc.State.Entities.Values, e => Assert.Equal(walls, e.LayerId));
        Assert.True(PropertyEditor.Apply(doc, [l1.Id, l2.Id], "color", "#ff8000").Success);
        Assert.All(doc.State.Entities.Values, e => Assert.Equal(CadColor.FromRgb(255, 128, 0), e.Color));
        Assert.Equal(undo + 2, doc.UndoCount);

        Assert.False(PropertyEditor.Apply(doc, [l1.Id], "layer", "NoSuch").Success);
        Assert.False(PropertyEditor.Apply(doc, [l1.Id], "color", "red").Success);
        Assert.Equal(undo + 2, doc.UndoCount);

        var rows = PropertyEditor.Describe(doc.State, [l1.Id, l2.Id]);
        Assert.Equal("Walls", rows.Single(r => r.Key == "layer").Value);
        Assert.Equal("#FF8000", rows.Single(r => r.Key == "color").Value);
    }

    [Fact]
    public void Describe_shows_varies_for_mixed_layers()
    {
        var doc = Doc();
        LayerEdits.Create(doc, "A", out var a);
        var l1 = AddLine(doc, LayerId.Zero);
        var l2 = AddLine(doc, a);
        var rows = PropertyEditor.Describe(doc.State, [l1.Id, l2.Id]);
        Assert.Equal(PropertyEditor.Varies, rows.Single(r => r.Key == "layer").Value);
    }

    [Fact]
    public void Line_geometry_fields_edit_exactly_and_support_relative_and_imperial_input()
    {
        var doc = Doc(LengthUnit.Foot);
        var line = AddLine(doc, LayerId.Zero);
        Assert.True(PropertyEditor.Apply(doc, [line.Id], "end", "@2',0").Success); // relative to the current end
        Assert.Equal(new Point2(12, 0), ((LineEntity)doc.State.Entities[line.Id]).End);
        Assert.True(PropertyEditor.Apply(doc, [line.Id], "angle", "90").Success);
        Assert.Equal(new Point2(0, 12), ((LineEntity)doc.State.Entities[line.Id]).End);
        Assert.True(PropertyEditor.Apply(doc, [line.Id], "length", "14'6\"").Success);
        Assert.Equal(new Point2(0, 14.5), ((LineEntity)doc.State.Entities[line.Id]).End);

        var before = doc.State;
        Assert.False(PropertyEditor.Apply(doc, [line.Id], "length", "0").Success);
        Assert.False(PropertyEditor.Apply(doc, [line.Id], "end", "0,0").Success); // zero length rejected by validation
        Assert.False(PropertyEditor.Apply(doc, [line.Id], "start", "abc").Success);
        Assert.Same(before, doc.State);
    }

    [Fact]
    public void Circle_and_polyline_fields()
    {
        var doc = Doc();
        var circle = new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), 5);
        var pl = new PolylineEntity(EntityId.New(), LayerId.Zero,
            [new PolylineVertex(new Point2(0, 0)), new PolylineVertex(new Point2(10, 0)), new PolylineVertex(new Point2(10, 10))], false);
        using (var tx = doc.BeginTransaction("seed"))
        {
            tx.Add(circle);
            tx.Add(pl);
            tx.Commit();
        }

        Assert.True(PropertyEditor.Apply(doc, [circle.Id], "diameter", "30").Success);
        Assert.Equal(15, ((CircleEntity)doc.State.Entities[circle.Id]).Radius);
        Assert.True(PropertyEditor.Apply(doc, [pl.Id], "closed", "Yes").Success);
        Assert.True(((PolylineEntity)doc.State.Entities[pl.Id]).IsClosed);
        Assert.True(PropertyEditor.Apply(doc, [pl.Id], "vertex2", "0,10").Success);
        var rows = PropertyEditor.Describe(doc.State, [pl.Id]);
        Assert.Equal("50.00 mm²", rows.Single(r => r.Label == "Area").Value);
        Assert.False(PropertyEditor.Apply(doc, [pl.Id, circle.Id], "radius", "3").Success);
    }

    [Fact]
    public void Objects_on_locked_layer_are_read_only_in_the_inspector()
    {
        var doc = Doc();
        LayerEdits.Create(doc, "L", out var l);
        var line = AddLine(doc, l);
        LayerEdits.SetLocked(doc, l, true);
        var rows = PropertyEditor.Describe(doc.State, [line.Id]);
        Assert.All(rows, r => Assert.Equal(PropertyKind.ReadOnly, r.Kind));
        Assert.False(PropertyEditor.Apply(doc, [line.Id], "start", "1,1").Success);
    }

    [Fact]
    public void No_selection_rows_set_current_layer_and_snap()
    {
        var doc = Doc();
        LayerEdits.Create(doc, "A", out var a);
        Assert.True(PropertyEditor.Apply(doc, [], "currentLayer", "a").Success);
        Assert.Equal(a, doc.State.CurrentLayerId);
        Assert.True(PropertyEditor.Apply(doc, [], "snap", "2.5").Success);
        Assert.Equal(2.5, doc.State.SnapSpacing);
        Assert.False(PropertyEditor.Apply(doc, [], "snap", "-1").Success);
    }

    [Fact]
    public void Layer_command_sequence()
    {
        var doc = Doc();
        var e = new CommandEngine(doc, CommandCatalog.CreateDefault());
        foreach (var input in new[] { "LA", "N", "Walls", "N", "Doors", "S", "walls", "C", "Doors", "#00FF00", "R", "Doors", "Openings", "F", "Walls", "", "LO", "Openings", "" })
        {
            e.SubmitText(input);
        }

        Assert.True(e.IsIdle);
        var walls = LayerEdits.FindByName(doc.State, "Walls")!;
        var openings = LayerEdits.FindByName(doc.State, "Openings")!;
        Assert.Equal(walls.Id, doc.State.CurrentLayerId);
        Assert.False(walls.IsFrozen); // freezing the current layer was refused
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.Contains("current layer", StringComparison.Ordinal));
        Assert.True(openings.IsLocked);
        Assert.Equal(CadColor.FromRgb(0, 255, 0), openings.Color);
    }

    [Fact]
    public void Layer_linetype_and_ltscale_commands_are_undoable_settings()
    {
        var doc = Doc();
        var e = new CommandEngine(doc, CommandCatalog.CreateDefault());
        foreach (var input in new[] { "LA", "N", "Axis", "LT", "axis", "zigzag", "center", "", "LTS", "0", "2.5" })
        {
            e.SubmitText(input);
        }

        Assert.True(e.IsIdle);
        Assert.Equal("Center", LayerEdits.FindByName(doc.State, "Axis")!.Linetype); // canonical name
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.Contains("Unknown linetype", StringComparison.Ordinal));
        Assert.Contains(e.History, m => m.Kind == CommandMessageKind.Error && m.Text.Contains("Linetype scale must be", StringComparison.Ordinal));
        Assert.Equal(2.5, doc.State.LinetypeScale);

        Assert.True(doc.Undo());
        Assert.Equal(1, doc.State.LinetypeScale);
        Assert.True(doc.Undo());
        Assert.Equal("Continuous", LayerEdits.FindByName(doc.State, "Axis")!.Linetype);

        Assert.True(PropertyEditor.Apply(doc, [], "ltscale", "0.5").Success);
        Assert.Equal(0.5, doc.State.LinetypeScale);
        Assert.False(PropertyEditor.Apply(doc, [], "ltscale", "-1").Success);
    }

    [Fact]
    public void Layer_lineweight_and_plot_flag_are_set_by_command_and_undoable()
    {
        var doc = Doc();
        var e = new CommandEngine(doc, CommandCatalog.CreateDefault());
        foreach (var input in new[] { "LA", "N", "Walls", "LW", "walls", "12", "0,5", "0.5 mm", "NP", "walls", "" })
        {
            e.SubmitText(input);
        }

        Assert.True(e.IsIdle);
        var walls = LayerEdits.FindByName(doc.State, "Walls")!;
        Assert.Equal(0.5, walls.LineWeightMm);
        Assert.False(walls.IsPlottable);
        Assert.Equal(2, e.History.Count(m => m.Kind == CommandMessageKind.Error && m.Text.StartsWith("Lineweight must be", StringComparison.Ordinal)));

        Assert.True(doc.Undo());
        Assert.True(LayerEdits.FindByName(doc.State, "Walls")!.IsPlottable);
        Assert.True(doc.Undo());
        Assert.Null(LayerEdits.FindByName(doc.State, "Walls")!.LineWeightMm);

        foreach (var input in new[] { "LA", "LW", "walls", "1.4", "LW", "walls", "default", "P", "walls", "" })
        {
            e.SubmitText(input);
        }

        walls = LayerEdits.FindByName(doc.State, "Walls")!;
        Assert.Null(walls.LineWeightMm);
        Assert.True(walls.IsPlottable);
        Assert.Contains(e.History, m => m.Text == "'Walls': Layer lineweight set to 1.4 mm.");
    }

    [Theory]
    [InlineData("Default", true, null)]
    [InlineData(" d ", true, null)]
    [InlineData("0", true, 0.0)]
    [InlineData("0.35", true, 0.35)]
    [InlineData("2mm", true, 2.0)]
    [InlineData("10", true, 10.0)]
    [InlineData("10.01", false, null)]
    [InlineData("-0.1", false, null)]
    [InlineData("0,35", false, null)]
    [InlineData("NaN", false, null)]
    [InlineData("", false, null)]
    public void Lineweight_text_is_millimetres_or_default(string text, bool ok, double? expected)
    {
        Assert.Equal(ok, LayerEdits.TryParseLineweight(text, out var mm));
        Assert.Equal(expected, mm);
    }

    [Fact]
    public void New_objects_go_on_the_current_layer()
    {
        var doc = Doc();
        LayerEdits.Create(doc, "A", out var a, makeCurrent: true);
        var e = new CommandEngine(doc, CommandCatalog.CreateDefault());
        e.SubmitText("C");
        e.SubmitText("0,0");
        e.SubmitText("5");
        Assert.Equal(a, doc.State.Entities.Values.Single().LayerId);
    }

    [Theory]
    [InlineData(1.0, 0.5)] // semicircle bulging outward below the chord, r = 1
    [InlineData(-1.0, -0.5)]
    public void Closed_polyline_area_includes_arc_segments(double bulge, double halfPiFactor)
    {
        // Square 2x2 counterclockwise with its bottom edge replaced by an arc.
        var pl = new PolylineEntity(EntityId.New(), LayerId.Zero,
        [
            new PolylineVertex(new Point2(0, 0), bulge), new PolylineVertex(new Point2(2, 0)),
            new PolylineVertex(new Point2(2, 2)), new PolylineVertex(new Point2(0, 2)),
        ], true);
        Assert.Equal(4 + (halfPiFactor * Math.PI), pl.SignedArea!.Value, 1e-12);
    }

    [Fact]
    public void Area_is_stable_far_from_origin_and_null_when_open()
    {
        var o = 1e7;
        var pl = new PolylineEntity(EntityId.New(), LayerId.Zero,
        [
            new PolylineVertex(new Point2(o, o)), new PolylineVertex(new Point2(o + 12, o)),
            new PolylineVertex(new Point2(o + 12, o + 14)), new PolylineVertex(new Point2(o, o + 14)),
        ], true);
        Assert.Equal(168, pl.SignedArea!.Value, 1e-9);
        Assert.Null((pl with { IsClosed = false }).SignedArea);
    }
}
