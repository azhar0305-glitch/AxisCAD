using System.Collections.Immutable;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// Immutable snapshot of a drawing's persistent content. Structural sharing keeps snapshots cheap,
/// so undo/redo can hold before/after states (docs/DECISIONS.md D-009).
/// </summary>
public sealed record DrawingState
{
    public const int MaxEntities = 500_000;

    public required LengthUnit Units { get; init; }
    public required ImmutableList<Layer> Layers { get; init; }
    public required ImmutableDictionary<EntityId, Entity> Entities { get; init; }

    /// <summary>Model-space draw order (first drawn first). Paper-space entities are listed by their layout.</summary>
    public required ImmutableList<EntityId> DrawOrder { get; init; }

    /// <summary>Paper-space layouts in tab order (PRT-02).</summary>
    public ImmutableList<Layout> Layouts { get; init; } = [];

    /// <summary>
    /// The space being edited: null for model space, otherwise a layout. New entities go there, and
    /// <see cref="OrderedEntities"/>, <see cref="Extents"/> and <see cref="SpatialIndex.For"/> see only that space.
    /// </summary>
    public LayoutId? ActiveLayoutId { get; init; }

    public required LayerId CurrentLayerId { get; init; }

    /// <summary>Grid snap increment in drawing units.</summary>
    public required double SnapSpacing { get; init; }

    /// <summary>
    /// Global linetype scale (LTSCALE): multiplies every dash pattern. Model space draws patterns in millimetres
    /// converted to drawing units; viewports and paper space draw them in paper millimetres (D-032).
    /// </summary>
    public double LinetypeScale { get; init; } = 1;

    /// <summary>How model lengths are displayed (decimal places or smallest inch fraction); display only.</summary>
    public DisplayPrecision Precision { get; init; } = DisplayPrecision.Default;

    /// <summary>
    /// The annotation scale (D-048) as model units per paper unit: 50 for 1:50. Annotative text, dimensions and
    /// leaders in model space are drawn at their paper size × this. One per drawing.
    /// </summary>
    public double AnnotationScale { get; init; } = 1;

    /// <summary>The size multiplier for a new object in an annotative style: the annotation scale in model space, 1 in paper space.</summary>
    public double AnnotationFactor(bool annotative) => annotative && !IsPaperSpace ? AnnotationScale : 1;

    /// <summary>Text styles; "Standard" always exists (<see cref="TextStyleId.Standard"/>).</summary>
    public ImmutableList<TextStyle> TextStyles { get; init; } = [TextStyle.CreateStandard()];

    public TextStyleId CurrentTextStyleId { get; init; } = TextStyleId.Standard;

    /// <summary>Dimension styles; "Standard" always exists (<see cref="DimStyleId.Standard"/>).</summary>
    public ImmutableList<DimStyle> DimStyles { get; init; } = [DimStyle.CreateStandard(LengthUnit.Millimeter)];

    public DimStyleId CurrentDimStyleId { get; init; } = DimStyleId.Standard;

    /// <summary>Leader styles; "Standard" always exists (<see cref="LeaderStyleId.Standard"/>, D-044).</summary>
    public ImmutableList<LeaderStyle> LeaderStyles { get; init; } = [LeaderStyle.CreateStandard(LengthUnit.Millimeter)];

    public LeaderStyleId CurrentLeaderStyleId { get; init; } = LeaderStyleId.Standard;

    /// <summary>Parametric constraints between objects (D-054), kept true by every commit.</summary>
    public ImmutableList<Constraint> Constraints { get; init; } = [];

    /// <summary>The most constraints a drawing may hold.</summary>
    public const int MaxConstraints = 20_000;

    /// <summary>Named groups of objects picked together (D-066); members always exist (commits prune them).</summary>
    public ImmutableList<Group> Groups { get; init; } = [];

    /// <summary>Block definitions (BLK-01). Inserts embed the record with the same id (D-023).</summary>
    public ImmutableList<BlockDefinition> Blocks { get; init; } = [];

