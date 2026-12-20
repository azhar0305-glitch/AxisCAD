namespace AxisCAD.Model;

/// <summary>
/// Dimension style table operations, each one undoable transaction. Changing a style updates every dimension that
/// embeds it in the same transaction (D-023), including dimensions on locked layers.
/// </summary>
public static class DimStyleEdits
{
    public static DimStyle? FindByName(DrawingState state, string name)
    {
        ArgumentNullException.ThrowIfNull(state);
        var n = name?.Trim() ?? string.Empty;
        return state.DimStyles.FirstOrDefault(s => string.Equals(s.Name, n, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Creates a style as a copy of <paramref name="template"/> under a new name and makes it current.</summary>
    public static EditResult Create(CadDocument document, string name, DimStyle template, out DimStyleId id)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(template);
        var newId = DimStyleId.New();
        id = newId;
        var trimmed = name?.Trim() ?? string.Empty;
        if (FindByName(document.State, trimmed) is not null)
        {
            return EditResult.Fail($"A dimension style named '{trimmed}' already exists.");
        }

        var style = template with { Id = newId, Name = trimmed };
        if (style.Validate() is { } error)
        {
            return EditResult.Fail(error);
        }

        return Run(document, $"New dimension style {trimmed}", s => s with
        {
            DimStyles = s.DimStyles.Add(style),
            CurrentDimStyleId = newId,
        }, $"Dimension style '{trimmed}' created and made current.");
    }

    public static EditResult SetCurrent(CadDocument document, DimStyleId id)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.State.FindDimStyle(id) is not { } style)
        {
            return EditResult.Fail("The dimension style no longer exists.");
        }

        return document.State.CurrentDimStyleId == id
            ? EditResult.Ok($"'{style.Name}' is already the current dimension style.")
            : Run(document, "Set current dimension style", s => s with { CurrentDimStyleId = id }, $"Current dimension style is '{style.Name}'.");
    }

    /// <summary>Replaces a style's settings (and name) and restyles every dimension that uses it.</summary>
    public static EditResult Modify(CadDocument document, DimStyle updated)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(updated);
        if (document.State.FindDimStyle(updated.Id) is not { } old)
        {
            return EditResult.Fail("The dimension style no longer exists.");
        }

        if (updated.Validate() is { } error)
        {
            return EditResult.Fail(error);
        }

        if (FindByName(document.State, updated.Name) is { } clash && clash.Id != updated.Id)
        {
            return EditResult.Fail($"A dimension style named '{updated.Name}' already exists.");
        }

        if (updated.Equals(old))
        {
            return EditResult.Ok("Nothing changed.");
        }

        var users = document.State.Entities.Values.OfType<DimensionEntity>().Count(d => d.Style.Id == updated.Id);
        return Run(document, $"Modify dimension style {old.Name}", s => Apply(s, updated),
            $"Dimension style '{updated.Name}' updated ({users} dimension{(users == 1 ? string.Empty : "s")}).");
    }

    public static DrawingState Apply(DrawingState state, DimStyle updated)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(updated);
        var index = state.DimStyles.FindIndex(s => s.Id == updated.Id);
        var next = state with { DimStyles = state.DimStyles.SetItem(index, updated) };
        var paper = state.Layouts.SelectMany(l => l.PaperOrder).ToHashSet();
        return StateRewriter.MapEntities(next, e => e is DimensionEntity d && d.Style.Id == updated.Id
            ? d with
            {
                Style = updated,

                // Turning annotative on or off puts model-space dimensions at the annotation scale or back to 1 (D-048).
                SizeFactor = d.Style.Annotative == updated.Annotative || paper.Contains(d.Id) ? d.SizeFactor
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
