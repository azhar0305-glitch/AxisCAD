using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AxisCAD.IO.Native;

namespace AxisCAD.Desktop;

public enum RecoveryChoice
{
    Later,
    Recover,
    Discard,
}

/// <summary>Startup prompt listing drawings autosaved by a session that ended abruptly (NFR-03, scenario F).</summary>
public partial class RecoveryDialog : Window
{
    public RecoveryDialog(IReadOnlyList<RecoveryEntry> entries)
    {
        InitializeComponent();
        WindowFit.ToWorkArea(this);
        foreach (var e in entries)
        {
            var source = e.OriginalPath is null ? "never saved" : e.OriginalPath;
            var when = e.SavedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
            EntryList.Items.Add(new ListBoxItem { Content = $"{e.Name} — autosaved {when} — {source}", Tag = e });
        }

        EntryList.SelectAll();
        EntryList.SelectionChanged += (_, _) => RecoverButton.IsEnabled = DiscardButton.IsEnabled = EntryList.SelectedItems.Count > 0;
        Loaded += (_, _) =>
        {
            Activate();
            RecoverButton.Focus();
        };
    }

    public RecoveryChoice Choice { get; private set; } = RecoveryChoice.Later;

    public IReadOnlyList<RecoveryEntry> Selected =>
        [.. EntryList.SelectedItems.Cast<ListBoxItem>().Select(i => (RecoveryEntry)i.Tag)];

    private void OnRecover(object sender, RoutedEventArgs e)
    {
        Choice = RecoveryChoice.Recover;
        DialogResult = true;
    }

    private void OnDiscard(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this, $"Delete {EntryList.SelectedItems.Count} autosaved drawing(s)? This cannot be undone.",
            "Discard recovery copies", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer == MessageBoxResult.Yes)
        {
            Choice = RecoveryChoice.Discard;
            DialogResult = true;
        }
    }
}
