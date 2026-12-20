using System.Windows;
using System.Windows.Controls;

namespace AxisCAD.Desktop;

/// <summary>Keeps the layer list usable on short windows: the layers panel's minimum height follows its own layout.</summary>
public partial class MainWindow
{
    private void StartLayerPanelFit()
    {
        SizeChangedEventHandler refit = (_, _) => KeepLayerRowsVisible();
        InspectorGrid.SizeChanged += refit;
        LayerButtons.SizeChanged += refit;
        LayersHint.SizeChanged += refit;
        LayerList.SizeChanged += refit;
    }

    private void KeepLayerRowsVisible()
    {
        var fixedParts = LayersHeader.DesiredSize.Height + LayerButtons.DesiredSize.Height + LayersHint.DesiredSize.Height;
        var rowHeight = LayerList.Items.OfType<ListBoxItem>().Select(item => item.ActualHeight).FirstOrDefault(h => h > 0);
        var otherMinimum = InspectorGrid.RowDefinitions[0].MinHeight + InspectorGrid.RowDefinitions[1].ActualHeight;
        var minimum = LayerPanelFit.MinimumHeight(fixedParts, rowHeight, InspectorGrid.ActualHeight, otherMinimum);
        if (Math.Abs(LayersRow.MinHeight - minimum) > 0.5)
        {
            LayersRow.MinHeight = minimum;
        }
    }
}