    public static DrawingState CreateEmpty(LengthUnit units) => new()
    {
        Units = units,
        Layers = [Layer.CreateZero()],
        Entities = ImmutableDictionary<EntityId, Entity>.Empty,
        DrawOrder = [],
        CurrentLayerId = LayerId.Zero,
        SnapSpacing = DefaultSnapSpacing(units),
        DimStyles = [DimStyle.CreateStandard(units)],
        LeaderStyles = [LeaderStyle.CreateStandard(units)],
    };

    public static double DefaultSnapSpacing(LengthUnit units) => units switch
    {
        LengthUnit.Millimeter => 10,
        LengthUnit.Inch => 1,
        LengthUnit.Foot => 0.5,
        _ => 1,
    };

    /// <summary>Entities of the active space in draw order.</summary>
    public IEnumerable<Entity> OrderedEntities => ActiveOrder.Select(id => Entities[id]);

    /// <summary>Model-space entities in draw order, whichever space is active.</summary>
    public IEnumerable<Entity> ModelEntities => DrawOrder.Select(id => Entities[id]);

    public Layout? ActiveLayout => ActiveLayoutId is { } id ? FindLayout(id) : null;

    public bool IsPaperSpace => ActiveLayoutId is not null;

    /// <summary>Draw order of the active space.</summary>
    public ImmutableList<EntityId> ActiveOrder => ActiveLayout?.PaperOrder ?? DrawOrder;

    /// <summary>Units of coordinates in the active space: the drawing units in model space, millimetres on paper.</summary>
    public LengthUnit ActiveUnits => IsPaperSpace ? LengthUnit.Millimeter : Units;

    public Layout? FindLayout(LayoutId id) => Layouts.FirstOrDefault(l => l.Id == id);

    public Layout? FindLayout(string name) => Layouts.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>This state with <paramref name="space"/> active (the same instance when it already is).</summary>
    public DrawingState InSpace(LayoutId? space) => space == ActiveLayoutId ? this : this with { ActiveLayoutId = space };

    /// <summary>The layout holding the entity, or null for model space (or when it does not exist).</summary>
    public LayoutId? SpaceOf(EntityId id)
    {
        foreach (var layout in Layouts)
        {
            if (layout.PaperOrder.Contains(id))
            {
                return layout.Id;
            }
        }

        return null;
    }

    /// <summary>Number of entities listed by model space and all layouts together.</summary>
    public int ListedEntityCount => DrawOrder.Count + Layouts.Sum(l => l.PaperOrder.Count);

    /// <summary>Appends an entity id to the active space's draw order.</summary>
    internal DrawingState AppendToActive(EntityId id)
    {
        if (ActiveLayout is not { } layout)
        {
            return this with { DrawOrder = DrawOrder.Add(id) };
        }

        return this with { Layouts = Layouts.SetItem(Layouts.IndexOf(layout), layout with { PaperOrder = layout.PaperOrder.Add(id) }) };
    }

    /// <summary>Replaces the active space's draw order (same ids, new order).</summary>
    internal DrawingState WithActiveOrder(ImmutableList<EntityId> order)
    {
        if (ActiveLayout is not { } layout)
        {
            return this with { DrawOrder = order };
        }

        return this with { Layouts = Layouts.SetItem(Layouts.IndexOf(layout), layout with { PaperOrder = order }) };
    }

    /// <summary>Removes an entity id from whichever space lists it.</summary>
    internal DrawingState RemoveFromOrder(EntityId id)
    {
        var active = ActiveLayout;
        if (active is not null && active.PaperOrder.Contains(id))
        {
            return this with { Layouts = Layouts.SetItem(Layouts.IndexOf(active), active with { PaperOrder = active.PaperOrder.Remove(id) }) };
        }

        var before = DrawOrder.Count;
        var model = DrawOrder.Remove(id);
        if (model.Count != before)
        {
            return this with { DrawOrder = model };
        }

        for (var i = 0; i < Layouts.Count; i++)
        {
            var l = Layouts[i];
            var order = l.PaperOrder.Remove(id);
            if (order.Count != l.PaperOrder.Count)
            {
                return this with { Layouts = Layouts.SetItem(i, l with { PaperOrder = order }) };
            }
        }

        return this;
    }

