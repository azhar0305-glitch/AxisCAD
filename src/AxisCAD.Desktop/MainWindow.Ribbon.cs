using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using AxisCAD.Commands.Properties;
using AxisCAD.Model;
using WpfPath = System.Windows.Shapes.Path;

namespace AxisCAD.Desktop;

/// <summary>
/// The toolbar (D-039): quick-access buttons, tabs of grouped tools from <see cref="RibbonLayout"/>, the current-layer and
/// colour lists, and the collapse and inspector toggles. All edits still go through the command engine, PropertyEditor
/// or LayerEdits, so every change is one undoable transaction.
/// </summary>
public partial class MainWindow
{
    private const double SmallRowHeight = 24;

    /// <summary>Below this window height (DIP) the toolbar panels hide themselves, leaving the tabs (UI-02).</summary>
    private const double ShortWindowHeight = 540;

    private readonly List<ToggleButton> _toolToggles = [];
    private readonly List<ToggleButton> _inspectorToggles = [];
    private readonly List<ToggleButton> _constraintToggles = [];
    private readonly Dictionary<string, FrameworkElement> _ribbonPages = new(StringComparer.Ordinal);
    private readonly Dictionary<FrameworkElement, List<List<TextBlock>>> _smallLabels = [];
    private Button _undoButton = null!;
    private Button _redoButton = null!;
    private Button _recentButton = null!;
    private ComboBox _layerCombo = null!;
    private ComboBox? _leaderStyleCombo;
    private ComboBox _colorCombo = null!;
    private bool _refreshingRibbon;
    private bool _ribbonCollapsed;
    private bool? _shortWindow;
    private List<List<TextBlock>> _currentLabels = [];

    private void BuildRibbon()
    {
        foreach (var item in RibbonLayout.QuickAccess)
        {
            var button = new Button
            {
                Style = (Style)FindResource("RibbonButton"),
                Padding = new Thickness(5, 3, 5, 3),
                Content = ToolIcon(item.Id, 16),
                ToolTip = item.ToolTip,
                Tag = item.Kind == RibbonItemKind.Action ? null : item.Id,
            };
            AutomationProperties.SetName(button, item.Label);
            if (item.Id == RibbonLayout.RecentAction)
            {
                button.Click += OnRecentButton;
                _recentButton = button;
            }
            else
            {
                button.Click += OnCommandButton;
            }

            if (item.Id == "UNDO") _undoButton = button;
            if (item.Id == "REDO") _redoButton = button;
            QuickAccess.Children.Add(button);
        }

        var first = true;
        var position = 0;
        foreach (var tab in RibbonLayout.Tabs)
        {
            var header = new RibbonTabButton { Style = (Style)FindResource("RibbonTab"), Content = tab.Name, GroupName = "RibbonTabs", IsChecked = first };
            AutomationProperties.SetName(header, $"{tab.Name} tab");
            AutomationProperties.SetPositionInSet(header, ++position);
            AutomationProperties.SetSizeOfSet(header, RibbonLayout.Tabs.Count);
            header.ToolTip = $"Show the {tab.Name} tools";
            var name = tab.Name;
            header.Checked += (_, _) => ShowRibbonPage(name);
            header.Click += (_, _) =>
            {
                if (_ribbonCollapsed) SetRibbonCollapsed(false); // a tab click on a collapsed toolbar opens it again
            };
            RibbonTabs.Children.Add(header);
            _ribbonPages[tab.Name] = BuildRibbonPage(tab);
            first = false;
        }

        ShowRibbonPage(RibbonLayout.Tabs[0].Name);
        RibbonScroll.SizeChanged += (_, e) =>
        {
            // Width only: the sideways scroll bar changes the height, and reacting to that would loop.
            if (e.WidthChanged) UpdateRibbonCompact();
        };
        SetRibbonCollapsed(_preferences.RibbonCollapsed);
        SetInspectorVisible(_preferences.ShowInspector);
    }

