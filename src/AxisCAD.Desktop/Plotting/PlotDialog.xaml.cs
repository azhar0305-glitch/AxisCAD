using System.Collections.Immutable;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Xps;
using AxisCAD.Commands.Input;
using AxisCAD.Geometry;
using AxisCAD.IO.Native;
using AxisCAD.Model;
using AxisCAD.Plotting;
using AxisCAD.Rendering;
using Microsoft.Win32;
using SkiaSharp.Views.Desktop;

namespace AxisCAD.Desktop.Plotting;

internal enum PlotDialogMode
{
    /// <summary>Choose settings and send the plot to a PDF file or a printer.</summary>
    Plot,

    /// <summary>Only the page (paper, orientation, margins, profile); OK returns it.</summary>
    PageSetup,
}

/// <summary>Model-space plot settings remembered per open drawing (model space has no stored page setup).</summary>
internal sealed record ModelPlotOptions(PageSetup Page, PlotArea Area, Bounds2? Window, string Scale, bool Center, Vector2 Offset)
{
    public const string Fit = "Fit";

    public static ModelPlotOptions Default { get; } = new(PageSetup.Default, PlotArea.Extents, null, Fit, true, default);
}

/// <summary>
/// PLOT and PAGESETUP (PRT-01..03): page, area, scale and profile with a live preview drawn from the same
/// <see cref="PlotPlan"/> that the PDF writer and the printer adapter use. Exact scales are never shrunk; every
/// warning the planner reports is shown before output. PDF output runs on a worker and can be cancelled; printer
/// output is reported as queued, not as printed.
/// </summary>
internal sealed partial class PlotDialog : Window
{
    private const string PdfTarget = "PDF file (vector)";

    private readonly DrawingState _state;
    private readonly Layout? _layout;
    private readonly Bounds2? _display;
    private readonly PlotDialogMode _mode;
    private readonly PlotProfileStore _store;
    private readonly string _documentName;
    private readonly List<string> _profileProblems = [];
    private ImmutableArray<PlotProfile> _profiles = [];
    private bool _loading = true;
    private PlotPlan? _plan;
    private CancellationTokenSource? _work;
    private XpsDocumentWriter? _printing;
    private IDisposable? _printResources;

    public PlotDialog(DrawingState state, string documentName, Bounds2? display, ModelPlotOptions model, PlotDialogMode mode, PlotProfileStore store)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(store);
        InitializeComponent();
        WindowFit.ToWorkArea(this);
        _state = state;
        _layout = state.ActiveLayout;
        _display = display;
        _mode = mode;
        _store = store;
        _documentName = documentName;
        Initialize(model);
        _loading = false;
        Rebuild();
        // Keyboard focus starts on the first visible setting (the output choice is hidden in page-setup mode).
        Loaded += (_, _) => MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    /// <summary>Loads attached image files for the plot (D-051); null plots no pictures.</summary>
    public Func<string, PlotRaster?>? Images { get; init; }

    /// <summary>The page as last edited (also after plotting, so the next plot starts from it).</summary>
    public PageSetup? ResultPage { get; private set; }

    /// <summary>Model-space settings as last edited (model plots only).</summary>
    public ModelPlotOptions? ResultModel { get; private set; }

    /// <summary>What was done, for the main window's status bar.</summary>
    public string? ResultMessage { get; private set; }

    /// <summary>The current plan (null when the settings are invalid); for tests and automation.</summary>
    public PlotPlan? Plan => _plan;

    private bool IsModel => _layout is null;

    private LengthUnit Units => _state.Units;

    // ---------------------------------------------------------------- set up

