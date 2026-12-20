using System.Collections;
using System.Collections.Immutable;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// A block attribute definition (BLK-01 P2, D-047): a labelled text field. Inside a block definition it marks where each
/// reference shows its own value; drawn on its own (outside a block) it shows its <see cref="Tag"/>. The text
/// properties mirror <see cref="TextEntity"/>; the value is always a single line.
/// </summary>
public sealed record AttributeDefinitionEntity(EntityId Id, LayerId LayerId, string Tag, Point2 Position, double Height, double Rotation, TextStyle Style)
    : Entity(Id, LayerId)
{
    public const int MaxTagLength = 255;
    public const int MaxValueLength = 2048;

    /// <summary>The question asked when a reference is inserted; empty asks with the tag.</summary>
    public string PromptText { get; init; } = string.Empty;

    /// <summary>The value a new reference gets when none is typed.</summary>
    public string DefaultValue { get; init; } = string.Empty;

    /// <summary>The value is stored with each reference but not drawn.</summary>
    public bool Invisible { get; init; }

    public TextHAlign HAlign { get; init; }

    public TextVAlign VAlign { get; init; }

    public override string TypeName => "Attribute definition";

    /// <summary>The question shown when inserting.</summary>
    public string Question => PromptText.Length > 0 ? PromptText : Tag;

    /// <summary>Normalised tag: trimmed and upper case (tags are matched without regard to case).</summary>
    public static string NormalizeTag(string tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        return tag.Trim().ToUpperInvariant();
    }

    public static string? ValidateTag(string tag) =>
        string.IsNullOrEmpty(tag) || tag.Length > MaxTagLength || tag.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            ? "An attribute tag must be 1-255 characters without spaces."
            : null;

    public static string? ValidateValue(string value) =>
        value is null ? "An attribute value is missing."
        : value.Length > MaxValueLength ? $"An attribute value is limited to {MaxValueLength:N0} characters."
        : value.Any(char.IsControl) ? "An attribute value must be a single line without control characters."
        : null;

    /// <summary>This definition drawn as text with <paramref name="content"/> (same id, layer and colour).</summary>
    public TextEntity AsText(string content) =>
        new(Id, LayerId, Position, content, Height, Rotation, Style) { HAlign = HAlign, VAlign = VAlign, Color = Color };

    private TextEntity Label => AsText(Tag.Length == 0 ? "?" : Tag);

    public override Bounds2 Bounds => Label.Bounds;

    public override string? Validate(Tolerance tolerance)
    {
        if ((ValidateTag(Tag) ?? (Tag != NormalizeTag(Tag) ? "An attribute tag must be upper case." : null)) is { } tagError)
        {
            return tagError;
        }

        if ((ValidateValue(DefaultValue) ?? ValidateValue(PromptText)) is { } valueError)
        {
            return $"Attribute {Tag}: {valueError}";
        }

        return Label.Validate(tolerance) is { } textError ? $"Attribute {Tag}: {textError}" : null;
    }

    public override string? ValidateReferences(DrawingState state) => Label.ValidateReferences(state);

    public override double DistanceTo(Point2 p) => Label.DistanceTo(p);

    public override bool IsInside(Bounds2 window) => Label.IsInside(window);

    public override bool Crosses(Bounds2 window, Tolerance tolerance) => Label.Crosses(window, tolerance);

    public override Entity Transform(Transform2 transform)
    {
        var t = (TextEntity)Label.Transform(transform);
        return this with { Position = t.Position, Rotation = t.Rotation, Height = t.Height };
    }

    public override IEnumerable<Curve2> Curves() => [];

    public override IEnumerable<DisplayPart> Display() => Label.Display();
}

/// <summary>
/// The attribute values of one block reference, by tag (matched without regard to case). Immutable, with value
/// equality so equal drawings compare equal.
/// </summary>
public sealed class AttributeValues : IEquatable<AttributeValues>, IEnumerable<KeyValuePair<string, string>>
{
    private readonly ImmutableSortedDictionary<string, string> _values;

    private AttributeValues(ImmutableSortedDictionary<string, string> values) => _values = values;

    public static AttributeValues Empty { get; } = new(ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal));

    public int Count => _values.Count;

    public static AttributeValues From(IEnumerable<KeyValuePair<string, string>> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var result = Empty;
        foreach (var (tag, value) in values)
        {
            result = result.With(tag, value);
        }

        return result;
    }

    public string? Get(string tag) => _values.GetValueOrDefault(AttributeDefinitionEntity.NormalizeTag(tag));

    public AttributeValues With(string tag, string value) =>
        new(_values.SetItem(AttributeDefinitionEntity.NormalizeTag(tag), value ?? string.Empty));

    public AttributeValues Without(string tag) => new(_values.Remove(AttributeDefinitionEntity.NormalizeTag(tag)));

    public string? Validate()
    {
        foreach (var (tag, value) in _values)
        {
            if ((AttributeDefinitionEntity.ValidateTag(tag) ?? AttributeDefinitionEntity.ValidateValue(value)) is { } error)
            {
                return error;
            }
        }

        return null;
    }

    public bool Equals(AttributeValues? other) =>
        other is not null && (ReferenceEquals(this, other) || (_values.Count == other._values.Count && _values.All(kv => other._values.TryGetValue(kv.Key, out var v) && v == kv.Value)));

    public override bool Equals(object? obj) => Equals(obj as AttributeValues);

    public override int GetHashCode() => _values.Aggregate(_values.Count, (h, kv) => HashCode.Combine(h, kv.Key, kv.Value));

    public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => _values.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
