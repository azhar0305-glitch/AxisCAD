using AxisCAD.Geometry;

namespace AxisCAD.Model;

public enum DocumentChangeKind
{
    Commit,
    Undo,
    Redo,
    Saved,
    Replaced,

    /// <summary>The active space (model or a layout) changed; no edit and no history entry.</summary>
    SpaceChanged,
}

public sealed class DocumentChangedEventArgs(DocumentChangeKind kind, string description, IReadOnlyCollection<EntityId>? added = null) : EventArgs
{
    public DocumentChangeKind Kind { get; } = kind;
    public string Description { get; } = description;

    /// <summary>For a commit: the objects the transaction added that are still there (D-062). Empty otherwise.</summary>
    public IReadOnlyCollection<EntityId> Added { get; } = added ?? [];
}

/// <summary>Raised when a transaction cannot be committed; the document is unchanged.</summary>
public sealed class TransactionException : Exception
{
    public TransactionException()
    {
    }

    public TransactionException(string message)
        : base(message)
    {
    }

    public TransactionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// One open drawing: current immutable state, transactional edits and undo/redo history.
/// Not thread-safe; owned by the UI thread. Background work reads immutable <see cref="State"/> snapshots.
/// </summary>
public sealed class CadDocument
{
    private readonly List<HistoryEntry> _undo = [];
    private readonly List<HistoryEntry> _redo = [];
    private long _revisionCounter;
    private long _savedRevision;
    private Transaction? _open;

    public CadDocument(LengthUnit units, Tolerance? tolerance = null)
        : this(Guid.NewGuid(), DrawingState.CreateEmpty(units), tolerance)
    {
    }

    public CadDocument(Guid documentId, DrawingState state, Tolerance? tolerance = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        Tolerance = tolerance ?? Tolerance.Default;
        var error = state.Validate(Tolerance);
        if (error is not null)
        {
            throw new ArgumentException($"Invalid drawing: {error}", nameof(state));
        }

        DocumentId = documentId;
        State = state;
        Revision = NextRevision();
        _savedRevision = Revision;
    }

    public Guid DocumentId { get; }
    public Tolerance Tolerance { get; }
    public DrawingState State { get; private set; }

    /// <summary>Identity of the current state; returns to an earlier value on undo.</summary>
    public long Revision { get; private set; }

    public bool IsDirty => Revision != _savedRevision;

    /// <summary>Maximum undo entries kept; the oldest are dropped first.</summary>
    public int HistoryLimit { get; set; } = 1000;

    public bool CanUndo => _undo.Count > 0 && _open is null;
    public bool CanRedo => _redo.Count > 0 && _open is null;
    public string? UndoDescription => _undo.Count > 0 ? _undo[^1].Description : null;
    public string? RedoDescription => _redo.Count > 0 ? _redo[^1].Description : null;
    public int UndoCount => _undo.Count;
    public bool HasOpenTransaction => _open is not null;

    public event EventHandler<DocumentChangedEventArgs>? Changed;

    /// <summary>Begins an atomic edit. Only one may be open; dispose without <see cref="Transaction.Commit"/> to roll back.</summary>
    public Transaction BeginTransaction(string description)
    {
        if (_open is not null)
        {
            throw new InvalidOperationException("Another transaction is already open on this document.");
        }

        _open = new Transaction(this, description);
        return _open;
    }

    public bool Undo()
    {
        if (!CanUndo)
        {
            return false;
        }

        var entry = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add(entry);
        State = entry.Before;
        Revision = entry.BeforeRevision;
        Changed?.Invoke(this, new DocumentChangedEventArgs(DocumentChangeKind.Undo, entry.Description));
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo)
        {
            return false;
        }

        var entry = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(entry);
        State = entry.After;
        Revision = entry.AfterRevision;
        Changed?.Invoke(this, new DocumentChangedEventArgs(DocumentChangeKind.Redo, entry.Description));
        return true;
    }

    /// <summary>
    /// Switches the space being edited (null = model space). This is a view choice, not an edit: it creates no
    /// history entry and does not mark the drawing modified. Undo and redo restore the space their state was in.
    /// </summary>
    public void SetActiveLayout(LayoutId? layout)
    {
        if (_open is not null)
        {
            throw new InvalidOperationException("Cannot switch spaces while a transaction is open.");
        }

        if (layout == State.ActiveLayoutId)
        {
            return;
        }

        if (layout is { } id && State.FindLayout(id) is null)
        {
            throw new ArgumentException("The layout does not exist.", nameof(layout));
        }

        State = State with { ActiveLayoutId = layout };
        Changed?.Invoke(this, new DocumentChangedEventArgs(DocumentChangeKind.SpaceChanged, State.ActiveLayout?.Name ?? Layout.ModelName));
    }

    /// <summary>Records that the current revision is what is on disk.</summary>
    public void MarkSaved()
    {
        _savedRevision = Revision;
        Changed?.Invoke(this, new DocumentChangedEventArgs(DocumentChangeKind.Saved, "Saved"));
    }

    /// <summary>Records that the current state is not on disk (e.g. a recovered drawing), so closing it asks to save.</summary>
    public void MarkModified()
    {
        _savedRevision = -1;
        Changed?.Invoke(this, new DocumentChangedEventArgs(DocumentChangeKind.Replaced, "Modified"));
    }

    internal void Complete(Transaction tx, DrawingState after, IReadOnlyCollection<EntityId> touched, bool committed)
    {
        if (!ReferenceEquals(_open, tx))
        {
            throw new InvalidOperationException("Transaction does not belong to this document or is already closed.");
        }

        if (!committed)
        {
            _open = null;
            return;
        }

        if (ReferenceEquals(after, State))
        {
            _open = null; // nothing changed: no history entry
            return;
        }

        var error = after.Validate(Tolerance, touched.Count > 0 && after.ListedEntityCount == after.Entities.Count ? touched : null);
        if (error is not null)
        {
            _open = null;
            throw new TransactionException(error);
        }

        var entry = new HistoryEntry(tx.Description, State, Revision, after, NextRevision());
        _undo.Add(entry);
        if (_undo.Count > HistoryLimit)
        {
            _undo.RemoveRange(0, _undo.Count - HistoryLimit);
        }

        _redo.Clear();
        State = after;
        Revision = entry.AfterRevision;
        _open = null;
        Changed?.Invoke(this, new DocumentChangedEventArgs(DocumentChangeKind.Commit, tx.Description, [.. tx.Added.Where(after.Entities.ContainsKey)]));
    }

    private long NextRevision() => Interlocked.Increment(ref _revisionCounter);

    private sealed record HistoryEntry(string Description, DrawingState Before, long BeforeRevision, DrawingState After, long AfterRevision);
}