    private void Initialize(ModelPlotOptions model)
    {
        var page = _layout?.Page ?? model.Page;
        if (_mode == PlotDialogMode.PageSetup)
        {
            Title = _layout is { } l ? $"Page setup — {l.Name}" : "Page setup — Model";
            OutputSection.Visibility = Visibility.Collapsed;
            ModelSection.Visibility = Visibility.Collapsed;
            PrimaryButton.Content = "OK";
            PrimaryButton.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, "OK");
            SpaceText.Text = _layout is { } layout
                ? $"Layout '{layout.Name}': the page is saved with the drawing (undo restores the previous page)."
                : "Model space: these page settings are used by PLOT for this drawing while it is open; they are not saved in the file.";
        }
        else
        {
            Title = _layout is { } l ? $"Plot — {l.Name}" : "Plot — Model";
            ModelSection.Visibility = IsModel ? Visibility.Visible : Visibility.Collapsed;
            SpaceText.Text = _layout is { } layout
                ? $"Layout '{layout.Name}' plots at 1:1 on its own page; each viewport carries its model scale. A page changed here is saved to the layout's page setup when the plot is made."
                : "Model space.";
            TargetCombo.Items.Add(PdfTarget);
            foreach (var name in PrinterOutput.PrinterNames(out var defaultName))
            {
                TargetCombo.Items.Add(new ComboBoxItem { Content = name == defaultName ? $"{name} (default printer)" : name, Tag = name });
            }

            TargetCombo.SelectedIndex = 0;
        }

        foreach (var paper in PaperSize.Standard)
        {
            PaperCombo.Items.Add(new ComboBoxItem { Content = paper.ToString(), Tag = paper });
        }

        PaperCombo.Items.Add(new ComboBoxItem { Content = "Custom size", Tag = null });
        var standard = PaperSize.FindStandard(page.Paper.Name);
        PaperCombo.SelectedIndex = standard is null ? PaperCombo.Items.Count - 1 : PaperSize.Standard.IndexOf(standard);
        PaperWidthBox.Text = Num(page.Paper.WidthMm);
        PaperHeightBox.Text = Num(page.Paper.HeightMm);
        (page.Orientation == PaperOrientation.Landscape ? LandscapeRadio : PortraitRadio).IsChecked = true;
        MarginLeftBox.Text = Num(page.Margins.Left);
        MarginBottomBox.Text = Num(page.Margins.Bottom);
        MarginRightBox.Text = Num(page.Margins.Right);
        MarginTopBox.Text = Num(page.Margins.Top);

        AreaCombo.SelectedIndex = model.Area switch { PlotArea.Display => 1, PlotArea.Window => 2, _ => 0 };
        if (model.Area == PlotArea.Display && _display is null)
        {
            AreaCombo.SelectedIndex = 0;
        }

        var window = model.Window ?? _display ?? PlotPlanner.PlottableModelExtents(_state);
        if (!window.IsEmpty)
        {
            WindowX1Box.Text = Num(window.MinX);
            WindowY1Box.Text = Num(window.MinY);
            WindowX2Box.Text = Num(window.MaxX);
            WindowY2Box.Text = Num(window.MaxY);
        }

        ScaleCombo.Items.Add(ModelPlotOptions.Fit);
        foreach (var n in DrawingScale.CommonDenominators.Where(d => Units is LengthUnit.Inch or LengthUnit.Foot || d is not (12 or 16 or 24 or 48 or 96 or 192)))
        {
            ScaleCombo.Items.Add(string.Create(CultureInfo.InvariantCulture, $"1:{n}"));
        }

        if (Units is LengthUnit.Inch or LengthUnit.Foot)
        {
            foreach (var s in new[] { "1/8\"=1'-0\"", "1/4\"=1'-0\"", "1/2\"=1'-0\"", "1\"=1'-0\"" })
            {
                ScaleCombo.Items.Add(s);
            }
        }

