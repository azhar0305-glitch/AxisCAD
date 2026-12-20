using System.Windows;
using System.Windows.Controls;
using AxisCAD.Commands;
using AxisCAD.Model;

namespace AxisCAD.Desktop;

/// <summary>NEW (D-062): units, print scale, paper and orientation; the summary says what the sheet covers.</summary>
public partial class NewDrawingDialog : Window
{
    private bool _loading = true;

    public NewDrawingDialog(LengthUnit initial)
    {
        InitializeComponent();
        WindowFit.ToWorkArea(this);
        foreach (var paper in PaperSize.Standard)
        {
            PaperBox.Items.Add(new ComboBoxItem { Content = paper.ToString(), Tag = paper });
        }

        PaperBox.SelectedIndex = PaperSize.Standard.IndexOf(PaperSize.A3);
        foreach (ComboBoxItem item in UnitsBox.Items)
        {
            if ((string)item.Tag == initial.ToString())
            {
                UnitsBox.SelectedItem = item;
            }
        }

        if (UnitsBox.SelectedIndex < 0)
        {
            UnitsBox.SelectedIndex = 0;
        }

        _loading = false;
        FillScales();
        Loaded += (_, _) => UnitsBox.Focus();
    }

    /// <summary>The chosen setup (after Create).</summary>
    public DrawingSetup? Setup { get; private set; }

    public LengthUnit SelectedUnits => Enum.Parse<LengthUnit>((string)((ComboBoxItem)UnitsBox.SelectedItem).Tag);

    private void OnUnitsChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading)
        {
            FillScales();
        }
    }

    private void FillScales()
    {
        _loading = true;
        var typed = ScaleBox.Text;
        ScaleBox.Items.Clear();
        foreach (var s in DrawingSetup.ScaleChoices(SelectedUnits))
        {
            ScaleBox.Items.Add(s);
        }

        ScaleBox.Text = string.IsNullOrWhiteSpace(typed) || !DrawingSetup.TryParseScale(typed, SelectedUnits, out _, out _) ? "1:1" : typed;
        _loading = false;
        Refresh();
    }

    private void OnChoiceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading)
        {
            // A picked scale reaches Text only after this event.
            Dispatcher.BeginInvoke(Refresh);
        }
    }

    private void OnScaleTyped(object sender, RoutedEventArgs e) => Refresh();

    /// <summary>Reads the fields; shows the summary or the reason they cannot be used.</summary>
    private DrawingSetup? Refresh()
    {
        if (_loading || PaperBox.SelectedItem is not ComboBoxItem { Tag: PaperSize paper } || OrientationBox.SelectedItem is not ComboBoxItem orientation)
        {
            return null;
        }

        if (!DrawingSetup.TryParseScale(ScaleBox.Text, SelectedUnits, out var scale, out var error))
        {
            ErrorText.Text = error ?? "Enter a scale such as 1:50.";
            ErrorText.Visibility = Visibility.Visible;
            LiveText.Announce(ErrorText);
            SummaryText.Text = string.Empty;
            return null;
        }

        ErrorText.Visibility = Visibility.Collapsed;
        var setup = new DrawingSetup(SelectedUnits, scale, paper, Enum.Parse<PaperOrientation>((string)orientation.Tag));
        SummaryText.Text = setup.Describe() + (scale == 1 ? string.Empty
            : $" Text, dimensions and leaders are sized for printing at {AnnotationScaling.Describe(scale)} (ANNOSCALE changes this later).");
        return setup;
    }

    private void OnCreate(object sender, RoutedEventArgs e)
    {
        if (Refresh() is not { } setup)
        {
            ScaleBox.Focus();
            return;
        }

        Setup = setup;
        DialogResult = true;
    }
}
