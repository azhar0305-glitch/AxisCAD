using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using AxisCAD.Desktop.Plotting;
using AxisCAD.Geometry;
using AxisCAD.Model;
using AxisCAD.Plotting;
using AxisCAD.Rendering;

namespace AxisCAD.Desktop;

/// <summary>
/// Model/layout tabs (PRT-02), one remembered view per space, and the PLOT and PAGESETUP dialogs (PRT-01..03).
/// Switching space is a view choice (no undo entry); creating, renaming, deleting and page changes are transactions.
/// </summary>
public partial class MainWindow
{
    private readonly PlotProfileStore _plotProfiles = new(PlotProfileStore.DefaultDirectory);
    private LayoutId? _viewSpace; // the space _view belongs to

    private void RegisterLayoutCommands()
    {
        _registry.Register(new Commands.CommandDescriptor("PUBLISH", ["PUB"], "Plot several sheets, of this and other drawings, into one PDF", () => new UiActionCommand("PUBLISH", ShowPublishDialog), Repeatable: false));
        _registry.Register(new Commands.CommandDescriptor("PLOT", ["PRINT"], "Plot the current space to a PDF file or a printer", () => new UiActionCommand("PLOT", () => ShowPlotDialog(PlotDialogMode.Plot)), Repeatable: false));
        _registry.Register(new Commands.CommandDescriptor("PAGESETUP", [], "Paper, orientation, margins and plot profile of the current space", () => new UiActionCommand("PAGESETUP", () => ShowPlotDialog(PlotDialogMode.PageSetup)), Repeatable: false));
    }

    private static Guid SpaceKey(LayoutId? id) => id is { } l ? l.Value : Guid.Empty;

    /// <summary>Keeps the view in step with the document's active space (tab click, LAYOUT, undo or redo).</summary>
    private void SyncViewSpace()
    {
        var space = _document.State.ActiveLayoutId;
        if (space == _viewSpace)
        {
            return;
        }

        var session = _active!;
        session.SpaceViews[SpaceKey(_viewSpace)] = _view;
        _viewSpace = space;
        _viewHistory.Clear();
        CancelWindowSelection();
        if (session.SpaceViews.TryGetValue(SpaceKey(space), out var remembered))
        {
            _view = remembered.WithViewport(_view.Width, _view.Height);
        }
        else
        {
            FitSpace();
        }

        RefreshZoomText();
    }

    /// <summary>Fits the whole sheet (layouts) or the model extents.</summary>
    private void FitSpace()
    {
        var state = _document.State;
        if (state.ActiveLayout is { } layout)
        {
            _view = _view.Fit(layout.Page.PageBounds.Union(state.Extents), 0.05, CommandOverlayHeight);
        }
        else if (state.Extents.IsEmpty)
        {
            FitDefaultArea();
        }
        else
        {
            _view = _view.Fit(state.Extents, 0.05, CommandOverlayHeight);
        }
    }

    private void SwitchSpace(LayoutId? id)
    {
        if (id == _document.State.ActiveLayoutId)
        {
            return;
        }

        CancelWindowSelection();
        if (_engine.Active is { } running && running is not UiActionCommand)
        {
            _engine.Cancel();
            AppendHistory($"{running.Name} cancelled: switched space.");
        }

        Selection.Clear();
        _document.SetActiveLayout(id);
        var name = _document.State.ActiveLayout?.Name ?? Layout.ModelName;
        SetStatus(id is null ? "Model space." : $"Layout '{name}' (paper millimetres).");
    }

    private bool CommitLayoutEdit(string description, Func<DrawingState, DrawingState> change)
    {
        _engine.Cancel();
        try
        {
            using var tx = _document.BeginTransaction(description);
            tx.Update(change);
            tx.Commit();
            return true;
        }
        catch (TransactionException ex)
        {
            SetStatus(ex.Message, error: true);
            return false;
        }
    }

    private void NewLayout()
    {
        var id = LayoutId.New();
        var name = LayoutEdits.NextName(_document.State);
        if (CommitLayoutEdit("New layout", s => LayoutEdits.Create(s, id, name, PageSetup.Default)))
        {
            SwitchSpace(id);
            SetStatus($"Layout '{name}' created (A3 landscape). MVIEW adds a viewport; PAGESETUP changes the paper; PLOT prints it.");
        }
    }

    private void RenameLayout(Layout layout)
    {
        var dialog = new TextInputDialog("Rename layout", "Layout name", layout.Name, null,
            validate: v => Layout.ValidateName(v) ?? (_document.State.FindLayout(v) is { } other && other.Id != layout.Id ? $"A layout named '{other.Name}' already exists." : null))
        { Owner = this };
        if (dialog.ShowDialog() == true && dialog.Value != layout.Name
            && CommitLayoutEdit("Rename layout", s => LayoutEdits.Rename(s, layout.Id, dialog.Value)))
        {
            SetStatus($"Layout '{layout.Name}' renamed to '{dialog.Value}'.");
        }
    }

    private void DeleteLayout(Layout layout)
    {
        var answer = MessageBox.Show(this,
            $"Delete layout '{layout.Name}' and the {layout.PaperOrder.Count} object(s) on it (viewports, title block, notes)?\n\nModel space is not affected. Undo restores the layout.",
            "Delete layout", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer == MessageBoxResult.Yes && CommitLayoutEdit("Delete layout", s => LayoutEdits.Delete(s, layout.Id)))
        {
            SetStatus($"Layout '{layout.Name}' deleted. Undo restores it.");
        }
    }

