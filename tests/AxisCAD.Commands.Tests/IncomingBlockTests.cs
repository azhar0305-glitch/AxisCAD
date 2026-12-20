using System.Collections.Immutable;
using AxisCAD.Commands.Blocks;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>BLK-01 (D-041): a drawing file or a built-in symbol inserted as a block, through the command engine.</summary>
public class IncomingBlockTests
{
    private const double Eps = 1e-9;

    private static (CommandEngine Engine, CadDocument Doc) Create(LengthUnit units)
    {
        var doc = new CadDocument(units);
        return (new CommandEngine(doc, CommandCatalog.CreateDefault()) { PickRadius = 0.25 }, doc);
    }

    private static DrawingState Drawing(LengthUnit units, params Entity[] entities) =>
        DrawingState.CreateEmpty(units) with
        {
            Entities = entities.ToImmutableDictionary(x => x.Id, x => x),
            DrawOrder = [.. entities.Select(x => x.Id)],
        };

    private static LineEntity Line(LayerId layer, double x0, double y0, double x1, double y1) =>
        new(EntityId.New(), layer, new Point2(x0, y0), new Point2(x1, y1));

    private static string LastMessage(CommandEngine e) => e.History[^1].Text;

    [Fact]
    public void Every_symbol_is_a_valid_drawing_with_a_unique_name()
    {
        Assert.Equal(SymbolLibrary.All.Length, SymbolLibrary.All.Select(s => s.Name.ToUpperInvariant()).Distinct().Count());
        foreach (var symbol in SymbolLibrary.All)
        {
            var state = symbol.ToDrawing();
            _ = new CadDocument(Guid.NewGuid(), state); // throws when invalid
            Assert.NotEmpty(state.DrawOrder);
            Assert.Null(symbol.ToIncoming().Problem);
            Assert.Same(symbol, SymbolLibrary.Find(symbol.Name.ToLowerInvariant()));
        }
    }

    [Theory]
    [InlineData(LengthUnit.Millimeter)]
    [InlineData(LengthUnit.Meter)]
    [InlineData(LengthUnit.Foot)]
    [InlineData(LengthUnit.Unitless)]
    public void Every_symbol_inserts_as_one_undo_step(LengthUnit units)
    {
        foreach (var symbol in SymbolLibrary.All)
        {
            var (e, doc) = Create(units);
            var undo = doc.UndoCount;
            e.Run(new InsertCommand(symbol.ToIncoming()));
            e.SubmitPoint(new Point2(3, 4));

            Assert.True(e.IsIdle);
            var def = Assert.Single(doc.State.Blocks);
            Assert.Equal(symbol.Name, def.Name);
            var insert = Assert.IsType<InsertEntity>(Assert.Single(doc.State.Entities.Values));
            Assert.Equal(new Point2(3, 4), insert.Position);
            Assert.Equal(undo + 1, doc.UndoCount);

            Assert.True(doc.Undo());
            Assert.Empty(doc.State.Blocks);
            Assert.Empty(doc.State.Entities);
        }
    }

    [Fact]
    public void A_millimetre_symbol_keeps_its_physical_size_in_a_metre_drawing()
    {
        var (e, doc) = Create(LengthUnit.Meter);
        e.Run(new InsertCommand(SymbolLibrary.Find("Door 900")!.ToIncoming()));
        e.SubmitPoint(Point2.Origin);

        var arc = Assert.Single(doc.State.Blocks[0].Entities.OfType<ArcEntity>());
        Assert.Equal(0.9, arc.Radius, Eps);
        Assert.Equal(new Bounds2(0, 0, 0.9, 0.9), doc.State.Entities.Values.Single().Bounds);
    }

    [Fact]
    public void A_unitless_drawing_takes_symbol_numbers_as_they_are()
    {
        var (e, doc) = Create(LengthUnit.Unitless);
        e.Run(new InsertCommand(SymbolLibrary.Find("Door 900")!.ToIncoming()));
        e.SubmitPoint(Point2.Origin);
        Assert.Equal(900, doc.State.Blocks[0].Entities.OfType<ArcEntity>().Single().Radius, Eps);
    }

    [Fact]
    public void Cancelling_before_the_point_adds_nothing()
    {
        var (e, doc) = Create(LengthUnit.Millimeter);
        e.Run(new InsertCommand(SymbolLibrary.All[0].ToIncoming()));
        Assert.NotEmpty(e.BuildPreview(new Point2(5, 5)).Entities);
        Assert.True(e.Cancel());
        Assert.Empty(doc.State.Blocks);
        Assert.Equal(0, doc.UndoCount);
    }

