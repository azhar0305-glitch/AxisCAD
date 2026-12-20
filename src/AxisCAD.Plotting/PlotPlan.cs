using System.Collections.Immutable;
using System.Globalization;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Plotting;

/// <summary>What part of the drawing a plot covers.</summary>
public enum PlotArea
{
    /// <summary>Everything in model space.</summary>
    Extents,

    /// <summary>The model area visible in the canvas (given as <see cref="PlotSettings.Window"/>).</summary>
    Display,

    /// <summary>A model-space rectangle (<see cref="PlotSettings.Window"/>).</summary>
    Window,

    /// <summary>A paper-space layout at 1:1 on its own page (<see cref="PlotSettings.Layout"/>).</summary>
    Layout,
}

/// <summary>
/// A plot request. For model plots <see cref="PaperPerUnit"/> is the exact scale (paper mm per drawing unit) or
/// null to fit the area into the printable area. Layout plots always print at 1:1 on the layout's page; their
/// viewports carry the model scales.
/// </summary>
public sealed record PlotSettings
{
    public required PageSetup Page { get; init; }
    public PlotArea Area { get; init; } = PlotArea.Extents;

    /// <summary>Model rectangle for <see cref="PlotArea.Display"/> and <see cref="PlotArea.Window"/>.</summary>
    public Bounds2? Window { get; init; }

    public LayoutId? Layout { get; init; }

    /// <summary>Exact scale in paper mm per drawing unit; null = fit.</summary>
    public double? PaperPerUnit { get; init; }

    /// <summary>Centre the plot area in the printable area; otherwise place its lower-left corner at <see cref="Offset"/>.</summary>
    public bool Center { get; init; } = true;

    /// <summary>Millimetres from the printable area's lower-left corner (when not centred).</summary>
    public Vector2 Offset { get; init; }
}

/// <summary>One drawing step of a page, in order.</summary>
public abstract record PlotItem;

/// <summary>Model space seen through a rectangle on the page: model → paper transform, paper clip, model area to draw.</summary>
public sealed record PlotModelView(Transform2 ModelToPaper, Bounds2 Clip, Bounds2 ModelArea) : PlotItem;

/// <summary>A paper-space object drawn at 1:1 (paper millimetres).</summary>
public sealed record PlotPaperEntity(Entity Entity) : PlotItem;

/// <summary>
/// An immutable plot job for one page (docs/ARCHITECTURE.md IPlotService): physical page size in mm, printable
/// area, ordered items and warnings. Preview, PDF and printer output all draw from the same plan.
/// </summary>
public sealed record PlotPlan(
    double PageWidthMm,
    double PageHeightMm,
    Bounds2 Printable,
    ImmutableArray<PlotItem> Items,
    ImmutableArray<string> Warnings,
    string ScaleText,
    PlotProfile Profile,
    DrawingState State)
{
    /// <summary>Paper mm per drawing unit of a model plot (null for layouts).</summary>
    public double? PaperPerUnit { get; init; }

    /// <summary>n of 1:n actually used by a model plot, when the drawing has physical units.</summary>
    public double? ScaleDenominator { get; init; }

    /// <summary>True when the scale was computed to fit rather than requested exactly.</summary>
    public bool IsFit { get; init; }

    /// <summary>Page or layout name, used for the page title.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>Loads the pixels of an attached image by its stored path (D-051); null or a null result plots no picture.</summary>
    public Func<string, PlotRaster?>? Images { get; init; }

    public string PageDescription => string.Create(CultureInfo.InvariantCulture, $"{PageWidthMm:0.##} × {PageHeightMm:0.##} mm");
}

/// <summary>The plot request cannot be carried out (nothing changed).</summary>
public sealed class PlotException : Exception
{
    public PlotException()
    {
    }

    public PlotException(string message)
        : base(message)
    {
    }

    public PlotException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
