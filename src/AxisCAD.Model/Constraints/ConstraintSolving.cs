using System.Collections.Immutable;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// Keeps parametric constraints true (D-054). <see cref="Enforce"/> runs inside every transaction commit, before
/// associative dimensions are updated: constraints whose objects are gone are dropped, and when a constrained object
/// or a constraint changed, the connected group is solved so the rest follows, all in the same undo step.
/// The values the edit changed are held first; only if that cannot work are they allowed to move too (as little as
/// possible). If the constraints still cannot be met the commit fails with the reason, and nothing changes.
/// </summary>
public static class ConstraintSolving
{
    private const double HeldWeight = 1e6;
    private const double PreferredWeight = 1e4;

    /// <summary>
    /// The state after <paramref name="after"/>'s edit with its constraints met. <paramref name="moved"/> lists objects
    /// the solver changed beyond the edit. Throws <see cref="TransactionException"/> when they cannot be met.
    /// </summary>
    public static DrawingState Enforce(DrawingState before, DrawingState after, Tolerance tolerance, out IReadOnlyCollection<EntityId> moved)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentNullException.ThrowIfNull(tolerance);
        moved = [];
        if (after.Constraints.IsEmpty)
        {
            return after;
        }

        after = Prune(after);
        if (after.Constraints.IsEmpty)
        {
            return after;
        }

        var oldConstraints = before.Constraints.ToDictionary(c => c.Id);
        var changedConstraints = after.Constraints.Where(c => !oldConstraints.TryGetValue(c.Id, out var o) || !o.Equals(c)).ToList();
        var constrained = after.Constraints.SelectMany(c => c.Entities).ToHashSet();
        var changedEntities = constrained.Where(id => !before.Entities.TryGetValue(id, out var b) || !ReferenceEquals(b, after.Entities[id]) && !b.Equals(after.Entities[id])).ToHashSet();
        if (changedConstraints.Count == 0 && changedEntities.Count == 0)
        {
            return after;
        }

        var seeds = changedEntities.Concat(changedConstraints.SelectMany(c => c.Entities)).ToHashSet();
        var result = after;
        var movedIds = new List<EntityId>();
        foreach (var group in Groups(after, seeds))
        {
            var system = new ConstraintSystem(after, group);
            var weights = new double[system.Values.Length];
            var preferred = changedConstraints.Where(c => group.Constraints.Contains(c)).Select(c => c.Refs[0].Entity).ToHashSet();
            for (var i = 0; i < weights.Length; i++)
            {
                weights[i] = 1;
            }

            var held = new bool[weights.Length];
            var heldFrom = new double[weights.Length];
            var prefer = new bool[weights.Length];
            foreach (var (id, offset, entity) in system.Objects)
            {
                var count = ConstraintGeometry.VariableCount(entity);
                var locked = after.FindLayer(entity.LayerId) is { IsLocked: true };
                double[]? previous = null;
                if (before.Entities.TryGetValue(id, out var b) && ConstraintGeometry.VariableCount(b) == count)
                {
                    previous = new double[count];
                    ConstraintGeometry.Read(b, previous);
                }

                for (var k = 0; k < count; k++)
                {
                    var i = offset + k;
                    if (locked)
                    {
                        weights[i] = 0; // objects on locked layers never move
                    }
                    else if (previous is not null && changedEntities.Contains(id) && !previous[k].Equals(system.Values[i]))
                    {
                        held[i] = true;
                        heldFrom[i] = previous[k];
                        weights[i] = HeldWeight;
                    }
                    else if (preferred.Contains(id))
                    {
                        weights[i] = PreferredWeight;
                        prefer[i] = true;
                    }
                }
            }

            var tol = system.ResidualTolerance;
            if (system.MaxResidual(system.Values) <= tol)
            {
                continue;
            }

            // First with the edited values (and the object a new constraint names first) held exactly; then the
            // first-named object may move; then the edited values give way too, as little as possible.
            var strictest = weights.Select((w, i) => held[i] || prefer[i] ? 0 : w).ToArray();
            var strict = weights.Select((w, i) => held[i] ? 0 : w).ToArray();
            var solved = (prefer.Any(b => b) && strictest.Any(w => w > 0) ? system.Solve(strictest, tolerance) : null)
                ?? system.Solve(strict, tolerance);
            if (solved is null)
            {
                solved = system.Solve(weights, tolerance, out var values) ?? throw new TransactionException(Conflict(system, group));
                var undone = Enumerable.Range(0, held.Length).Where(i => held[i]).ToList();
                if (undone.Count > 0 && undone.All(i => Math.Abs(values[i] - heldFrom[i]) <= tol * 1e3))
                {
                    throw new TransactionException("The constraints hold these objects where they are, so the change cannot be made. Nothing changed. (DELCONSTRAINT removes constraints.)");
                }
            }
            foreach (var (id, entity) in solved)
            {
                result = result with { Entities = result.Entities.SetItem(id, entity) };
                movedIds.Add(id);
            }
        }

