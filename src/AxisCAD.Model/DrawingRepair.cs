using System.Collections.Immutable;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>What <see cref="DrawingRepair.Repair"/> did: the repaired drawing (null when it could not be repaired) and each fix.</summary>
public sealed record RepairReport(DrawingState? State, IReadOnlyList<string> Fixes, string? Unfixable)
{
    public bool Changed => Fixes.Count > 0;
}

/// <summary>
/// AUDIT and RECOVER (D-065): fixes the problems that would stop a drawing from validating, with the smallest change
/// that makes it valid. Broken references are pointed at layer 0 or the Standard styles; lists are rebuilt from the
/// entity table; an object that is still invalid is removed, and so is a constraint on an object that is gone. Each fix
/// is described so the person can see what changed. Damage inside block definitions is reported, not repaired.
/// </summary>
public static class DrawingRepair
{
    private const int MaxPasses = 4;

    public static RepairReport Repair(DrawingState state, Tolerance tolerance)
    {
        ArgumentNullException.ThrowIfNull(state);
        var fixes = new List<string>();
        var s = RepairLayers(state, fixes);
        s = RepairCurrentRecords(s, fixes);
        s = RepairListings(s, fixes);
        s = RepairLayerReferences(s, fixes);
        for (var pass = 0; pass < MaxPasses; pass++)
        {
            var removed = RemoveInvalidEntities(ref s, tolerance, fixes);
            removed |= RemoveInvalidConstraints(ref s, fixes);
            if (!removed)
            {
                break;
            }
        }

        var pruned = Grouping.Prune(s);
        if (!ReferenceEquals(pruned, s))
        {
            fixes.Add("Removed missing objects from their groups.");
            s = pruned;
        }

        if (Grouping.Validate(s) is { } groupError)
        {
            fixes.Add($"Removed the drawing's groups ({groupError}).");
            s = s with { Groups = [] };
        }

        var error = s.Validate(tolerance);
        return error is null ? new RepairReport(s, fixes, null) : new RepairReport(null, fixes, error);
    }

    private static DrawingState RepairLayers(DrawingState s, List<string> fixes)
    {
        var ids = new HashSet<LayerId>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var layers = new List<Layer>();
        foreach (var layer in s.Layers)
        {
            if (!ids.Add(layer.Id))
            {
                fixes.Add($"Removed a second copy of layer '{layer.Name}'.");
                continue;
            }

            var candidate = layer;
            if (candidate.Validate() is { } error)
            {
                if (candidate.Id != LayerId.Zero)
                {
                    ids.Remove(candidate.Id);
                    fixes.Add($"Removed damaged layer '{candidate.Name}' ({error}); its objects moved to layer 0.");
                    continue;
                }

                candidate = Layer.CreateZero();
                fixes.Add($"Reset damaged layer 0 ({error}).");
            }

            if (!names.Add(candidate.Name))
            {
                var unique = Unique(candidate.Name, names);
                fixes.Add($"Renamed a second layer '{candidate.Name}' to '{unique}'.");
                candidate = candidate with { Name = unique };
                names.Add(unique);
            }

            layers.Add(candidate);
        }

        if (!ids.Contains(LayerId.Zero))
        {
            var zero = Layer.CreateZero();
            if (!names.Add(zero.Name))
            {
                var index = layers.FindIndex(l => string.Equals(l.Name, zero.Name, StringComparison.OrdinalIgnoreCase));
                var unique = Unique(zero.Name, names);
                layers[index] = layers[index] with { Name = unique };
                fixes.Add($"Renamed layer '{zero.Name}' to '{unique}' to make room for layer 0.");
            }

            layers.Insert(0, zero);
            fixes.Add("Added the missing layer 0.");
        }

        return fixes.Count == 0 ? s : s with { Layers = [.. layers] };
    }

    private static string Unique(string name, HashSet<string> taken)
    {
        for (var n = 2; ; n++)
        {
            var candidate = $"{name} ({n})";
            if (!taken.Contains(candidate) && Layer.ValidateName(candidate) is null)
            {
                return candidate;
            }
        }
    }