    [Fact]
    public void Symbol_command_lists_and_finds_symbols_by_name()
    {
        var (e, doc) = Create(LengthUnit.Millimeter);
        e.SubmitText("SYMBOL");
        e.SubmitText("?");
        Assert.Contains("North arrow", LastMessage(e), StringComparison.Ordinal);
        e.SubmitText("no such thing");
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
        Assert.False(e.IsIdle);

        e.SubmitText("north ARROW");
        e.SubmitPoint(new Point2(100, 100));
        Assert.Equal("North arrow", Assert.Single(doc.State.Blocks).Name);
        var text = Assert.Single(doc.State.Blocks[0].Entities.OfType<TextEntity>());
        Assert.Equal(doc.State.FindTextStyle(TextStyleId.Standard), text.Style);
    }

    [Fact]
    public void A_symbol_reuses_a_block_of_the_same_name_without_changing_it()
    {
        var (e, doc) = Create(LengthUnit.Millimeter);
        var own = new BlockDefinition(BlockId.New(), "wc", Point2.Origin, [Line(LayerId.Zero, 0, 0, 1, 1)]);
        using (var tx = doc.BeginTransaction("seed"))
        {
            tx.Update(s => BlockEdits.Define(s, own));
            tx.Commit();
        }

        e.Run(new InsertCommand(SymbolLibrary.Find("WC")!.ToIncoming()));
        e.SubmitPoint(Point2.Origin);

        Assert.Equal(own, Assert.Single(doc.State.Blocks));
        Assert.Equal(own.Id, doc.State.Entities.Values.OfType<InsertEntity>().Single().Block.Id);
    }

    /// <summary>
    /// A millimetre source with a layer the target has (other case, other colour), a layer it lacks, a text style it
    /// lacks and a nested block; inserted into a metre drawing.
    /// </summary>
    [Fact]
    public void A_drawing_merges_by_name_converts_units_and_nests()
    {
        var walls = new Layer(LayerId.New(), "Walls") { Color = CadColor.FromRgb(255, 0, 0) };
        var furniture = new Layer(LayerId.New(), "Furniture") { Color = CadColor.FromRgb(0, 0, 255) };
        var notes = new TextStyle(TextStyleId.New(), "Notes") { Height = 5 };
        var bolt = new BlockDefinition(BlockId.New(), "Bolt", Point2.Origin, [new CircleEntity(EntityId.New(), furniture.Id, Point2.Origin, 10)]);
        var source = Drawing(LengthUnit.Millimeter,
            Line(walls.Id, 0, 0, 1000, 0),
            Line(furniture.Id, 0, 0, 0, 500),
            new TextEntity(EntityId.New(), LayerId.Zero, new Point2(100, 100), "Table", 5, 0, notes),
            new InsertEntity(EntityId.New(), furniture.Id, bolt, new Point2(200, 0)));
        source = source with
        {
            Layers = source.Layers.AddRange([walls, furniture]),
            TextStyles = source.TextStyles.Add(notes),
            Blocks = [bolt],
        };
        _ = new CadDocument(Guid.NewGuid(), source);

        var (e, doc) = Create(LengthUnit.Meter);
        var targetWalls = new Layer(LayerId.New(), "walls") { Color = CadColor.FromRgb(0, 255, 0) };
        using (var tx = doc.BeginTransaction("seed"))
        {
            tx.Update(s => s with { Layers = s.Layers.Add(targetWalls) });
            tx.Commit();
        }

        e.Run(new InsertCommand(new IncomingBlock("Table set", source, redefineExisting: true)));
        e.SubmitPoint(new Point2(10, 20));

        var state = doc.State;
        Assert.Equal(["0", "walls", "Furniture"], state.Layers.Select(l => l.Name));
        Assert.Equal(CadColor.FromRgb(0, 255, 0), state.Layers[1].Color); // the target's record wins
        var newFurniture = state.Layers[2];
        Assert.NotEqual(furniture.Id, newFurniture.Id);
        Assert.Equal(CadColor.FromRgb(0, 0, 255), newFurniture.Color);

        var style = Assert.Single(state.TextStyles, s => s.Name == "Notes");
        Assert.Equal(0.005, style.Height, Eps);

        Assert.Equal(["Bolt", "Table set"], state.Blocks.Select(b => b.Name).Order(StringComparer.Ordinal));
        var table = state.Blocks.Single(b => b.Name == "Table set");
        var wall = table.Entities.OfType<LineEntity>().Single(l => l.LayerId == targetWalls.Id);
        Assert.Equal(new Point2(1, 0), wall.End);
        Assert.Contains(table.Entities, x => x is LineEntity l && l.LayerId == newFurniture.Id);
        Assert.Equal(style, table.Entities.OfType<TextEntity>().Single().Style);
        var nested = table.Entities.OfType<InsertEntity>().Single();
        Assert.Equal(new Point2(0.2, 0), nested.Position);
        Assert.Equal(state.Blocks.Single(b => b.Name == "Bolt"), nested.Block);
        Assert.Equal(0.01, ((CircleEntity)nested.Block.Entities[0]).Radius, Eps);

        var insert = state.Entities.Values.OfType<InsertEntity>().Single();
        Assert.Equal(10, insert.Bounds.MinX, Eps);
        Assert.Equal(19.99, insert.Bounds.MinY, Eps); // the nested 10 mm bolt reaches below the origin
        Assert.Equal(11, insert.Bounds.MaxX, Eps);
        Assert.Equal(20.5, insert.Bounds.MaxY, Eps);

        Assert.True(doc.Undo());
        Assert.Equal(["0", "walls"], doc.State.Layers.Select(l => l.Name));
        Assert.Single(doc.State.TextStyles);
        Assert.Empty(doc.State.Blocks);
    }

