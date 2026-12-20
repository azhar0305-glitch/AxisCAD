using System.Windows;
using System.Windows.Controls;
using AxisCAD.Model;

namespace AxisCAD.Desktop;

public partial class NewDrawingDialog : Window
{
    public NewDrawingDialog(LengthUnit initial)
    {
        InitializeComponent();
        WindowFit.ToWorkArea(this);
        foreach (ComboBoxItem item in UnitsBox.Items)
        {
            if ((string)item.Tag == initial.ToString())
            {
                UnitsBox.SelectedItem = item;
            }
        }

        Loaded += (_, _) => UnitsBox.Focus();
    }

    public LengthUnit SelectedUnits { get; private set; } = LengthUnit.Millimeter;

    private void OnCreate(object sender, RoutedEventArgs e)
    {
        SelectedUnits = Enum.Parse<LengthUnit>((string)((ComboBoxItem)UnitsBox.SelectedItem).Tag);
        DialogResult = true;
    }
}
