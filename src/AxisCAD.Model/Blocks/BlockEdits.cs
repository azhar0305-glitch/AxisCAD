using System.Collections.Immutable;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>Block table operations (BLK-01). Changing a definition updates every insert of it, nested ones included.</summary>
public static class BlockEdits
{
    public static BlockDefinition? FindByName(DrawingState state, string name)
    {
        ArgumentNullException.ThrowIfNull(state);
        var n = name?.Trim() ?? string.Empty;
        return state.Blocks.FirstOrDefault(b => string.Equals(b.Name, n, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A definition from model objects: contents are copied relative to <paramref name="basePoint"/> (stored at the
    /// origin of the block), given fresh ids, and associative references are dropped (objects in a block cannot
    /// follow objects outside it).
    /// </summary>
    public static BlockDefinition FromEntities(BlockId id, string name, Point2 basePoint, IEnumerable<Entity> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var shift = Transform2.Translation(Point2.Origin - basePoint);
        var entities = sources.Select(e => Detach(e.Transform(shift)) with { Id = EntityId.New() }).ToImmutableArray();
        return new BlockDefinition(id, name.Trim(), Point2.Origin, entities);
    }

    /// <summary>The object as it can be kept in a block: associative links to objects outside it are dropped.</summary>
    public static Entity Detach(Entity e) => e switch
    {
        DimensionEntity d => d with { Ref1 = null, Ref2 = null, IsDetached = false },
        HatchEntity h => h with { Boundaries = [], IsDetached = false },
        _ => e,
    };

    /// <summary>The state with <paramref name="definition"/> added or replacing the one with its id, and all inserts relinked.</summary>
    public static DrawingState Define(DrawingState state, BlockDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(definition);
        var index = state.Blocks.FindIndex(b => b.Id == definition.Id);
        var next = state with { Blocks = index < 0 ? state.Blocks.Add(definition) : state.Blocks.SetItem(index, definition) };
        return Relink(next);
    }

    /// <summary>
    /// Makes every insert (nested and in the model) embed the current table record of its block, bottom-up. Inserts of
    /// a missing block are left as they are, so validation reports them.
    /// </summary>
    public static DrawingState Relink(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Blocks.IsEmpty)
        {
            return state;
        }

        var table = state.Blocks.ToDictionary(b => b.Id);
        var resolved = new Dictionary<BlockId, BlockDefinition>();
        var active = new HashSet<BlockId>();

        BlockDefinition Resolve(BlockDefinition def)
        {
            if (resolved.TryGetValue(def.Id, out var done))
            {
                return done;
            }

            if (!active.Add(def.Id) || active.Count > BlockDefinition.MaxNesting + 1)
            {
                return def; // a cycle or runaway nesting: leave it for validation to report
            }

            var current = table.GetValueOrDefault(def.Id, def);
            var changed = false;
            var items = ImmutableArray.CreateBuilder<Entity>(current.Entities.Length);
            foreach (var e in current.Entities)
            {
                if (e is InsertEntity i && table.ContainsKey(i.Block.Id))
                {
                    var inner = Resolve(i.Block);
                    if (!ReferenceEquals(inner, i.Block))
                    {
                        items.Add(i with { Block = inner });
                        changed = true;
                        continue;
                    }
                }

                items.Add(e);
            }

            active.Remove(def.Id);
            var result = changed ? current with { Entities = items.MoveToImmutable() } : current;
            if (table.ContainsKey(def.Id))
            {
                resolved[def.Id] = result;
            }

            return result;
        }

        var blocks = state.Blocks.Select(Resolve).ToImmutableList();
        var next = state with { Blocks = blocks };
        var map = blocks.ToDictionary(b => b.Id);
        var builder = next.Entities.ToBuilder();
        var any = false;
        foreach (var e in next.Entities.Values)
        {
            if (e is InsertEntity i && map.TryGetValue(i.Block.Id, out var def) && !ReferenceEquals(def, i.Block))
            {
                builder[i.Id] = i with { Block = def };
                any = true;
            }
        }

        return any ? next with { Entities = builder.ToImmutable() } : next;
    }

    /// <summary>Applies <paramref name="map"/> to the contents of every definition (null keeps an object), then relinks.</summary>
    public static DrawingState MapContents(DrawingState state, Func<Entity, Entity?> map)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(map);
        if (state.Blocks.IsEmpty)
        {
            return state;
        }

        var blocks = state.Blocks.Select(b =>
        {
            var changed = false;
            var entities = b.Entities.Select(e =>
            {
                if (map(e) is { } r && !ReferenceEquals(r, e))
                {
                    changed = true;
                    return r;
                }

                return e;
            }).ToImmutableArray();
            return changed ? b with { Entities = entities } : b;
        }).ToImmutableList();
        return Relink(state with { Blocks = blocks });
    }

    /// <summary>Number of inserts of <paramref name="id"/> in the model and inside other definitions.</summary>
    public static int CountUses(DrawingState state, BlockId id)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.Entities.Values.Count(e => e is InsertEntity i && i.Block.Id == id)
            + state.Blocks.Sum(b => b.Entities.Count(e => e is InsertEntity i && i.Block.Id == id));
    }
}