    private static DrawingState RepairCurrentRecords(DrawingState s, List<string> fixes)
    {
        if (s.FindLayer(s.CurrentLayerId) is null)
        {
            s = s with { CurrentLayerId = LayerId.Zero };
            fixes.Add("The current layer was missing: layer 0 is current now.");
        }

        if (s.CurrentLayer.IsFrozen)
        {
            var index = s.Layers.FindIndex(l => l.Id == s.CurrentLayerId);
            s = s with { Layers = s.Layers.SetItem(index, s.CurrentLayer with { IsFrozen = false }) };
            fixes.Add($"Thawed layer '{s.CurrentLayer.Name}': the current layer cannot be frozen.");
        }

        if (!s.TextStyles.Any(t => t.Id == TextStyleId.Standard))
        {
            s = s with { TextStyles = s.TextStyles.Insert(0, TextStyle.CreateStandard()) };
            fixes.Add("Added the missing Standard text style.");
        }

        if (!s.TextStyles.Any(t => t.Id == s.CurrentTextStyleId))
        {
            s = s with { CurrentTextStyleId = TextStyleId.Standard };
            fixes.Add("The current text style was missing: Standard is current now.");
        }

        if (!s.DimStyles.Any(d => d.Id == DimStyleId.Standard))
        {
            s = s with { DimStyles = s.DimStyles.Insert(0, DimStyle.CreateStandard(s.Units)) };
            fixes.Add("Added the missing Standard dimension style.");
        }

        if (!s.DimStyles.Any(d => d.Id == s.CurrentDimStyleId))
        {
            s = s with { CurrentDimStyleId = DimStyleId.Standard };
            fixes.Add("The current dimension style was missing: Standard is current now.");
        }

        if (!s.LeaderStyles.Any(l => l.Id == LeaderStyleId.Standard))
        {
            s = s with { LeaderStyles = s.LeaderStyles.Insert(0, LeaderStyle.CreateStandard(s.Units)) };
            fixes.Add("Added the missing Standard leader style.");
        }

        if (!s.LeaderStyles.Any(l => l.Id == s.CurrentLeaderStyleId))
        {
            s = s with { CurrentLeaderStyleId = LeaderStyleId.Standard };
            fixes.Add("The current leader style was missing: Standard is current now.");
        }

        if (s.ActiveLayoutId is { } active && s.FindLayout(active) is null)
        {
            s = s with { ActiveLayoutId = null };
            fixes.Add("The active layout was missing: model space is shown.");
        }

        return s;
    }

    /// <summary>Every entity listed exactly once: in a layout's paper order or in the model draw order.</summary>
    private static DrawingState RepairListings(DrawingState s, List<string> fixes)
    {
        var listed = new HashSet<EntityId>();
        var bad = 0;
        var layouts = s.Layouts.Select(layout =>
        {
            var order = layout.PaperOrder.Where(id => s.Entities.ContainsKey(id) && listed.Add(id)).ToImmutableList();
            bad += layout.PaperOrder.Count - order.Count;
            return order.Count == layout.PaperOrder.Count ? layout : layout with { PaperOrder = order };
        }).ToImmutableList();

        var model = s.DrawOrder.Where(id => s.Entities.ContainsKey(id) && listed.Add(id)).ToImmutableList();
        bad += s.DrawOrder.Count - model.Count;

        var entities = s.Entities;
        var unlisted = s.Entities.Keys.Where(id => !listed.Contains(id)).ToList();
        var droppedViewports = 0;
        foreach (var id in unlisted)
        {
            if (entities[id] is ViewportEntity)
            {
                entities = entities.Remove(id); // a viewport without its layout shows nothing
                droppedViewports++;
            }
            else
            {
                model = model.Add(id);
            }
        }

        // A viewport listed in model space cannot be shown there.
        var modelViewports = model.Where(id => entities[id] is ViewportEntity).ToList();
        if (modelViewports.Count > 0)
        {
            model = model.RemoveRange(modelViewports);
            entities = entities.RemoveRange(modelViewports);
            droppedViewports += modelViewports.Count;
        }

        if (bad > 0)
        {
            fixes.Add($"Removed {Plural(bad, "missing or repeated entry", "missing or repeated entries")} from the draw order.");
        }

        if (unlisted.Count - droppedViewports > 0)
        {
            fixes.Add($"Put {Plural(unlisted.Count - droppedViewports, "object")} that no space listed into model space.");
        }

        if (droppedViewports > 0)
        {
            fixes.Add($"Removed {Plural(droppedViewports, "viewport")} that belonged to no layout.");
        }

        return bad + unlisted.Count + droppedViewports == 0 ? s : s with { Layouts = layouts, DrawOrder = model, Entities = entities };
    }

