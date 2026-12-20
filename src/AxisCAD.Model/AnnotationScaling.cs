using System.Globalization;

namespace AxisCAD.Model;

/// <summary>
/// The annotation scale (D-048): one ratio per drawing, model units per paper unit. Text, dimensions and leaders whose
/// style is annotative are sized on paper; in model space they are drawn at paper size × the scale, and changing the
/// scale resizes all of them in one undoable step. Objects on layouts (paper space) are never rescaled. There is one
/// representation per object: a viewport at a different scale shows them at the drawing's annotation scale.
/// </summary>
public static class AnnotationScaling
{
    public const double MinScale = 1e-6;
    public const double MaxScale = 1e6;

    public static string? Validate(double scale) =>
        double.IsFinite(scale) && scale >= MinScale && scale <= MaxScale ? null : "The annotation scale must be a positive ratio such as 1:50.";

    /// <summary>"1:50", "2:1", or "1:1".</summary>
    public static string Describe(double scale)
    {
        static string R(double v) => Math.Abs(v - Math.Round(v)) < 1e-9 * Math.Max(1, v)
            ? Math.Round(v).ToString("0", CultureInfo.InvariantCulture)
            : v.ToString("0.####", CultureInfo.InvariantCulture);
        return scale >= 1 ? "1:" + R(scale) : R(1 / scale) + ":1";
    }

    /// <summary>
    /// Reads an annotation scale as typed: "1:50", "1/50", "50" (1:50), "2:1", or, for drawings in physical units, an
    /// imperial equation such as 1/4"=1'-0". Returns model units per paper unit.
    /// </summary>
    public static bool TryParse(string? text, LengthUnit units, out double scale, out string? error)
    {
        scale = 0;
        error = null;
        var t = (text ?? string.Empty).Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        if (t.Contains('=', StringComparison.Ordinal))
        {
            if (UnitConversion.MillimetersPerUnit(units) is null)
            {
                error = "A unitless drawing cannot use an imperial scale; type a ratio such as 1:50.";
                return false;
            }

            if (!DrawingScale.TryParse(t, units, out var paperPerUnit, out error) || DrawingScale.Denominator(paperPerUnit, units) is not { } n)
            {
                error ??= "Enter a scale such as 1:50.";
                return false;
            }

            scale = n;
            return Validate(scale) is null || Fail(out error);
        }

        var sep = t.IndexOfAny([':', '/']);
        double paper = 1, model;
        if (sep < 0)
        {
            if (!TryNumber(t, out model))
            {
                error = "Enter a scale such as 1:50.";
                return false;
            }
        }
        else if (!TryNumber(t[..sep], out paper) || !TryNumber(t[(sep + 1)..], out model))
        {
            error = "Enter a scale such as 1:50 (paper : model).";
            return false;
        }

        scale = model / paper;
        return Validate(scale) is null || Fail(out error);

        static bool TryNumber(string s, out double v) =>
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && double.IsFinite(v) && v > 0;

        static bool Fail(out string? e)
        {
            e = "The annotation scale must be between 1:1000000 and 1000000:1.";
            return false;
        }
    }

    /// <summary>True when the object is sized on paper by an annotative style.</summary>
    public static bool IsAnnotative(Entity entity) => entity switch
    {
        TextEntity t => t.Style.Annotative,
        AttributeDefinitionEntity a => a.Style.Annotative,
        TableEntity t => t.Style.Annotative,
        DimensionEntity d => d.Style.Annotative,
        LeaderEntity l => l.Style.Annotative,
        _ => false,
    };

    /// <summary>
    /// The drawing at a new annotation scale: every annotative object in model space is resized by new ÷ old about its
    /// own anchor (objects inside block definitions are not: they follow their references) (text height and wrap width, table sizes, dimension and leader size factors). Geometry that is measured
    /// or pointed at (dimension points, leader tips and landings, table corners) does not move.
    /// </summary>
    public static DrawingState Rescale(DrawingState state, double scale)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (Validate(scale) is { } error)
        {
            throw new ArgumentOutOfRangeException(nameof(scale), error);
        }

        var k = scale / state.AnnotationScale;
        var paper = state.Layouts.SelectMany(l => l.PaperOrder).ToHashSet();
        var next = state with { AnnotationScale = scale };
        if (k == 1)
        {
            return next;
        }

        // Top-level model-space objects only: block contents are sized with their references, and paper space is 1:1.
        var builder = next.Entities.ToBuilder();
        foreach (var e in next.Entities.Values)
        {
            if (!paper.Contains(e.Id) && IsAnnotative(e))
            {
                builder[e.Id] = Resize(e, k);
            }
        }

        return next with { Entities = builder.ToImmutable() };
    }

    /// <summary>The number of annotative objects in model space (what <see cref="Rescale"/> resizes).</summary>
    public static int CountAnnotative(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var paper = state.Layouts.SelectMany(l => l.PaperOrder).ToHashSet();
        return state.Entities.Values.Count(e => !paper.Contains(e.Id) && IsAnnotative(e));
    }

    /// <summary>Changes the annotation scale as one undoable step.</summary>
    public static EditResult SetScale(CadDocument document, double scale)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (Validate(scale) is { } error)
        {
            return EditResult.Fail(error);
        }

        var state = document.State;
        if (state.AnnotationScale.Equals(scale))
        {
            return EditResult.Ok($"The annotation scale is already {Describe(scale)}.");
        }

        var count = CountAnnotative(state);
        try
        {
            using var tx = document.BeginTransaction($"Annotation scale {Describe(scale)}");
            tx.Update(s => Rescale(s, scale));
            tx.Commit();
        }
        catch (TransactionException ex)
        {
            return EditResult.Fail(ex.Message);
        }

        return EditResult.Ok($"Annotation scale set to {Describe(scale)}; {count} annotative object{(count == 1 ? string.Empty : "s")} resized.");
    }

    private static Entity Resize(Entity e, double k) => e switch
    {
        TextEntity t => t with { Height = t.Height * k, WrapWidth = t.WrapWidth * k },
        AttributeDefinitionEntity a => a with { Height = a.Height * k },
        TableEntity t => t with
        {
            TextHeight = t.TextHeight * k,
            ColumnWidths = [.. t.ColumnWidths.Select(w => w * k)],
            RowHeights = [.. t.RowHeights.Select(h => h * k)],
        },
        DimensionEntity d => d with { SizeFactor = d.SizeFactor * k },
        LeaderEntity l => l with { SizeFactor = l.SizeFactor * k },
        _ => e,
    };
}
