using System.Collections.Immutable;
using System.Globalization;

namespace AxisCAD.Model;

/// <summary>Stable object group identifier (D-066).</summary>
public readonly record struct GroupId(Guid Value)
{
    public static GroupId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString("D", CultureInfo.InvariantCulture);
}

/// <summary>
/// A named set of objects that are picked together (D-066). An object may belong to several groups. Members that are
/// erased leave the group; a group left with no members is removed by the same commit.
/// </summary>
public sealed record Group(GroupId Id, string Name, ImmutableList<EntityId> Members)
{
    public const int MaxNameLength = 255;

    public bool Equals(Group? other) =>
        other is not null && Id == other.Id && Name == other.Name && Members.SequenceEqual(other.Members);

    public override int GetHashCode() => HashCode.Combine(Id, Name, Members.Count);
}

public static class Grouping
{
    /// <summary>The most groups a drawing may hold.</summary>
    public const int MaxGroups = 10_000;

    public static string? ValidateName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "A group needs a name.";
        }

        if (name.Length > Group.MaxNameLength)
        {
            return $"A group name can have at most {Group.MaxNameLength} characters.";
        }

        return name.Trim() != name ? "A group name cannot start or end with a space."
            : name.Any(char.IsControl) ? "A group name cannot contain control characters."
            : null;
    }

    /// <summary>The first free name "Group1", "Group2", … in the drawing.</summary>
    public static string NextName(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var taken = state.Groups.Select(g => g.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var n = 1; ; n++)
        {
            var name = string.Create(CultureInfo.InvariantCulture, $"Group{n}");
            if (!taken.Contains(name))
            {
                return name;
            }
        }
    }

    public static Group? Find(DrawingState state, string name) =>
        state.Groups.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The groups any of <paramref name="ids"/> belongs to.</summary>
    public static IReadOnlyList<Group> Containing(DrawingState state, IEnumerable<EntityId> ids)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Groups.IsEmpty)
        {
            return [];
        }

        var set = ids.ToHashSet();
        return [.. state.Groups.Where(g => g.Members.Any(set.Contains))];
    }

    /// <summary><paramref name="ids"/> and every other member of the groups they belong to, in that order.</summary>
    public static IReadOnlyList<EntityId> Expand(DrawingState state, IReadOnlyCollection<EntityId> ids)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(ids);
        var groups = Containing(state, ids);
        if (groups.Count == 0)
        {
            return [.. ids];
        }

        var seen = new HashSet<EntityId>();
        return [.. ids.Concat(groups.SelectMany(g => g.Members)).Where(seen.Add)];
    }

    /// <summary>Drops members that no longer exist, and groups left empty (run by every commit).</summary>
    public static DrawingState Prune(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Groups.IsEmpty || state.Groups.All(g => g.Members.All(state.Entities.ContainsKey)))
        {
            return state;
        }

        var groups = state.Groups
            .Select(g => g.Members.All(state.Entities.ContainsKey) ? g : g with { Members = g.Members.RemoveAll(id => !state.Entities.ContainsKey(id)) })
            .Where(g => !g.Members.IsEmpty)
            .ToImmutableList();
        return state with { Groups = groups };
    }

    internal static string? Validate(DrawingState state)
    {
        if (state.Groups.IsEmpty)
        {
            return null;
        }

        if (state.Groups.Count > MaxGroups)
        {
            return $"A drawing can have at most {MaxGroups:N0} groups.";
        }

        var ids = new HashSet<GroupId>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in state.Groups)
        {
            if (ValidateName(g.Name) is { } nameError)
            {
                return nameError;
            }

            if (!ids.Add(g.Id) || !names.Add(g.Name))
            {
                return $"Two groups are named '{g.Name}'.";
            }

            if (g.Members.IsEmpty)
            {
                return $"Group '{g.Name}' has no objects.";
            }

            var members = new HashSet<EntityId>();
            if (g.Members.Any(id => !members.Add(id) || !state.Entities.ContainsKey(id)))
            {
                return $"Group '{g.Name}' lists a missing or repeated object.";
            }
        }

        return null;
    }
}