    private void ShowRibbonPage(string name)
    {
        RibbonPage.Content = _ribbonPages[name];
        Dispatcher.BeginInvoke(UpdateRibbonCompact, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>
    /// UI-02: when the page is wider than the window, the groups with the most small buttons show only icons, one group at a
    /// time until the page fits (the tooltip and accessible name keep the full label). Each pass starts from all labels shown,
    /// so the result depends only on the width and cannot flip back and forth.
    /// </summary>
    private void UpdateRibbonCompact()
    {
        if (!IsLoaded || RibbonPage.Content is not FrameworkElement page || RibbonScroll.ActualWidth <= 0)
        {
            return;
        }

        var available = RibbonScroll.ActualWidth - RibbonPage.Margin.Left - RibbonPage.Margin.Right;
        var groups = _smallLabels[page];
        foreach (var group in groups)
        {
            SetLabelsVisible(group, true);
        }

        foreach (var group in groups.Where(g => g.Count > 0).OrderByDescending(g => g.Count))
        {
            page.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (page.DesiredSize.Width <= available)
            {
                break;
            }

            SetLabelsVisible(group, false);
        }
    }

    private static void SetLabelsVisible(List<TextBlock> labels, bool visible)
    {
        foreach (var label in labels)
        {
            label.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

            // A direct Measure of the page reuses cached sizes, so mark the path from the label up as needing a new measure.
            for (DependencyObject? e = label; e is not null and not ScrollViewer; e = VisualTreeHelper.GetParent(e))
            {
                (e as UIElement)?.InvalidateMeasure();
            }
        }
    }

    private FrameworkElement BuildRibbonPage(RibbonTab tab)
    {
        var page = new StackPanel { Orientation = Orientation.Horizontal };
        AutomationProperties.SetName(page, $"{tab.Name} tools");
        _currentLabels = [];
        foreach (var group in tab.Groups)
        {
            _currentLabels.Add([]);
            page.Children.Add(BuildGroup(group));
        }

        _smallLabels[page] = _currentLabels;

        return page;
    }

    private Border BuildGroup(RibbonGroup group)
    {
        var body = new StackPanel { Orientation = Orientation.Horizontal, Height = SmallRowHeight * 3 + 6 };
        foreach (var item in group.Items.Where(i => i.Large))
        {
            body.Children.Add(BuildLargeItem(item));
        }

        if (group.Special == RibbonLayout.LayerSpecial)
        {
            body.Children.Insert(0, BuildLayerFields());
        }
        else if (group.Special == RibbonLayout.PropertiesSpecial)
        {
            body.Children.Add(BuildPropertyFields());
        }

        var small = group.Items.Where(i => !i.Large).ToList();
        if (group.Special == RibbonLayout.LeaderSpecial)
        {
            // The style list and the style command share the top row; the other small entries go below it, in
            // columns of two.
            var column = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(2, 3, 2, 0) };
            var top = new StackPanel { Orientation = Orientation.Horizontal };
            top.Children.Add(BuildLeaderStyleField());
            column.Children.Add(top);
            var below = new WrapPanel { Orientation = Orientation.Vertical, Height = SmallRowHeight * 2 };
            column.Children.Add(below);
            foreach (var item in small)
            {
                var control = BuildSmallItem(item);
                if (item.Id == "MLEADERSTYLE")
                {
                    control.Margin = new Thickness(4, 0, 0, 2);
                    top.Children.Add(control);
                }
                else
                {
                    below.Children.Add(control);
                }
            }

            body.Children.Add(column);
            small.Clear();
        }

        if (small.Count > 0)
        {
            // Small entries fill columns of three, top to bottom.
            var columns = new WrapPanel { Orientation = Orientation.Vertical, Height = SmallRowHeight * 3, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 0, 0) };
            foreach (var item in small)
            {
                columns.Children.Add(BuildSmallItem(item));
            }

            body.Children.Add(columns);
        }

        var caption = new TextBlock { Style = (Style)FindResource("RibbonGroupCaption"), Text = group.Caption };
        var stack = new StackPanel();
        stack.Children.Add(body);
        stack.Children.Add(caption);
        var border = new Border { Child = stack, Padding = new Thickness(4, 0, 6, 0), BorderThickness = new Thickness(0, 0, 1, 0), Margin = new Thickness(0, 0, 4, 0) };
        border.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        AutomationProperties.SetName(border, $"{group.Caption} group");
        if (group.Special is null)
        {
            // One Tab stop per group of buttons; the arrow keys move inside it. Groups with lists keep a stop per
            // control, because the arrow keys change a closed list's value (the current layer, the colour).
            ArrowNavigation.SetIsGroup(border, true);
        }

        return border;
    }

    private ButtonBase BuildLargeItem(RibbonItem item)
    {
        var content = new StackPanel { Width = 52 };
        var icon = ToolIcon(item.Id, 24);
        icon.Margin = new Thickness(0, 4, 0, 3);
        content.Children.Add(icon);
        content.Children.Add(new TextBlock { Text = item.Caption, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, FontSize = 11.5 });
        var control = CreateItemControl(item, content);
        control.Padding = new Thickness(2, 1, 2, 2);
        control.VerticalAlignment = VerticalAlignment.Top;
        control.Margin = new Thickness(1, 3, 1, 0);
        return control;
    }

