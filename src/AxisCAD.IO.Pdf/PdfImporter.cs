using AxisCAD.Geometry;
using AxisCAD.Model;
using UglyToad.PdfPig;

namespace AxisCAD.IO.Pdf;

/// <summary>Import settings.</summary>
public sealed record PdfImportOptions
{
    /// <summary>1-based page number.</summary>
    public int Page { get; init; } = 1;

    /// <summary>Scale denominator of the drawing on the page: real size = size on paper × <see cref="Scale"/> (1:100 → 100).</summary>
    public double Scale { get; init; } = 1;

    public long MaxFileBytes { get; init; } = 100L * 1024 * 1024;

    /// <summary>At most this many objects are created; the rest is reported as left out.</summary>
    public int MaxEntities { get; init; } = BlockDefinition.MaxEntities;
}

/// <summary>
/// The page as a millimetre drawing (the page's lower-left corner at the origin, sizes multiplied by the scale), with
/// what was changed or left out.
/// </summary>
public sealed record PdfImportResult(DrawingState State, PdfImportReport Report);

/// <summary>
/// Reads the vector content of one PDF page (D-042): stroked and filled paths and text. Scanned pages and pictures
/// have no lines to recover and are reported, not converted. The file is only read. On failure a
/// <see cref="PdfImportException"/> is thrown and nothing is created. Cancellation is checked between objects.
/// </summary>
public static class PdfImporter
{
    /// <summary>Number of pages, for choosing one before the import.</summary>
    public static int CountPages(string path, PdfImportOptions? options = null)
    {
        options ??= new PdfImportOptions();
        using var document = Open(ReadFile(path, options.MaxFileBytes));
        return document.NumberOfPages;
    }

    public static PdfImportResult Import(string path, PdfImportOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new PdfImportOptions();
        return Import(ReadFile(path, options.MaxFileBytes), Path.GetFileName(path), options, cancellationToken);
    }

    public static PdfImportResult Import(byte[] content, string fileName, PdfImportOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        options ??= new PdfImportOptions();
        if (!(options.Scale > 0) || !double.IsFinite(options.Scale))
        {
            throw new PdfImportException("The scale must be a number greater than zero.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var document = Open(content);
        if (options.Page < 1 || options.Page > document.NumberOfPages)
        {
            throw new PdfImportException($"The file has {document.NumberOfPages} page(s); page {options.Page} does not exist.");
        }

        var report = new PdfImportReport { FileName = fileName, Page = options.Page, PageCount = document.NumberOfPages, Scale = options.Scale };
        DrawingState state;
        try
        {
            var page = document.GetPage(options.Page);
            state = new PdfPageConverter(page, options, report, cancellationToken).Convert();
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException and not PdfImportException)
        {
            throw new PdfImportException($"Page {options.Page} could not be read: {ex.Message}", ex);
        }

        if (state.DrawOrder.IsEmpty)
        {
            throw new PdfImportException(report.Notes.Any(n => n.Contains("picture", StringComparison.Ordinal))
                ? $"Page {options.Page} has no lines or text to import, only pictures. It is probably a scan; AxisCAD can only import drawings that were saved as vector PDF."
                : $"Page {options.Page} has no lines or text to import.");
        }

        if (state.Validate(Tolerance.Default) is { } error)
        {
            throw new PdfImportException($"The converted page is not valid: {error}");
        }

        return new PdfImportResult(state, report);
    }

    private static byte[] ReadFile(string path, long maxBytes)
    {
        ArgumentNullException.ThrowIfNull(path);
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                throw new PdfImportException($"The file '{path}' does not exist.");
            }

            if (info.Length > maxBytes)
            {
                throw new PdfImportException($"The file is {info.Length / (1024.0 * 1024.0):F1} MB; the import limit is {maxBytes / (1024 * 1024)} MB.");
            }

            return File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            throw new PdfImportException($"The file cannot be read: {ex.Message}", ex);
        }
    }

    private static PdfDocument Open(byte[] content)
    {
        if (content.Length < 5 || content[0] != '%' || content[1] != 'P' || content[2] != 'D' || content[3] != 'F')
        {
            throw new PdfImportException("The file is not a PDF file.");
        }

        try
        {
            return PdfDocument.Open(content, new ParsingOptions { UseLenientParsing = true });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var message = ex.GetType().Name.Contains("Encrypt", StringComparison.Ordinal)
                ? "The PDF is password-protected or encrypted; remove the protection and try again."
                : $"The file is not a readable PDF: {ex.Message}";
            throw new PdfImportException(message, ex);
        }
    }
}
