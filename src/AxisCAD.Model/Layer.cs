namespace AxisCAD.Model;

/// <summary>
/// Drawing layer. Visibility (hidden), frozen and locked are distinct policies:
/// hidden/frozen layers are neither drawn nor selectable; locked layers are drawn but not editable.
/// </summary>
public sealed record Layer(LayerId Id, string Name)
{
    public const string ZeroName = "0";
    public const int MaxNameLength = 255;
    private const string InvalidNameChars = "<>/\\\":;?*|=`";

    public CadColor Color { get; init; } = CadColor.Foreground;
    public bool IsVisible { get; init; } = true;
    public bool IsFrozen { get; init; }
    public bool IsLocked { get; init; }
    public bool IsPlottable { get; init; } = true;

    /// <summary>Plot lineweight in physical millimetres; null means the default weight.</summary>
    public double? LineWeightMm { get; init; }

    public string Linetype { get; init; } = "Continuous";

    /// <summary>Transparency in percent of the layer's objects that take it (ByLayer), 0 to <see cref="Entity.MaxTransparency"/> (D-048).</summary>
    public int Transparency { get; init; }

    public bool IsDisplayed => IsVisible && !IsFrozen;

    public static Layer CreateZero() => new(LayerId.Zero, ZeroName);

    /// <summary>Returns an error message, or null if the name is acceptable.</summary>
    public static string? ValidateName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Layer name cannot be empty.";
        }

        if (name.Length > MaxNameLength)
        {
            return $"Layer name is longer than {MaxNameLength} characters.";
        }

        if (name != name.Trim())
        {
            return "Layer name cannot start or end with spaces.";
        }

        foreach (var c in name)
        {
            if (char.IsControl(c))
            {
                return "Layer name cannot contain control characters.";
            }

            if (InvalidNameChars.Contains(c, StringComparison.Ordinal))
            {
                return $"Layer name cannot contain '{c}'.";
            }
        }

        return null;
    }

    public string? Validate()
    {
        var nameError = ValidateName(Name);
        if (nameError is not null)
        {
            return nameError;
        }

        if (Id == LayerId.Zero && Name != ZeroName)
        {
            return "Layer 0 cannot be renamed.";
        }

        if (LineWeightMm is { } w && (!double.IsFinite(w) || w < 0 || w > 10))
        {
            return "Lineweight must be between 0 and 10 mm.";
        }

        if (Transparency is < 0 or > Entity.MaxTransparency)
        {
            return $"Layer transparency must be between 0 and {Entity.MaxTransparency} percent.";
        }

        return Color.Kind == CadColorKind.ByLayer || Color.Kind == CadColorKind.ByBlock
            ? "A layer colour must be an explicit or foreground colour."
            : null;
    }
}
