namespace AxisCAD.Desktop;

/// <summary>
/// How tall the layers panel must be so its list still shows a few rows under the header, the wrapped buttons
/// and the hint. On a short window (high display scaling) these left room for half a row. Pure arithmetic, in DIPs.
/// </summary>
public static class LayerPanelFit
{
    /// <summary>Rows of the layer list kept in view.</summary>
    public const int VisibleRows = 3;

    /// <summary>Row height assumed before the first row has been laid out.</summary>
    public const double FallbackRowHeight = 26;

    /// <summary>
    /// The minimum height for the layers panel: its fixed parts plus <see cref="VisibleRows"/> list rows, but never
    /// more than the inspector can give while the properties panel keeps <paramref name="otherMinimum"/>.
    /// </summary>
    /// <param name="fixedParts">Header, buttons and hint as laid out, margins included.</param>
    /// <param name="rowHeight">Height of one layer row; zero or less uses <see cref="FallbackRowHeight"/>.</param>
    /// <param name="available">Height of the whole inspector; zero or less while it is not laid out.</param>
    /// <param name="otherMinimum">What the properties panel and the splitter keep.</param>
    public static double MinimumHeight(double fixedParts, double rowHeight, double available, double otherMinimum)
    {
        var row = rowHeight > 0 ? rowHeight : FallbackRowHeight;
        var wanted = Math.Max(0, fixedParts) + VisibleRows * row;
        if (available <= 0)
        {
            return wanted;
        }

        return Math.Max(0, Math.Min(wanted, available - otherMinimum));
    }
}
