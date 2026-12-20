using System.Collections.Immutable;
using AxisCAD.Geometry;

namespace AxisCAD.Model.Tests;

/// <summary>BLK-01 / M-03 model rules: insert transforms, layer 0 and ByBlock, redefinition through nesting, validation.</summary>
public class BlockTests
{
    private const double Eps = 1e-9;

    private static LineEntity Line(double x0, double y0, double x1, double y1, LayerId? layer = null) =>
        new(EntityId.New(), layer ?? LayerId.Zero, new Point2(x0, y0), new Point2(x1, y1));

    private static BlockDefinition Block(string name, params Entity[] entities) =>
        new(BlockId.New(), name, Point2.Origin, [.. entities]);

    private static CadDocument Doc(params BlockDefinition[] blocks)
    {
        var doc = new CadDocument(LengthUnit.Meter);
        using var tx = doc.BeginTransaction("blocks");
        tx.Update(s => blocks.Aggregate(s, BlockEdits.Define));
        tx.Commit();
        return doc;
    }

    private static void Add(CadDocument doc, params Entity[] entities)
    {
        using var tx = doc.BeginTransaction("add");
        foreach (var e in entities)
        {
            tx.Add(e);
        }

        tx.Commit();
    }

    [Fact]
    public void Insert_places_the_base_point_then_mirrors_scales_and_rotates()
    {
        var def = new BlockDefinition(BlockId.New(), "Arrow", new Point2(1, 1), [Line(1, 1, 2, 1), Line(1, 1, 1, 3)]);
        var insert = new InsertEntity(EntityId.New(), LayerId.Zero, def, new Point2(10, 10)) { Scale = 2, Rotation = Math.PI / 2 };
        var lines = insert.WorldEntities.Cast<LineEntity>().ToList();
        Assert.Equal(new Point2(10, 10), lines[0].Start);
        Assert.Equal(10, lines[0].End.X, Eps); // block +X becomes model +Y, length ×2
        Assert.Equal(12, lines[0].End.Y, Eps);
        Assert.Equal(6, lines[1].End.X, Eps);  // block +Y becomes model −X, length 2 × 2
        Assert.Equal(10, lines[1].End.Y, Eps);

        var mirrored = (insert with { Mirrored = true }).WorldEntities.Cast<LineEntity>().ToList();
        Assert.Equal(14, mirrored[1].End.X, Eps); // block +Y mirrored to −Y, then rotated to +X
        Assert.Equal(insert.Bounds.Width, insert.Bounds.Width);
        Assert.Equal(0, insert.DistanceTo(new Point2(10, 11)), Eps);
        Assert.True(insert.Crosses(new Bounds2(9.5, 11, 10.5, 11.5), Tolerance.Default));
        Assert.False(insert.Crosses(new Bounds2(11, 11, 12, 12), Tolerance.Default));
    }

    [Theory]
    [InlineData(0.0, 1.0, false)]
    [InlineData(0.7, 2.5, false)]
    [InlineData(1.3, 0.5, true)]
    public void Transforming_an_insert_matches_transforming_its_contents(double angle, double scale, bool mirror)
    {
        var def = new BlockDefinition(BlockId.New(), "B", new Point2(0.5, -1),
            [Line(0, 0, 3, 1), new ArcEntity(EntityId.New(), LayerId.Zero, new Point2(1, 1), 2, 0.3, 2.0)]);
        var insert = new InsertEntity(EntityId.New(), LayerId.Zero, def, new Point2(4, 5)) { Scale = 1.5, Rotation = 0.4 };
        var t = Transform2.Rotation(angle, new Point2(2, 3)).Then(Transform2.Scaling(scale, new Point2(-1, 0)));
        if (mirror)
        {
            t = t.Then(Transform2.Mirror(new Point2(0, 0), new Point2(1, 2)));
        }

        var moved = (InsertEntity)insert.Transform(t);
        Assert.Equal(insert.Mirrored ^ mirror, moved.Mirrored);
        var expected = insert.WorldEntities.Select(e => e.Transform(t)).ToList();
        for (var k = 0; k < expected.Count; k++)
        {
            var a = expected[k].Curves().Single();
            var b = moved.WorldEntities[k].Curves().Single();
            Assert.True(a.Start.DistanceTo(b.Start) < 1e-9 && a.End.DistanceTo(b.End) < 1e-9 && a.PointAt(0.5).DistanceTo(b.PointAt(0.5)) < 1e-9,
                $"piece {k} differs");
        }

        Assert.Throws<NotSupportedException>(() => insert.Transform(new Transform2(2, 0, 0, 1, 0, 0)));
    }

