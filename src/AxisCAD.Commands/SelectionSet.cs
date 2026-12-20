using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands;

/// <summary>
/// Transient set of selected entity identifiers (not part of history or files). Keeps insertion order.
/// Only entities on displayed, unlocked layers are eligible.
/// </summary>
public sealed class SelectionSet
{
    private readonly List<EntityId> _ordered = [];
    private readonly HashSet<EntityId> _set = [];

    public event EventHandler? Changed;

    public IReadOnlyList<EntityId> Items => _ordered;
    public int Count => _ordered.Count;
    public bool Contains(EntityId id) => _set.Contains(id);

    public static bool IsSelectable(DrawingState state, Entity entity) =>
        state.FindLayer(entity.LayerId) is { IsDisplayed: true, IsLocked: false };

    public void Add(IEnumerable<EntityId> ids)
    {
        var changed = false;
        foreach (var id in ids)
        {
            if (_set.Add(id))
            {
                _ordered.Add(id);
                changed = true;
            }
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Remove(IEnumerable<EntityId> ids)
    {
        var changed = false;
        foreach (var id in ids)
        {
            if (_set.Remove(id))
            {
                _ordered.Remove(id);
                changed = true;
            }
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Clear()
    {
        if (_ordered.Count == 0)
        {
            return;
        }

        _ordered.Clear();
        _set.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Drops identifiers that no longer exist, are no longer selectable, or are not in the active space (after undo,
    /// erase, layer changes or switching between model and layouts).
    /// </summary>
    public void Reconcile(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        // Membership of the active space, by set lookups (selections and layouts can both be large).
        var active = state.ActiveLayout is { } layout ? layout.PaperOrder.ToHashSet() : null;
        var paper = active is null && state.Layouts.Count > 0 ? state.Layouts.SelectMany(l => l.PaperOrder).ToHashSet() : null;
        bool InActiveSpace(EntityId id) => active?.Contains(id) ?? paper?.Contains(id) != true;
        var stale = _ordered.Where(id => !state.Entities.TryGetValue(id, out var e) || !IsSelectable(state, e) || !InActiveSpace(id)).ToList();
        Remove(stale);
    }

    /// <summary>Nearest selectable entity within <paramref name="tolerance"/> drawing units, ties broken by later draw order.</summary>
    public static Entity? HitTest(DrawingState state, Point2 p, double tolerance)
    {
        Entity? best = null;
        var bestDistance = double.PositiveInfinity;
        var probe = Bounds2.FromCenter(p, tolerance, tolerance);
        foreach (var e in SpatialIndex.For(state).Query(probe.Inflate(tolerance)))
        {
            if (!IsSelectable(state, e))
            {
                continue;
            }

            var d = e.DistanceTo(p);
            if (d <= tolerance && d <= bestDistance)
            {
                best = e;
                bestDistance = d;
            }
        }

        return best;
    }

    /// <summary>Window (enclosing) or crossing selection with exact curve predicates.</summary>
    public static IReadOnlyList<EntityId> WindowSelect(DrawingState state, Bounds2 window, bool crossing, Tolerance tolerance) =>
        SpatialIndex.For(state).Query(window)
            .Where(e => IsSelectable(state, e) && (crossing ? e.Crosses(window, tolerance) : e.IsInside(window)))
            .Select(e => e.Id)
            .ToList();
}
