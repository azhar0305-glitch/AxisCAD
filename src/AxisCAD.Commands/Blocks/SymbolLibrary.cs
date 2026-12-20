using System.Collections.Immutable;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Blocks;

/// <summary>A built-in symbol: original AxisCAD geometry drawn in millimetres on layer 0 around its base point.</summary>
public sealed record LibrarySymbol(string Name, string Description, Func<IEnumerable<Entity>> Draw)
{
    /// <summary>The symbol as a one-off millimetre drawing.</summary>
    public DrawingState ToDrawing()
    {
        var state = DrawingState.CreateEmpty(LengthUnit.Millimeter);
        var entities = Draw().ToList();
        return state with
        {
            Entities = entities.ToImmutableDictionary(e => e.Id, e => e),
            DrawOrder = [.. entities.Select(e => e.Id)],
        };
    }

    /// <summary>Inserting a symbol reuses a block of the same name already in the drawing instead of replacing it.</summary>
    public IncomingBlock ToIncoming() => new(Name, ToDrawing(), redefineExisting: false);
}

/// <summary>
/// A small set of plan symbols drawn for AxisCAD (BLK-01, D-041). Sizes are common nominal sizes in millimetres;
/// inserting into a drawing in other units converts them. Base points: door hinges, the outer corner of a window
/// or bed, the wall centre of fixtures, the centre of the north arrow.
/// </summary>
public static class SymbolLibrary
{
    /// <summary>Bulge of a quarter-circle polyline segment, tan(90° / 4).</summary>
    private const double QuarterBulge = 0.41421356237309503;

    private const double LeafThickness = 40;

    public static ImmutableArray<LibrarySymbol> All { get; } =
    [
        new("Door 800", "Single door, 800 mm leaf, hinge at the base point", () => Door(800)),
        new("Door 900", "Single door, 900 mm leaf, hinge at the base point", () => Door(900)),
        new("Double door 1500", "Pair of 750 mm leaves, left hinge at the base point", DoubleDoor),
        new("Window 1200", "1200 mm window in a 200 mm wall, outer corner at the base point", Window),
        new("North arrow", "North arrow in a 1000 mm circle, centred on the base point", NorthArrow),
        new("Bed 1500 x 2000", "Double bed with pillows, foot corner at the base point", Bed),
        new("WC", "Toilet with cistern, wall centre at the base point", Toilet),
        new("Washbasin", "Basin on a 600 mm counter, wall centre at the base point", Washbasin),
    ];

    public static LibrarySymbol? Find(string name)
    {
        var n = name?.Trim() ?? string.Empty;
        return All.FirstOrDefault(s => string.Equals(s.Name, n, StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<Entity> Door(double width)
    {
        yield return Rectangle(0, 0, LeafThickness, width);
        yield return new ArcEntity(EntityId.New(), LayerId.Zero, Point2.Origin, width, 0, Math.PI / 2);
    }

    private static IEnumerable<Entity> DoubleDoor()
    {
        const double total = 1500, leaf = total / 2;
        yield return Rectangle(0, 0, LeafThickness, leaf);
        yield return new ArcEntity(EntityId.New(), LayerId.Zero, Point2.Origin, leaf, 0, Math.PI / 2);
        yield return Rectangle(total - LeafThickness, 0, total, leaf);
        yield return new ArcEntity(EntityId.New(), LayerId.Zero, new Point2(total, 0), leaf, Math.PI / 2, Math.PI / 2);
    }

    private static IEnumerable<Entity> Window()
    {
        yield return Rectangle(0, 0, 1200, 200);
        yield return Line(0, 80, 1200, 80);
        yield return Line(0, 120, 1200, 120);
    }

    private static IEnumerable<Entity> NorthArrow()
    {
        yield return new CircleEntity(EntityId.New(), LayerId.Zero, Point2.Origin, 500);
        yield return Polygon((0, 450), (180, -300), (0, -150), (-180, -300));
        yield return Line(0, 450, 0, -150);
        yield return new TextEntity(EntityId.New(), LayerId.Zero, new Point2(0, 560), "N", 250, 0, TextStyle.CreateStandard())
        {
            HAlign = TextHAlign.Center,
            VAlign = TextVAlign.Bottom,
        };
    }

    private static IEnumerable<Entity> Bed()
    {
        yield return Rectangle(0, 0, 1500, 2000);
        yield return RoundedRectangle(120, 1680, 700, 1900, 60);
        yield return RoundedRectangle(800, 1680, 1380, 1900, 60);
        yield return Line(0, 1550, 1500, 1550);
        yield return Line(0, 1400, 250, 1550);
    }

    private static IEnumerable<Entity> Toilet()
    {
        yield return Rectangle(-250, 0, 250, 180);
        yield return RoundEnded(190, 180, 460);
        yield return RoundEnded(130, 240, 460);
    }

    private static IEnumerable<Entity> Washbasin()
    {
        yield return Rectangle(-300, 0, 300, 450);
        yield return RoundedRectangle(-200, 90, 200, 390, 120);
        yield return new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(0, 45), 20);
    }

    private static LineEntity Line(double x0, double y0, double x1, double y1) =>
        new(EntityId.New(), LayerId.Zero, new Point2(x0, y0), new Point2(x1, y1));

    private static PolylineEntity Rectangle(double x0, double y0, double x1, double y1) =>
        Polygon((x0, y0), (x1, y0), (x1, y1), (x0, y1));

    private static PolylineEntity Polygon(params (double X, double Y)[] points) =>
        new(EntityId.New(), LayerId.Zero, [.. points.Select(p => new PolylineVertex(new Point2(p.X, p.Y)))], isClosed: true);

    private static PolylineEntity RoundedRectangle(double x0, double y0, double x1, double y1, double r) =>
        new(EntityId.New(), LayerId.Zero,
        [
            new(new Point2(x0 + r, y0)),
            new(new Point2(x1 - r, y0), QuarterBulge),
            new(new Point2(x1, y0 + r)),
            new(new Point2(x1, y1 - r), QuarterBulge),
            new(new Point2(x1 - r, y1)),
            new(new Point2(x0 + r, y1), QuarterBulge),
            new(new Point2(x0, y1 - r)),
            new(new Point2(x0, y0 + r), QuarterBulge),
        ], isClosed: true);

    /// <summary>A bowl shape: straight back at <paramref name="back"/>, straight sides, a semicircular front.</summary>
    private static PolylineEntity RoundEnded(double halfWidth, double back, double sideEnd) =>
        new(EntityId.New(), LayerId.Zero,
        [
            new(new Point2(-halfWidth, back)),
            new(new Point2(halfWidth, back)),
            new(new Point2(halfWidth, sideEnd), 1),
            new(new Point2(-halfWidth, sideEnd)),
        ], isClosed: true);
}
