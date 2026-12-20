namespace AxisCAD.Desktop.Tests;

/// <summary>The layers panel keeps three rows of its list in view on short windows (display scaling check).</summary>
public sealed class LayerPanelFitTests
{
    [Fact]
    public void Room_for_three_rows_below_the_fixed_parts() =>
        Assert.Equal(130 + 3 * 24, LayerPanelFit.MinimumHeight(130, 24, 600, 64), 6);

    [Fact]
    public void Before_rows_are_laid_out_an_assumed_row_height_is_used() =>
        Assert.Equal(130 + 3 * LayerPanelFit.FallbackRowHeight, LayerPanelFit.MinimumHeight(130, 0, 600, 64), 6);

    [Fact]
    public void Never_takes_the_space_the_properties_panel_keeps() =>
        Assert.Equal(294 - 64, LayerPanelFit.MinimumHeight(180, 26, 294, 64), 6);

    [Fact]
    public void Inspector_not_laid_out_yet_gives_the_wanted_height() =>
        Assert.Equal(100 + 3 * 20, LayerPanelFit.MinimumHeight(100, 20, 0, 64), 6);

    [Fact]
    public void Never_negative() =>
        Assert.Equal(0, LayerPanelFit.MinimumHeight(100, 20, 40, 64), 6);
}
