namespace AxisCAD.IO.Native;

/// <summary>
/// Safe-replacement file writing (docs/ARCHITECTURE.md §5): content is written to a temporary file in the
/// destination directory, flushed to disk, then swapped in atomically. On any failure the original file is
/// untouched and the temporary file is removed. Optionally keeps the previous version as a backup.
/// </summary>
public static class AtomicFileWriter
{
    public static void Write(string destinationPath, Action<Stream> writeContent, string? backupPath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentNullException.ThrowIfNull(writeContent);

        var fullPath = Path.GetFullPath(destinationPath);
        var directory = Path.GetDirectoryName(fullPath)
            ?? throw new ArgumentException("Destination must include a directory.", nameof(destinationPath));
        if (!Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException($"The folder '{directory}' does not exist.");
        }

        var tempPath = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.WriteThrough))
            {
                writeContent(stream);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(fullPath))
            {
                if (backupPath is not null)
                {
                    File.Replace(tempPath, fullPath, Path.GetFullPath(backupPath), ignoreMetadataErrors: true);
                }
                else
                {
                    File.Move(tempPath, fullPath, overwrite: true);
                }
            }
            else
            {
                File.Move(tempPath, fullPath);
            }
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    public static void WriteAllBytes(string destinationPath, ReadOnlySpan<byte> content, string? backupPath = null)
    {
        var copy = content.ToArray();
        Write(destinationPath, s => s.Write(copy, 0, copy.Length), backupPath);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Best effort: a stale temp file never replaces user data and is hidden by its leading dot.
        }
        catch (UnauthorizedAccessException)
        {
            // Same as above.
        }
    }
}
