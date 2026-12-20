using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>Stable block definition identifier.</summary>
public readonly record struct BlockId(Guid Value)
{
    public static BlockId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString("D", CultureInfo.InvariantCulture);
}

/// <summary>
/// Named, reusable geometry (BLK-01). <see cref="Entities"/> are stored relative to the definition's own coordinate
/// system; <see cref="BasePoint"/> is the point that lands on an insert's position. Entities on layer 0 take the
/// insert's layer, and ByBlock colours take the insert's colour, when drawn. A definition may contain inserts of
/// other blocks (nesting); immutable records cannot form cycles, and files are checked on load (D-023).
/// </summary>
public sealed record BlockDefinition(BlockId Id, string Name, Point2 BasePoint, ImmutableArray<Entity> Entities)
{
    public const int MaxNameLength = 255;
    public const int MaxNesting = 64;
    public const int MaxEntities = 100_000;

    private static readonly ConditionalWeakTable<BlockDefinition, StrongBox<int>> DepthCache = new();

    /// <summary>
    /// For an external reference (D-052): the attached drawing file, absolute or relative to the drawing's folder. Its
    /// contents are read from that file when the drawing opens or the reference is reloaded, and are not saved.
    /// </summary>
    public string? ExternalPath { get; init; }

    /// <summary>Why an external reference's file could not be loaded (it then has no contents), or null.</summary>
    public string? ExternalProblem { get; init; }

    public bool IsExternal => ExternalPath is not null;

    /// <summary>Levels of blocks inside this one (0 when it contains no inserts). Cached per instance.</summary>
    public int Depth => DepthCache.GetValue(this, static d =>
        new StrongBox<int>(d.Entities.IsDefault ? 0 : d.Entities.OfType<InsertEntity>().Select(i => i.Block.Depth + 1).DefaultIfEmpty(0).Max())).Value;

    /// <summary>The attribute definitions directly in this block, in drawing order (D-047).</summary>
    public IReadOnlyList<AttributeDefinitionEntity> Attributes =>
        Entities.IsDefault ? [] : [.. Entities.OfType<AttributeDefinitionEntity>()];

    /// <summary>True when this definition, or any block nested in it, is <paramref name="id"/>.</summary>
    public bool Uses(BlockId id)
    {
        var seen = new HashSet<BlockDefinition>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<BlockDefinition>([this]);
        while (stack.TryPop(out var d))
        {
            if (d.Id == id)
            {
                return true;
            }

            if (!seen.Add(d) || d.Entities.IsDefault)
            {
                continue;
            }

            foreach (var i in d.Entities.OfType<InsertEntity>())
            {
                stack.Push(i.Block);
            }
        }

        return false;
    }

    public static string? ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > MaxNameLength || name.Trim() != name || name.Any(char.IsControl))
        {
            return "Block names must be 1-255 printable characters without leading or trailing spaces.";
        }

        return null;
    }

    /// <summary>Checks the definition on its own (names, geometry, nesting). Table references are checked by the drawing.</summary>
    public string? Validate(Tolerance tolerance)
    {
        if (ValidateName(Name) is { } nameError)
        {
            return nameError;
        }

        if (!BasePoint.IsFinite)
        {
            return $"Block '{Name}': the base point is not finite.";
        }

        if (ExternalPath is { } path && (string.IsNullOrWhiteSpace(path) || path.Length > 1024 || path.Any(char.IsControl)))
        {
            return $"External reference '{Name}' needs a file path of at most 1024 characters.";
        }

        if (Entities.IsDefault || (Entities.IsEmpty && !IsExternal))
        {
            return $"Block '{Name}' has no objects.";
        }

        if (Entities.Length > MaxEntities)
        {
            return $"Block '{Name}' exceeds {MaxEntities:N0} objects.";
        }

        if (Depth > MaxNesting)
        {
            return $"Block '{Name}' is nested more than {MaxNesting} levels deep.";
        }

        var tags = new HashSet<string>(StringComparer.Ordinal);
        foreach (var a in Attributes)
        {
            if (!tags.Add(a.Tag))
            {
                return $"Block '{Name}' has two attributes tagged {a.Tag}.";
            }
        }

        var ids = new HashSet<EntityId>();
        foreach (var e in Entities)
        {
            if (!ids.Add(e.Id))
            {
                return $"Block '{Name}' has duplicate object identifiers.";
            }

            if (e is DimensionEntity { IsAssociative: true } or HatchEntity { IsAssociative: true })
            {
                return $"Block '{Name}': objects inside a block cannot be associative.";
            }

            if (e is ViewportEntity)
            {
                return $"Block '{Name}': a viewport cannot be part of a block.";
            }

            if ((e.ValidateCommon() ?? e.Validate(tolerance)) is { } error)
            {
                return $"Block '{Name}': {error}";
            }
        }

        return null;
    }

    public bool Equals(BlockDefinition? other) =>
        other is not null && (ReferenceEquals(this, other)
            || (Id == other.Id && Name == other.Name && BasePoint == other.BasePoint && ExternalPath == other.ExternalPath
                && ExternalProblem == other.ExternalProblem && Entities.SequenceEqual(other.Entities)));

    public override int GetHashCode() => HashCode.Combine(Id, Name, BasePoint, Entities.Length);
}