    public Layer? FindLayer(LayerId id) => Layers.FirstOrDefault(l => l.Id == id);

    public Layer CurrentLayer => FindLayer(CurrentLayerId) ?? Layers[0];

    public TextStyle? FindTextStyle(TextStyleId id) => TextStyles.FirstOrDefault(s => s.Id == id);

    public TextStyle CurrentTextStyle => FindTextStyle(CurrentTextStyleId) ?? TextStyles[0];

    public DimStyle? FindDimStyle(DimStyleId id) => DimStyles.FirstOrDefault(s => s.Id == id);

    public DimStyle CurrentDimStyle => FindDimStyle(CurrentDimStyleId) ?? DimStyles[0];

    public LeaderStyle? FindLeaderStyle(LeaderStyleId id) => LeaderStyles.FirstOrDefault(s => s.Id == id);

    public LeaderStyle CurrentLeaderStyle => FindLeaderStyle(CurrentLeaderStyleId) ?? LeaderStyles[0];

    public BlockDefinition? FindBlock(BlockId id) => Blocks.FirstOrDefault(b => b.Id == id);

    /// <summary>Extents of the active space.</summary>
    public Bounds2 Extents => SpatialIndex.For(this).Extents;

    /// <summary>Extents of model space.</summary>
    public Bounds2 ModelExtents => SpatialIndex.ForModel(this).Extents;

