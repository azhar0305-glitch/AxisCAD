using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using AxisCAD.IO.Native;
using AxisCAD.Model;
using AxisCAD.Plotting;
using AxisCAD.Rendering;
using Microsoft.Win32;

namespace AxisCAD.Desktop.Plotting;

/// <summary>One row of the publish list.</summary>
internal sealed class PublishItem(PublishSheet sheet) : INotifyPropertyChanged
{
    private bool _include = true;

    public event PropertyChangedEventHandler? PropertyChanged;

    public PublishSheet Sheet { get; } = sheet;

    public string Label => Sheet.Title;

    public bool Include
    {
        get => _include;
        set
        {
            _include = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Include)));
        }
    }
}

/// <summary>
/// PUBLISH (D-053): the sheets of the open drawing, plus sheets of other drawings added from files, plotted into one
/// multi-page PDF in a background task that the Cancel button stops. The file is written only when every page is done.
/// </summary>
internal sealed partial class PublishDialog : Window
{
    private readonly ObservableCollection<PublishItem> _items = [];
    private readonly PlotProfileStore _store;
    private readonly PageSetup _modelPage;
    private readonly Dictionary<string, ImageCache> _images = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, (DrawingState? State, string? Problem)> _read;
    private readonly Dictionary<DrawingState, string?> _folders = new(ReferenceEqualityComparer.Instance);
    private CancellationTokenSource? _running;

    /// <param name="folder">The drawing's folder, against which attached images are found; null for a new drawing.</param>
    /// <param name="read">Reads another drawing file with its external references.</param>
    public PublishDialog(string drawing, DrawingState state, string? folder, PageSetup modelPage, PlotProfileStore store,
        Func<string, (DrawingState? State, string? Problem)> read)
    {
        InitializeComponent();
        WindowFit.ToWorkArea(this);
        _store = store;
        _modelPage = modelPage;
        _read = read;
        _folders[state] = folder;
        SheetList.ItemsSource = _items;
        Add(drawing, state);
        StatusText.Text = _items.Count == 0 ? "This drawing has nothing to plot. Add drawings, or draw something first." : $"{_items.Count} sheet(s).";
    }

    /// <summary>The PDF written, when publishing finished.</summary>
    public string? Written { get; private set; }

    private void Add(string drawing, DrawingState state)
    {
        foreach (var sheet in PublishPlanner.SheetsOf(drawing, state))
        {
            _items.Add(new PublishItem(sheet));
        }
    }

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Drawings (*.axcad;*.dxf)|*.axcad;*.dxf", Multiselect = true, CheckFileExists = true, Title = "Add drawings to publish" };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var problems = new List<string>();
        var before = _items.Count;
        foreach (var file in dialog.FileNames)
        {
            var (state, problem) = _read(file);
            if (state is null)
            {
                problems.Add(problem ?? $"{Path.GetFileName(file)} could not be read.");
                continue;
            }

            _folders[state] = Path.GetDirectoryName(file);
            var count = _items.Count;
            Add(Path.GetFileNameWithoutExtension(file), state);
            if (_items.Count == count)
            {
                problems.Add($"{Path.GetFileName(file)} has nothing to plot.");
            }
        }

        StatusText.Text = $"{_items.Count - before} sheet(s) added." + (problems.Count > 0 ? " " + string.Join(" ", problems) : string.Empty);
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (SheetList.SelectedItem is PublishItem item)
        {
            _items.Remove(item);
        }
    }

    private void OnUp(object sender, RoutedEventArgs e) => MoveSelected(-1);

    private void OnDown(object sender, RoutedEventArgs e) => MoveSelected(1);

    private void MoveSelected(int step)
    {
        if (SheetList.SelectedItem is PublishItem item)
        {
            var i = _items.IndexOf(item);
            var j = i + step;
            if (j >= 0 && j < _items.Count)
            {
                _items.Move(i, j);
                SheetList.SelectedItem = item;
            }
        }
    }

    private async void OnPublish(object sender, RoutedEventArgs e)
    {
        var sheets = _items.Where(i => i.Include).Select(i => i.Sheet).ToList();
        if (sheets.Count == 0)
        {
            StatusText.Text = "Tick at least one sheet.";
            return;
        }

        var plans = new List<PlotPlan>();
        foreach (var sheet in sheets)
        {
            try
            {
                plans.Add(PublishPlanner.Plan(sheet, _store.Find, _modelPage) with { Images = ImagesFor(_folders.GetValueOrDefault(sheet.State)).Raster });
            }
            catch (Exception ex) when (ex is PlotException or InvalidOperationException)
            {
                StatusText.Text = $"{sheet.Title}: {ex.Message} Nothing was published.";
                return;
            }
        }

        var save = new SaveFileDialog { Filter = "PDF file (*.pdf)|*.pdf", DefaultExt = ".pdf", AddExtension = true, OverwritePrompt = true, FileName = sheets[0].Drawing, Title = "Publish to PDF" };
        if (save.ShowDialog(this) != true)
        {
            return;
        }

        using var cancel = new CancellationTokenSource();
        _running = cancel;
        SetBusy(true, plans.Count);
        var progress = new Progress<int>(n =>
        {
            Progress.Value = n;
            StatusText.Text = $"Plotting sheet {n} of {plans.Count}… (Cancel stops)";
        });
        try
        {
            var bytes = await Task.Run(() => PublishPlanner.Write(plans, progress, cancel.Token), cancel.Token);
            AtomicFileWriter.Write(save.FileName, stream => stream.Write(bytes));
            Written = save.FileName;
            var warnings = plans.Sum(p => p.Warnings.Length);
            StatusText.Text = $"Published {plans.Count} sheet(s) to {Path.GetFileName(save.FileName)}." + (warnings > 0 ? $" {warnings} plot warning(s): check those sheets with PLOT's preview." : string.Empty);
            AppLog.Write($"publish sheets={plans.Count} warnings={warnings}");
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Publishing cancelled; no file was written.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlotException or InvalidOperationException)
        {
            AppLog.Write("publish-failed", ex);
            StatusText.Text = $"Publishing failed: {ex.Message}";
        }
        finally
        {
            _running = null;
            SetBusy(false, 0);
        }
    }

    private void SetBusy(bool busy, int pages)
    {
        PublishButton.IsEnabled = !busy;
        AddButton.IsEnabled = !busy;
        RemoveButton.IsEnabled = !busy;
        UpButton.IsEnabled = !busy;
        DownButton.IsEnabled = !busy;
        SheetList.IsEnabled = !busy;
        CloseButton.Content = busy ? "Cancel" : "Close";
        Progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        Progress.Maximum = Math.Max(1, pages);
        Progress.Value = 0;
    }

    private void OnClose(object sender, RoutedEventArgs e)
    {
        if (_running is { } running)
        {
            running.Cancel();
            return;
        }

        Close();
    }

    /// <summary>One image cache a folder, so that each drawing's relative image paths resolve against its own folder.</summary>
    private ImageCache ImagesFor(string? folder)
    {
        var key = folder ?? string.Empty;
        if (!_images.TryGetValue(key, out var cache))
        {
            cache = new ImageCache { BaseDirectory = folder };
            _images[key] = cache;
        }

        return cache;
    }

    protected override void OnClosed(EventArgs e)
    {
        foreach (var cache in _images.Values)
        {
            cache.Dispose();
        }

        _images.Clear();
        base.OnClosed(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_running is not null)
        {
            _running.Cancel();
            e.Cancel = true; // the task finishes first, then Close works
        }

        base.OnClosing(e);
    }
}