        moved = movedIds;
        return result;
    }

    /// <summary>
    /// Why the newly added <paramref name="added"/> would over-constrain the drawing (its equations are already implied
    /// by the others), or null. Call on a state that includes it and has been solved.
    /// </summary>
    public static string? CheckRedundant(DrawingState state, Constraint added)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(added);
        var group = Groups(state, added.Entities.ToHashSet()).First(g => g.Constraints.Contains(added));
        var with = new ConstraintSystem(state, group);
        var without = new ConstraintSystem(state, group with { Constraints = [.. group.Constraints.Where(c => c.Id != added.Id)] });
        var gained = with.Rank() - without.Rank();
        return gained < ConstraintSystem.EquationCount(added.Kind)
            ? $"That would over-constrain the geometry: the other constraints already decide it. Remove one of them first (DELCONSTRAINT), or use a reference instead."
            : null;
    }

    /// <summary>The degrees of freedom left in the group of constraints around <paramref name="entity"/> (null when it has none).</summary>
    public static int? FreedomAround(DrawingState state, EntityId entity)
    {
        ArgumentNullException.ThrowIfNull(state);
        var group = Groups(state, new HashSet<EntityId> { entity }).FirstOrDefault();
        if (group is null)
        {
            return null;
        }

        var system = new ConstraintSystem(state, group);
        return system.Values.Length - system.Rank();
    }

    /// <summary>The drawing without constraints whose objects are gone or no longer have the referenced part.</summary>
    public static DrawingState Prune(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var keep = state.Constraints.RemoveAll(c => c.Refs.Any(r => ConstraintGeometry.CheckRef(state.Entities.GetValueOrDefault(r.Entity), r) is not null)
            || ConstraintSystem.CheckKinds(state, c) is not null);
        return keep.Count == state.Constraints.Count ? state : state with { Constraints = keep };
    }

    /// <summary>Constraints of the drawing that refer to <paramref name="entity"/>.</summary>
    public static IEnumerable<Constraint> On(DrawingState state, EntityId entity) =>
        state.Constraints.Where(c => c.Refs.Any(r => r.Entity == entity));

    /// <summary>The next unused name d1, d2, … for a dimensional constraint.</summary>
    public static string NextName(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var used = state.Constraints.Where(c => c.Name is not null).Select(c => c.Name!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var n = 1;
        while (used.Contains("d" + n.ToString(System.Globalization.CultureInfo.InvariantCulture)))
        {
            n++;
        }

        return "d" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string Conflict(ConstraintSystem system, ConstraintGroup group)
    {
        var worst = system.WorstConstraint(group);
        return worst is null
            ? "The constraints cannot all be met. Nothing changed."
            : $"The constraints cannot all be met (the {worst.Describe().ToLowerInvariant()} constraint is furthest off). Nothing changed; remove or change a constraint first.";
    }

    /// <summary>Connected groups of constraints (through shared objects) that contain any of <paramref name="seeds"/>.</summary>
    internal static IEnumerable<ConstraintGroup> Groups(DrawingState state, IReadOnlySet<EntityId> seeds)
    {
        var byEntity = new Dictionary<EntityId, List<Constraint>>();
        foreach (var c in state.Constraints)
        {
            foreach (var id in c.Entities)
            {
                if (!byEntity.TryGetValue(id, out var list))
                {
                    byEntity[id] = list = [];
                }

                list.Add(c);
            }
        }

        var visited = new HashSet<EntityId>();
        foreach (var seed in seeds)
        {
            if (visited.Contains(seed) || !byEntity.ContainsKey(seed))
            {
                continue;
            }

            var entities = new List<EntityId>();
            var constraints = new HashSet<Constraint>();
            var queue = new Queue<EntityId>([seed]);
            visited.Add(seed);
            while (queue.Count > 0)
            {
                var id = queue.Dequeue();
                entities.Add(id);
                foreach (var c in byEntity[id])
                {
                    if (constraints.Add(c))
                    {
                        foreach (var other in c.Entities.Where(visited.Add))
                        {
                            queue.Enqueue(other);
                        }
                    }
                }
            }

            yield return new ConstraintGroup(entities, [.. state.Constraints.Where(constraints.Contains)]);
        }
    }
}

/// <summary>A connected group: the objects and the constraints between them.</summary>
internal sealed record ConstraintGroup(IReadOnlyList<EntityId> Entities, ImmutableArray<Constraint> Constraints);