    private void MoveLayout(Layout layout, int step)
    {
        var index = _document.State.Layouts.IndexOf(layout) + step;
        if (index >= 0 && index < _document.State.Layouts.Count)
        {
            CommitLayoutEdit("Move layout", s => LayoutEdits.Move(s, layout.Id, index));
        }
    }

    private void RebuildLayoutTabs()
    {
        RefreshViewLabel();
        LayoutTabs.Children.Clear();
        var state = _document.State;
        LayoutTabs.Children.Add(SpaceTab(Layout.ModelName, null, state.ActiveLayoutId is null));
        foreach (var layout in state.Layouts)
        {
            LayoutTabs.Children.Add(SpaceTab(layout.Name, layout, state.ActiveLayoutId == layout.Id));
        }

        var add = new Button
        {
            Style = (Style)FindResource("TabButton"),
            Content = "+",
            ToolTip = "New layout (paper space sheet with page setup)",
            Margin = new Thickness(4, 0, 0, 0),
        };
        AutomationProperties.SetName(add, "New layout");
        add.Click += (_, _) =>
        {
            NewLayout();
            Canvas.Focus();
        };
        LayoutTabs.Children.Add(add);
    }

    private Border SpaceTab(string name, Layout? layout, bool active)
    {
        var button = new Button
        {
            Style = (Style)FindResource("TabButton"),
            Content = name,
            FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
            ToolTip = layout is null
                ? "Model space: the drawing at full size in its units"
                : $"Layout {layout.Name}: {layout.Page.Paper.Name} {layout.Page.Orientation.ToString().ToLowerInvariant()}. Right-click for page setup, plot, rename, delete.",
        };
        AutomationProperties.SetName(button, $"{(layout is null ? "Model space tab" : $"Layout tab {name}")}{(active ? ", active" : string.Empty)}");
        button.Click += (_, _) =>
        {
            SwitchSpace(layout?.Id);
            Canvas.Focus();
        };

        var menu = new ContextMenu();
        menu.Items.Add(MenuItem("Page setup…", () => { SwitchSpace(layout?.Id); ShowPlotDialog(PlotDialogMode.PageSetup); }));
        menu.Items.Add(MenuItem("Plot…", () => { SwitchSpace(layout?.Id); ShowPlotDialog(PlotDialogMode.Plot); }));
        if (layout is not null)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuItem("Rename…", () => RenameLayout(layout)));
            menu.Items.Add(MenuItem("Move left", () => MoveLayout(layout, -1)));
            menu.Items.Add(MenuItem("Move right", () => MoveLayout(layout, 1)));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuItem("Delete…", () => DeleteLayout(layout)));
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem("New layout", NewLayout));
        button.ContextMenu = menu;

        var tab = new Border
        {
            BorderThickness = new Thickness(1, 0, 1, 1),
            CornerRadius = new CornerRadius(0, 0, 4, 4),
            Margin = new Thickness(0, 0, 2, 0),
            Padding = new Thickness(4, 0, 4, 0),
            Child = button,
        };
        tab.SetResourceReference(Border.BackgroundProperty, active ? "CanvasBrush" : "PanelBrush");
        tab.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        return tab;
    }

    private static MenuItem MenuItem(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    /// <summary>The model rectangle the canvas shows (for "Display" plots); null in paper space.</summary>
    private Bounds2? DisplayedModelArea() =>
        _document.State.IsPaperSpace || _view.Width < 1
            ? null
            : Bounds2.FromPoints(_view.ScreenToWorld(new ScreenPoint(0, 0)), _view.ScreenToWorld(new ScreenPoint(_view.Width, _view.Height)));

    /// <summary>PUBLISH: the sheets of this drawing (and of drawings added in the dialog) into one PDF.</summary>
    private void ShowPublishDialog()
    {
        var session = _active!;
        var dialog = new PublishDialog(session.Name, _document.State, DrawingFolder(session), session.ModelPlot.Page, _plotProfiles,
            file => ReadReference(file, null, [])) { Owner = this };
        dialog.ShowDialog();
        if (dialog.Written is { } written)
        {
            AppendHistory($"Published to {written}.");
        }
    }

    private void ShowPlotDialog(PlotDialogMode mode)
    {
        var session = _active!;
        var layout = _document.State.ActiveLayout;
        var dialog = new PlotDialog(_document.State, session.Name, DisplayedModelArea(), session.ModelPlot, mode, _plotProfiles) { Owner = this, Images = _images.Raster };
        var done = dialog.ShowDialog() == true;
        if (layout is null)
        {
            // Model space settings live with the open drawing; they are not part of the file.
            if (dialog.ResultModel is { } model)
            {
                session.ModelPlot = model;
            }
            else if (dialog.ResultPage is { } page && (done || mode == PlotDialogMode.Plot))
            {
                session.ModelPlot = session.ModelPlot with { Page = page };
            }
        }
        else if (done && dialog.ResultPage is { } page && page != layout.Page)
        {
            CommitLayoutEdit("Page setup", s => LayoutEdits.SetPage(s, layout.Id, page));
        }

        if (dialog.ResultMessage is { } message)
        {
            SetStatus(message);
            AppendHistory(message);
        }
        else if (done && mode == PlotDialogMode.PageSetup)
        {
            SetStatus(layout is null ? "Page setup kept for model plots of this drawing." : $"Page setup of layout '{layout.Name}' updated.");
        }

        InvalidateCanvas();
    }
}
