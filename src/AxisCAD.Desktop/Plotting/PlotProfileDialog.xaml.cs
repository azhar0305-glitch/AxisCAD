using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AxisCAD.Commands.Input;
using AxisCAD.Plotting;

namespace AxisCAD.Desktop.Plotting;

/// <summary>
/// Edits plot profiles (PRT-03) in AxisCAD's own JSON format. Built-in profiles are read-only templates: saving one
/// under a new name creates a user profile. Every save is validated first and written atomically.
/// </summary>
internal sealed partial class PlotProfileDialog : Window
{
    private readonly PlotProfileStore _store;
    private bool _loading;

    public PlotProfileDialog(PlotProfile initial, PlotProfileStore store)
    {
        ArgumentNullException.ThrowIfNull(initial);
        ArgumentNullException.ThrowIfNull(store);
        InitializeComponent();
        WindowFit.ToWorkArea(this);
        _store = store;
        Reload(initial.Name);
    }

    /// <summary>The profile last saved or selected, for the plot dialog to select.</summary>
    public string? SelectedName { get; private set; }

    /// <summary>Editable pen row; texts are validated on save.</summary>
    public sealed class PenRow
    {
        public string Source { get; set; } = string.Empty;

        public string Output { get; set; } = string.Empty;

        public string Weight { get; set; } = string.Empty;
    }

    private void Reload(string select)
    {
        _loading = true;
        var problems = new List<string>();
        var profiles = _store.List(problems);
        ProfileList.Items.Clear();
        foreach (var p in profiles)
        {
            ProfileList.Items.Add(new ComboBoxItem { Content = p.IsBuiltIn ? $"{p.Name} (built-in)" : p.Name, Tag = p });
        }

        var index = Math.Max(0, profiles.IndexOf(profiles.FirstOrDefault(p => string.Equals(p.Name, select, StringComparison.OrdinalIgnoreCase))!));
        ProfileList.SelectedIndex = index;
        _loading = false;
        Show(profiles[index]);
        StatusText.Text = problems.Count > 0 ? "Not loaded: " + string.Join("; ", problems) : string.Empty;
    }

    private void OnProfileSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && ProfileList.SelectedItem is ComboBoxItem { Tag: PlotProfile p })
        {
            Show(p);
        }
    }

    private void Show(PlotProfile p)
    {
        SelectedName = p.Name;
        NameBox.Text = p.IsBuiltIn ? $"{p.Name} copy" : p.Name;
        ModeCombo.SelectedIndex = (int)p.Mode;
        WeightsCheck.IsChecked = p.PrintLineweights;
        DefaultWeightBox.Text = p.DefaultLineweightMm.ToString("0.###", CultureInfo.InvariantCulture);
        PenGrid.ItemsSource = new ObservableCollection<PenRow>(p.Pens.Select(pen => new PenRow
        {
            Source = pen.Source,
            Output = pen.Output?.ToHex() ?? string.Empty,
            Weight = pen.WeightMm?.ToString("0.###", CultureInfo.InvariantCulture) ?? string.Empty,
        }));
        DeleteButton.IsEnabled = !p.IsBuiltIn;
        ErrorText.Text = string.Empty;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        PenGrid.CommitEdit(DataGridEditingUnit.Row, true);
        ErrorText.Text = string.Empty;
        if (Read(out var profile) is { } error)
        {
            ErrorText.Text = error;
            return;
        }

        try
        {
            var existing = _store.List().FirstOrDefault(p => !p.IsBuiltIn && string.Equals(p.Name, profile!.Name, StringComparison.OrdinalIgnoreCase));
            if (existing is not null && !string.Equals(existing.Name, SelectedName, StringComparison.OrdinalIgnoreCase)
                && MessageBox.Show(this, $"A profile named '{existing.Name}' already exists. Replace it?", "Plot profiles",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                return;
            }

            _store.Save(profile!);
            Reload(profile!.Name);
            StatusText.Text = $"Saved '{profile.Name}'.";
        }
        catch (Exception ex) when (ex is PlotProfileException or IOException or UnauthorizedAccessException)
        {
            AppLog.Write("plot-profile-save-failed", ex);
            ErrorText.Text = "The profile was not saved: " + ex.Message;
        }
    }

    private string? Read(out PlotProfile? profile)
    {
        profile = null;
        var name = NameBox.Text.Trim();
        var weight = InputParser.ParseNumber(DefaultWeightBox.Text);
        if (!weight.Success)
        {
            return "Default weight: " + weight.Error;
        }

        var pens = new List<PenOverride>();
        var row = 0;
        foreach (var r in (PenGrid.ItemsSource as IEnumerable<PenRow>) ?? [])
        {
            row++;
            if (string.IsNullOrWhiteSpace(r.Source) && string.IsNullOrWhiteSpace(r.Output) && string.IsNullOrWhiteSpace(r.Weight))
            {
                continue;
            }

            var source = r.Source.Trim();
            source = string.Equals(source, PenOverride.ForegroundKey, StringComparison.OrdinalIgnoreCase) ? PenOverride.ForegroundKey : source.ToUpperInvariant();
            PlotColor? output = null;
            if (!string.IsNullOrWhiteSpace(r.Output))
            {
                if (!PlotColor.TryParseHex(r.Output.Trim(), out var c))
                {
                    return $"Pen row {row}: '{r.Output.Trim()}' is not a colour; write it as #RRGGBB.";
                }

                output = c;
            }

            double? w = null;
            if (!string.IsNullOrWhiteSpace(r.Weight))
            {
                var parsed = InputParser.ParseNumber(r.Weight);
                if (!parsed.Success)
                {
                    return $"Pen row {row}: {parsed.Error}";
                }

                w = parsed.Value;
            }

            pens.Add(new PenOverride(source, output, w));
        }

        var mode = ModeCombo.SelectedItem is ComboBoxItem { Tag: string tag } ? Enum.Parse<PlotColorMode>(tag) : PlotColorMode.Color;
        var candidate = new PlotProfile(name, mode)
        {
            PrintLineweights = WeightsCheck.IsChecked == true,
            DefaultLineweightMm = weight.Value,
            Pens = [.. pens],
        };
        if (PlotProfile.BuiltIn.Any(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            return $"'{name}' is a built-in profile; choose another name.";
        }

        if (candidate.Validate() is { } error)
        {
            return error;
        }

        profile = candidate;
        return null;
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        if (ProfileList.SelectedItem is not ComboBoxItem { Tag: PlotProfile { IsBuiltIn: false } p })
        {
            return;
        }

        if (MessageBox.Show(this, $"Delete the plot profile '{p.Name}'? Layouts that name it will plot with Color until another is chosen.",
                "Plot profiles", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            _store.Delete(p.Name);
            Reload(PlotProfile.ColorProfile.Name);
            StatusText.Text = $"Deleted '{p.Name}'.";
        }
        catch (Exception ex) when (ex is PlotProfileException or IOException or UnauthorizedAccessException)
        {
            AppLog.Write("plot-profile-delete-failed", ex);
            ErrorText.Text = "The profile was not deleted: " + ex.Message;
        }
    }

}
