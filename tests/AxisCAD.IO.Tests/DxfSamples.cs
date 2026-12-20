using System.Collections.Immutable;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.IO.Tests;

/// <summary>Round-trip fixture for DXF (IO-02): every supported type, layer properties and two nested block instances.</summary>
internal static class DxfSamples
{
    public static readonly CadColor Orange = CadColor.FromRgb(200, 100, 50); // no exact index colour
    public static readonly CadColor Red = CadColor.FromRgb(255, 0, 0);        // index colour 1

    public static DrawingState Rich(LengthUnit units)
    {
        var doc = new CadDocument(units);
        var walls = new Layer(LayerId.New(), "Walls") { Color = Orange, LineWeightMm = 0.5, IsLocked = true };
        var hidden = new Layer(LayerId.New(), "Hidden") { Color = Red, IsFrozen = true, IsVisible = false, IsPlottable = false };
        using (var tx = doc.BeginTransaction("layers"))
        {
            tx.Update(s => s with { Layers = s.Layers.Add(walls).Add(hidden) });
            tx.Commit();
        }

        var chair = new BlockDefinition(BlockId.New(), "Chair", new Point2(0.5, 0),
            [new LineEntity(EntityId.New(), LayerId.Zero, Point2.Origin, new Point2(1, 0)) { Color = CadColor.ByBlock },
             new CircleEntity(EntityId.New(), LayerId.Zero, new Point2(0.5, 0.5), 0.25)]);
        using (var tx = doc.BeginTransaction("chair"))
        {
            tx.Update(s => BlockEdits.Define(s, chair));
            tx.Commit();
        }

        var table = new BlockDefinition(BlockId.New(), "Table", Point2.Origin,
            [new LineEntity(EntityId.New(), LayerId.Zero, Point2.Origin, new Point2(2, 0)),
             new InsertEntity(EntityId.New(), LayerId.Zero, doc.State.FindBlock(chair.Id)!, new Point2(1, -1)) { Rotation = Math.PI, Mirrored = true }]);
        using (var tx = doc.BeginTransaction("table"))
        {
            tx.Update(s => BlockEdits.Define(s, table));
            tx.Commit();
        }

        var state = doc.State;
        var text = state.TextStyles[0];
        var dim = state.DimStyles[0];
        var square = Square(0, 0, 20);
        var entities = new List<Entity>
        {
            new LineEntity(EntityId.New(), walls.Id, new Point2(0, 0), new Point2(1000.125, 0)),
            new LineEntity(EntityId.New(), LayerId.Zero, new Point2(-3.5, 7.25), new Point2(12, -0.001)) { Color = CadColor.FromRgb(0, 0, 255) },
            new PointEntity(EntityId.New(), LayerId.Zero, new Point2(5, 5)),
            new CircleEntity(EntityId.New(), hidden.Id, new Point2(100, 100), 25.5) { Color = Orange },
            new ArcEntity(EntityId.New(), LayerId.Zero, new Point2(0, 0), 10, Angles.DegreesToRadians(30), Angles.DegreesToRadians(250)),
            EllipseEntity.Create(EntityId.New(), LayerId.Zero, Ellipse2.Full(new Point2(50, 50), new Vector2(40, 10), 0.5)),
            EllipseEntity.Create(EntityId.New(), LayerId.Zero, new Ellipse2(new Point2(-50, 50), new Vector2(0, 30), 0.25, 1, 2)),
            new PolylineEntity(EntityId.New(), walls.Id, [new(new Point2(0, 0)), new(new Point2(100, 0), 0.5), new(new Point2(100, 50)), new(new Point2(0, 50))], true),
            new PolylineEntity(EntityId.New(), LayerId.Zero, [new(new Point2(0, -10), -0.25), new(new Point2(30, -10)), new(new Point2(40, -20))], false),
            new TextEntity(EntityId.New(), LayerId.Zero, new Point2(10, 20), "Room 1 – 12.5 m² ±0.5 Ø 50%", 2.5, 0.3, text) { HAlign = TextHAlign.Center, VAlign = TextVAlign.Middle },
            new TextEntity(EntityId.New(), LayerId.Zero, new Point2(0, -40), "Plain {braces} \\ back", 3, 0, text),
            new TextEntity(EntityId.New(), LayerId.Zero, new Point2(0, -60), "Line one\nLine two", 2, 0, text) { VAlign = TextVAlign.Top },
            new TextEntity(EntityId.New(), LayerId.Zero, new Point2(0, -80), "Wrapped paragraph of several words", 2, Math.PI / 2, text) { WrapWidth = 30, HAlign = TextHAlign.Right, VAlign = TextVAlign.Bottom },
            new HatchEntity(EntityId.New(), LayerId.Zero, [square, HatchLoop.FromCurve(Ellipse2.Full(new Point2(10, 10), new Vector2(3, 0), 1))],
                new HatchPattern(HatchPatternKind.Lines, Math.PI / 4, 2.5, 1, Point2.Origin)),
            new HatchEntity(EntityId.New(), LayerId.Zero, [Square(30, 0, 10)], HatchPattern.Solid) { Color = Red },
            new HatchEntity(EntityId.New(), LayerId.Zero, [Square(50, 0, 10)], new HatchPattern(HatchPatternKind.Cross, 0, 1, 2, new Point2(50, 0))),
            new DimensionEntity(EntityId.New(), LayerId.Zero, DimensionKind.Linear, new Point2(0, 0), new Point2(100, 0), new Point2(0, 0), new Point2(50, -20), dim, units),
            new DimensionEntity(EntityId.New(), LayerId.Zero, DimensionKind.Aligned, new Point2(0, 0), new Point2(30, 40), new Point2(0, 0), new Point2(-8, 6), dim, units) { Override = "<> typ." },
            new DimensionEntity(EntityId.New(), LayerId.Zero, DimensionKind.Angular, new Point2(10, 0), new Point2(0, 10), new Point2(0, 0), new Point2(7, 7), dim, units),
            new DimensionEntity(EntityId.New(), LayerId.Zero, DimensionKind.Radius, new Point2(125.5, 100), new Point2(125.5, 100), new Point2(100, 100), new Point2(140, 110), dim, units),
            new DimensionEntity(EntityId.New(), LayerId.Zero, DimensionKind.Diameter, new Point2(100, 125.5), new Point2(100, 125.5), new Point2(100, 100), new Point2(100, 110), dim, units),
            new InsertEntity(EntityId.New(), LayerId.Zero, state.FindBlock(table.Id)!, new Point2(500, 500)) { Scale = 2, Rotation = 0.25 },
            new InsertEntity(EntityId.New(), walls.Id, state.FindBlock(table.Id)!, new Point2(600, 500)) { Mirrored = true, Rotation = 4 },
        };

        using (var tx = doc.BeginTransaction("content"))
        {
            foreach (var e in entities)
            {
                tx.Add(e);
            }

            tx.Commit();
        }

        return doc.State;
    }

