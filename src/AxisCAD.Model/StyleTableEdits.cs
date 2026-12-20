using System.Collections.Immutable;

namespace AxisCAD.Model;

/// <summary>
/// Commits a whole edited style table, as a style dialog produces it, in one undoable transaction (D-061): changed
/// styles are restyled into every object that uses them (as one <c>Modify</c> each would), new styles are added and the
/// chosen style becomes current. Styles cannot be removed here, and "Standard" keeps its name.
/// </summary>
public static class StyleTableEdits
{
    public static EditResult CommitDimStyles(CadDocument document, IReadOnlyList<DimStyle> table, DimStyleId current)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Commit(document, table, current, new Kind<DimStyle, DimStyleId>(
            "dimension style",
            s => s.DimStyles,
            s => s.CurrentDimStyleId,
            d => d.Id,
            d => d.Name,
            d => d.Validate(),
            DimStyleId.Standard,
            DimStyleEdits.Apply,
            (s, d) => s with { DimStyles = s.DimStyles.Add(d) },
            (s, id) => s with { CurrentDimStyleId = id }));
    }

    public static EditResult CommitTextStyles(CadDocument document, IReadOnlyList<TextStyle> table, TextStyleId current)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Commit(document, table, current, new Kind<TextStyle, TextStyleId>(
            "text style",
            s => s.TextStyles,
            s => s.CurrentTextStyleId,
            t => t.Id,
            t => t.Name,
            t => t.Validate(),
            TextStyleId.Standard,
            TextStyleEdits.Apply,
            (s, t) => s with { TextStyles = s.TextStyles.Add(t) },
            (s, id) => s with { CurrentTextStyleId = id }));
    }

    public static EditResult CommitLeaderStyles(CadDocument document, IReadOnlyList<LeaderStyle> table, LeaderStyleId current)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Commit(document, table, current, new Kind<LeaderStyle, LeaderStyleId>(
            "leader style",
            s => s.LeaderStyles,
            s => s.CurrentLeaderStyleId,
            l => l.Id,
            l => l.Name,
            l => l.Validate(),
            LeaderStyleId.Standard,
            LeaderStyleEdits.Apply,
            (s, l) => s with { LeaderStyles = s.LeaderStyles.Add(l) },
            (s, id) => s with { CurrentLeaderStyleId = id }));
    }

    private sealed record Kind<TStyle, TId>(
        string Noun,
        Func<DrawingState, ImmutableList<TStyle>> Table,
        Func<DrawingState, TId> CurrentOf,
        Func<TStyle, TId> IdOf,
        Func<TStyle, string> NameOf,
        Func<TStyle, string?> Validate,
        TId Standard,
        Func<DrawingState, TStyle, DrawingState> Apply,
        Func<DrawingState, TStyle, DrawingState> Add,
        Func<DrawingState, TId, DrawingState> SetCurrent)
        where TStyle : class
        where TId : struct;

    private static EditResult Commit<TStyle, TId>(CadDocument document, IReadOnlyList<TStyle> table, TId current, Kind<TStyle, TId> kind)
        where TStyle : class
        where TId : struct
    {
        ArgumentNullException.ThrowIfNull(table);
        var state = document.State;
        var existing = kind.Table(state).ToDictionary(kind.IdOf);
        if (Check(table, current, existing, kind) is { } error)
        {
            return EditResult.Fail(error);
        }

        var changed = table.Where(s => existing.TryGetValue(kind.IdOf(s), out var old) && !old.Equals(s)).ToList();
        var added = table.Where(s => !existing.ContainsKey(kind.IdOf(s))).ToList();
        var currentChanged = !EqualityComparer<TId>.Default.Equals(kind.CurrentOf(state), current);
        if (changed.Count == 0 && added.Count == 0 && !currentChanged)
        {
            return EditResult.Ok("Nothing changed.");
        }

        try
        {
            using var tx = document.BeginTransaction($"Edit {kind.Noun}s");
            tx.Update(s =>
            {
                foreach (var style in changed)
                {
                    s = kind.Apply(s, style);
                }

                foreach (var style in added)
                {
                    s = kind.Add(s, style);
                }

                return kind.SetCurrent(s, current);
            });
            tx.Commit();
        }
        catch (TransactionException ex)
        {
            return EditResult.Fail(ex.Message);
        }

        var currentName = kind.NameOf(table.First(s => EqualityComparer<TId>.Default.Equals(kind.IdOf(s), current)));
        var parts = new List<string>();
        if (added.Count > 0)
        {
            parts.Add($"{added.Count} new");
        }

        if (changed.Count > 0)
        {
            parts.Add($"{changed.Count} changed");
        }

        var summary = parts.Count > 0 ? $"{Capitalise(kind.Noun)}s: {string.Join(", ", parts)}. " : string.Empty;
        return EditResult.Ok($"{summary}Current {kind.Noun}: '{currentName}'.");
    }

    private static string? Check<TStyle, TId>(IReadOnlyList<TStyle> table, TId current, Dictionary<TId, TStyle> existing, Kind<TStyle, TId> kind)
        where TStyle : class
        where TId : struct
    {
        var ids = table.Select(kind.IdOf).ToList();
        if (ids.Distinct().Count() != ids.Count)
        {
            return $"The same {kind.Noun} appears twice.";
        }

        if (existing.Keys.Any(id => !ids.Contains(id)))
        {
            return $"A {kind.Noun} cannot be removed here.";
        }

        if (!ids.Contains(current))
        {
            return $"The current {kind.Noun} is not in the list.";
        }

        foreach (var style in table)
        {
            if (kind.Validate(style) is { } error)
            {
                return $"{kind.NameOf(style)}: {error}";
            }
        }

        if (existing.TryGetValue(kind.Standard, out var standard)
            && table.First(s => EqualityComparer<TId>.Default.Equals(kind.IdOf(s), kind.Standard)) is { } edited
            && kind.NameOf(edited) != kind.NameOf(standard))
        {
            return $"The Standard {kind.Noun} cannot be renamed.";
        }

        var clash = table.GroupBy(kind.NameOf, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        return clash is null ? null : $"Two {kind.Noun}s are named '{clash.Key}'.";
    }

    private static string Capitalise(string text) => char.ToUpperInvariant(text[0]) + text[1..];
}
