namespace AxisCAD.Model;

/// <summary>
/// Text style table operations, each one undoable transaction. Changing a style updates every text that embeds
/// it in the same transaction (D-023), including text on locked layers: the style is a drawing-wide definition.
/// </summary>
public static class TextStyleEdits
{
    public static TextStyle? FindByName(DrawingState state, string name)
    {
        ArgumentNullException.ThrowIfNull(state);
        var n = name?.Trim() ?? string.Empty;
        return state.TextStyles.FirstOrDefault(s => string.Equals(s.Name, n, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Creates a style as a copy of <paramref name="template"/> under a new name and makes it current.</summary>
    public static EditResult Create(CadDocument document, string name, TextStyle template, out TextStyleId id)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(template);
        var newId = TextStyleId.New();
        id = newId;
        var trimmed = name?.Trim() ?? string.Empty;
        if (FindByName(document.State, trimmed) is not null)
        {
            return EditResult.Fail($"A text style named '{trimmed}' already exists.");
        }

        var style = template with { Id = newId, Name = trimmed };
        if (style.Validate() is { } error)
        {
            return EditResult.Fail(error);
        }

        return Run(document, $"New text style {trimmed}", s => s with
        {
            TextStyles = s.TextStyles.Add(style),
            CurrentTextStyleId = newId,
        }, $"Text style '{trimmed}' created and made current.");
    }

    public static EditResult SetCurrent(CadDocument document, TextStyleId id)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.State.FindTextStyle(id) is not { } style)
        {
            return EditResult.Fail("The text style no longer exists.");
        }

        return document.State.CurrentTextStyleId == id
            ? EditResult.Ok($"'{style.Name}' is already the current text style.")
            : Run(document, "Set current text style", s => s with { CurrentTextStyleId = id }, $"Current text style is '{style.Name}'.");
    }

    /// <summary>Replaces a style's settings (and name) and restyles every text that uses it.</summary>
    public static EditResult Modify(CadDocument document, TextStyle updated)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(updated);
        if (document.State.FindTextStyle(updated.Id) is not { } old)
        {
            return EditResult.Fail("The text style no longer exists.");
        }

        if (updated.Validate() is { } error)
        {
            return EditResult.Fail(error);
        }

        if (FindByName(document.State, updated.Name) is { } clash && clash.Id != updated.Id)
        {
            return EditResult.Fail($"A text style named '{updated.Name}' already exists.");
        }

        if (updated.Equals(old))
        {
            return EditResult.Ok("Nothing changed.");
        }

        var users = document.State.Entities.Values.OfType<TextEntity>().Count(t => t.Style.Id == updated.Id);
        return Run(document, $"Modify text style {old.Name}", s => Apply(s, updated),
            $"Text style '{updated.Name}' updated ({users} text object{(users == 1 ? string.Empty : "s")}).");
    }

    /// <summary>The state with <paramref name="updated"/> in the table and embedded in every text that uses it.</summary>
    public static DrawingState Apply(DrawingState state, TextStyle updated)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(updated);
        var index = state.TextStyles.FindIndex(s => s.Id == updated.Id);
        var next = state with { TextStyles = state.TextStyles.SetItem(index, updated) };
        return StateRewriter.MapEntities(next, e => e switch
        {
            TextEntity t when t.Style.Id == updated.Id => t with { Style = updated },
            AttributeDefinitionEntity a when a.Style.Id == updated.Id => a with { Style = updated },
            TableEntity tb when tb.Style.Id == updated.Id => tb with { Style = updated },
            LeaderEntity l when l.TextStyle.Id == updated.Id => l with { TextStyle = updated },
            _ => null,
        });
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

/// <summary>Whole-drawing rewrites used by table edits (styles, block definitions).</summary>
public static class StateRewriter
{
    /// <summary>
    /// Replaces every entity for which <paramref name="map"/> returns a new instance (null keeps it), in the model
    /// and inside block definitions (whose inserts are then relinked). Identifiers and draw order are unchanged.
    /// </summary>
    public static DrawingState MapEntities(DrawingState state, Func<Entity, Entity?> map)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(map);
        var builder = state.Entities.ToBuilder();
        var changed = false;
        foreach (var e in state.Entities.Values)
        {
            if (map(e) is { } replacement && !ReferenceEquals(replacement, e))
            {
                builder[e.Id] = replacement;
                changed = true;
            }
        }

        return BlockEdits.MapContents(changed ? state with { Entities = builder.ToImmutable() } : state, map);
    }
}
