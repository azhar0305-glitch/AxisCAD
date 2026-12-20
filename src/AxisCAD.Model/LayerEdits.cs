namespace AxisCAD.Model;

/// <summary>Outcome of a user-level edit: success, or a message explaining why nothing changed.</summary>
public readonly record struct EditResult(bool Success, string Message)
{
    public static EditResult Ok(string message) => new(true, message);

    public static EditResult Fail(string message) => new(false, message);
}

/// <summary>
/// Layer table operations (M-01). Each is one undoable transaction. Rules: layer 0 always exists and keeps
/// its name; names are unique ignoring case; the current layer cannot be frozen or deleted; a layer that
/// still has objects cannot be deleted (no dangling references).
/// </summary>
public static class LayerEdits
{
    public static EditResult Create(CadDocument document, string name, out LayerId id, bool makeCurrent = false)
    {
        var newId = LayerId.New();
        id = newId;
        var trimmed = name?.Trim() ?? string.Empty;
        var error = Layer.ValidateName(trimmed) ?? DuplicateName(document.State, trimmed, null);
        if (error is not null)
        {
            return EditResult.Fail(error);
        }

        return Run(document, $"New layer {trimmed}", s =>
        {
            var next = s with { Layers = s.Layers.Add(new Layer(newId, trimmed)) };
            return makeCurrent ? next with { CurrentLayerId = newId } : next;
        }, $"Layer '{trimmed}' created{(makeCurrent ? " and made current" : string.Empty)}.");
    }

    public static EditResult Rename(CadDocument document, LayerId id, string name)
    {
        if (document.State.FindLayer(id) is not { } layer)
        {
            return EditResult.Fail("The layer no longer exists.");
        }

        var trimmed = name?.Trim() ?? string.Empty;
        if (id == LayerId.Zero)
        {
            return EditResult.Fail("Layer 0 cannot be renamed.");
        }

        if (trimmed == layer.Name)
        {
            return EditResult.Ok("Name unchanged.");
        }

        var error = Layer.ValidateName(trimmed) ?? DuplicateName(document.State, trimmed, id);
        return error is not null
            ? EditResult.Fail(error)
            : Modify(document, id, l => l with { Name = trimmed }, $"Rename layer {layer.Name}", $"Layer '{layer.Name}' renamed to '{trimmed}'.");
    }

    public static EditResult SetCurrent(CadDocument document, LayerId id)
    {
        var state = document.State;
        if (state.FindLayer(id) is not { } layer)
        {
            return EditResult.Fail("The layer no longer exists.");
        }

        if (layer.IsFrozen)
        {
            return EditResult.Fail($"Layer '{layer.Name}' is frozen and cannot be made current.");
        }

        if (state.CurrentLayerId == id)
        {
            return EditResult.Ok($"Layer '{layer.Name}' is already current.");
        }

        return Run(document, $"Current layer {layer.Name}", s => s with { CurrentLayerId = id }, $"Current layer is '{layer.Name}'.");
    }

    public static EditResult SetVisible(CadDocument document, LayerId id, bool visible) =>
        Modify(document, id, l => l with { IsVisible = visible }, visible ? "Show layer" : "Hide layer",
            visible ? "Layer shown." : "Layer hidden.");

    public static EditResult SetFrozen(CadDocument document, LayerId id, bool frozen)
    {
        if (frozen && document.State.CurrentLayerId == id)
        {
            return EditResult.Fail("The current layer cannot be frozen. Make another layer current first.");
        }

        return Modify(document, id, l => l with { IsFrozen = frozen }, frozen ? "Freeze layer" : "Thaw layer",
            frozen ? "Layer frozen." : "Layer thawed.");
    }

    public static EditResult SetLocked(CadDocument document, LayerId id, bool locked) =>
        Modify(document, id, l => l with { IsLocked = locked }, locked ? "Lock layer" : "Unlock layer",
            locked ? "Layer locked." : "Layer unlocked.");

    public static EditResult SetColor(CadDocument document, LayerId id, CadColor color)
    {
        if (color.Kind is CadColorKind.ByLayer or CadColorKind.ByBlock)
        {
            return EditResult.Fail("A layer colour must be an explicit colour or Foreground.");
        }

        return Modify(document, id, l => l with { Color = color }, "Layer colour", $"Layer colour set to {color}.");
    }

    public static EditResult SetPlottable(CadDocument document, LayerId id, bool plottable) =>
        Modify(document, id, l => l with { IsPlottable = plottable }, plottable ? "Plot layer" : "Do not plot layer",
            plottable ? "Layer will be plotted." : "Layer will not be plotted (it is still shown on screen).");

    /// <summary>Largest layer lineweight, in millimetres (matches <see cref="Layer.Validate"/>).</summary>
    public const double MaxLineweightMm = 10;

    public const string LineweightRule = "Lineweight must be Default or a width in millimetres from 0 to 10 (0 is the thinnest line the device draws).";

