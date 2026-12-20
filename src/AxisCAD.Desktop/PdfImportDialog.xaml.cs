using System.Globalization;
using System.Windows;

namespace AxisCAD.Desktop;

/// <summary>Page and scale for PDFIMPORT (D-042). The scale accepts invariant or local decimal numbers.</summary>
public partial class PdfImportDialog : Window
{
    public PdfImportDialog(string fileName, int pageCount, double scale, bool keepAsBlock)
    {
        InitializeComponent();
        WindowFit.ToWorkArea(this);
        FileText.Text = fileName;
        FileText.ToolTip = fileName;
        for (var i = 1; i <= pageCount; i++)
        {
            PageBox.Items.Add(i.ToString(CultureInfo.InvariantCulture) + " of " + pageCount.ToString(CultureInfo.InvariantCulture));
        }

        PageBox.SelectedIndex = 0;
        PageBox.IsEnabled = pageCount > 1;
        ScaleBox.Text = scale.ToString("0.######", CultureInfo.InvariantCulture);
        BlockBox.IsChecked = keepAsBlock;
        Loaded += (_, _) =>
        {
            ScaleBox.Focus();
            ScaleBox.SelectAll();
        };
    }

    public int Page => PageBox.SelectedIndex + 1;

    public double Scale { get; private set; } = 1;

    public bool KeepAsBlock => BlockBox.IsChecked == true;

    /// <summary>A positive scale denominator from "100", "1:100" or "0.5".</summary>
    public static bool TryParseScale(string text, out double scale)
    {
        var t = text.Trim();
        if (t.StartsWith("1:", StringComparison.Ordinal))
        {
            t = t[2..].Trim();
        }

        return (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out scale)
                || double.TryParse(t, NumberStyles.Float, CultureInfo.CurrentCulture, out scale))
            && double.IsFinite(scale) && scale > 0 && scale <= 1e6;
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (!TryParseScale(ScaleBox.Text, out var scale))
        {
            ErrorText.Text = "Type the scale as a number greater than zero, for example 100 for 1:100.";
            ErrorText.Visibility = Visibility.Visible;
            LiveText.Announce(ErrorText);
            ScaleBox.Focus();
            return;
        }

        Scale = scale;
        DialogResult = true;
    }
}