    private static DrawingState RepairLayerReferences(DrawingState s, List<string> fixes)
    {
        var layers = s.Layers.Select(l => l.Id).ToHashSet();
        var moved = s.Entities.Values.Where(e => !layers.Contains(e.LayerId)).ToList();
        if (moved.Count == 0)
        {
            return s;
        }

        fixes.Add($"Moved {Plural(moved.Count, "object")} on a missing layer to layer 0.");
        return s with { Entities = s.Entities.SetItems(moved.Select(e => KeyValuePair.Create(e.Id, e with { LayerId = LayerId.Zero }))) };
    }

    private static bool RemoveInvalidEntities(ref DrawingState s, Tolerance tolerance, List<string> fixes)
    {
        var paper = new Dictionary<EntityId, LayoutId>();
        foreach (var layout in s.Layouts)
        {
            foreach (var id in layout.PaperOrder)
            {
                paper[id] = layout.Id;
            }
        }

        var views = new Dictionary<LayoutId, DrawingState>();
        var model = s.InSpace(null);
        var invalid = new List<EntityId>();
        foreach (var e in s.Entities.Values)
        {
            DrawingState view;
            if (paper.TryGetValue(e.Id, out var space))
            {
                if (!views.TryGetValue(space, out view!))
                {
                    view = s.InSpace(space);
                    views[space] = view;
                }
            }
            else
            {
                view = model;
            }

            string? error;
            try
            {
                error = e.ValidateCommon() ?? e.Validate(tolerance) ?? e.ValidateReferences(view);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ArithmeticException)
            {
                error = ex.Message;
            }

            if (error is not null)
            {
                invalid.Add(e.Id);
                fixes.Add($"Removed a damaged {e.TypeName.ToLowerInvariant()}: {error}");
            }
        }

        if (invalid.Count == 0)
        {
            return false;
        }

        var gone = invalid.ToHashSet();
        s = s with
        {
            Entities = s.Entities.RemoveRange(invalid),
            DrawOrder = s.DrawOrder.RemoveAll(gone.Contains),
            Layouts = [.. s.Layouts.Select(l => l with { PaperOrder = l.PaperOrder.RemoveAll(gone.Contains) })],
        };
        return true;
    }

    private static bool RemoveInvalidConstraints(ref DrawingState s, List<string> fixes)
    {
        if (s.Constraints.IsEmpty || s.ValidateConstraints() is null)
        {
            return false;
        }

        var state = s;
        var ids = new HashSet<ConstraintId>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var kept = s.Constraints.Where(c =>
            ids.Add(c.Id)
            && c.ValidateShape() is null
            && (c.Name is not { } name || names.Add(name))
            && c.Refs.All(r => ConstraintGeometry.CheckRef(state.Entities.GetValueOrDefault(r.Entity), r) is null)).ToImmutableList();
        var next = s with { Constraints = kept };
        if (next.ValidateConstraints() is not null)
        {
            kept = [];
            next = s with { Constraints = kept };
        }

        fixes.Add($"Removed {Plural(s.Constraints.Count - kept.Count, "damaged constraint")}.");
        s = next;
        return true;
    }

    private static string Plural(int count, string one, string? many = null) => count == 1 ? $"1 {one}" : $"{count:N0} {many ?? one + "s"}";
}