    /// <summary>Checks document-level invariants. Returns an error message or null.</summary>
    public string? Validate(Tolerance tolerance, IEnumerable<EntityId>? onlyEntities = null)
    {
        if (!Enum.IsDefined(Units))
        {
            return "Unknown drawing units.";
        }

        if (!(SnapSpacing > 0) || !double.IsFinite(SnapSpacing))
        {
            return "Snap spacing must be positive.";
        }

        if (Linetypes.ValidateScale(LinetypeScale) is { } scaleError)
        {
            return scaleError;
        }

        if (Precision is null)
        {
            return "Display precision is missing.";
        }

        if (AnnotationScaling.Validate(AnnotationScale) is { } annotationError)
        {
            return annotationError;
        }

        if (Precision.Validate() is { } precisionError)
        {
            return precisionError;
        }

        if (Layers.IsEmpty || Layers.All(l => l.Id != LayerId.Zero))
        {
            return "Layer 0 must exist.";
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<LayerId>();
        foreach (var layer in Layers)
        {
            var err = layer.Validate();
            if (err is not null)
            {
                return $"Layer '{layer.Name}': {err}";
            }

            if (!names.Add(layer.Name))
            {
                return $"Duplicate layer name '{layer.Name}' (names are case-insensitive).";
            }

            if (!ids.Add(layer.Id))
            {
                return "Duplicate layer identifier.";
            }
        }

        if (!ids.Contains(CurrentLayerId))
        {
            return "The current layer does not exist.";
        }

        if (CurrentLayer.IsFrozen)
        {
            return "The current layer cannot be frozen.";
        }

        if ((ValidateTextStyles() ?? ValidateDimStyles() ?? ValidateLeaderStyles()) is { } styleError)
        {
            return styleError;
        }

        if (ValidateLayouts() is { } layoutError)
        {
            return layoutError;
        }

        if (ValidateConstraints() is { } constraintError)
        {
            return constraintError;
        }

        if (Grouping.Validate(this) is { } groupError)
        {
            return groupError;
        }

        // Block contents change only through table edits, which validate the whole drawing.
        if (onlyEntities is null && InSpace(null).ValidateBlocks(tolerance, ids) is { } blockError)
        {
            return blockError;
        }

        if (Entities.Count > MaxEntities)
        {
            return $"The drawing exceeds the limit of {MaxEntities:N0} entities.";
        }

        if (ListedEntityCount != Entities.Count)
        {
            return "Draw order and entity table disagree.";
        }

        // Which layout lists each paper entity (model space lists the rest).
        var paper = new Dictionary<EntityId, LayoutId>();
        foreach (var layout in Layouts)
        {
            foreach (var id in layout.PaperOrder)
            {
                if (!paper.TryAdd(id, layout.Id) || !Entities.ContainsKey(id))
                {
                    return $"Layout '{layout.Name}' references a missing or duplicate entity.";
                }
            }
        }

        if (onlyEntities is null)
        {
            var seen = new HashSet<EntityId>();
            foreach (var id in DrawOrder)
            {
                if (!seen.Add(id) || !Entities.ContainsKey(id) || paper.ContainsKey(id))
                {
                    return "Draw order references a missing or duplicate entity.";
                }
            }
        }

        // References are checked in the entity's own space (paper dimensions measure millimetres).
        var views = new Dictionary<LayoutId, DrawingState>();
        var modelView = InSpace(null);
        foreach (var id in onlyEntities ?? Entities.Keys)
        {
            if (!Entities.TryGetValue(id, out var e))
            {
                continue; // removed
            }

            if (e.Id != id)
            {
                return "Entity identifier mismatch.";
            }

            if (!ids.Contains(e.LayerId))
            {
                return $"{e.TypeName} references a layer that does not exist.";
            }

            DrawingState view;
            if (paper.TryGetValue(id, out var space))
            {
                if (!views.TryGetValue(space, out view!))
                {
                    view = InSpace(space);
                    views[space] = view;
                }
            }
            else if (e is ViewportEntity)
            {
                return "A viewport can only be placed on a layout.";
            }
            else
            {
                view = modelView;
            }

            var err = e.ValidateCommon() ?? e.Validate(tolerance) ?? e.ValidateReferences(view);
            if (err is not null)
            {
                return err;
            }
        }

        return null;
    }

    private string? ValidateLayouts()
    {
        if (Layouts.Count > Layout.MaxLayouts)
        {
            return $"A drawing can have at most {Layout.MaxLayouts} layouts.";
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<LayoutId>();
        foreach (var layout in Layouts)
        {
            if (Layout.ValidateName(layout.Name) is { } nameError)
            {
                return nameError;
            }

            if (!names.Add(layout.Name) || !ids.Add(layout.Id))
            {
                return $"Duplicate layout '{layout.Name}'.";
            }

            if (layout.Page.Validate() is { } pageError)
            {
                return $"Layout '{layout.Name}': {pageError}";
            }
        }

        return ActiveLayoutId is { } active && !ids.Contains(active) ? "The active layout does not exist." : null;
    }

    private string? ValidateBlocks(Tolerance tolerance, HashSet<LayerId> layers)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<BlockId>();
        foreach (var block in Blocks)
        {
            if (!ids.Add(block.Id) || !names.Add(block.Name))
            {
                return $"Duplicate block definition '{block.Name}'.";
            }

            if (block.Validate(tolerance) is { } error)
            {
                return error;
            }

            foreach (var e in block.Entities)
            {
                if (!layers.Contains(e.LayerId))
                {
                    return $"Block '{block.Name}': a {e.TypeName.ToLowerInvariant()} references a layer that does not exist.";
                }

                if (e.ValidateReferences(this) is { } refError)
                {
                    return $"Block '{block.Name}': {refError}";
                }
            }
        }

        return null;
    }

    private string? ValidateDimStyles()
    {
        if (DimStyles.IsEmpty || DimStyles.All(s => s.Id != DimStyleId.Standard))
        {
            return "Dimension style Standard must exist.";
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<DimStyleId>();
        foreach (var style in DimStyles)
        {
            if (style.Validate() is { } err)
            {
                return $"Dimension style '{style.Name}': {err}";
            }

            if (!names.Add(style.Name) || !ids.Add(style.Id))
            {
                return $"Duplicate dimension style '{style.Name}'.";
            }
        }

        return ids.Contains(CurrentDimStyleId) ? null : "The current dimension style does not exist.";
    }

    private string? ValidateLeaderStyles()
    {
        if (LeaderStyles.IsEmpty || LeaderStyles.All(s => s.Id != LeaderStyleId.Standard))
        {
            return "Leader style Standard must exist.";
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<LeaderStyleId>();
        foreach (var style in LeaderStyles)
        {
            if (style.Validate() is { } err)
            {
                return $"Leader style '{style.Name}': {err}";
            }

            if (!names.Add(style.Name) || !ids.Add(style.Id))
            {
                return $"Duplicate leader style '{style.Name}'.";
            }
        }

        return ids.Contains(CurrentLeaderStyleId) ? null : "The current leader style does not exist.";
    }

    private string? ValidateTextStyles()
    {
        if (TextStyles.IsEmpty || TextStyles.All(s => s.Id != TextStyleId.Standard))
        {
            return "Text style Standard must exist.";
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<TextStyleId>();
        foreach (var style in TextStyles)
        {
            if (style.Validate() is { } err)
            {
                return $"Text style '{style.Name}': {err}";
            }

            if (!names.Add(style.Name) || !ids.Add(style.Id))
            {
                return $"Duplicate text style '{style.Name}'.";
            }
        }

        return ids.Contains(CurrentTextStyleId) ? null : "The current text style does not exist.";
    }

    /// <summary>Value comparison of everything persisted (for tests and exact snapshot checks).</summary>
    internal string? ValidateConstraints()
    {
        if (Constraints.IsEmpty)
        {
            return null;
        }

        if (Constraints.Count > MaxConstraints)
        {
            return $"The drawing exceeds the limit of {MaxConstraints:N0} constraints.";
        }

        var ids = new HashSet<ConstraintId>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in Constraints)
        {
            if (!ids.Add(c.Id))
            {
                return "Two constraints have the same identifier.";
            }

            if (c.ValidateShape() is { } shape)
            {
                return shape;
            }

            if (c.Name is { } name && !names.Add(name))
            {
                return $"Two dimensional constraints are named '{name}'.";
            }

            foreach (var r in c.Refs)
            {
                if (ConstraintGeometry.CheckRef(Entities.GetValueOrDefault(r.Entity), r) is { } refError)
                {
                    return refError;
                }
            }

            if (ConstraintSystem.CheckKinds(this, c) is { } kindError)
            {
                return kindError;
            }

            var space = SpaceOf(c.Refs[0].Entity);
            if (c.Refs.Skip(1).Any(r => SpaceOf(r.Entity) != space))
            {
                return "A constraint joins objects in different spaces.";
            }
        }

        return null;
    }

    public bool ContentEquals(DrawingState other) =>
        Units == other.Units
        && CurrentLayerId == other.CurrentLayerId
        && SnapSpacing.Equals(other.SnapSpacing)
        && LinetypeScale.Equals(other.LinetypeScale)
        && Precision == other.Precision
        && AnnotationScale.Equals(other.AnnotationScale)
        && CurrentTextStyleId == other.CurrentTextStyleId
        && TextStyles.SequenceEqual(other.TextStyles)
        && CurrentDimStyleId == other.CurrentDimStyleId
        && DimStyles.SequenceEqual(other.DimStyles)
        && CurrentLeaderStyleId == other.CurrentLeaderStyleId
        && LeaderStyles.SequenceEqual(other.LeaderStyles)
        && Blocks.SequenceEqual(other.Blocks)
        && Constraints.SequenceEqual(other.Constraints)
        && Groups.SequenceEqual(other.Groups)
        && Layers.SequenceEqual(other.Layers)
        && DrawOrder.SequenceEqual(other.DrawOrder)
        && ActiveLayoutId == other.ActiveLayoutId
        && Layouts.SequenceEqual(other.Layouts)
        && Entities.Count == other.Entities.Count
        && Entities.All(kv => other.Entities.TryGetValue(kv.Key, out var o) && kv.Value.Equals(o));
}