    private static HatchLoop Square(double x, double y, double size) =>
        new([new(new Point2(x, y)), new(new Point2(x + size, y)), new(new Point2(x + size, y + size)), new(new Point2(x, y + size))]);

    // ---------------------------------------------------------------- semantic comparison

    public static void AssertSameDrawing(DrawingState expected, DrawingState actual, bool exactColors = true)
    {
        Assert.Equal(expected.Units, actual.Units);
        foreach (var layer in expected.Layers)
        {
            var other = actual.Layers.Single(l => l.Name == layer.Name);
            if (exactColors)
            {
                Assert.Equal(layer.Color, other.Color);
            }

            Assert.Equal(layer.IsVisible, other.IsVisible);
            Assert.Equal(layer.IsFrozen, other.IsFrozen);
            Assert.Equal(layer.IsLocked, other.IsLocked);
            Assert.Equal(layer.IsPlottable, other.IsPlottable);
            Assert.Equal(layer.LineWeightMm, other.LineWeightMm);
        }

        var a = expected.OrderedEntities.ToList();
        var b = actual.OrderedEntities.ToList();
        Assert.Equal(a.Select(e => e.TypeName), b.Select(e => e.TypeName));
        for (var i = 0; i < a.Count; i++)
        {
            AssertSameEntity(expected, a[i], actual, b[i], exactColors);
        }
    }

