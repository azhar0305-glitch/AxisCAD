using System.Collections.Immutable;
using System.Globalization;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Plotting;

/// <summary>
/// Builds immutable <see cref="PlotPlan"/>s (docs/DXF_AND_PRINTING.md "Plot model and page geometry"). An exact
/// scale is never changed to make content fit: content beyond the printable area is cut off and a warning says so.
/// Fit computes the largest uniform scale and reports the denominator it used.
/// </summary>
public static class PlotPlanner
{
    /// <summary>Paper tolerance for "lies inside the printable area" (1 µm).</summary>
    public const double PaperToleranceMm = 1e-3;

    public static PlotPlan Create(DrawingState state, PlotSettings settings, PlotProfile profile)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(profile);
        if (settings.Page.Validate() is { } pageError)
        {
            throw new PlotException(pageError);
        }

        if (profile.Validate() is { } profileError)
        {
            throw new PlotException($"Plot profile '{profile.Name}': {profileError}");
        }

        return settings.Area == PlotArea.Layout ? CreateLayout(state, settings, profile) : CreateModel(state, settings, profile);
    }

    /// <summary>Union of the bounds of model objects that would print (displayed, plottable layers).</summary>
    public static Bounds2 PlottableModelExtents(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var b = Bounds2.Empty;
        foreach (var e in state.ModelEntities)
        {
            if (state.FindLayer(e.LayerId) is { IsDisplayed: true, IsPlottable: true })
            {
                b = b.Union(e.Bounds);
            }
        }

        return b;
    }

    private static PlotPlan CreateModel(DrawingState state, PlotSettings settings, PlotProfile profile)
    {
        var area = settings.Area switch
        {
            PlotArea.Extents => PlottableModelExtents(state),
            _ => settings.Window ?? Bounds2.Empty,
        };
        if (area.IsEmpty)
        {
            throw new PlotException(settings.Area == PlotArea.Extents
                ? "There is nothing in model space to plot (no objects on plottable, displayed layers)."
                : "Choose a window to plot.");
        }

        var page = settings.Page;
        var printable = page.PrintableBounds;
        double s;
        var warnings = ImmutableArray.CreateBuilder<string>();
        if (settings.PaperPerUnit is { } exact)
        {
            if (!double.IsFinite(exact) || exact < ViewportEntity.MinScale || exact > ViewportEntity.MaxScale)
            {
                throw new PlotException("The plot scale must be a positive number.");
            }

            s = exact;
        }
        else
        {
            var sx = area.Width > 0 ? printable.Width / area.Width : double.PositiveInfinity;
            var sy = area.Height > 0 ? printable.Height / area.Height : double.PositiveInfinity;
            s = Math.Min(sx, sy);
            if (!double.IsFinite(s))
            {
                throw new PlotException("The plot area has no width or height; choose an exact scale to plot it.");
            }
        }

        // Model → paper: uniform scale s, then placement. No rotation; the model stays 1:1 in its units.
        var anchorModel = settings.Center ? area.Center : area.Min;
        var anchorPaper = settings.Center ? printable.Center : printable.Min + settings.Offset;
        var t = new Transform2(s, 0, 0, s, anchorPaper.X - (anchorModel.X * s), anchorPaper.Y - (anchorModel.Y * s));
        var onPaper = Bounds2.FromPoints(t.Apply(area.Min), t.Apply(area.Max));
        if (!onPaper.Intersects(printable))
        {
            throw new PlotException("With this offset the plot area falls outside the printable area of the page.");
        }

        // A window or display plot shows only that rectangle. Extents are not clipped to themselves (that would cut
        // the outer half of line widths), only to the printable area.
        var clip = settings.Area == PlotArea.Extents ? printable : Intersect(onPaper, printable);
        if (clip.IsEmpty || clip.Width <= 0 || clip.Height <= 0)
        {
            throw new PlotException("The plot window has no width or height on the page.");
        }

        var scaleText = DrawingScale.Describe(s, state.Units);
        if (!printable.Inflate(PaperToleranceMm).Contains(onPaper))
        {
            warnings.Add(string.Create(CultureInfo.InvariantCulture,
                $"At {scaleText} the plot area is {onPaper.Width:0.#} × {onPaper.Height:0.#} mm, but the printable area is {printable.Width:0.#} × {printable.Height:0.#} mm. Content outside it is cut off; it is not shrunk."));
        }

        if (state.Units == LengthUnit.Unitless)
        {
            warnings.Add("The drawing is unitless, so the plot has no physical scale; it shows how many millimetres one drawing unit takes.");
        }

        var inverse = new Transform2(1 / s, 0, 0, 1 / s, -t.Dx / s, -t.Dy / s);
        var modelArea = Bounds2.FromPoints(inverse.Apply(clip.Min), inverse.Apply(clip.Max));
        return new PlotPlan(page.PageWidth, page.PageHeight, printable, [new PlotModelView(t, clip, modelArea)], warnings.ToImmutable(),
            settings.PaperPerUnit is null ? $"Fit ({scaleText})" : scaleText, profile, state)
        {
            PaperPerUnit = s,
            ScaleDenominator = DrawingScale.Denominator(s, state.Units),
            IsFit = settings.PaperPerUnit is null,
            Title = "Model",
        };
    }

    private static PlotPlan CreateLayout(DrawingState state, PlotSettings settings, PlotProfile profile)
    {
        var layout = (settings.Layout is { } id ? state.FindLayout(id) : null)
            ?? throw new PlotException("Choose a layout to plot.");
        var page = settings.Page;
        var printable = page.PrintableBounds;
        var items = ImmutableArray.CreateBuilder<PlotItem>();
        var content = Bounds2.Empty;
        foreach (var eid in layout.PaperOrder)
        {
            var e = state.Entities[eid];
            var layer = state.FindLayer(e.LayerId);
            if (e is ViewportEntity vp)
            {
                // A viewport shows the model unless its layer is frozen; its frame follows the layer's display and plot flags.
                if (layer is not { IsFrozen: true })
                {
                    var clip = Intersect(vp.Bounds, printable);
                    if (!clip.IsEmpty && clip.Width > 0 && clip.Height > 0)
                    {
                        items.Add(new PlotModelView(vp.ModelToPaper, clip, Bounds2.FromPoints(vp.PaperToModel(clip.Min), vp.PaperToModel(clip.Max))));
                    }

                    content = content.Union(vp.Bounds);
                }
            }
            else if (layer is { IsDisplayed: true, IsPlottable: true })
            {
                content = content.Union(e.Bounds);
            }

            items.Add(new PlotPaperEntity(e));
        }

        var warnings = ImmutableArray.CreateBuilder<string>();
        if (items.Count == 0)
        {
            warnings.Add($"Layout '{layout.Name}' is empty.");
        }

        if (!content.IsEmpty && !printable.Inflate(PaperToleranceMm).Contains(content))
        {
            warnings.Add($"Part of layout '{layout.Name}' lies outside the printable area (inside the margins) and is cut off.");
        }

        return new PlotPlan(page.PageWidth, page.PageHeight, printable, items.ToImmutable(), warnings.ToImmutable(), "1:1 (layout)", profile, state)
        {
            Title = layout.Name,
        };
    }

    private static Bounds2 Intersect(Bounds2 a, Bounds2 b) =>
        !a.Intersects(b) ? Bounds2.Empty
        : new(Math.Max(a.MinX, b.MinX), Math.Max(a.MinY, b.MinY), Math.Min(a.MaxX, b.MaxX), Math.Min(a.MaxY, b.MaxY));
}
