using AxisCAD.Geometry;

namespace AxisCAD.Model.Tests;

/// <summary>V-02 support: the spatial index must return exactly what a full scan returns, in draw order.</summary>
public class SpatialIndexTests
{
    private static CadDocument Random(int count, int seed)
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var rng = new Random(seed);
        using var tx = doc.BeginTransaction("seed");
        for (var i = 0; i < count; i++)
        {
            var p = new Point2(rng.NextDouble() * 1000, rng.NextDouble() * 1000);
            Entity e = (i % 3) switch
            {
                0 => new LineEntity(EntityId.New(), LayerId.Zero, p, p + new Vector2((rng.NextDouble() * 60) - 30, (rng.NextDouble() * 60) - 30)),
                1 => new CircleEntity(EntityId.New(), LayerId.Zero, p, 1 + (rng.NextDouble() * 20)),
                _ => new PointEntity(EntityId.New(), LayerId.Zero, p),
            };
            tx.Add(e);
        }

        tx.Commit();
        return doc;
    }

    [Fact]
    public void Query_matches_brute_force_in_draw_order()
    {
        var state = Random(3000, 11).State;
        var index = SpatialIndex.For(state);
        var rng = new Random(5);
        for (var q = 0; q < 200; q++)
        {
            var a = new Point2((rng.NextDouble() * 1100) - 50, (rng.NextDouble() * 1100) - 50);
            var area = Bounds2.FromPoints(a, a + new Vector2(rng.NextDouble() * 200, rng.NextDouble() * 200));
            var expected = state.OrderedEntities.Where(e => e.Bounds.Intersects(area)).Select(e => e.Id).ToList();
            Assert.Equal(expected, index.Query(area).Select(e => e.Id).ToList());
        }
    }

    [Fact]
    public void Extents_and_counts_match_the_state()
    {
        var state = Random(500, 3).State;
        var index = SpatialIndex.For(state);
        Assert.Equal(500, index.Count);
        var expected = state.Entities.Values.Aggregate(Bounds2.Empty, (b, e) => b.Union(e.Bounds));
        Assert.Equal(expected, index.Extents);
        Assert.Equal(expected, state.Extents);
        Assert.Equal(state.OrderedEntities.Select(e => e.Id), index.Entities.Select(e => e.Id));
    }

    [Fact]
    public void Index_is_cached_per_state_and_follows_edits()
    {
        var doc = Random(50, 1);
        var before = doc.State;
        Assert.Same(SpatialIndex.For(before), SpatialIndex.For(before));

        var far = new LineEntity(EntityId.New(), LayerId.Zero, new Point2(5000, 5000), new Point2(5001, 5000));
        using (var tx = doc.BeginTransaction("add"))
        {
            tx.Add(far);
            tx.Commit();
        }

        var probe = Bounds2.FromCenter(new Point2(5000, 5000), 2, 2);
        Assert.Empty(SpatialIndex.For(before).Query(probe));
        Assert.Equal(far.Id, Assert.Single(SpatialIndex.For(doc.State).Query(probe)).Id);
        doc.Undo();
        Assert.Empty(SpatialIndex.For(doc.State).Query(probe));
    }

    [Fact]
    public void Empty_drawing_has_empty_extents_and_no_hits()
    {
        var state = new CadDocument(LengthUnit.Inch).State;
        Assert.True(SpatialIndex.For(state).Extents.IsEmpty);
        Assert.Empty(SpatialIndex.For(state).Query(new Bounds2(-1e9, -1e9, 1e9, 1e9)));
    }
}