    [Fact]
    public void Layer_zero_and_by_block_take_the_insert_properties_but_explode_keeps_their_own()
    {
        var walls = new Layer(LayerId.New(), "Walls");
        var furniture = new Layer(LayerId.New(), "Furniture");
        var onZero = Line(0, 0, 1, 0) with { Color = CadColor.ByBlock };
        var onWalls = Line(0, 0, 0, 1, walls.Id);
        var def = Block("Desk", onZero, onWalls);
        var insert = new InsertEntity(EntityId.New(), furniture.Id, def, Point2.Origin) { Color = CadColor.FromRgb(255, 0, 0) };
        var world = insert.WorldEntities;
        Assert.Equal(furniture.Id, world[0].LayerId);
        Assert.Equal(CadColor.FromRgb(255, 0, 0), world[0].Color);
        Assert.Equal(walls.Id, world[1].LayerId);
        Assert.Equal(CadColor.ByLayer, world[1].Color);

        var parts = insert.Explode();
        Assert.Equal(LayerId.Zero, parts[0].LayerId);
        Assert.Equal(CadColor.ByBlock, parts[0].Color);
        Assert.DoesNotContain(parts, p => p.Id == onZero.Id || p.Id == onWalls.Id);
    }

    [Fact]
    public void Redefining_a_block_updates_model_and_nested_references_in_one_undo_step()
    {
        var chair = Block("Chair", Line(0, 0, 1, 0));
        var doc = Doc(chair);
        var table = Block("Table", Line(0, 0, 4, 0), new InsertEntity(EntityId.New(), LayerId.Zero, doc.State.FindBlock(chair.Id)!, new Point2(1, 1)));
        using (var tx = doc.BeginTransaction("table"))
        {
            tx.Update(s => BlockEdits.Define(s, table));
            tx.Commit();
        }

        var loose = new InsertEntity(EntityId.New(), LayerId.Zero, doc.State.FindBlock(chair.Id)!, new Point2(20, 0));
        var set = new InsertEntity(EntityId.New(), LayerId.Zero, doc.State.FindBlock(table.Id)!, new Point2(0, 20));
        Add(doc, loose, set);
        var before = doc.State;

        using (var tx = doc.BeginTransaction("redefine chair"))
        {
            tx.Update(s => BlockEdits.Define(s, chair with { Entities = [Line(0, 0, 1, 0), Line(0, 0, 0, 2)] }));
            tx.Commit();
        }

        var state = doc.State;
        Assert.Null(state.Validate(Tolerance.Default));
        Assert.Equal(2, ((InsertEntity)state.Entities[loose.Id]).Block.Entities.Length);
        var nested = ((InsertEntity)state.Entities[set.Id]).Block.Entities.OfType<InsertEntity>().Single();
        Assert.Same(state.FindBlock(chair.Id), nested.Block);
        Assert.Same(state.FindBlock(table.Id), ((InsertEntity)state.Entities[set.Id]).Block);
        Assert.Equal(23, state.Entities[set.Id].Bounds.MaxY, Eps); // nested chair at (1,1)+(0,20) now 2 tall

        Assert.True(doc.Undo());
        Assert.True(doc.State.ContentEquals(before));
    }

