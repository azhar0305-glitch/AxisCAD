using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Model.Tests;

/// <summary>HIS-01 / C-03: atomic transactions, undo/redo exactness, save point, locked layers.</summary>
public class DocumentTransactionTests
{
    private static LineEntity Line(double x1, double y1, double x2, double y2, LayerId? layer = null) =>
        new(EntityId.New(), layer ?? LayerId.Zero, new Point2(x1, y1), new Point2(x2, y2));

    [Fact]
    public void Commit_applies_all_changes_as_one_history_entry()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        using (var tx = doc.BeginTransaction("Two lines"))
        {
            tx.Add(Line(0, 0, 10, 0));
            tx.Add(Line(10, 0, 10, 10));
            tx.Commit();
        }

        Assert.Equal(2, doc.State.Entities.Count);
        Assert.Equal(1, doc.UndoCount);
        Assert.Equal("Two lines", doc.UndoDescription);
    }

    [Fact]
    public void Commit_event_lists_the_objects_added_and_still_present()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        DocumentChangedEventArgs? seen = null;
        doc.Changed += (_, e) => seen = e;
        var kept = Line(0, 0, 10, 0);
        var dropped = Line(0, 0, 0, 10);
        using (var tx = doc.BeginTransaction("Lines"))
        {
            tx.Add(kept);
            tx.Add(dropped);
            tx.Remove(dropped.Id);
            tx.Commit();
        }

        Assert.Equal([kept.Id], seen!.Added);
        doc.Undo();
        Assert.Empty(seen.Added); // undo and redo add nothing new
    }

    [Fact]
    public void Dispose_without_commit_rolls_back()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var before = doc.State;
        using (var tx = doc.BeginTransaction("Abandoned"))
        {
            tx.Add(Line(0, 0, 1, 0));
        }

        Assert.Same(before, doc.State);
        Assert.False(doc.CanUndo);
        Assert.False(doc.IsDirty);
    }

    [Fact]
    public void Invalid_entity_fails_atomically_and_leaves_document_unchanged()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var before = doc.State;
        var tx = doc.BeginTransaction("Bad");
        tx.Add(Line(0, 0, 5, 0));
        tx.Add(new CircleEntity(EntityId.New(), LayerId.Zero, Point2.Origin, 0));
        var ex = Assert.Throws<TransactionException>(tx.Commit);
        Assert.Contains("radius", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Same(before, doc.State);
        Assert.False(doc.HasOpenTransaction);
        Assert.False(doc.CanUndo);
    }

    [Fact]
    public void Dangling_layer_reference_is_rejected()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        using var tx = doc.BeginTransaction("Bad layer");
        tx.Add(Line(0, 0, 1, 0, LayerId.New()));
        Assert.Throws<TransactionException>(tx.Commit);
        Assert.Empty(doc.State.Entities);
    }

    [Fact]
    public void Only_one_transaction_may_be_open()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        using var tx = doc.BeginTransaction("A");
        Assert.Throws<InvalidOperationException>(() => doc.BeginTransaction("B"));
    }

    [Fact]
    public void Undo_redo_restore_exact_snapshots_and_stable_ids()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var s0 = doc.State;
        var line = Line(0, 0, 10, 0);
        Commit(doc, "Add", tx => tx.Add(line));
        var s1 = doc.State;
        Commit(doc, "Move", tx => tx.Replace(line with { End = new Point2(20, 5) }));
        var s2 = doc.State;

        Assert.True(doc.Undo());
        Assert.True(doc.State.ContentEquals(s1));
        Assert.True(doc.Undo());
        Assert.True(doc.State.ContentEquals(s0));
        Assert.True(doc.Redo());
        Assert.True(doc.Redo());
        Assert.True(doc.State.ContentEquals(s2));
        Assert.Equal(line.Id, Assert.Single(doc.State.Entities).Key);
    }

    [Fact]
    public void New_edit_after_undo_clears_redo()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        Commit(doc, "A", tx => tx.Add(Line(0, 0, 1, 0)));
        doc.Undo();
        Assert.True(doc.CanRedo);
        Commit(doc, "B", tx => tx.Add(Line(0, 0, 0, 1)));
        Assert.False(doc.CanRedo);
    }

    [Fact]
    public void Save_point_tracks_revision_not_stack_depth()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        Assert.False(doc.IsDirty);
        Commit(doc, "A", tx => tx.Add(Line(0, 0, 1, 0)));
        Assert.True(doc.IsDirty);
        doc.MarkSaved();
        Assert.False(doc.IsDirty);
        doc.Undo();
        Assert.True(doc.IsDirty);
        doc.Redo();
        Assert.False(doc.IsDirty);

        // Same stack depth but different content must be dirty.
        doc.Undo();
        Commit(doc, "B", tx => tx.Add(Line(5, 5, 6, 6)));
        Assert.Equal(1, doc.UndoCount);
        Assert.True(doc.IsDirty);
    }

    [Fact]
    public void Empty_transaction_creates_no_history()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        Commit(doc, "Nothing", _ => { });
        Assert.False(doc.CanUndo);
        Assert.False(doc.IsDirty);
    }

    [Fact]
    public void Locked_layer_entities_cannot_be_modified_or_removed()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var locked = new Layer(LayerId.New(), "Survey") { IsLocked = true };
        var line = Line(0, 0, 1, 0, locked.Id);
        Commit(doc, "Setup", tx =>
        {
            tx.Update(s => s with { Layers = s.Layers.Add(locked) });
            tx.Add(line);
        });

        using var tx = doc.BeginTransaction("Erase");
        var ex = Assert.Throws<TransactionException>(() => tx.Remove(line.Id));
        Assert.Contains("locked", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void History_is_bounded()
    {
        var doc = new CadDocument(LengthUnit.Millimeter) { HistoryLimit = 3 };
        for (var i = 0; i < 5; i++)
        {
            Commit(doc, $"L{i}", tx => tx.Add(Line(i, 0, i + 1, 0)));
        }

        Assert.Equal(3, doc.UndoCount);
        Assert.Equal("L4", doc.UndoDescription);
    }

    [Fact]
    public void Changed_event_reports_kind()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var kinds = new List<DocumentChangeKind>();
        doc.Changed += (_, e) => kinds.Add(e.Kind);
        Commit(doc, "A", tx => tx.Add(Line(0, 0, 1, 0)));
        doc.Undo();
        doc.Redo();
        Assert.Equal([DocumentChangeKind.Commit, DocumentChangeKind.Undo, DocumentChangeKind.Redo], kinds);
    }

    private static void Commit(CadDocument doc, string name, Action<Transaction> edit)
    {
        using var tx = doc.BeginTransaction(name);
        edit(tx);
        tx.Commit();
    }
}