    private ButtonBase BuildSmallItem(RibbonItem item)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(ToolIcon(item.Id, 16));
        var label = new TextBlock { Text = item.Caption, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 4, 0) };
        _currentLabels[^1].Add(label);
        content.Children.Add(label);
        var control = CreateItemControl(item, content);
        control.Padding = new Thickness(4, 1, 4, 1);
        control.Height = SmallRowHeight - 2;
        control.HorizontalContentAlignment = HorizontalAlignment.Left;
        return control;
    }

    private ButtonBase CreateItemControl(RibbonItem item, object content)
    {
        ButtonBase control;
        switch (item.Kind)
        {
            case RibbonItemKind.Tool:
                var toggle = new ClickToggleButton { Style = (Style)FindResource("RibbonToggle"), Tag = item.Id };
                toggle.Click += OnToolButton;
                _toolToggles.Add(toggle);
                control = toggle;
                break;
            case RibbonItemKind.Command:
                control = new Button { Style = (Style)FindResource("RibbonButton"), Tag = item.Id };
                control.Click += OnCommandButton;
                break;
            default:
                control = CreateActionControl(item.Id);
                break;
        }

        control.Content = content;
        control.ToolTip = item.ToolTip;
        AutomationProperties.SetName(control, item.Label);
        return control;
    }

    private ButtonBase CreateActionControl(string id)
    {
        switch (id)
        {
            case RibbonLayout.ZoomExtentsAction:
                var zoom = new Button { Style = (Style)FindResource("RibbonButton") };
                zoom.Click += OnZoomExtents;
                return zoom;
            case RibbonLayout.InspectorAction:
                var toggle = new ToggleButton { Style = (Style)FindResource("RibbonToggle") };
                // Checked/Unchecked rather than Click: UI Automation's Toggle (screen readers, voice control) raises no Click.
                toggle.IsChecked = Inspector.Visibility == Visibility.Visible;
                toggle.Checked += (_, _) => ShowInspectorFromToggle(true);
                toggle.Unchecked += (_, _) => ShowInspectorFromToggle(false);
                _inspectorToggles.Add(toggle);
                return toggle;
            case RibbonLayout.ConstraintsAction:
                var constraints = new ToggleButton { Style = (Style)FindResource("RibbonToggle"), IsChecked = _drafting.ShowConstraints };
                // Checked/Unchecked rather than Click: UI Automation's Toggle (screen readers, voice control) raises no Click.
                constraints.Checked += (_, _) => _drafting.ShowConstraints = true;
                constraints.Unchecked += (_, _) => _drafting.ShowConstraints = false;
                _constraintToggles.Add(constraints);
                return constraints;
            case RibbonLayout.SymbolsAction:
                var symbols = new Button { Style = (Style)FindResource("RibbonButton") };
                symbols.Click += OnSymbolsButton;
                return symbols;
            default:
                throw new InvalidOperationException($"No toolbar action '{id}'.");
        }
    }

    private static WpfPath ToolIcon(string key, double size)
    {
        var path = new WpfPath
        {
            Data = RibbonIcons.Get(key),
            StrokeThickness = 1.4,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Stretch = Stretch.None,
            Width = 20,
            Height = 20,
            LayoutTransform = new ScaleTransform(size / 20, size / 20),
            HorizontalAlignment = HorizontalAlignment.Center,
            SnapsToDevicePixels = false,
        };
        path.SetResourceReference(Shape.StrokeProperty, "TextBrush");
        return path;
    }

    // ---------------------------------------------------------------- layer and colour fields

    private ComboBox BuildLeaderStyleField()
    {
        _leaderStyleCombo = new ComboBox
        {
            Width = 150,
            Height = SmallRowHeight - 4,
            Margin = new Thickness(0, 0, 0, 2),
            ToolTip = "Leader style for new leaders; with only leaders selected, changes their style",
        };
        AutomationProperties.SetName(_leaderStyleCombo, "Current leader style");
        _leaderStyleCombo.SelectionChanged += OnRibbonLeaderStyleChanged;
        return _leaderStyleCombo;
    }

    private void OnRibbonLeaderStyleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshingRibbon || _leaderStyleCombo?.SelectedItem is not string name)
        {
            return;
        }

        if (SelectionIsOnlyLeaders())
        {
            ApplyProperty("leaderStyle", name);
        }
        else if (LeaderStyleEdits.FindByName(_document.State, name) is { } style)
        {
            _engine.Cancel();
            ShowResult(LeaderStyleEdits.SetCurrent(_document, style.Id));
        }

        UpdateRibbonProperties();
    }

    private bool SelectionIsOnlyLeaders() =>
        Selection.Items.Count > 0 && Selection.Items.All(id => _document.State.Entities.GetValueOrDefault(id) is LeaderEntity);

    private StackPanel BuildLayerFields()
    {
        _layerCombo = new ComboBox { Width = 160, Margin = new Thickness(2, 6, 6, 0), ToolTip = "Current layer for new objects; with a selection, moves the selected objects to the chosen layer" };
        AutomationProperties.SetName(_layerCombo, "Current layer");
        _layerCombo.SelectionChanged += OnRibbonLayerChanged;
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        panel.Children.Add(_layerCombo);
        return panel;
    }

    private const string MoreColors = "More colours…";

    private Border _byLayerSwatch = null!;
    private ComboBoxItem? _customColorItem;
    private ComboBoxItem _moreColorsItem = null!;

    /// <summary>
    /// Colour, linetype and lineweight rows, each with its icon. Colours show a swatch and their R,G,B value; ByLayer shows
    /// the layer's colour. Linetype and lineweight are ByLayer in Release 1 (D-033), shown with a line preview.
    /// </summary>
    private StackPanel BuildPropertyFields()
    {
        _colorCombo = new ComboBox { Width = 150 };
        AutomationProperties.SetName(_colorCombo, "Object colour");
        ToolTipService.SetShowOnDisabled(_colorCombo, true);
        foreach (var value in ColorSuggestions)
        {
            var item = ColorItem(value);
            if (value == "ByLayer")
            {
                _byLayerSwatch = (Border)((StackPanel)item.Content).Children[0];
            }

            _colorCombo.Items.Add(item);
        }

        _moreColorsItem = new ComboBoxItem { Content = MoreColors, Tag = MoreColors, ToolTip = "Type any colour: #RRGGBB, R,G,B or Foreground" };
        AutomationProperties.SetName(_moreColorsItem, MoreColors);
        _colorCombo.Items.Add(_moreColorsItem);
        _colorCombo.SelectionChanged += OnRibbonColorChanged;

        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(2, 2, 6, 0) };
        panel.Children.Add(PropertyRow("COLOR", _colorCombo));
        panel.Children.Add(PropertyRow("LINEWEIGHT", ByLayerOnly("Object lineweight", 2,
            "Lineweight comes from the layer in Release 1 (per-object lineweights are deferred). Set it in the layer panel.")));
        panel.Children.Add(PropertyRow("LINETYPE", ByLayerOnly("Object linetype", 1,
            "Linetype comes from the layer in Release 1 (per-object linetypes are deferred). Set it in the layer panel.")));
        return panel;
    }

    private static StackPanel PropertyRow(string icon, ComboBox combo)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 1) };
        var glyph = ToolIcon(icon, 16);
        glyph.Margin = new Thickness(0, 0, 5, 0);
        glyph.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(glyph);
        combo.Height = 22;
        row.Children.Add(combo);
        return row;
    }

    /// <summary>A colour list entry: swatch and text ("ByLayer", "Foreground" or "R,G,B"); Tag holds the value to apply.</summary>
    private ComboBoxItem ColorItem(string value)
    {
        PropertyEditor.TryParseColor(value, out var color);
        var text = PropertyEditor.DisplayColor(color);
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(Swatch(color));
        content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        var item = new ComboBoxItem { Content = content, Tag = value };
        AutomationProperties.SetName(item, color.Kind == CadColorKind.Rgb ? $"Colour {text}" : text);
        return item;
    }

    private static Border Swatch(CadColor color)
    {
        var swatch = new Border { Width = 14, Height = 14, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        swatch.SetResourceReference(Border.BorderBrushProperty, "InputBorderBrush");
        SetSwatchColor(swatch, color);
        return swatch;
    }

    /// <summary>Foreground follows the theme's text colour; ByLayer without a known layer is left empty.</summary>
    private static void SetSwatchColor(Border swatch, CadColor color)
    {
        if (color.Kind == CadColorKind.Rgb)
        {
            var brush = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
            brush.Freeze();
            swatch.Background = brush;
        }
        else if (color.Kind == CadColorKind.Foreground)
        {
            swatch.SetResourceReference(Border.BackgroundProperty, "TextBrush");
        }
        else
        {
            swatch.Background = Brushes.Transparent;
        }
    }

    private static ComboBox ByLayerOnly(string name, double previewThickness, string why)
    {
        var preview = new StackPanel { Orientation = Orientation.Horizontal };
        var line = new Rectangle { Width = 34, Height = previewThickness, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        line.SetResourceReference(Shape.FillProperty, "TextBrush");
        preview.Children.Add(line);
        preview.Children.Add(new TextBlock { Text = "ByLayer", VerticalAlignment = VerticalAlignment.Center });
        var item = new ComboBoxItem { Content = preview };
        AutomationProperties.SetName(item, "ByLayer");
        var combo = new ComboBox { Width = 150, IsEnabled = false, ToolTip = why };
        combo.Items.Add(item);
        combo.SelectedIndex = 0;
        ToolTipService.SetShowOnDisabled(combo, true);
        AutomationProperties.SetName(combo, name);
        AutomationProperties.SetHelpText(combo, why);
        return combo;
    }

    /// <summary>Selects the list entry for <paramref name="value"/>, adding a custom entry for a colour not in the list.</summary>
    private void SelectColorItem(string? value)
    {
        if (_customColorItem is not null)
        {
            _colorCombo.Items.Remove(_customColorItem);
            _customColorItem = null;
        }

        if (value is null)
        {
            _colorCombo.SelectedItem = null;
            return;
        }

        var match = _colorCombo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals(i.Tag as string, value, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            match = _customColorItem = ColorItem(value);
            _colorCombo.Items.Insert(_colorCombo.Items.IndexOf(_moreColorsItem), match);
        }

        _colorCombo.SelectedItem = match;
    }

    /// <summary>Shows the current layer, or the selection's layer and colour, in the toolbar lists.</summary>
    private void UpdateRibbonProperties()
    {
        if (_layerCombo is null || _active is null)
        {
            return;
        }

        _refreshingRibbon = true;
        try
        {
            var state = _document.State;
            var rows = PropertyEditor.Describe(state, Selection.Items);
            var layerRow = rows.FirstOrDefault(r => r.Key == "layer");
            var colorRow = rows.FirstOrDefault(r => r.Key == "color");
            var hasSelection = Selection.Items.Count > 0;

            _layerCombo.ItemsSource = state.Layers.Select(l => l.Name).ToList();
            _layerCombo.SelectedItem = hasSelection
                ? (layerRow?.Value is { } v && v != PropertyEditor.Varies ? v : null)
                : state.Layers.FirstOrDefault(l => l.Id == state.CurrentLayerId)?.Name;

            // ByLayer's swatch shows the colour it resolves to: the selection's layer, or the current layer.
            var layerName = hasSelection ? layerRow?.Value : null;
            var layer = layerName is not null && layerName != PropertyEditor.Varies
                ? state.Layers.FirstOrDefault(l => l.Name == layerName)
                : hasSelection ? null : state.Layers.FirstOrDefault(l => l.Id == state.CurrentLayerId);
            SetSwatchColor(_byLayerSwatch, layer?.Color ?? CadColor.ByLayer);

            if (_leaderStyleCombo is not null)
            {
                _leaderStyleCombo.ItemsSource = state.LeaderStyles.Select(s => s.Name).ToList();
                var leaderRow = rows.FirstOrDefault(r => r.Key == "leaderStyle");
                _leaderStyleCombo.SelectedItem = SelectionIsOnlyLeaders()
                    ? (leaderRow?.Value is { } lv && lv != PropertyEditor.Varies ? lv : null)
                    : state.CurrentLeaderStyle.Name;
            }

            _colorCombo.IsEnabled = hasSelection && colorRow is not null;
            SelectColorItem(!_colorCombo.IsEnabled ? "ByLayer" : colorRow!.Value != PropertyEditor.Varies ? colorRow.Value : null);
            _colorCombo.ToolTip = _colorCombo.IsEnabled
                ? "Colour of the selected objects"
                : "Select objects to change their colour; new objects use ByLayer";
        }
        finally
        {
            _refreshingRibbon = false;
        }
    }

    private void OnRibbonLayerChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshingRibbon || _layerCombo.SelectedItem is not string name)
        {
            return;
        }

        if (Selection.Items.Count > 0)
        {
            ApplyProperty("layer", name);
        }
        else if (_document.State.Layers.FirstOrDefault(l => l.Name == name) is { } layer)
        {
            _engine.Cancel();
            ShowResult(LayerEdits.SetCurrent(_document, layer.Id));
        }

        UpdateRibbonProperties();
    }

    private void OnRibbonColorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshingRibbon || _colorCombo.SelectedItem is not ComboBoxItem { Tag: string value } || Selection.Items.Count == 0)
        {
            return;
        }

        if (value == MoreColors)
        {
            // Show the real value again before the dialog, so cancelling leaves the list as it was.
            UpdateRibbonProperties();
            var current = PropertyEditor.Describe(_document.State, Selection.Items).FirstOrDefault(r => r.Key == "color")?.Value;
            var initial = current is not null && PropertyEditor.TryParseColor(current, out var c) ? PropertyEditor.DisplayColor(c) : string.Empty;
            var dialog = new TextInputDialog("Object colour", "Colour for the selected objects", initial,
                "R,G,B (each 0-255) such as 94,103,175, #RRGGBB, Foreground or ByLayer.", null,
                v => PropertyEditor.TryParseColor(v, out var parsed) && parsed.Kind != CadColorKind.ByBlock ? null : "Enter a colour such as 94,103,175 or #5E67AF.")
            { Owner = this };
            if (dialog.ShowDialog() != true || !PropertyEditor.TryParseColor(dialog.Value, out var chosen))
            {
                return;
            }

            value = PropertyEditor.FormatColor(chosen);
        }

        ApplyProperty("color", value);
        UpdateRibbonProperties();
    }

    // ---------------------------------------------------------------- collapse and inspector

    private void OnRibbonCollapse(object sender, RoutedEventArgs e)
    {
        SetRibbonCollapsed(!_ribbonCollapsed);
        _preferences = _preferences with { RibbonCollapsed = _ribbonCollapsed };
        SavePreferences();
    }

    private void SetRibbonCollapsed(bool collapsed)
    {
        _ribbonCollapsed = collapsed;
        RibbonBody.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        RibbonCollapseButton.Content = ToolIcon(collapsed ? "EXPAND" : "COLLAPSE", 16);
        var name = collapsed ? "Show toolbar" : "Hide toolbar";
        AutomationProperties.SetName(RibbonCollapseButton, name);
        RibbonCollapseButton.ToolTip = collapsed ? "Show the toolbar panels (or click a tab)" : "Hide the toolbar panels to make room for the drawing";
    }

    /// <summary>
    /// On short windows (1280x720 at 150 % leaves 432 DIP) the toolbar would leave almost no drawing area, so its panels
    /// hide when the window becomes short and come back (unless hidden by the user) when it grows again. A tab click or the
    /// show button still opens them at any size. Acts only when the threshold is crossed, so the user's choice stands.
    /// </summary>
    private void UpdateRibbonForHeight(double height)
    {
        var isShort = height < ShortWindowHeight;
        if (_shortWindow == isShort)
        {
            return;
        }

        _shortWindow = isShort;
        SetRibbonCollapsed(isShort || _preferences.RibbonCollapsed);
    }

    private void ToggleInspector()
    {
        SetInspectorVisible(Inspector.Visibility != Visibility.Visible);
        SavePreferences();
    }

    /// <summary>A layer-panel toggle changed; nothing to do when it only follows the panel (SetInspectorVisible syncs every toggle).</summary>
    private void ShowInspectorFromToggle(bool show)
    {
        if ((Inspector.Visibility == Visibility.Visible) != show)
        {
            SetInspectorVisible(show);
            SavePreferences();
        }
    }

    private void SetInspectorVisible(bool show)
    {
        Inspector.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        InspectorSplitter.Visibility = Inspector.Visibility;
        InspectorColumn.Width = show ? new GridLength(280) : new GridLength(0);
        foreach (var toggle in _inspectorToggles)
        {
            toggle.IsChecked = show;
        }
    }

    /// <summary>The canvas height covered by the floating command line, kept free when fitting the view.</summary>
    private double CommandOverlayHeight => CommandPanel.ActualHeight > 0 ? CommandPanel.ActualHeight + CommandPanel.Margin.Bottom : 0;

    private void RefreshViewLabel()
    {
        var state = _document.State;
        var space = state.Layouts.FirstOrDefault(l => l.Id == state.ActiveLayoutId)?.Name ?? Layout.ModelName;
        var units = (UnitsCombo.SelectedItem as ComboBoxItem)?.Content as string ?? state.Units.ToString();
        ViewLabel.Text = $"{space} · Top view · {units}";
    }
}