    [Fact]
    public void Validation_rejects_stale_definitions_associative_contents_duplicates_and_deep_nesting()
    {
        var chair = Block("Chair", Line(0, 0, 1, 0));
        var doc = Doc(chair);
        var stale = new InsertEntity(EntityId.New(), LayerId.Zero, chair with { Entities = [Line(0, 0, 5, 0)] }, Point2.Origin);
        Assert.Contains("missing or out of date", stale.ValidateReferences(doc.State), StringComparison.Ordinal);

        var dim = new DimensionEntity(EntityId.New(), LayerId.Zero, DimensionKind.Aligned, Point2.Origin, new Point2(1, 0), Point2.Origin, new Point2(0.5, 1),
            doc.State.CurrentDimStyle, LengthUnit.Meter) { Ref1 = new DimRef(EntityId.New(), DimFeature.Start) };
        Assert.Contains("cannot be associative", Block("Dims", dim).Validate(Tolerance.Default), StringComparison.Ordinal);
        Assert.Contains("no objects", new BlockDefinition(BlockId.New(), "Empty", Point2.Origin, []).Validate(Tolerance.Default), StringComparison.Ordinal);
        Assert.NotNull(BlockDefinition.ValidateName(" padded"));

        var duplicate = doc.State with { Blocks = doc.State.Blocks.Add(Block("CHAIR", Line(0, 0, 1, 1))) };
        Assert.Contains("Duplicate block", duplicate.Validate(Tolerance.Default), StringComparison.Ordinal);

        var level = Block("L0", Line(0, 0, 1, 0));
        for (var k = 1; k <= BlockDefinition.MaxNesting + 1; k++)
        {
            level = Block($"L{k}", new InsertEntity(EntityId.New(), LayerId.Zero, level, Point2.Origin));
        }

        Assert.Equal(BlockDefinition.MaxNesting + 1, level.Depth);
        Assert.Contains("nested more than", level.Validate(Tolerance.Default), StringComparison.Ordinal);
    }

    [Fact]
    public void Style_changes_and_layer_deletion_respect_block_contents()
    {
        var doc = new CadDocument(LengthUnit.Meter);
        var notes = new Layer(LayerId.New(), "Notes");
        using (var tx = doc.BeginTransaction("layer"))
        {
            tx.Update(s => s with { Layers = s.Layers.Add(notes) });
            tx.Commit();
        }

        var text = new TextEntity(EntityId.New(), notes.Id, Point2.Origin, "W1", 0.2, 0, doc.State.CurrentTextStyle);
        var tag = Block("Tag", text);
        using (var tx = doc.BeginTransaction("tag"))
        {
            tx.Update(s => BlockEdits.Define(s, tag));
            tx.Commit();
        }

        var insert = new InsertEntity(EntityId.New(), LayerId.Zero, doc.State.FindBlock(tag.Id)!, new Point2(5, 5));
        Add(doc, insert);

        Assert.True(TextStyleEdits.Modify(doc, doc.State.CurrentTextStyle with { WidthFactor = 2 }).Success);
        var inner = (TextEntity)((InsertEntity)doc.State.Entities[insert.Id]).Block.Entities[0];
        Assert.Equal(2, inner.Style.WidthFactor);
        Assert.Null(doc.State.Validate(Tolerance.Default));

        var deleted = LayerEdits.Delete(doc, notes.Id);
        Assert.False(deleted.Success);
        Assert.Contains("inside block 'Tag'", deleted.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Blocks_can_contain_points_text_and_hatches_drawn_through_the_insert()
    {
        var square = new PolylineEntity(EntityId.New(), LayerId.Zero,
            [new(new Point2(0, 0)), new(new Point2(1, 0)), new(new Point2(1, 1)), new(new Point2(0, 1))], true);
        var hatch = new HatchEntity(EntityId.New(), LayerId.Zero, [HatchGeometry.LoopFrom(square, out _)!], HatchPattern.Solid);
        var def = Block("Mark", square, hatch, new PointEntity(EntityId.New(), LayerId.Zero, new Point2(0.5, 0.5)));
        var insert = new InsertEntity(EntityId.New(), LayerId.Zero, def, new Point2(10, 0)) { Scale = 3 };
        var parts = insert.Display().ToList();
        Assert.Contains(parts, p => p is FillPart);
        Assert.Contains(parts, p => p is PointPart pp && pp.Location == new Point2(11.5, 1.5));
        Assert.Equal(9, ((HatchEntity)insert.WorldEntities[1]).Area, Eps);
        Assert.Equal(new Bounds2(10, 0, 13, 3), insert.Bounds);
    }
}