    private static void AssertSameEntity(DrawingState es, Entity e, DrawingState xs, Entity x, bool exactColors)
    {
        Assert.Equal(es.FindLayer(e.LayerId)!.Name, xs.FindLayer(x.LayerId)!.Name);
        if (exactColors)
        {
            Assert.Equal(e.Color, x.Color);
        }

        switch (e, x)
        {
            case (LineEntity l, LineEntity m):
                Near(l.Start, m.Start);
                Near(l.End, m.End);
                break;
            case (PointEntity p, PointEntity q):
                Near(p.Location, q.Location);
                break;
            case (CircleEntity c, CircleEntity d):
                Near(c.Center, d.Center);
                Near(c.Radius, d.Radius);
                break;
            case (ArcEntity a, ArcEntity b):
                Near(a.Center, b.Center);
                Near(a.Radius, b.Radius);
                Near(a.StartAngle, b.StartAngle);
                Near(a.Sweep, b.Sweep);
                break;
            case (EllipseEntity a, EllipseEntity b):
                Near(a.Center, b.Center);
                Near(a.MajorAxis.X, b.MajorAxis.X);
                Near(a.MajorAxis.Y, b.MajorAxis.Y);
                Near(a.Ratio, b.Ratio);
                Near(a.StartParam, b.StartParam);
                Near(a.Sweep, b.Sweep);
                break;
            case (PolylineEntity a, PolylineEntity b):
                Assert.Equal(a.IsClosed, b.IsClosed);
                Vertices(a.Vertices, b.Vertices);
                break;
            case (TextEntity a, TextEntity b):
                Assert.Equal(a.Content, b.Content);
                Near(a.Position, b.Position);
                Near(a.Height, b.Height);
                Near(Angles.Normalize(a.Rotation), Angles.Normalize(b.Rotation));
                Assert.Equal(a.HAlign, b.HAlign);
                Assert.Equal(a.VAlign, b.VAlign);
                Near(a.WrapWidth, b.WrapWidth);
                Assert.Equal(a.Style.Name, b.Style.Name);
                break;
            case (HatchEntity a, HatchEntity b):
                Assert.Equal(a.Pattern.Kind, b.Pattern.Kind);
                if (a.Pattern.Kind != HatchPatternKind.Solid)
                {
                    Near(a.Pattern.Angle, b.Pattern.Angle);
                    Near(a.Pattern.EffectiveSpacing, b.Pattern.EffectiveSpacing);
                    Near(a.Pattern.Origin, b.Pattern.Origin);
                }

                Assert.Equal(a.Loops.Length, b.Loops.Length);
                for (var i = 0; i < a.Loops.Length; i++)
                {
                    Assert.Equal(a.Loops[i].Ellipse is null, b.Loops[i].Ellipse is null);
                    if (a.Loops[i].Ellipse is { } ea)
                    {
                        var eb = b.Loops[i].Ellipse!.Value;
                        Near(ea.Center, eb.Center);
                        Near(ea.MajorAxis.Length, eb.MajorAxis.Length);
                        Near(ea.Ratio, eb.Ratio);
                    }

                    Vertices(a.Loops[i].Vertices, b.Loops[i].Vertices);
                }

                Near(a.Area, b.Area);
                break;
            case (DimensionEntity a, DimensionEntity b):
                Assert.Equal(a.Kind, b.Kind);
                Near(a.Measurement, b.Measurement);
                Assert.Equal(a.DisplayText, b.DisplayText);
                Assert.Equal(a.Override, b.Override);
                Assert.Equal(a.Style.Name, b.Style.Name);
                Near(a.P1, b.P1);
                Near(a.P3, b.P3);
                Near(a.Bounds.MinX, b.Bounds.MinX);
                Near(a.Bounds.MinY, b.Bounds.MinY);
                Near(a.Bounds.MaxX, b.Bounds.MaxX);
                Near(a.Bounds.MaxY, b.Bounds.MaxY);
                break;
            case (InsertEntity a, InsertEntity b):
                Assert.Equal(a.Block.Name, b.Block.Name);
                Near(a.Position, b.Position);
                Near(a.Scale, b.Scale);
                Near(Angles.Normalize(a.Rotation), Angles.Normalize(b.Rotation));
                Assert.Equal(a.Mirrored, b.Mirrored);
                Near(a.Block.BasePoint, b.Block.BasePoint);
                Assert.Equal(a.Block.Entities.Length, b.Block.Entities.Length);
                for (var i = 0; i < a.Block.Entities.Length; i++)
                {
                    AssertSameEntity(es, a.Block.Entities[i], xs, b.Block.Entities[i], exactColors);
                }

                Near(a.Bounds.MinX, b.Bounds.MinX);
                Near(a.Bounds.MaxY, b.Bounds.MaxY);
                break;
            default:
                Assert.Fail($"Unexpected pair {e.TypeName} / {x.TypeName}");
                break;
        }
    }

    private static void Vertices(ImmutableArray<PolylineVertex> a, ImmutableArray<PolylineVertex> b)
    {
        Assert.Equal(a.Length, b.Length);
        for (var i = 0; i < a.Length; i++)
        {
            Near(a[i].Position, b[i].Position);
            Near(a[i].Bulge, b[i].Bulge);
        }
    }

    /// <summary>Documented round-trip tolerance: 1e-9 relative (DXF stores doubles in text).</summary>
    public static void Near(double expected, double actual) =>
        Assert.True(Math.Abs(expected - actual) <= 1e-9 * Math.Max(1, Math.Abs(expected)), $"Expected {expected:R}, got {actual:R}");

    public static void Near(Point2 expected, Point2 actual)
    {
        Near(expected.X, actual.X);
        Near(expected.Y, actual.Y);
    }
}
