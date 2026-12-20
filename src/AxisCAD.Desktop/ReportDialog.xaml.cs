using System.Windows;
using System.Windows.Controls;
using AxisCAD.Model;

namespace AxisCAD.Desktop;

/// <summary>
/// Shows a DXF import or export report and asks the user to accept it (IO-02: lossy conversions need explicit
/// consent). For an import without usable units it also offers a units choice; numbers are never rescaled.
/// </summary>
public partial class ReportDialog : Window
{
    public ReportDialog(string title, string heading, string report, string acceptLabel, LengthUnit? unitsChoice = null)
    {
        InitializeComponent();
        WindowFit.ToWorkArea(this);
        Title = title;
        HeadingText.Text = heading;
        ReportBox.Text = report;
        AcceptButton.Content = acceptLabel;
        if (unitsChoice is { } current)
        {
            UnitsPanel.Visibility = Visibility.Visible;
            foreach (var unit in Enum.GetValues<LengthUnit>())
            {
                UnitsBox.Items.Add(new ComboBoxItem { Content = unit == LengthUnit.Unitless ? "Unitless" : UnitConversion.Abbreviation(unit), Tag = unit });
            }

            UnitsBox.SelectedIndex = (int)current;
        }

        Loaded += (_, _) => AcceptButton.Focus();
    }

    /// <summary>The units chosen in the units box (when shown).</summary>
    public LengthUnit? ChosenUnits => UnitsPanel.Visibility == Visibility.Visible && UnitsBox.SelectedItem is ComboBoxItem { Tag: LengthUnit u } ? u : null;

    private void OnAccept(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(ReportBox.Text);
            CopyButton.Content = "Copied";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            CopyButton.Content = "Clipboard busy";
        }
    }
}
