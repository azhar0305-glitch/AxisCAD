using System.Collections.Immutable;

namespace AxisCAD.Model;

/// <summary>
/// Atomic edit of a <see cref="CadDocument"/>. Changes accumulate on a private working state and are
/// applied as one history entry on <see cref="Commit"/>. Disposing without committing discards everything.
/// Entities on locked layers cannot be modified or removed.
/// </summary>
public sealed class Transaction : IDisposable
{
    private readonly CadDocument _document;
    private readonly HashSet<EntityId> _touched = [];
    private readonly List<EntityId> _added = [];
    private bool _closed;

    internal Transaction(CadDocument document, string description)
    {
        _document = document;
        Description = description;
        Working = document.State;
    }

    public string Description { get; }

    /// <summary>The objects added with <see cref="Add"/>, in order (some may have been removed again).</summary>
    public IReadOnlyList<EntityId> Added => _added;

    /// <summary>The state including this transaction's pending changes.</summary>
    public DrawingState Working { get; private set; }

    /// <summary>Adds an entity to the end of the active space (model space, or the active layout).</summary>
    public void Add(Entity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        EnsureOpen();
        if (Working.Entities.ContainsKey(entity.Id))
        {
            throw new TransactionException("An entity with this identifier already exists.");
        }

        Working = (Working with { Entities = Working.Entities.Add(entity.Id, entity) }).AppendToActive(entity.Id);
        _touched.Add(entity.Id);
        _added.Add(entity.Id);
    }

    public void Replace(Entity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        EnsureOpen();
        var existing = Get(entity.Id);
        EnsureEditable(existing);
        Working = Working with { Entities = Working.Entities.SetItem(entity.Id, entity) };
        _touched.Add(entity.Id);
    }

    public void Remove(EntityId id)
    {
        EnsureOpen();
        var existing = Get(id);
        EnsureEditable(existing);
        Working = (Working with { Entities = Working.Entities.Remove(id) }).RemoveFromOrder(id);
        _touched.Add(id);
    }

    /// <summary>
    /// Moves entities of the active space to the front (drawn last, on top) or the back (drawn first), keeping their
    /// order relative to each other. Entities on locked layers cannot be moved.
    /// </summary>
    public void Reorder(IReadOnlyCollection<EntityId> ids, bool toFront)
    {
        ArgumentNullException.ThrowIfNull(ids);
        EnsureOpen();
        var order = Working.ActiveOrder;
        var inSpace = order.ToHashSet();
        var moving = new HashSet<EntityId>();
        foreach (var id in ids)
        {
            if (!inSpace.Contains(id))
            {
                throw new TransactionException("Only objects of the current space can be reordered.");
            }

            EnsureEditable(Get(id));
            moving.Add(id);
        }

        var moved = order.Where(moving.Contains);
        var rest = order.Where(id => !moving.Contains(id));
        Working = Working.WithActiveOrder([.. toFront ? rest.Concat(moved) : moved.Concat(rest)]);
        _touched.UnionWith(moving);
    }

    /// <summary>Arbitrary state change (settings, layers). The whole state is validated on commit.</summary>
    public void Update(Func<DrawingState, DrawingState> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        EnsureOpen();
        Working = change(Working) ?? throw new TransactionException("State update returned nothing.");
        _touched.Clear();
        _fullValidation = true;
    }

    private bool _fullValidation;

    public void Commit()
    {
        EnsureOpen();

        // Constraints (D-054) and then associative dimensions join this transaction, so one undo restores all of it.
        try
        {
            Working = ConstraintSolving.Enforce(_document.State, Working, _document.Tolerance, out var moved);
            _touched.UnionWith(moved);
        }
        catch (TransactionException)
        {
            _closed = true;
            _document.Complete(this, Working, [], committed: false);
            throw;
        }

        Working = Associativity.Update(Working, _fullValidation ? null : _touched, _touched);
        Working = Grouping.Prune(Working); // erased objects leave their groups (D-066)
        _closed = true;
        _document.Complete(this, Working, _fullValidation ? ImmutableArray<EntityId>.Empty : _touched.ToImmutableArray(), committed: true);
    }

    public void Dispose()
    {
        if (!_closed)
        {
            _closed = true;
            _document.Complete(this, Working, [], committed: false);
        }
    }

    private Entity Get(EntityId id) =>
        Working.Entities.TryGetValue(id, out var e) ? e : throw new TransactionException("The entity no longer exists.");

    private void EnsureEditable(Entity entity)
    {
        var layer = Working.FindLayer(entity.LayerId);
        if (layer is { IsLocked: true })
        {
            throw new TransactionException($"Layer '{layer.Name}' is locked.");
        }
    }

    private void EnsureOpen() => ObjectDisposedException.ThrowIf(_closed, this);
}
