using System.Globalization;
using System.Text;
using AxisCAD.Model;

namespace AxisCAD.IO.Dxf;

/// <summary>How one source record fared in a conversion.</summary>
public enum DxfOutcome
{
    /// <summary>Converted, but something about it changed or was dropped (reason given).</summary>
    Degraded,

    /// <summary>Not converted at all.</summary>
    Skipped,
}

/// <summary>One reported conversion issue: the DXF type, the outcome, why, and the source handle (when known).</summary>
public sealed record DxfIssue(string Type, DxfOutcome Outcome, string Reason, string? Handle = null);

/// <summary>Raised when a DXF file cannot be read at all; no drawing was created or changed.</summary>
public sealed class DxfImportException : Exception
{
    public DxfImportException()
    {
    }

    public DxfImportException(string message)
        : base(message)
    {
    }

    public DxfImportException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// What an import or export did (IO-02): file version, interpreted units, totals, and every degraded or skipped
/// record with the reason. Issues are unique per source record; <see cref="Warnings"/> holds file-level notes.
/// </summary>
public sealed class DxfReport
{
    private readonly List<DxfIssue> _issues = [];
    private readonly List<string> _warnings = [];

    public required string FileName { get; init; }

    /// <summary>DXF version of the file read or written, e.g. "AC1015 (R2000)".</summary>
    public string Version { get; set; } = "unknown";

    public LengthUnit Units { get; set; }

    /// <summary>Records considered: model-space entities plus the contents of block definitions that are used.</summary>
    public int Total { get; set; }

    /// <summary>Records converted (including degraded ones).</summary>
    public int Converted { get; set; }

    public IReadOnlyList<DxfIssue> Issues => _issues;

    public IReadOnlyList<string> Warnings => _warnings;

    public int DegradedCount => _issues.Count(i => i.Outcome == DxfOutcome.Degraded);

    public int SkippedCount => _issues.Count(i => i.Outcome == DxfOutcome.Skipped);

    /// <summary>True when anything was degraded or skipped: the user must confirm before accepting the result.</summary>
    public bool IsLossy => _issues.Count > 0;

    public void Degraded(string type, string reason, string? handle = null) => _issues.Add(new DxfIssue(type, DxfOutcome.Degraded, reason, handle));

    public void Skipped(string type, string reason, string? handle = null) => _issues.Add(new DxfIssue(type, DxfOutcome.Skipped, reason, handle));

    public void Warn(string message)
    {
        if (!_warnings.Contains(message))
        {
            _warnings.Add(message);
        }
    }

    /// <summary>Issues grouped by type, outcome and reason with counts (largest first) for display.</summary>
    public IEnumerable<(string Type, DxfOutcome Outcome, string Reason, int Count, IReadOnlyList<string> Handles)> Summary() =>
        _issues.GroupBy(i => (i.Type, i.Outcome, i.Reason))
            .Select(g => (g.Key.Type, g.Key.Outcome, g.Key.Reason, g.Count(),
                (IReadOnlyList<string>)g.Select(i => i.Handle).OfType<string>().Take(20).ToList()))
            .OrderBy(x => x.Outcome)
            .ThenByDescending(x => x.Item4)
            .ThenBy(x => x.Type, StringComparer.Ordinal);

    /// <summary>Plain-text report (invariant formatting) for display, copying and logs.</summary>
    public string ToText(string heading)
    {
        var sb = new StringBuilder();
        var ci = CultureInfo.InvariantCulture;
        sb.AppendLine(heading);
        sb.AppendLine(ci, $"File: {FileName}");
        sb.AppendLine(ci, $"Version: {Version}");
        sb.AppendLine(ci, $"Units: {UnitConversion.Abbreviation(Units)}");
        sb.AppendLine(ci, $"Objects: {Total} considered, {Converted} converted ({DegradedCount} degraded), {SkippedCount} skipped");
        foreach (var w in _warnings)
        {
            sb.AppendLine(ci, $"Note: {w}");
        }

        foreach (var (type, outcome, reason, count, handles) in Summary())
        {
            var where = handles.Count > 0 ? $" [handles {string.Join(", ", handles)}{(count > handles.Count ? ", …" : string.Empty)}]" : string.Empty;
            sb.AppendLine(ci, $"{(outcome == DxfOutcome.Skipped ? "Skipped" : "Degraded")} {count} × {type}: {reason}{where}");
        }

        return sb.ToString();
    }
}
