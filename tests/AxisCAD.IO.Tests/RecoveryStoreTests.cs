using AxisCAD.Geometry;
using AxisCAD.IO.Native;
using AxisCAD.Model;

namespace AxisCAD.IO.Tests;

/// <summary>NFR-03 / IO-01: autosave copies, rotation, orphan detection after an abrupt end, and clean shutdown.</summary>
public sealed class RecoveryStoreTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("axiscad-recovery-");

    public void Dispose() => _root.Delete(recursive: true);

    private static DrawingState WithLines(int count)
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        using var tx = doc.BeginTransaction("lines");
        for (var i = 0; i < count; i++)
        {
            tx.Add(new LineEntity(EntityId.New(), LayerId.Zero, new Point2(i, 0), new Point2(i, 10)));
        }

        tx.Commit();
        return doc.State;
    }

    [Fact]
    public void Live_sessions_are_not_offered_and_a_clean_close_leaves_nothing()
    {
        var id = Guid.NewGuid();
        using (var store = new RecoveryStore(_root.FullName))
        {
            store.Save(id, "Plan", null, WithLines(2));
            Assert.Empty(RecoveryStore.FindOrphans(_root.FullName)); // still running
        }

        Assert.Empty(RecoveryStore.FindOrphans(_root.FullName));
        Assert.Empty(_root.GetFileSystemInfos());
    }

    [Fact]
    public void Abrupt_end_leaves_the_latest_copy_for_recovery()
    {
        var id = Guid.NewGuid();
        var store = new RecoveryStore(_root.FullName);
        store.Save(id, "Plan", @"C:\drawings\plan.axcad", WithLines(1));
        store.Save(id, "Plan", @"C:\drawings\plan.axcad", WithLines(3));
        store.Save(Guid.NewGuid(), "Discarded", null, WithLines(1));
        store.Abandon();

        var entries = RecoveryStore.FindOrphans(_root.FullName);
        var entry = Assert.Single(entries, e => e.DocumentId == id);
        Assert.Equal("Plan", entry.Name);
        Assert.Equal(@"C:\drawings\plan.axcad", entry.OriginalPath);
        var loaded = RecoveryStore.Load(entry);
        Assert.Equal(id, loaded.DocumentId);
        Assert.Equal(3, loaded.State.Entities.Count);

        foreach (var e in entries)
        {
            RecoveryStore.Delete(e);
        }

        Assert.Empty(RecoveryStore.FindOrphans(_root.FullName));
        Assert.Empty(_root.GetFileSystemInfos());
    }

    [Fact]
    public void Corrupt_latest_copy_falls_back_to_a_backup()
    {
        var id = Guid.NewGuid();
        var store = new RecoveryStore(_root.FullName);
        for (var n = 1; n <= RecoveryStore.Backups + 2; n++)
        {
            store.Save(id, "Plan", null, WithLines(n));
        }

        var dir = store.SessionDirectory;
        store.Abandon();
        Assert.Equal(RecoveryStore.Backups + 1, Directory.GetFiles(dir, "*.axcad").Length); // current + rotating backups
        File.WriteAllText(Path.Combine(dir, $"{id:N}.axcad"), "{ not json");

        var loaded = RecoveryStore.Load(Assert.Single(RecoveryStore.FindOrphans(_root.FullName)));
        Assert.Equal(RecoveryStore.Backups + 1, loaded.State.Entities.Count); // the previous save
    }

    [Fact]
    public void Discard_removes_a_drawing_after_it_was_saved()
    {
        var id = Guid.NewGuid();
        var store = new RecoveryStore(_root.FullName);
        store.Save(id, "Plan", null, WithLines(1));
        store.Discard(id);
        store.Abandon();
        Assert.Empty(RecoveryStore.FindOrphans(_root.FullName));
    }
}
