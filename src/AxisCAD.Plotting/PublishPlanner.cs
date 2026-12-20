using AxisCAD.Model;

namespace AxisCAD.Plotting;

/// <summary>One page of a batch publish: a layout of a drawing, or its model space (<see cref="Layout"/> null).</summary>
public sealed record PublishSheet(string Drawing, DrawingState State, LayoutId? Layout)
{
    public string SheetName => Layout is { } id ? State.Layouts.First(l => l.Id == id).Name : "Model";

    public string Title => $"{Drawing} – {SheetName}";
}

/// <summary>
/// PUBLISH (D-053): the sheets of one or more drawings plotted into one multi-page PDF. Each layout prints on its own
/// page setup and plot profile; a model sheet prints its extents, fitted, on the model page setup. The plans are made
/// with the same planner as PLOT, so a published page matches a plotted one.
/// </summary>
public static class PublishPlanner
{
    /// <summary>The sheets of a drawing: model space first (when it has something to print), then the layouts in tab order.</summary>
    public static IReadOnlyList<PublishSheet> SheetsOf(string drawing, DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var sheets = new List<PublishSheet>();
        if (!PlotPlanner.PlottableModelExtents(state).IsEmpty)
        {
            sheets.Add(new PublishSheet(drawing, state, null));
        }

        sheets.AddRange(state.Layouts.Select(l => new PublishSheet(drawing, state, l.Id)));
        return sheets;
    }

    /// <summary>
    /// The plan of one sheet. <paramref name="profiles"/> finds a page setup's plot profile by name (the built-in colour
    /// profile when it is missing); <paramref name="modelPage"/> is the page a model sheet uses.
    /// </summary>
    public static PlotPlan Plan(PublishSheet sheet, Func<string, PlotProfile?> profiles, PageSetup modelPage)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(modelPage);
        var page = sheet.Layout is { } id ? sheet.State.Layouts.First(l => l.Id == id).Page : modelPage;
        var settings = sheet.Layout is { } layout
            ? new PlotSettings { Page = page, Area = PlotArea.Layout, Layout = layout }
            : new PlotSettings { Page = page, Area = PlotArea.Extents };
        var profile = profiles(page.PlotProfile) ?? PlotProfile.ColorProfile;
        return PlotPlanner.Create(sheet.State, settings, profile) with { Title = sheet.Title };
    }

    /// <summary>A multi-page PDF of the plans, in order.</summary>
    public static byte[] Write(IReadOnlyList<PlotPlan> plans, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plans);
        if (plans.Count == 0)
        {
            throw new PlotException("There are no sheets to publish.");
        }

        var writer = new PdfPlotWriter();
        for (var i = 0; i < plans.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PlotRenderer.Render(plans[i], writer, cancellationToken);
            progress?.Report(i + 1);
        }

        return writer.ToBytes();
    }
}
