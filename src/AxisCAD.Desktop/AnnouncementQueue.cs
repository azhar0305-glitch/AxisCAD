using System.Text.RegularExpressions;

namespace AxisCAD.Desktop;

/// <summary>What a screen reader is told in one go: the text, and whether it interrupts speech in progress.</summary>
public readonly record struct Announcement(string Text, bool Assertive);

/// <summary>
/// Collects the messages one input produces (a result, an error, the next prompt) so a screen reader hears them as
/// one announcement instead of each cutting off the last. Repeats within a batch are dropped; one urgent message
/// (an error) makes the whole announcement assertive. A bare count ("4 objects selected.") is dropped when the batch
/// also says what was selected ("4 selected: Line 2, …").
/// </summary>
public sealed partial class AnnouncementQueue
{
    private readonly List<string> _parts = [];
    private bool _assertive;

    public bool IsEmpty => _parts.Count == 0;

    /// <summary>Adds a message. Returns true when it starts a new batch, so the caller schedules one flush.</summary>
    public bool Add(string? text, bool urgent = false)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return false;
        }

        var starts = _parts.Count == 0;
        if (!_parts.Contains(trimmed, StringComparer.Ordinal))
        {
            _parts.Add(trimmed);
        }

        _assertive |= urgent;
        return starts;
    }

    /// <summary>The combined announcement, or null when nothing was added; the queue is empty afterwards.</summary>
    public Announcement? Flush()
    {
        if (_parts.Count == 0)
        {
            return null;
        }

        var described = _parts.Any(p => p.StartsWith("Selected: ", StringComparison.Ordinal) || SelectionDetail().IsMatch(p));
        var text = string.Join(" ", _parts.Where(p => !(described && BareCount().IsMatch(p))).Select(Sentence));
        var result = new Announcement(text, _assertive);
        _parts.Clear();
        _assertive = false;
        return result;
    }

    [GeneratedRegex(@"^\d+ selected: ", RegexOptions.CultureInvariant)]
    private static partial Regex SelectionDetail();

    [GeneratedRegex(@"^\d+ objects? selected\.?$", RegexOptions.CultureInvariant)]
    private static partial Regex BareCount();

    /// <summary>Ends each part with punctuation so the reader pauses between them.</summary>
    private static string Sentence(string part) =>
        part[^1] is '.' or ':' or '?' or '!' or ')' or ']' ? part : part + ".";
}
