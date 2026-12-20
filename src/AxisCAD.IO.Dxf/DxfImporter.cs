using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using ACadSharp.IO;
using AxisCAD.Geometry;
using AxisCAD.Model;
using AcadDocument = ACadSharp.CadDocument;

namespace AxisCAD.IO.Dxf;

/// <summary>Import settings. <see cref="Units"/> chooses how to read a file whose units are missing or unknown.</summary>
public sealed record DxfImportOptions
{
    /// <summary>
    /// Drawing units to use instead of the file's $INSUNITS (for unitless or unknown units). The numbers are kept
    /// exactly; nothing is rescaled.
    /// </summary>
    public LengthUnit? Units { get; init; }

    public long MaxFileBytes { get; init; } = 100L * 1024 * 1024;

    public int MaxEntities { get; init; } = DrawingState.MaxEntities;
}

/// <summary>A drawing converted from DXF together with what was degraded or skipped.</summary>
public sealed record DxfImportResult(DrawingState State, DxfReport Report)
{
    /// <summary>True when the file declared no usable units, so the user should confirm how to read them.</summary>
    public bool UnitsUncertain { get; init; }
}

/// <summary>
/// Reads ASCII or binary DXF into a new, validated <see cref="DrawingState"/> (IO-02). The source file is only read.
/// On failure a <see cref="DxfImportException"/> is thrown and no drawing exists. Parsing runs to completion once
/// started (the parser cannot be interrupted); cancellation is honoured before parsing and during conversion.
/// </summary>
public static class DxfImporter
{
    public static DxfImportResult Import(string path, DxfImportOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        options ??= new DxfImportOptions();
        FileInfo info;
        try
        {
            info = new FileInfo(path);
            if (!info.Exists)
            {
                throw new DxfImportException($"The file '{path}' does not exist.");
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            throw new DxfImportException($"The file '{path}' cannot be opened: {ex.Message}", ex);
        }

        if (info.Length > options.MaxFileBytes)
        {
            throw new DxfImportException(
                $"The file is {info.Length / (1024.0 * 1024.0):F1} MB; the import limit is {options.MaxFileBytes / (1024 * 1024)} MB.");
        }

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Import(stream, Path.GetFileName(path), options, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DxfImportException($"The file cannot be read: {ex.Message}", ex);
        }
    }

    public static DxfImportResult Import(Stream stream, string fileName, DxfImportOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        options ??= new DxfImportOptions();
        var bytes = ReadAll(stream, options.MaxFileBytes);
        Preflight(bytes);
        cancellationToken.ThrowIfCancellationRequested();

        var notes = new List<string>();
        AcadDocument source;
        try
        {
            source = DxfReader.Read(new MemoryStream(bytes, writable: false), new DxfReaderConfiguration(), (_, e) =>
            {
                if (e.NotificationType is NotificationType.Error or NotificationType.NotSupported && notes.Count < 50)
                {
                    notes.Add(e.Message);
                }
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            throw new DxfImportException($"The file is not a readable DXF file: {ex.Message}", ex);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var report = new DxfReport { FileName = fileName, Version = DescribeVersion(source.Header.Version) };
        foreach (var n in notes)
        {
            report.Warn("Reader: " + n);
        }

        var converter = new DxfToModel(source, report, options, cancellationToken) { GradientColors = DxfGradientColors.Scan(bytes, cancellationToken) };
        var state = converter.Convert();
        var error = state.Validate(Tolerance.Default);
        if (error is not null)
        {
            throw new DxfImportException($"The converted drawing is not valid: {error}");
        }

        return new DxfImportResult(state, report) { UnitsUncertain = converter.UnitsUncertain };
    }

    internal static string DescribeVersion(ACadSharp.ACadVersion version) => version switch
    {
        ACadSharp.ACadVersion.AC1009 => "AC1009 (R12)",
        ACadSharp.ACadVersion.AC1012 => "AC1012 (R13)",
        ACadSharp.ACadVersion.AC1014 => "AC1014 (R14)",
        ACadSharp.ACadVersion.AC1015 => "AC1015 (R2000)",
        ACadSharp.ACadVersion.AC1018 => "AC1018 (R2004)",
        ACadSharp.ACadVersion.AC1021 => "AC1021 (R2007)",
        ACadSharp.ACadVersion.AC1024 => "AC1024 (R2010)",
        ACadSharp.ACadVersion.AC1027 => "AC1027 (R2013)",
        ACadSharp.ACadVersion.AC1032 => "AC1032 (R2018)",
        _ => version.ToString(),
    };

    private static byte[] ReadAll(Stream stream, long limit)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + read > limit)
            {
                throw new DxfImportException($"The file exceeds the import limit of {limit / (1024 * 1024)} MB.");
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    /// <summary>Rejects empty files, DWG files and files that do not start like a DXF file, before parsing.</summary>
    private static void Preflight(byte[] bytes)
    {
        if (bytes.Length == 0 || bytes.All(b => b is (byte)' ' or (byte)'\r' or (byte)'\n' or (byte)'\t'))
        {
            throw new DxfImportException("The file is empty.");
        }

        var head = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 64));
        if (head.StartsWith("AutoCAD Binary DXF", StringComparison.Ordinal))
        {
            return;
        }

        if (head.Length >= 6 && head.StartsWith("AC10", StringComparison.Ordinal) && char.IsAsciiDigit(head[4]))
        {
            throw new DxfImportException("This is a DWG file. AxisCAD reads DXF only; save the drawing as DXF in the application that created it.");
        }

        // An ASCII DXF starts with group code 0 (or 999, a comment) on its own line.
        var firstLine = head.TrimStart('﻿', ' ', '\t', '\r', '\n').Split('\n')[0].Trim();
        if (firstLine is not "0" and not "999")
        {
            throw new DxfImportException("The file does not start like a DXF file (expected group code 0).");
        }
    }

    internal static string Hex(ulong handle) => handle.ToString("X", CultureInfo.InvariantCulture);

    internal static ImmutableArray<T> ToImmutable<T>(List<T> list) => [.. list];
}
