using System.Collections.Immutable;

namespace AxisCAD.Model;

/// <summary>
/// A paper-space sheet (PRT-02): its page setup and its own ordered entities in paper millimetres, including the
/// viewports that show model space. Entities are stored in the drawing's entity table; <see cref="PaperOrder"/>
/// says which belong here and in what order they are drawn.
/// </summary>
public sealed record Layout(LayoutId Id, string Name, PageSetup Page, ImmutableList<EntityId> PaperOrder)
{
    public const int MaxNameLength = 64;
    public const int MaxLayouts = 255;

    /// <summary>The name of model space, which no layout may take.</summary>
    public const string ModelName = "Model";

    public static string? ValidateName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "A layout name cannot be empty.";
        }

        if (name.Length > MaxNameLength)
        {
            return $"A layout name cannot be longer than {MaxNameLength} characters.";
        }

        if (name != name.Trim())
        {
            return "A layout name cannot start or end with spaces.";
        }

        if (name.Any(char.IsControl) || name.IndexOfAny(['<', '>', '/', '\\', '"', ':', ';', '?', '*', '|', '=', '`']) >= 0)
        {
            return "A layout name cannot contain control characters or any of < > / \\ \" : ; ? * | = `.";
        }

        return string.Equals(name, ModelName, StringComparison.OrdinalIgnoreCase) ? "'Model' is reserved for model space." : null;
    }

    public bool Equals(Layout? other) =>
        other is not null && Id == other.Id && Name == other.Name && Page == other.Page && PaperOrder.SequenceEqual(other.PaperOrder);

    public override int GetHashCode() => HashCode.Combine(Id, Name, Page, PaperOrder.Count);
}

/// <summary>Layout table edits for use inside <see cref="Transaction.Update"/> (each result is validated on commit).</summary>
public static class LayoutEdits
{
    public static string NextName(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        for (var i = 1; ; i++)
        {
            var name = $"Layout{i}";
            if (state.FindLayout(name) is null)
            {
                return name;
            }
        }
    }

    public static DrawingState Create(DrawingState state, LayoutId id, string name, PageSetup page)
    {
        ArgumentNullException.ThrowIfNull(state);
        CheckName(state, name, null);
        if (state.Layouts.Count >= Layout.MaxLayouts)
        {
            throw new TransactionException($"A drawing can have at most {Layout.MaxLayouts} layouts.");
        }

        return state with { Layouts = state.Layouts.Add(new Layout(id, name, page, [])) };
    }

    public static DrawingState Rename(DrawingState state, LayoutId id, string name)
    {
        ArgumentNullException.ThrowIfNull(state);
        var layout = Get(state, id);
        CheckName(state, name, id);
        return Replace(state, layout with { Name = name });
    }

    public static DrawingState SetPage(DrawingState state, LayoutId id, PageSetup page)
    {
        ArgumentNullException.ThrowIfNull(state);
        return Replace(state, Get(state, id) with { Page = page });
    }

    /// <summary>Removes the layout and everything on it. Model space is not affected.</summary>
    public static DrawingState Delete(DrawingState state, LayoutId id)
    {
        ArgumentNullException.ThrowIfNull(state);
        var layout = Get(state, id);
        return state with
        {
            Layouts = state.Layouts.Remove(layout),
            Entities = state.Entities.RemoveRange(layout.PaperOrder),
            ActiveLayoutId = state.ActiveLayoutId == id ? null : state.ActiveLayoutId,
        };
    }

    /// <summary>Moves a layout tab to a new position in the list.</summary>
    public static DrawingState Move(DrawingState state, LayoutId id, int index)
    {
        ArgumentNullException.ThrowIfNull(state);
        var layout = Get(state, id);
        var list = state.Layouts.Remove(layout);
        return state with { Layouts = list.Insert(Math.Clamp(index, 0, list.Count), layout) };
    }

    private static Layout Get(DrawingState state, LayoutId id) =>
        state.FindLayout(id) ?? throw new TransactionException("The layout no longer exists.");

    private static DrawingState Replace(DrawingState state, Layout layout) =>
        state with { Layouts = state.Layouts.SetItem(state.Layouts.FindIndex(l => l.Id == layout.Id), layout) };

    private static void CheckName(DrawingState state, string name, LayoutId? self)
    {
        if (Layout.ValidateName(name) is { } error)
        {
            throw new TransactionException(error);
        }

        if (state.FindLayout(name) is { } other && other.Id != self)
        {
            throw new TransactionException($"A layout named '{other.Name}' already exists.");
        }
    }
}
