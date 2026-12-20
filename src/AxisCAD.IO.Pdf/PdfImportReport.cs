using System.Globalization;
using System.Text;

namespace AxisCAD.IO.Pdf;

/// <summary>Raised when a PDF cannot be read or has nothing to import; no drawing was created or changed.</summary>
public sealed class PdfImportException : Exception
{
    public PdfImportException()
    {
    }

    public PdfImportException(string message)
        : base(message)
    {
    }

    public PdfImportException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// What a PDF import did (D-042): the page and scale, totals, and counts of what was changed or left out, with the
/// reason. Counts are kept per (kind, reason) because one page can hold hundreds of thousands of paths.
/// </summary>
public sealed class PdfImportReport
{
    private readonly Dictionary<(string Kind, string Reason), int> _degraded = [];
    private readonly Dictionary<(string Kind, string Reason), int> _skipped = [];
    private readonly List<string> _notes = [];

    public required string FileName { get; init; }

    public int Page { get; init; }

    public int PageCount { get; init; }

    /// <summary>The scale denominator used: real size = size on paper × this.</summary>
    public double Scale { get; init; }

    /// <summary>Paths and text lines considered.</summary>
    public int Total { get; set; }

    /// <summary>Objects created (one path can make several).</summary>
    public int Converted { get; set; }

    public int DegradedCount => _degraded.Values.Sum();

    public int SkippedCount => _skipped.Values.Sum();

    public IReadOnlyList<string> Notes => _notes;

    /// <summary>True when anything was changed or left out: the user sees the report before placing the page.</summary>
    public bool IsLossy => _degraded.Count > 0 || _skipped.Count > 0;

    public void Degraded(string kind, string reason) => Add(_degraded, kind, reason);

    public void Skipped(string kind, string reason) => Add(_skipped, kind, reason);

    public void Note(string text)
    {
        if (!_notes.Contains(text))
        {
            _notes.Add(text);
        }
    }

    /// <summary>Plain-text report (invariant formatting) for display, copying and logs.</summary>
    public string ToText(string heading)
    {
        var ci = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine(heading);
        sb.AppendLine(ci, $"File: {FileName}");
        sb.AppendLine(ci, $"Page: {Page} of {PageCount}");
        sb.AppendLine(ci, $"Scale: 1:{Scale.ToString("0.######", ci)} (real size = size on paper × {Scale.ToString("0.######", ci)})");
        sb.AppendLine(ci, $"Items: {Total} considered, {Converted} objects created, {DegradedCount} changed, {SkippedCount} left out");
        foreach (var n in _notes)
        {
            sb.AppendLine(ci, $"Note: {n}");
        }

        foreach (var ((kind, reason), count) in _skipped.OrderByDescending(x => x.Value))
        {
            sb.AppendLine(ci, $"Left out {count} × {kind}: {reason}");
        }

        foreach (var ((kind, reason), count) in _degraded.OrderByDescending(x => x.Value))
        {
            sb.AppendLine(ci, $"Changed {count} × {kind}: {reason}");
        }

        return sb.ToString();
    }

    private static void Add(Dictionary<(string, string), int> table, string kind, string reason) =>
        table[(kind, reason)] = table.GetValueOrDefault((kind, reason)) + 1;
}
