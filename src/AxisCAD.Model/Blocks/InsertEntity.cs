using System.Runtime.CompilerServices;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>
/// One placement of a block (BLK-01): the definition's base point lands on <see cref="Position"/>, then the contents
/// are mirrored (optional), scaled uniformly and rotated. Non-uniform scale is not representable and is refused, so
/// every transformed curve stays exact. The definition record is embedded by reference (D-023).
/// </summary>
public sealed record InsertEntity(EntityId Id, LayerId LayerId, BlockDefinition Block, Point2 Position) : Entity(Id, LayerId)
{
    private static readonly ConditionalWeakTable<InsertEntity, Entity[]> WorldCache = new();

    /// <summary>Uniform scale factor (positive).</summary>
    public double Scale { get; init; } = 1;

    /// <summary>Rotation of the block's X axis in radians, counterclockwise.</summary>
    public double Rotation { get; init; }

    /// <summary>Contents mirrored across the block's X axis (before rotation).</summary>
    public bool Mirrored { get; init; }

    /// <summary>
    /// This reference's attribute values by tag (D-047). A tag the block defines but this reference has no value for
    /// shows the definition's default; values for tags the block no longer defines are kept but not drawn.
    /// </summary>
    public AttributeValues Attributes { get; init; } = AttributeValues.Empty;

    /// <summary>The value shown for <paramref name="definition"/>: this reference's value, else the default.</summary>
    public string ValueOf(AttributeDefinitionEntity definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return Attributes.Get(definition.Tag) ?? definition.DefaultValue;
    }

    public override string TypeName => "Block reference";

    /// <summary>Block coordinates to model coordinates.</summary>
    public Transform2 BlockTransform
    {
        get
        {
            var t = Transform2.Translation(Point2.Origin - Block.BasePoint);
            if (Mirrored)
            {
                t = t.Then(Transform2.Mirror(Point2.Origin, new Point2(1, 0)));
            }

            return t.Then(Transform2.Scaling(Scale, Point2.Origin))
                .Then(Transform2.Rotation(Rotation, Point2.Origin))
                .Then(Transform2.Translation(Position - Point2.Origin));
        }
    }

    /// <summary>
    /// The contents as drawn, in model coordinates: layer-0 objects take this insert's layer and ByBlock colours
    /// take its colour. Cached per instance; not part of the drawing (their ids are the definition's).
    /// </summary>
    public IReadOnlyList<Entity> WorldEntities => WorldCache.GetValue(this, static i => i.Materialize(resolve: true));

    /// <summary>
    /// The contents as independent objects for EXPLODE: transformed, with new ids and their own layer and colour.
    /// Attributes become plain text showing this reference's values; invisible and empty ones are dropped (D-047).
    /// </summary>
    public IReadOnlyList<Entity> Explode() => [.. Materialize(resolve: false).Select(e => e with { Id = EntityId.New() })];

    private Entity[] Materialize(bool resolve)
    {
        var t = BlockTransform;
        var list = new List<Entity>(Block.Entities.Length);
        foreach (var source in Block.Entities)
        {
            var e = source.Transform(t);
            if (e is AttributeDefinitionEntity a)
            {
                var value = ValueOf(a);
                if (a.Invisible || value.Trim().Length == 0)
                {
                    continue;
                }

                e = a.AsText(value);
            }
            if (resolve)
            {
                var onZero = e.LayerId == LayerId.Zero;
                if (onZero)
                {
                    e = e with { LayerId = LayerId };
                }

                if (e.Color.Kind == CadColorKind.ByBlock)
                {
                    e = e with { Color = Color };
                }

                if (e.Transparency is null && onZero)
                {
                    e = e with { Transparency = Transparency }; // layer-0 contents follow the reference, as for its layer
                }
            }

            list.Add(e);
        }

        return [.. list];
    }

    public override Bounds2 Bounds => WorldEntities.Aggregate(Bounds2.Empty, (b, e) => b.Union(e.Bounds));

    public override string? Validate(Tolerance tolerance)
    {
        if (!Position.IsFinite || !double.IsFinite(Rotation))
        {
            return "Block reference geometry is not finite.";
        }

        if (!(Scale > 0) || !double.IsFinite(Scale))
        {
            return "A block reference scale must be greater than zero.";
        }

        if (Block.Depth >= BlockDefinition.MaxNesting)
        {
            return $"Blocks are nested more than {BlockDefinition.MaxNesting} levels deep.";
        }

        return Attributes.Validate();
    }

    public override string? ValidateReferences(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.FindBlock(Block.Id) is { } current && current.Equals(Block)
            ? null
            : $"A block reference refers to a block definition ('{Block.Name}') that is missing or out of date.";
    }

    public override double DistanceTo(Point2 p) =>
        WorldEntities.Select(e => e.DistanceTo(p)).DefaultIfEmpty(double.PositiveInfinity).Min();

    public override bool Crosses(Bounds2 window, Tolerance tolerance) =>
        Bounds.Intersects(window) && WorldEntities.Any(e => e.Crosses(window, tolerance));

    public override Entity Transform(Transform2 transform)
    {
        if (!transform.TryGetUniformScale(1e-12, out var s))
        {
            throw new NotSupportedException("A block reference can only be moved, rotated, mirrored or scaled uniformly.");
        }

        var axis = transform.Apply(new Vector2(Math.Cos(Rotation), Math.Sin(Rotation)));
        return this with
        {
            Position = transform.Apply(Position),
            Rotation = Angles.Normalize(axis.Angle),
            Scale = Scale * s,
            Mirrored = Mirrored ^ transform.IsMirroring,
        };
    }

    public override IEnumerable<Curve2> Curves() => WorldEntities.SelectMany(e => e.Curves());

    public override IEnumerable<DisplayPart> Display() =>
        WorldEntities.SelectMany(e => (e is PointEntity p ? [new PointPart(p.Location, p.Color, p.LayerId)] : e.Display())
            .Select(part => part.Transparency is null && e.Transparency is { } t ? part with { Transparency = t } : part));
}
