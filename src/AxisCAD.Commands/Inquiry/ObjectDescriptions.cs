using System.Globalization;
using AxisCAD.Commands.Properties;
using AxisCAD.Model;

namespace AxisCAD.Commands.Inquiry;

/// <summary>
/// Plain-language descriptions of drawing objects for screen readers (D-057): what each object is, its layer and its
/// main values, a summary of the drawing, and what is selected. Values use the same formatting as the properties panel.
/// </summary>
public static class ObjectDescriptions
{
    /// <summary>Values read out per object; the properties panel and LIST give the rest.</summary>
    public const int MaxDetails = 8;

    /// <summary>Object types named in a selection summary before the rest are counted together.</summary>
    public const int MaxTypes = 5;

    /// <summary>"Line, layer Walls. Start 0,0. End 100,0. Length 100. Angle 0°."</summary>
    public static string Describe(DrawingState state, Entity entity)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(entity);
        var layer = state.FindLayer(entity.LayerId)?.Name ?? "?";
        var details = PropertyEditor.Describe(state, [entity.Id])
            .Where(r => r.Key is not ("Type" or "layer")
                && r.Value.Length > 0
                && !string.Equals(r.Value, "ByLayer", StringComparison.OrdinalIgnoreCase))
            .Take(MaxDetails)
            .Select(r => $"{r.Label} {r.Value}");
        return Sentences([$"{entity.TypeName}, layer {layer}", .. details]);
    }

    /// <summary>"Model space. 19 objects, 12 in view. 2 selected."</summary>
    public static string Summary(DrawingState state, int inView, int listed, int selected)
    {
        ArgumentNullException.ThrowIfNull(state);
        var space = state.ActiveLayout is { } layout ? $"Layout {layout.Name}" : "Model space";
        var total = state.ActiveOrder.Count;
        var parts = new List<string> { space };
        if (total == 0)
        {
            parts.Add("No objects");
        }
        else
        {
            parts.Add($"{Count(total, "object")}, {inView.ToString(CultureInfo.CurrentCulture)} in view");
            if (listed < inView)
            {
                parts.Add($"The first {listed.ToString(CultureInfo.CurrentCulture)} in view are listed; zoom in to list the others");
            }
        }

        parts.Add(selected == 0 ? "Nothing selected" : $"{selected.ToString(CultureInfo.CurrentCulture)} selected");
        return Sentences(parts);
    }

    /// <summary>One object: its description; several: how many of each type.</summary>
    public static string Selection(DrawingState state, IReadOnlyList<EntityId> ids)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(ids);
        var entities = ids.Select(id => state.Entities.GetValueOrDefault(id)).OfType<Entity>().ToList();
        if (entities.Count == 0)
        {
            return "Nothing selected.";
        }

        if (entities.Count == 1)
        {
            return "Selected: " + Describe(state, entities[0]);
        }

        var groups = entities.GroupBy(e => e.TypeName)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .ToList();
        var named = groups.Take(MaxTypes).Select(g => $"{g.Key} {g.Count().ToString(CultureInfo.CurrentCulture)}").ToList();
        if (groups.Count > MaxTypes)
        {
            named.Add($"other {groups.Skip(MaxTypes).Sum(g => g.Count()).ToString(CultureInfo.CurrentCulture)}");
        }

        return $"{entities.Count.ToString(CultureInfo.CurrentCulture)} selected: {string.Join(", ", named)}.";
    }

    private static string Count(int n, string noun) => $"{n.ToString(CultureInfo.CurrentCulture)} {noun}{(n == 1 ? string.Empty : "s")}";

    private static string Sentences(IEnumerable<string> parts) =>
        string.Concat(parts.Select(p => p.TrimEnd().EndsWith('.') ? p.TrimEnd() + " " : p.TrimEnd() + ". ")).TrimEnd();
}