    /// <summary>
    /// Reads a layer lineweight as typed: "Default" (or "D") for the plot profile's default weight, otherwise
    /// millimetres with a decimal point and an optional "mm", from 0 to <see cref="MaxLineweightMm"/>.
    /// </summary>
    public static bool TryParseLineweight(string? text, out double? lineWeightMm)
    {
        lineWeightMm = null;
        var t = text?.Trim() ?? string.Empty;
        if (t.Equals("Default", StringComparison.OrdinalIgnoreCase) || t.Equals("D", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (t.EndsWith("mm", StringComparison.OrdinalIgnoreCase))
        {
            t = t[..^2].TrimEnd();
        }

        if (!double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var mm)
            || !double.IsFinite(mm) || mm < 0 || mm > MaxLineweightMm)
        {
            return false;
        }

        lineWeightMm = mm;
        return true;
    }

    public const string TransparencyRule = "Transparency must be a whole percentage from 0 (opaque) to 90.";

    /// <summary>
    /// Reads a transparency as typed (D-048): a whole percentage 0–90, with an optional "%"; when
    /// <paramref name="allowByLayer"/>, "ByLayer" (or "L") gives null.
    /// </summary>
    public static bool TryParseTransparency(string? text, bool allowByLayer, out int? percent)
    {
        percent = null;
        var t = text?.Trim() ?? string.Empty;
        if (allowByLayer && (t.Equals("ByLayer", StringComparison.OrdinalIgnoreCase) || t.Equals("L", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (t.EndsWith('%'))
        {
            t = t[..^1].TrimEnd();
        }

        if (!int.TryParse(t, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var p) || p > Entity.MaxTransparency)
        {
            return false;
        }

        percent = p;
        return true;
    }

    /// <summary>"ByLayer" or the percentage, as the inspector and layer panel show it.</summary>
    public static string FormatTransparency(int? percent) =>
        percent is { } p ? p.ToString(System.Globalization.CultureInfo.InvariantCulture) + "%" : "ByLayer";

    /// <summary>Sets how transparent the layer's ByLayer objects are drawn (D-048).</summary>
    public static EditResult SetTransparency(CadDocument document, LayerId id, int percent)
    {
        if (percent is < 0 or > Entity.MaxTransparency)
        {
            return EditResult.Fail(TransparencyRule);
        }

        return Modify(document, id, l => l with { Transparency = percent }, "Layer transparency", $"Layer transparency set to {FormatTransparency(percent)}.");
    }

    /// <summary>"Default" or the weight in millimetres, as the layer panel and LIST show it.</summary>
    public static string FormatLineweight(double? lineWeightMm) =>
        lineWeightMm is { } mm ? mm.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " mm" : "Default";

    /// <summary>Sets the layer's plot and display lineweight; null restores the default weight.</summary>
    public static EditResult SetLineweight(CadDocument document, LayerId id, double? lineWeightMm)
    {
        if (lineWeightMm is { } mm && (!double.IsFinite(mm) || mm < 0 || mm > MaxLineweightMm))
        {
            return EditResult.Fail(LineweightRule);
        }

        return Modify(document, id, l => l with { LineWeightMm = lineWeightMm }, "Layer lineweight",
            $"Layer lineweight set to {FormatLineweight(lineWeightMm)}.");
    }

    /// <summary>Sets the layer's linetype to a built-in pattern (matched ignoring case, stored with its canonical name).</summary>
    public static EditResult SetLinetype(CadDocument document, LayerId id, string name)
    {
        if (Linetypes.Find(name?.Trim()) is not { } pattern)
        {
            return EditResult.Fail($"Unknown linetype '{name}'. Available: {string.Join(", ", Linetypes.BuiltIn.Select(p => p.Name))}.");
        }

        return Modify(document, id, l => l with { Linetype = pattern.Name }, "Layer linetype", $"Layer linetype set to {pattern.Name}.");
    }

    public static EditResult Delete(CadDocument document, LayerId id)
    {
        var state = document.State;
        if (state.FindLayer(id) is not { } layer)
        {
            return EditResult.Fail("The layer no longer exists.");
        }

        if (id == LayerId.Zero)
        {
            return EditResult.Fail("Layer 0 cannot be deleted.");
        }

        if (state.CurrentLayerId == id)
        {
            return EditResult.Fail("The current layer cannot be deleted.");
        }

        var used = state.Entities.Values.Count(e => e.LayerId == id);
        if (used > 0)
        {
            return EditResult.Fail($"Layer '{layer.Name}' still contains {used} object{(used == 1 ? string.Empty : "s")}.");
        }

        if (state.Blocks.FirstOrDefault(b => b.Entities.Any(e => e.LayerId == id)) is { } block)
        {
            return EditResult.Fail($"Layer '{layer.Name}' is used inside block '{block.Name}'.");
        }

        return Run(document, $"Delete layer {layer.Name}", s => s with { Layers = s.Layers.RemoveAll(l => l.Id == id) },
            $"Layer '{layer.Name}' deleted.");
    }

    public static Layer? FindByName(DrawingState state, string name) =>
        state.Layers.FirstOrDefault(l => string.Equals(l.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    private static string? DuplicateName(DrawingState state, string name, LayerId? except) =>
        state.Layers.Any(l => l.Id != except && string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase))
            ? $"A layer named '{name}' already exists."
            : null;

    private static EditResult Modify(CadDocument document, LayerId id, Func<Layer, Layer> change, string description, string message)
    {
        var state = document.State;
        var index = state.Layers.FindIndex(l => l.Id == id);
        if (index < 0)
        {
            return EditResult.Fail("The layer no longer exists.");
        }

        var before = state.Layers[index];
        var after = change(before);
        if (after == before)
        {
            return EditResult.Ok(message);
        }

        return Run(document, $"{description} {before.Name}", s => s with { Layers = s.Layers.SetItem(index, after) }, $"'{before.Name}': {message}");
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
