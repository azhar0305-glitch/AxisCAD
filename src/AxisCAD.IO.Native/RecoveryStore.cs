using System.Globalization;
using System.Text.Json;
using AxisCAD.Model;

namespace AxisCAD.IO.Native;

/// <summary>An autosaved drawing left behind by a session that did not close normally.</summary>
public sealed record RecoveryEntry(Guid DocumentId, string Name, string? OriginalPath, DateTime SavedUtc, string Directory)
{
    internal string DataPath => Path.Combine(Directory, RecoveryStore.DataFile(DocumentId, 0));
}

/// <summary>
/// Autosave and crash recovery (NFR-03, IO-01). Each running instance owns one session folder under the recovery
/// root, marked by a lock file it holds open; drawings are autosaved there as native files with
/// <see cref="Backups"/> rotating older copies. A clean close removes the folder. At startup, folders whose lock is
/// no longer held belong to sessions that ended abruptly: their drawings are offered for recovery. Recovery never
/// writes to a user's own file.
/// </summary>
public sealed class RecoveryStore : IDisposable
{
    public const int Backups = 3;
    private const string LockFile = "session.lock";
    private const string MetaSuffix = ".recovery.json";
    private readonly FileStream _lock;
    private readonly Lock _gate = new();
    private bool _disposed;

    public RecoveryStore(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.GetFullPath(root);
        SessionDirectory = Path.Combine(Root, $"session-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(SessionDirectory);
        _lock = new FileStream(Path.Combine(SessionDirectory, LockFile), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
    }

    /// <summary>%LOCALAPPDATA%\AxisCAD\Recovery.</summary>
    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AxisCAD", "Recovery");

    public string Root { get; }

    public string SessionDirectory { get; }

    internal static string DataFile(Guid id, int generation) =>
        generation == 0 ? $"{id:N}{NativeFormat.FileExtension}" : $"{id:N}.{generation}{NativeFormat.FileExtension}";

    /// <summary>
    /// Writes an autosave copy (thread-safe; call from a worker with an immutable state snapshot). The previous copies
    /// rotate to backups first, so a failed write never loses the last good copy.
    /// </summary>
    public void Save(Guid documentId, string name, string? originalPath, DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var bytes = NativeFormat.Serialize(documentId, state);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            for (var g = Backups; g >= 1; g--)
            {
                var from = Path.Combine(SessionDirectory, DataFile(documentId, g - 1));
                var to = Path.Combine(SessionDirectory, DataFile(documentId, g));
                if (File.Exists(from))
                {
                    if (g - 1 == 0)
                    {
                        File.Copy(from, to, overwrite: true); // keep the current copy in place until the new one is written
                    }
                    else
                    {
                        File.Move(from, to, overwrite: true);
                    }
                }
            }

            AtomicFileWriter.WriteAllBytes(Path.Combine(SessionDirectory, DataFile(documentId, 0)), bytes);
            AtomicFileWriter.WriteAllBytes(Path.Combine(SessionDirectory, $"{documentId:N}{MetaSuffix}"), Meta(documentId, name, originalPath));
        }
    }

    /// <summary>Removes this session's copies of a drawing (after it was saved, or closed without keeping changes).</summary>
    public void Discard(Guid documentId)
    {
        lock (_gate)
        {
            if (!_disposed)
            {
                DeleteFiles(SessionDirectory, documentId);
            }
        }
    }

    /// <summary>Drawings left by sessions that ended without closing normally (their lock is free), newest first.</summary>
    public static IReadOnlyList<RecoveryEntry> FindOrphans(string root)
    {
        var result = new List<RecoveryEntry>();
        if (!Directory.Exists(root))
        {
            return result;
        }

        foreach (var dir in Directory.GetDirectories(root, "session-*"))
        {
            if (IsLive(dir))
            {
                continue;
            }

            foreach (var meta in Directory.GetFiles(dir, "*" + MetaSuffix))
            {
                if (ReadMeta(meta, dir) is { } entry && File.Exists(entry.DataPath))
                {
                    result.Add(entry);
                }
            }

            if (Directory.GetFileSystemEntries(dir).Length == 0)
            {
                TryDeleteDirectory(dir);
            }
        }

        return [.. result.OrderByDescending(e => e.SavedUtc)];
    }

    /// <summary>Loads a recovered drawing: the newest copy that reads, falling back to the rotated backups.</summary>
    public static NativeDrawing Load(RecoveryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        NativeFormatException? last = null;
        for (var g = 0; g <= Backups; g++)
        {
            var path = Path.Combine(entry.Directory, DataFile(entry.DocumentId, g));
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                return NativeFormat.Load(path);
            }
            catch (NativeFormatException ex)
            {
                last = ex;
            }
        }

        throw last ?? new NativeFormatException("The recovery copy no longer exists.");
    }

    /// <summary>Deletes a recovery entry (after it was recovered or the user discarded it).</summary>
    public static void Delete(RecoveryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        DeleteFiles(entry.Directory, entry.DocumentId);
        if (Directory.Exists(entry.Directory) && Directory.GetFileSystemEntries(entry.Directory).Length == 0)
        {
            TryDeleteDirectory(entry.Directory);
        }
    }

    /// <summary>Clean shutdown: releases the lock and removes this session's folder and copies.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _lock.Dispose();
            try
            {
                Directory.Delete(SessionDirectory, recursive: true);
            }
            catch (IOException)
            {
                // Left for the next start to clean up; it holds no lock, so it is offered or removed then.
            }
            catch (UnauthorizedAccessException)
            {
                // Same as above.
            }
        }
    }

    /// <summary>Test hook: ends the session the way a crash does (lock released, copies left behind).</summary>
    internal void Abandon()
    {
        lock (_gate)
        {
            _disposed = true;
            _lock.Dispose();
        }
    }

    /// <summary>A session folder is live while its owner holds the lock file open.</summary>
    private static bool IsLive(string dir)
    {
        var path = Path.Combine(dir, LockFile);
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            using var probe = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static byte[] Meta(Guid id, string name, string? originalPath)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("documentId", id.ToString("D", CultureInfo.InvariantCulture));
            w.WriteString("name", name);
            if (originalPath is null)
            {
                w.WriteNull("originalPath");
            }
            else
            {
                w.WriteString("originalPath", originalPath);
            }

            w.WriteString("savedUtc", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            w.WriteEndObject();
        }

        return buffer.ToArray();
    }

    private static RecoveryEntry? ReadMeta(string path, string dir)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = doc.RootElement;
            var id = Guid.Parse(root.GetProperty("documentId").GetString()!, CultureInfo.InvariantCulture);
            var name = root.GetProperty("name").GetString() ?? "Drawing";
            var original = root.TryGetProperty("originalPath", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString() : null;
            var saved = DateTime.Parse(root.GetProperty("savedUtc").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            return new RecoveryEntry(id, name.Length > 255 ? name[..255] : name, original, saved, dir);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or FormatException or KeyNotFoundException or InvalidOperationException or ArgumentNullException)
        {
            return null; // unreadable metadata: the entry is not offered
        }
    }

    private static void DeleteFiles(string dir, Guid id)
    {
        for (var g = 0; g <= Backups; g++)
        {
            TryDelete(Path.Combine(dir, DataFile(id, g)));
        }

        TryDelete(Path.Combine(dir, $"{id:N}{MetaSuffix}"));
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void TryDeleteDirectory(string dir)
    {
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
