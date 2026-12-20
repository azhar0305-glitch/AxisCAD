using System.Collections.Immutable;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands;

/// <summary>
/// Changing drawing units (DOC-02): <b>reinterpret</b> keeps every stored number and only changes what a unit means;
/// <b>rescale</b> keeps the physical size by scaling all geometry about the origin by the exact unit ratio.
/// Both are single undoable transactions. A rescale also converts objects on locked layers: it changes how they
/// are stored, not what they are (the physical drawing is identical), and a partly converted drawing would be wrong.
/// </summary>
public static class UnitChange
{
    /// <summary>True when a physical rescale is possible (neither side is unitless).</summary>
    public static bool CanRescale(LengthUnit from, LengthUnit to) =>
        from != LengthUnit.Unitless && to != LengthUnit.Unitless;

    public static void Apply(CadDocument document, LengthUnit newUnits, bool rescale)
    {
        ArgumentNullException.ThrowIfNull(document);
        var from = document.State.Units;
        if (from == newUnits)
        {
            return;
        }

        if (rescale && !CanRescale(from, newUnits))
        {
            throw new TransactionException("Unitless drawings have no physical size; choose 'reinterpret' instead.");
        }

        using var tx = document.BeginTransaction(rescale ? "Change units (rescale)" : "Change units (reinterpret)");
        Apply(tx, newUnits, rescale);
        tx.Commit();
    }

    /// <summary>
    /// The same change inside a transaction the caller owns (the units dialog also sets the display precision in the
    /// same undo step, D-061). Does nothing when the units are unchanged.
    /// </summary>
    public static void Apply(Transaction tx, LengthUnit newUnits, bool rescale)
    {
        ArgumentNullException.ThrowIfNull(tx);
        var from = tx.Working.Units;
        if (from == newUnits)
        {
            return;
        }

        if (rescale && !CanRescale(from, newUnits))
        {
            throw new TransactionException("Unitless drawings have no physical size; choose 'reinterpret' instead.");
        }

        if (rescale)
        {
            var factor = UnitConversion.Convert(1, from, newUnits);
            var t = Transform2.Scaling(factor, Point2.Origin);
            tx.Update(s =>
            {
                // State-level rewrite (not Transaction.Replace) so locked layers are converted too; see the summary.
                var entities = s.Entities.ToBuilder();
                foreach (var id in s.DrawOrder)
                {
                    entities[id] = Rescale(s.Entities[id], t);
                }

                // Paper stays in millimetres; viewports keep showing the same model area at the same physical scale.
                foreach (var vp in s.Entities.Values.OfType<ViewportEntity>())
                {
                    entities[vp.Id] = vp with { ViewCenter = t.Apply(vp.ViewCenter), Scale = vp.Scale / factor };
                }

                return s with { Entities = entities.ToImmutable() };
            });

            tx.Update(s => Restyle(s with { Units = newUnits, SnapSpacing = UnitConversion.Convert(s.SnapSpacing, from, newUnits) }, from, factor));
        }
        else
        {
            tx.Update(s => Restyle(s with { Units = newUnits }, from, 1));
        }
    }

    /// <summary>Block references keep their scale factor; their definitions are rescaled instead (below).</summary>
    private static Entity Rescale(Entity e, Transform2 t) =>
        e is InsertEntity i ? i with { Position = t.Apply(i.Position) } : e.Transform(t);

    /// <summary>
    /// Style sizes are lengths in drawing units, so a rescale scales them too; dimensions take the new units for
    /// their text. A dimension style still equal to the default for the old units takes the defaults for the new
    /// units instead (an untouched Standard style in a mm drawing switched to feet gets the feet defaults, not
    /// 2.5 ft arrows). Every dependant gets the updated style records (D-023).
    /// </summary>
    private static DrawingState Restyle(DrawingState s, LengthUnit from, double factor)
    {
        var textStyles = s.TextStyles.Select(t => t with { Height = t.Height * factor }).ToImmutableList();
        var oldDefault = DimStyle.CreateStandard(from);
        var newDefault = DimStyle.CreateStandard(s.Units);
        var dimStyles = s.DimStyles.Select(d => d == oldDefault with { Id = d.Id, Name = d.Name }
            ? newDefault with { Id = d.Id, Name = d.Name }
            : d with
            {
                TextHeight = d.TextHeight * factor,
                ArrowSize = d.ArrowSize * factor,
                ExtensionOffset = d.ExtensionOffset * factor,
                ExtensionExtend = d.ExtensionExtend * factor,
                TextGap = d.TextGap * factor,
            }).ToImmutableList();
        var oldLeader = LeaderStyle.CreateStandard(from);
        var newLeader = LeaderStyle.CreateStandard(s.Units);
        var leaderStyles = s.LeaderStyles.Select(l => l == oldLeader with { Id = l.Id, Name = l.Name }
            ? newLeader with { Id = l.Id, Name = l.Name }
            : l.Scaled(factor)).ToImmutableList();
        var next = s with { TextStyles = textStyles, DimStyles = dimStyles, LeaderStyles = leaderStyles };
        if (factor != 1)
        {
            var t = Transform2.Scaling(factor, Point2.Origin);
            next = BlockEdits.Relink(next with
            {
                Blocks = next.Blocks.Select(b => b with { BasePoint = t.Apply(b.BasePoint), Entities = [.. b.Entities.Select(e => Rescale(e, t))] }).ToImmutableList(),
            });
        }

        // Dimensions on layouts keep measuring millimetres.
        var paper = s.Layouts.SelectMany(l => l.PaperOrder).ToHashSet();
        return StateRewriter.MapEntities(next, e => e switch
        {
            TextEntity t => t with { Style = next.FindTextStyle(t.Style.Id)! },
            AttributeDefinitionEntity a => a with { Style = next.FindTextStyle(a.Style.Id)! },
            TableEntity tb => tb with { Style = next.FindTextStyle(tb.Style.Id)! },
            DimensionEntity d => d with { Style = next.FindDimStyle(d.Style.Id)!, Units = paper.Contains(d.Id) ? d.Units : s.Units },
            LeaderEntity l => l with { Style = next.FindLeaderStyle(l.Style.Id)!, TextStyle = next.FindTextStyle(l.TextStyle.Id)! },
            _ => null,
        });
    }
}