    [Fact]
    public void A_drawing_with_an_existing_name_redefines_the_block_and_its_references()
    {
        var (e, doc) = Create(LengthUnit.Millimeter);
        var old = new BlockDefinition(BlockId.New(), "Chair", Point2.Origin, [Line(LayerId.Zero, 0, 0, 1, 0)]);
        using (var tx = doc.BeginTransaction("seed"))
        {
            tx.Update(s => BlockEdits.Define(s, old));
            tx.Add(new InsertEntity(EntityId.New(), LayerId.Zero, old, new Point2(50, 50)));
            tx.Commit();
        }

        var source = Drawing(LengthUnit.Millimeter, Line(LayerId.Zero, 0, 0, 400, 0), Line(LayerId.Zero, 0, 0, 0, 400));
        e.Run(new InsertCommand(new IncomingBlock("chair", source, redefineExisting: true)));
        e.SubmitPoint(Point2.Origin);

        var def = Assert.Single(doc.State.Blocks);
        Assert.Equal(old.Id, def.Id);
        Assert.Equal(2, def.Entities.Length);
        Assert.All(doc.State.Entities.Values.OfType<InsertEntity>(), i => Assert.Equal(def, i.Block));
        Assert.Equal(2, doc.State.Entities.Count);
        Assert.Contains("1 existing reference shows the new version", LastMessage(e), StringComparison.Ordinal);

        Assert.True(doc.Undo());
        Assert.Equal(old, Assert.Single(doc.State.Blocks));
    }

    [Fact]
    public void Contents_can_be_placed_as_separate_objects_in_one_undo_step()
    {
        var ink = new Layer(LayerId.New(), "PDF geometry");
        var source = Drawing(LengthUnit.Millimeter, Line(ink.Id, 0, 0, 1000, 0), Line(ink.Id, 0, 0, 0, 500));
        source = source with { Layers = source.Layers.Add(ink) };

        var (e, doc) = Create(LengthUnit.Meter);
        e.Run(new InsertCommand(new IncomingBlock("plan page 2", source, redefineExisting: true) { KeepAsBlock = false }));
        Assert.Single(e.BuildPreview(Point2.Origin).Entities);
        e.SubmitText("R");
        e.SubmitText("90");
        e.SubmitPoint(new Point2(10, 10));

        Assert.Empty(doc.State.Blocks);
        var lines = doc.State.ModelEntities.OfType<LineEntity>().ToList();
        Assert.Equal(2, lines.Count);
        Assert.All(lines, l => Assert.Equal("PDF geometry", doc.State.FindLayer(l.LayerId)!.Name));
        var first = lines.Single(l => Math.Abs(l.Start.DistanceTo(l.End) - 1) < Eps);
        Assert.True(new Point2(10, 11).DistanceTo(first.End) < Eps, $"rotated 90°: {first.End}");
        Assert.Contains("2 objects placed from 'plan page 2'", LastMessage(e), StringComparison.Ordinal);
        Assert.Null(e.Document.State.Validate(Tolerance.Default));

        Assert.True(doc.Undo());
        Assert.Empty(doc.State.Entities);
        Assert.Single(doc.State.Layers);
    }

    [Fact]
    public void Drawings_that_cannot_become_blocks_are_refused_before_the_point()
    {
        var empty = Drawing(LengthUnit.Millimeter);
        Assert.Contains("no objects", new IncomingBlock("Empty", empty, true).Problem, StringComparison.Ordinal);

        var self = new BlockDefinition(BlockId.New(), "Desk", Point2.Origin, [Line(LayerId.Zero, 0, 0, 1, 0)]);
        var selfNamed = Drawing(LengthUnit.Millimeter, new InsertEntity(EntityId.New(), LayerId.Zero, self, Point2.Origin)) with { Blocks = [self] };
        Assert.Contains("its own name", new IncomingBlock("desk", selfNamed, true).Problem, StringComparison.Ordinal);

        Assert.NotNull(new IncomingBlock(" ", Drawing(LengthUnit.Millimeter, Line(LayerId.Zero, 0, 0, 1, 0)), true).Problem);

        var (e, doc) = Create(LengthUnit.Millimeter);
        e.Run(new InsertCommand(new IncomingBlock("Empty", empty, true)));
        Assert.True(e.IsIdle);
        Assert.Equal(CommandMessageKind.Error, e.History[^1].Kind);
        Assert.Empty(doc.State.Blocks);
    }
}
