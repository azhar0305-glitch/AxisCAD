using System.Collections.Immutable;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// Read-only bounding-box index over one <see cref="DrawingState"/> (a bulk-loaded R-tree, sort-tile-recursive
/// packing). Queries return entities in draw order. Because states are immutable the index never goes stale;
/// <see cref="For"/> keeps the indexes of the few most recently queried states so the cost of building one is
/// paid once per edit, not per frame, and undo snapshots do not each hold an index.
/// </summary>
public sealed class SpatialIndex
{
    private const int NodeCapacity = 16;
    private const int CacheSize = 8;
    private static readonly Lock CacheLock = new();
    private static readonly LinkedList<(WeakReference<DrawingState> State, LayoutId? Space, SpatialIndex Index)> Cache = new();

    private readonly Entity[] _entities;
    private readonly Bounds2[] _bounds;
    private readonly Node? _root;
    private readonly int[] _unbounded;

    private SpatialIndex(DrawingState state, ImmutableList<EntityId> order)
    {
        var n = order.Count;
        _entities = new Entity[n];
        _bounds = new Bounds2[n];
        var i = 0;
        foreach (var id in order)
        {
            var e = state.Entities[id];
            _entities[i] = e;
            _bounds[i] = e.Bounds;
            i++;
        }

        // Construction lines are tested against each query instead of being indexed, and add nothing to the extents.
        _unbounded = [.. Enumerable.Range(0, n).Where(k => _entities[k].IsUnbounded)];
        var items = Enumerable.Range(0, n).Where(k => !_bounds[k].IsEmpty && !_entities[k].IsUnbounded).ToArray();
        _root = items.Length == 0 ? null : Build(items);
        Extents = _root?.Bounds ?? Bounds2.Empty;
    }

    /// <summary>Union of all bounded entity bounds; <see cref="Bounds2.Empty"/> for an empty drawing.</summary>
    public Bounds2 Extents { get; }

    /// <summary>Entities in draw order.</summary>
    public IReadOnlyList<Entity> Entities => _entities;

    public int Count => _entities.Length;

    /// <summary>The (cached) index of the active space of <paramref name="state"/>. Thread-safe.</summary>
    public static SpatialIndex For(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return For(state, state.ActiveLayoutId);
    }

    /// <summary>The (cached) index of model space, whichever space is active.</summary>
    public static SpatialIndex ForModel(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return For(state, null);
    }

    /// <summary>The (cached) index of one space: null for model space, otherwise a layout of <paramref name="state"/>.</summary>
    public static SpatialIndex For(DrawingState state, LayoutId? space)
    {
        ArgumentNullException.ThrowIfNull(state);
        var order = space is { } id ? state.FindLayout(id)?.PaperOrder ?? [] : state.DrawOrder;
        lock (CacheLock)
        {
            for (var node = Cache.First; node is not null; node = node.Next)
            {
                if (node.Value.Space == space && node.Value.State.TryGetTarget(out var s) && ReferenceEquals(s, state))
                {
                    Cache.Remove(node);
                    Cache.AddFirst(node); // most recently used first
                    return node.Value.Index;
                }
            }
        }

        // Build outside the lock; a rare duplicate build for the same state is harmless.
        var index = new SpatialIndex(state, order);
        lock (CacheLock)
        {
            Cache.AddFirst((new WeakReference<DrawingState>(state), space, index));
            while (Cache.Count > CacheSize)
            {
                Cache.RemoveLast();
            }
        }

        return index;
    }

    /// <summary>Entities whose bounds intersect <paramref name="area"/> (boundaries touching count), in draw order.</summary>
    public IReadOnlyList<Entity> Query(Bounds2 area)
    {
        var hits = new List<int>();
        if (_root is not null && !area.IsEmpty)
        {
            Collect(_root, area, hits);
        }

        foreach (var k in _unbounded)
        {
            if (_entities[k].Crosses(area, Tolerance.Default))
            {
                hits.Add(k);
            }
        }

        hits.Sort();
        var result = new Entity[hits.Count];
        for (var k = 0; k < result.Length; k++)
        {
            result[k] = _entities[hits[k]];
        }

        return result;
    }

    /// <summary>The bounds recorded for the entity at draw position <paramref name="drawIndex"/>.</summary>
    public Bounds2 BoundsAt(int drawIndex) => _bounds[drawIndex];

    private void Collect(Node node, Bounds2 area, List<int> hits)
    {
        if (!node.Bounds.Intersects(area))
        {
            return;
        }

        if (node.Items is { } items)
        {
            foreach (var k in items)
            {
                if (_bounds[k].Intersects(area))
                {
                    hits.Add(k);
                }
            }

            return;
        }

        foreach (var child in node.Children!)
        {
            Collect(child, area, hits);
        }
    }

    private Node Build(int[] items)
    {
        // Leaves: sort-tile-recursive packing by centre X into vertical slices, then by centre Y.
        var level = Pack(items, (a, b) => CenterX(_bounds[a]).CompareTo(CenterX(_bounds[b])), (a, b) => CenterY(_bounds[a]).CompareTo(CenterY(_bounds[b])))
            .Select(group => new Node(Union(group.Select(k => _bounds[k])), group, null))
            .ToArray();
        while (level.Length > 1)
        {
            level = Pack(level, (a, b) => CenterX(a.Bounds).CompareTo(CenterX(b.Bounds)), (a, b) => CenterY(a.Bounds).CompareTo(CenterY(b.Bounds)))
                .Select(group => new Node(Union(group.Select(c => c.Bounds)), null, group))
                .ToArray();
        }

        return level[0];
    }

    private static List<T[]> Pack<T>(T[] items, Comparison<T> byX, Comparison<T> byY)
    {
        var groups = new List<T[]>();
        var leafCount = (int)Math.Ceiling(items.Length / (double)NodeCapacity);
        var slices = (int)Math.Ceiling(Math.Sqrt(leafCount));
        var sliceSize = slices * NodeCapacity;
        var sorted = (T[])items.Clone();
        Array.Sort(sorted, byX);
        for (var s = 0; s < sorted.Length; s += sliceSize)
        {
            var slice = sorted[s..Math.Min(sorted.Length, s + sliceSize)];
            Array.Sort(slice, byY);
            for (var g = 0; g < slice.Length; g += NodeCapacity)
            {
                groups.Add(slice[g..Math.Min(slice.Length, g + NodeCapacity)]);
            }
        }

        return groups;
    }

    private static Bounds2 Union(IEnumerable<Bounds2> boxes) => boxes.Aggregate(Bounds2.Empty, (a, b) => a.Union(b));

    private static double CenterX(Bounds2 b) => (b.MinX + b.MaxX) / 2;

    private static double CenterY(Bounds2 b) => (b.MinY + b.MaxY) / 2;

    private sealed record Node(Bounds2 Bounds, int[]? Items, Node[]? Children);
}
