using System.Globalization;

namespace AxisCAD.Model;

/// <summary>Stable entity identifier; survives save/load, undo and redo.</summary>
public readonly record struct EntityId(Guid Value)
{
    public static EntityId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString("D", CultureInfo.InvariantCulture);
}

/// <summary>Stable paper-space layout identifier.</summary>
public readonly record struct LayoutId(Guid Value)
{
    public static LayoutId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString("D", CultureInfo.InvariantCulture);
}

/// <summary>Stable layer identifier. Layer 0 has a fixed, well-known identifier.</summary>
public readonly record struct LayerId(Guid Value)
{
    public static LayerId Zero { get; } = new(new Guid("00000000-0000-0000-0000-000000000001"));

    public static LayerId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString("D", CultureInfo.InvariantCulture);
}
