namespace AxisCAD.Model;

/// <summary>
/// Leader style table operations (D-044), each one undoable transaction. Changing a style updates every leader that
/// embeds it in the same transaction (D-023), including leaders on locked layers.
/// </summary>
public static class LeaderStyleEdits
{
    public static LeaderStyle? FindByName(DrawingState state, string name)
    {
        ArgumentNullException.ThrowIfNull(state);
        var n = name?.Trim() ?? string.Empty;
        return state.LeaderStyles.FirstOrDefault(s => string.Equals(s.Name, n, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Creates a style as a copy of <paramref name="template"/> under a new name and makes it current.</summary>
    public static EditResult Create(CadDocument document, string name, LeaderStyle template, out LeaderStyleId id)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(template);
        var newId = LeaderStyleId.New();
        id = newId;
        var trimmed = name?.Trim() ?? string.Empty;
        if (FindByName(document.State, trimmed) is not null)
        {
            return EditResult.Fail($"A leader style named '{trimmed}' already exists.");
        }

        var style = template with { Id = newId, Name = trimmed };
        if (style.Validate() is { } error)
        {
            return EditResult.Fail(error);
        }

        return Run(document, $"New leader style {trimmed}", s => s with
        {
            LeaderStyles = s.LeaderStyles.Add(style),
            CurrentLeaderStyleId = newId,
        }, $"Leader style '{trimmed}' created and made current.");
    }

    public static EditResult SetCurrent(CadDocument document, LeaderStyleId id)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.State.FindLeaderStyle(id) is not { } style)
        {
            return EditResult.Fail("The leader style no longer exists.");
        }

        return document.State.CurrentLeaderStyleId == id
            ? EditResult.Ok($"'{style.Name}' is already the current leader style.")
            : Run(document, "Set current leader style", s => s with { CurrentLeaderStyleId = id }, $"Current leader style is '{style.Name}'.");
    }

    /// <summary>Replaces a style's settings (and name) and restyles every leader that uses it.</summary>
    public static EditResult Modify(CadDocument document, LeaderStyle updated)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(updated);
        if (document.State.FindLeaderStyle(updated.Id) is not { } old)
        {
            return EditResult.Fail("The leader style no longer exists.");
        }

        if (updated.Validate() is { } error)
        {
            return EditResult.Fail(error);
        }

        if (FindByName(document.State, updated.Name) is { } clash && clash.Id != updated.Id)
        {
            return EditResult.Fail($"A leader style named '{updated.Name}' already exists.");
        }

        if (updated.Equals(old))
        {
            return EditResult.Ok("Nothing changed.");
        }

        var users = document.State.Entities.Values.OfType<LeaderEntity>().Count(l => l.Style.Id == updated.Id);
        return Run(document, $"Modify leader style {old.Name}", s => Apply(s, updated),
            $"Leader style '{updated.Name}' updated ({users} leader{(users == 1 ? string.Empty : "s")}).");
    }

    public static DrawingState Apply(DrawingState state, LeaderStyle updated)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(updated);
        var index = state.LeaderStyles.FindIndex(s => s.Id == updated.Id);
        var next = state with { LeaderStyles = state.LeaderStyles.SetItem(index, updated) };
        var paper = state.Layouts.SelectMany(l => l.PaperOrder).ToHashSet();
        return StateRewriter.MapEntities(next, e => e is LeaderEntity l && l.Style.Id == updated.Id
            ? l with
            {
                Style = updated,

                // Turning annotative on or off puts model-space leaders at the annotation scale or back to 1 (D-048).
                SizeFactor = l.Style.Annotative == updated.Annotative || paper.Contains(l.Id) ? l.SizeFactor
                    : updated.Annotative ? state.AnnotationScale : 1,
            }
            : null);
    }

    private static EditResult Run(CadDocument document, string description, Func<DrawingState, DrawingState> change, string message)
    {
        try
        {
            using var tx = document.BeginTransaction(description);
            tx.Update(change);
            tx.Commit();
            return EditResult.Ok(message);
        }
        catch (TransactionException ex)
        {
            return EditResult.Fail(ex.Message);
        }
    }
}