        ScaleCombo.Text = model.Scale;
        ScaleCombo.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler(OnSettingChanged));
        CenterCheck.IsChecked = model.Center;
        OffsetXBox.Text = Num(model.Offset.X);
        OffsetYBox.Text = Num(model.Offset.Y);
        LoadProfiles(page.PlotProfile);
    }

    private void LoadProfiles(string select)
    {
        _profileProblems.Clear();
        _profiles = _store.List(_profileProblems);
        ProfileCombo.Items.Clear();
        foreach (var p in _profiles)
        {
            ProfileCombo.Items.Add(new ComboBoxItem { Content = p.IsBuiltIn ? $"{p.Name} (built-in)" : p.Name, Tag = p });
        }

        var index = _profiles.IndexOf(_profiles.FirstOrDefault(p => string.Equals(p.Name, select, StringComparison.OrdinalIgnoreCase))!);
        if (index < 0)
        {
            _profileProblems.Insert(0, $"The page names plot profile '{select}', which does not exist on this computer; Color is used instead.");
            index = 0;
        }

        ProfileCombo.SelectedIndex = index;
        ProfileNote.Text = string.Join("\n", _profileProblems.Prepend($"Profiles are stored in {_store.Directory}."));
    }

    private static string Num(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    // ---------------------------------------------------------------- read settings

    private void OnSettingChanged(object sender, RoutedEventArgs e) => Rebuild();

    private void Rebuild()
    {
        if (_loading)
        {
            return;
        }

        var custom = PaperCombo.SelectedItem is ComboBoxItem { Tag: null };
        PaperWidthBox.IsEnabled = custom;
        PaperHeightBox.IsEnabled = custom;
        if (!custom && PaperCombo.SelectedItem is ComboBoxItem { Tag: PaperSize paper })
        {
            PaperWidthBox.Text = Num(paper.WidthMm);
            PaperHeightBox.Text = Num(paper.HeightMm);
        }

        WindowGrid.IsEnabled = AreaCombo.SelectedIndex == 2;
        OffsetGrid.IsEnabled = CenterCheck.IsChecked != true;

        _plan = null;
        ErrorText.Text = string.Empty;
        WarningsText.Text = string.Empty;
        var pageError = ReadPage(out var page);
        ResultPage = pageError is null ? page : ResultPage;
        string? error = pageError;
        PlotSettings? settings = null;
        if (error is null)
        {
            error = ReadSettings(page!, out settings);
        }

        var profile = (ProfileCombo.SelectedItem as ComboBoxItem)?.Tag as PlotProfile ?? PlotProfile.ColorProfile;
        if (error is null)
        {
            try
            {
                _plan = PlotPlanner.Create(_state, settings!, profile) with { Images = Images };
            }
            catch (PlotException ex)
            {
                error = ex.Message;
            }
            catch (InvalidOperationException ex)
            {
                error = ex.Message;
            }
        }

        if (error is not null)
        {
            ErrorText.Text = error;
        }

        if (_plan is { } plan)
        {
            WarningsText.Text = string.Join("\n", plan.Warnings.Select(w => "⚠ " + w));
        }

        PrimaryButton.IsEnabled = _work is null && _printing is null
            && (_mode == PlotDialogMode.PageSetup ? pageError is null : _plan is not null);
        RefreshPrimary();
        SummaryText.Text = Summary(page, profile);
        Preview.InvalidateVisual();
    }

    private string? ReadPage(out PageSetup? page)
    {
        page = null;
        PaperSize paper;
        if (PaperCombo.SelectedItem is ComboBoxItem { Tag: PaperSize standard })
        {
            paper = standard;
        }
        else
        {
            if (!TryMm(PaperWidthBox.Text, "Paper width", out var w, out var e1))
            {
                return e1;
            }

            if (!TryMm(PaperHeightBox.Text, "Paper height", out var h, out var e2))
            {
                return e2;
            }

            paper = PaperSize.Custom(w, h);
        }

        double[] margins = new double[4];
        var boxes = new[] { (MarginLeftBox, "Left margin"), (MarginBottomBox, "Bottom margin"), (MarginRightBox, "Right margin"), (MarginTopBox, "Top margin") };
        for (var i = 0; i < 4; i++)
        {
            if (!TryMm(boxes[i].Item1.Text, boxes[i].Item2, out margins[i], out var e))
            {
                return e;
            }
        }

        var profile = ((ProfileCombo.SelectedItem as ComboBoxItem)?.Tag as PlotProfile)?.Name ?? PageSetup.DefaultProfile;
        var candidate = new PageSetup(paper, LandscapeRadio.IsChecked == true ? PaperOrientation.Landscape : PaperOrientation.Portrait,
            new PaperMargins(margins[0], margins[1], margins[2], margins[3]), profile);
        if (candidate.Validate() is { } error)
        {
            return error;
        }

        page = candidate;
        return null;
    }

    private string? ReadSettings(PageSetup page, out PlotSettings? settings)
    {
        settings = null;
        if (!IsModel)
        {
            settings = new PlotSettings { Page = page, Area = PlotArea.Layout, Layout = _layout!.Id };
            return null;
        }

        var area = AreaCombo.SelectedIndex switch { 1 => PlotArea.Display, 2 => PlotArea.Window, _ => PlotArea.Extents };
        Bounds2? window = null;
        if (area == PlotArea.Display)
        {
            window = _display;
            if (window is null)
            {
                return "The canvas view is not available; choose Extents or Window.";
            }
        }
        else if (area == PlotArea.Window)
        {
            var values = new double[4];
            var boxes = new[] { WindowX1Box, WindowY1Box, WindowX2Box, WindowY2Box };
            for (var i = 0; i < 4; i++)
            {
                var r = InputParser.ParseLength(boxes[i].Text, Units);
                if (!r.Success)
                {
                    return "Window corner: " + r.Error;
                }

                values[i] = r.Value;
            }

            window = Bounds2.FromPoints(new Point2(values[0], values[1]), new Point2(values[2], values[3]));
        }

        double? paperPerUnit = null;
        var scaleText = ScaleCombo.Text.Trim();
        if (!string.Equals(scaleText, ModelPlotOptions.Fit, StringComparison.OrdinalIgnoreCase))
        {
            if (!DrawingScale.TryParse(scaleText, Units, out var s, out var scaleError))
            {
                return scaleError;
            }

            paperPerUnit = s;
        }

        var offset = default(Vector2);
        var center = CenterCheck.IsChecked == true;
        if (!center)
        {
            if (!TryNumber(OffsetXBox.Text, "Offset X", out var ox, out var e1))
            {
                return e1;
            }

            if (!TryNumber(OffsetYBox.Text, "Offset Y", out var oy, out var e2))
            {
                return e2;
            }

            offset = new Vector2(ox, oy);
        }

        settings = new PlotSettings { Page = page, Area = area, Window = window, PaperPerUnit = paperPerUnit, Center = center, Offset = offset };
        ResultModel = new ModelPlotOptions(page, area, area == PlotArea.Window ? window : ResultModel?.Window,
            paperPerUnit is null ? ModelPlotOptions.Fit : scaleText, center, offset);
        return null;
    }

    private static bool TryMm(string text, string what, out double value, out string? error)
    {
        if (!TryNumber(text, what, out value, out error))
        {
            return false;
        }

        if (value < 0)
        {
            error = $"{what} cannot be negative.";
            return false;
        }

        return true;
    }

    private static bool TryNumber(string text, string what, out double value, out string? error)
    {
        var r = InputParser.ParseNumber(text);
        value = r.Value;
        error = r.Success ? null : $"{what}: {r.Error}";
        return r.Success;
    }

    private string Summary(PageSetup? page, PlotProfile profile)
    {
        if (page is null)
        {
            return string.Empty;
        }

        var target = _mode == PlotDialogMode.PageSetup ? string.Empty : $" · Output: {PrinterName ?? PdfTarget}";
        var p = page.PrintableBounds;
        var scale = _plan?.ScaleText ?? "—";
        return string.Create(CultureInfo.InvariantCulture,
            $"Paper {page.Paper.Name}, {page.PageWidth:0.#} × {page.PageHeight:0.#} mm {page.Orientation.ToString().ToLowerInvariant()} · printable {p.Width:0.#} × {p.Height:0.#} mm · scale {scale} · profile {profile.Name}{target}");
    }

    private string? PrinterName => (TargetCombo.SelectedItem as ComboBoxItem)?.Tag as string;

    private void RefreshPrimary()
    {
        if (_mode == PlotDialogMode.Plot)
        {
            PrimaryButton.Content = PrinterName is null ? "Save PDF…" : "Print…";
        }
    }

    // ---------------------------------------------------------------- preview

    private void OnPaintPreview(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        if (_plan is not { } plan)
        {
            canvas.Clear(new SkiaSharp.SKColor(0x6B, 0x6F, 0x76));
            return;
        }

        try
        {
            PlotPreview.Render(canvas, e.Info.Width, e.Info.Height, plan);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException)
        {
            AppLog.Write("plot-preview-failed", ex);
            ErrorText.Text = "The preview could not be drawn: " + ex.Message;
        }
    }

    // ---------------------------------------------------------------- output

    private void OnPrimary(object sender, RoutedEventArgs e)
    {
        if (_mode == PlotDialogMode.PageSetup)
        {
            if (ResultPage is not null && ReadPage(out _) is null)
            {
                DialogResult = true;
            }

            return;
        }

        if (_plan is not { } plan)
        {
            return;
        }

        if (PrinterName is { } printer)
        {
            Print(plan, printer);
        }
        else
        {
            SavePdf(plan);
        }
    }

    private async void SavePdf(PlotPlan plan)
    {
        var dialog = new SaveFileDialog
        {
            Filter = "PDF document (*.pdf)|*.pdf",
            DefaultExt = ".pdf",
            AddExtension = true,
            OverwritePrompt = true, // replacing an existing PDF needs the user's confirmation
            FileName = $"{_documentName}-{plan.Title}",
            Title = "Save plot as PDF",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var path = dialog.FileName;
        using var cancel = new CancellationTokenSource();
        _work = cancel;
        SetBusy($"Writing {Path.GetFileName(path)}… (Stop cancels; the file is only written once the PDF is complete)");
        try
        {
            var bytes = await Task.Run(() => PdfPlotWriter.Write([plan], cancel.Token), cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            await Task.Run(() => AtomicFileWriter.WriteAllBytes(path, bytes), CancellationToken.None);
            AppLog.Write(string.Create(CultureInfo.InvariantCulture, $"plot-pdf pages=1 bytes={bytes.Length} page={plan.PageWidthMm:0.##}x{plan.PageHeightMm:0.##}"));
            ResultMessage = $"Saved {Path.GetFileName(path)}: 1 page, {plan.PageDescription}, scale {plan.ScaleText}.";
            _work = null;
            DialogResult = true;
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "PDF cancelled; no file was written.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlotException)
        {
            AppLog.Write("plot-pdf-failed", ex);
            ErrorText.Text = $"The PDF was not saved: {ex.Message} Any existing file was left unchanged.";
            StatusText.Text = string.Empty;
        }
        finally
        {
            _work = null;
            if (IsLoaded && DialogResult != true)
            {
                ClearBusy();
            }
        }
    }

    private void Print(PlotPlan plan, string printerName)
    {
        LocalPrintServer? server = null;
        PrintQueue? queue = null;
        try
        {
            server = new LocalPrintServer();
            queue = FindQueue(server, printerName);
            if (queue is null)
            {
                ErrorText.Text = $"The printer '{printerName}' is no longer available.";
                server.Dispose();
                return;
            }

            var dialog = new PrintDialog
            {
                PrintQueue = queue,
                PrintTicket = PrinterOutput.TicketFor(queue, plan),
                UserPageRangeEnabled = false,
            };
            if (dialog.ShowDialog() != true)
            {
                StatusText.Text = "Printing cancelled; nothing was sent.";
                Dispose();
                return;
            }

            var problems = PrinterOutput.Check(dialog.PrintQueue, dialog.PrintTicket, plan);
            if (problems.Count > 0)
            {
                var answer = MessageBox.Show(this,
                    string.Join("\n\n", problems) + "\n\nSend the plot to the printer anyway?",
                    "Print", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes)
                {
                    StatusText.Text = "Printing cancelled; nothing was sent.";
                    Dispose();
                    return;
                }
            }

            var document = WpfPlotTarget.CreateDocument([plan]);
            var target = dialog.PrintQueue.FullName;
            _printResources = new PrintResources(queue, server);
            SetBusy($"Sending the plot to {target}… (Stop cancels)");
            _printing = PrinterOutput.Submit(dialog.PrintQueue, dialog.PrintTicket, document, (cancelled, error) =>
            {
                _printing = null;
                _printResources?.Dispose();
                _printResources = null;
                if (error is not null)
                {
                    AppLog.Write("plot-print-failed", error);
                    ErrorText.Text = $"The plot could not be sent to {target}: {error.Message}";
                    ClearBusy();
                }
                else if (cancelled)
                {
                    StatusText.Text = "Printing cancelled. Pages already handed to Windows may still print; check the print queue.";
                    ClearBusy();
                }
                else
                {
                    AppLog.Write(string.Create(CultureInfo.InvariantCulture, $"plot-print queued pages=1 page={plan.PageWidthMm:0.##}x{plan.PageHeightMm:0.##}"));
                    ResultMessage = $"Plot sent to the {target} print queue ({plan.PageDescription}, scale {plan.ScaleText}). Windows and the printer complete the job; check the printed sheet.";
                    DialogResult = true;
                }
            });
            queue = null; // owned by _printResources now
            server = null;
        }
        catch (Exception ex) when (ex is PrintSystemException or PrintQueueException or InvalidOperationException or PlotException)
        {
            AppLog.Write("plot-print-failed", ex);
            ErrorText.Text = "The plot could not be sent to the printer: " + ex.Message;
            _printResources?.Dispose();
            _printResources = null;
            _printing = null;
            ClearBusy();
        }
        finally
        {
            if (_printResources is null)
            {
                Dispose();
            }
        }

        void Dispose()
        {
            queue?.Dispose();
            server?.Dispose();
            queue = null;
            server = null;
        }
    }

    private static PrintQueue? FindQueue(LocalPrintServer server, string fullName)
    {
        PrintQueue? found = null;
        foreach (var q in server.GetPrintQueues([EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections]))
        {
            if (found is null && string.Equals(q.FullName, fullName, StringComparison.OrdinalIgnoreCase))
            {
                found = q;
            }
            else
            {
                q.Dispose();
            }
        }

        return found;
    }

    private sealed class PrintResources(PrintQueue queue, PrintServer server) : IDisposable
    {
        public void Dispose()
        {
            queue.Dispose();
            server.Dispose();
        }
    }

    private void SetBusy(string status)
    {
        Busy.Visibility = Visibility.Visible;
        StatusText.Text = status;
        ErrorText.Text = string.Empty;
        SettingsPanel.IsEnabled = false;
        PrimaryButton.IsEnabled = false;
        CloseButton.Content = "Stop";
        CloseButton.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, "Stop");
    }

    private void ClearBusy()
    {
        Busy.Visibility = Visibility.Collapsed;
        SettingsPanel.IsEnabled = true;
        CloseButton.Content = "Cancel";
        CloseButton.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, "Cancel");
        Rebuild();
    }

    /// <summary>Stops running output first; closes only when nothing is running.</summary>
    private bool StopWork()
    {
        if (_work is { } work)
        {
            work.Cancel();
            StatusText.Text = "Stopping…";
            return true;
        }

        if (_printing is { } printing)
        {
            printing.CancelAsync();
            StatusText.Text = "Stopping…";
            return true;
        }

        return false;
    }

    // Cancel and Esc (IsCancel) arrive here too: a running plot is stopped and the dialog stays open showing the outcome;
    // with nothing running the dialog closes.
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (StopWork())
        {
            e.Cancel = true; // closes after the worker has stopped and nothing half-written remains
        }
    }

    private void OnEditProfile(object sender, RoutedEventArgs e)
    {
        var current = (ProfileCombo.SelectedItem as ComboBoxItem)?.Tag as PlotProfile ?? PlotProfile.ColorProfile;
        var dialog = new PlotProfileDialog(current, _store) { Owner = this };
        dialog.ShowDialog();
        _loading = true;
        LoadProfiles(dialog.SelectedName ?? current.Name);
        _loading = false;
        Rebuild();
    }
}
