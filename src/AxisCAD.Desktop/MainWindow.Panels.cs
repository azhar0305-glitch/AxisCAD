using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AxisCAD.Commands.Properties;
using AxisCAD.Model;

namespace AxisCAD.Desktop;

/// <summary>Inspector (editable properties) and layer manager panels. All edits go through PropertyEditor/LayerEdits.</summary>
public partial class MainWindow
{
    private static readonly string[] ColorSuggestions =
        ["ByLayer", "Foreground", "#E05A4F", "#E8A33D", "#E3D55B", "#5DBB63", "#4FB3D9", "#5B7FE0", "#B06FD8", "#9AA0A6"];

    private bool _rebuildingPanels;

    // ---------------------------------------------------------------- inspector

    private void RefreshInspector()
    {
        UpdateRibbonProperties();
        _rebuildingPanels = true;
        try
        {
            PropertiesGrid.Children.Clear();
            PropertiesGrid.RowDefinitions.Clear();
            foreach (var row in PropertyEditor.Describe(_document.State, Selection.Items))
            {
                AddPropertyRow(row);
            }
        }
        finally
        {
            _rebuildingPanels = false;
        }
    }

    private void AddPropertyRow(PropertyRow row)
    {
        var index = PropertiesGrid.RowDefinitions.Count;
        PropertiesGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var label = new TextBlock
        {
            Text = row.Label,
            Foreground = (Brush)FindResource("MutedBrush"),
            Margin = new Thickness(0, 3, 10, 3),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var editor = CreateEditor(row);
        AutomationProperties.SetName(editor, row.Label);
        Grid.SetRow(label, index);
        Grid.SetRow(editor, index);
        Grid.SetColumn(editor, 1);
        PropertiesGrid.Children.Add(label);
        PropertiesGrid.Children.Add(editor);
    }

    private FrameworkElement CreateEditor(PropertyRow row)
    {
        switch (row.Kind)
        {
            case PropertyKind.Layer:
                return CreateChoice(row, _document.State.Layers.Select(l => l.Name), editable: false);
            case PropertyKind.Color:
                return CreateChoice(row, ColorSuggestions, editable: true);
            case PropertyKind.Boolean:
                var check = new CheckBox { IsChecked = row.Value == "Yes", Margin = new Thickness(0, 3, 0, 3), VerticalAlignment = VerticalAlignment.Center };
                check.Click += (_, _) => ApplyProperty(row.Key, check.IsChecked == true ? "Yes" : "No");
                return check;
        }

        var editableText = row.Kind == PropertyKind.Text;
        var box = new TextBox
        {
            Text = row.Value,
            IsReadOnly = !editableText,
            BorderThickness = new Thickness(editableText ? 1 : 0),
            BorderBrush = (Brush)FindResource("BorderBrush"),
            Background = editableText ? (Brush)FindResource("CanvasBrush") : Brushes.Transparent,
            Foreground = (Brush)FindResource("TextBrush"),
            CaretBrush = (Brush)FindResource("TextBrush"),
            FontFamily = new FontFamily("Consolas"),
            Margin = new Thickness(0, 2, 0, 2),
            Padding = new Thickness(2, 1, 2, 1),
            IsTabStop = editableText,
        };
        if (editableText)
        {
            box.ToolTip = PropertyEditor.IsPoint(row.Key)
                ? "Edit and press Enter. Type x,y, or @dx,dy relative to the current point."
                : "Edit and press Enter.";
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    ApplyProperty(row.Key, box.Text, row.Value);
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    box.Text = row.Value;
                    Canvas.Focus();
                    e.Handled = true;
                }
            };
            box.LostKeyboardFocus += (_, _) =>
            {
                if (!_rebuildingPanels && box.Text != row.Value)
                {
                    ApplyProperty(row.Key, box.Text, row.Value);
                }
            };
        }

        return box;
    }

    private ComboBox CreateChoice(PropertyRow row, IEnumerable<string> items, bool editable)
    {
        var combo = new ComboBox { IsEditable = editable, Margin = new Thickness(0, 2, 0, 2), IsTextSearchEnabled = !editable };
        foreach (var item in items)
        {
            combo.Items.Add(item);
        }

        if (row.Value == PropertyEditor.Varies && !combo.Items.Contains(row.Value))
        {
            combo.Items.Insert(0, row.Value);
        }

        if (editable)
        {
            combo.Text = row.Value;
            combo.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    ApplyProperty(row.Key, combo.Text, row.Value);
                    e.Handled = true;
                }
            };
        }
        else
        {
            combo.SelectedItem = row.Value;
        }

        combo.SelectionChanged += (_, _) =>
        {
            if (!_rebuildingPanels && combo.SelectedItem is string value && value != PropertyEditor.Varies)
            {
                ApplyProperty(row.Key, value, row.Value);
            }
        };
        return combo;
    }

    private void ApplyProperty(string key, string value, string? unchanged = null)
    {
        if (value == unchanged)
        {
            return;
        }

        _engine.Cancel(); // an inspector edit is its own transaction; never mix with a running command
        var result = PropertyEditor.Apply(_document, Selection.Items.ToList(), key, value);
        ShowResult(result);
        if (!result.Success)
        {
            RefreshInspector(); // show the real value again
        }
    }

    private void ShowResult(EditResult result)
    {
        Announce(result.Message, !result.Success);
        StatusMessage.Text = result.Message;
        StatusMessage.Foreground = (Brush)FindResource(result.Success ? "TextBrush" : "ErrorBrush");
    }

    // ---------------------------------------------------------------- layers

    private void RefreshLayers()
    {
        UpdateRibbonProperties();
        _rebuildingPanels = true;
        try
        {
            var previous = (LayerList.SelectedItem as FrameworkElement)?.Tag as LayerId?;
            LayerList.Items.Clear();
            var state = _document.State;
            foreach (var layer in state.Layers)
            {
                // Explicit item container: a Grid has no automation peer, so the row's name must live on the item.
                var content = CreateLayerRow(layer, layer.Id == state.CurrentLayerId);
                var row = new ListBoxItem { Content = content, Tag = layer.Id };
                AutomationProperties.SetName(row, AutomationProperties.GetName(content));
                LayerList.Items.Add(row);
                if (layer.Id == (previous ?? state.CurrentLayerId))
                {
                    LayerList.SelectedItem = row;
                }
            }
        }
        finally
        {
            _rebuildingPanels = false;
        }

        UpdateLayerTabStops();
    }

    private void OnLayerListSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateLayerTabStops();

    /// <summary>Only the highlighted layer's On/Frz/Lck/Plt toggles are Tab stops, so Tab does not visit every row.</summary>
    private void UpdateLayerTabStops()
    {
        foreach (var row in LayerList.Items.OfType<ListBoxItem>())
        {
            var selected = ReferenceEquals(row, LayerList.SelectedItem);
            foreach (var toggle in LogicalDescendants<ToggleButton>(row))
            {
                toggle.IsTabStop = selected;
            }
        }
    }

    private static IEnumerable<T> LogicalDescendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T match)
            {
                yield return match;
            }

            foreach (var inner in LogicalDescendants<T>(child))
            {
                yield return inner;
            }
        }
    }

    private Grid CreateLayerRow(Layer layer, bool current)
    {
        var grid = new Grid { Tag = layer.Id };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var swatch = layer.Color.Kind == CadColorKind.Rgb
            ? new SolidColorBrush(Color.FromRgb(layer.Color.R, layer.Color.G, layer.Color.B))
            : (Brush)FindResource("TextBrush");
        grid.Children.Add(new Border
        {
            Width = 10,
            Height = 10,
            Background = swatch,
            BorderBrush = (Brush)FindResource("BorderBrush"),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });

        var linetype = Linetypes.Find(layer.Linetype) is { IsContinuous: true } ? null : layer.Linetype;
        var name = new TextBlock
        {
            Text = (current ? layer.Name + "  (current)" : layer.Name) + (linetype is null ? string.Empty : $"  · {linetype}")
                + (layer.LineWeightMm is null ? string.Empty : $"  · {LayerEdits.FormatLineweight(layer.LineWeightMm)}")
                + (layer.Transparency == 0 ? string.Empty : $"  · {LayerEdits.FormatTransparency(layer.Transparency)} transparent"),
            FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = (Brush)FindResource(layer.IsDisplayed ? "TextBrush" : "MutedBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        name.ToolTip = name.Text; // the toggles keep their width; a long name, linetype and weight are trimmed
        Grid.SetColumn(name, 1);
        grid.Children.Add(name);

        var toggles = new StackPanel { Orientation = Orientation.Horizontal };
        toggles.Children.Add(LayerToggle(layer, "On", layer.IsVisible, $"Layer {layer.Name} shown", (d, id, on) => LayerEdits.SetVisible(d, id, on)));
        toggles.Children.Add(LayerToggle(layer, "Frz", layer.IsFrozen, $"Layer {layer.Name} frozen", (d, id, on) => LayerEdits.SetFrozen(d, id, on)));
        toggles.Children.Add(LayerToggle(layer, "Lck", layer.IsLocked, $"Layer {layer.Name} locked", (d, id, on) => LayerEdits.SetLocked(d, id, on)));
        toggles.Children.Add(LayerToggle(layer, "Plt", layer.IsPlottable, $"Layer {layer.Name} plotted", (d, id, on) => LayerEdits.SetPlottable(d, id, on)));
        Grid.SetColumn(toggles, 2);
        grid.Children.Add(toggles);

        var flags = new List<string>();
        if (current)
        {
            flags.Add("current");
        }

        if (!layer.IsVisible)
        {
            flags.Add("hidden");
        }

        if (layer.IsFrozen)
        {
            flags.Add("frozen");
        }

        if (layer.IsLocked)
        {
            flags.Add("locked");
        }

        if (linetype is not null)
        {
            flags.Add($"linetype {linetype}");
        }

        if (layer.LineWeightMm is not null)
        {
            flags.Add($"lineweight {LayerEdits.FormatLineweight(layer.LineWeightMm)}");
        }

        if (layer.Transparency != 0)
        {
            flags.Add($"transparency {LayerEdits.FormatTransparency(layer.Transparency)}");
        }

        if (!layer.IsPlottable)
        {
            flags.Add("not plotted");
        }

        AutomationProperties.SetName(grid, $"Layer {layer.Name} {string.Join(" ", flags)}".TrimEnd());
        grid.RequestBringIntoView += OnLayerRowBringIntoView;
        return grid;
    }

    /// <summary>
    /// A press on a partly visible layer row would scroll the row into view under the pointer, so the button
    /// released on is no longer the one pressed and the click is lost (seen at 175 % with a short layer list).
    /// While a mouse button is down the list does not scroll; keyboard navigation still brings rows into view.
    /// Handled on the row itself: the request bubbles to the list's own ScrollViewer before it would reach the ListBox.
    /// </summary>
    private static void OnLayerRowBringIntoView(object sender, RequestBringIntoViewEventArgs e)
    {
        if (Mouse.LeftButton == MouseButtonState.Pressed || Mouse.RightButton == MouseButtonState.Pressed)
        {
            e.Handled = true;
        }
    }

    private ToggleButton LayerToggle(Layer layer, string text, bool on, string automationName, Func<CadDocument, LayerId, bool, EditResult> apply)
    {
        var toggle = new ClickToggleButton // UI Automation's Toggle acts like a click
        {
            Style = (Style)FindResource("StatusToggle"),
            Content = text,
            IsChecked = on,
            Margin = new Thickness(2, 1, 0, 1),
            Padding = new Thickness(4, 0, 4, 0),
            ToolTip = automationName,
        };
        AutomationProperties.SetName(toggle, automationName);
        toggle.Click += (_, _) =>
        {
            _engine.Cancel();
            var result = apply(_document, layer.Id, toggle.IsChecked == true);
            ShowResult(result);
            if (!result.Success)
            {
                RefreshLayers();
            }
        };
        return toggle;
    }

    private Layer? HighlightedLayer =>
        (LayerList.SelectedItem as FrameworkElement)?.Tag is LayerId id ? _document.State.FindLayer(id) : null;

    private void OnLayerNew(object sender, RoutedEventArgs e)
    {
        var dialog = new TextInputDialog("New layer", "Layer name", NextLayerName(), "Names are unique (ignoring case) and cannot contain < > / \\ \" : ; ? * | = `",
            validate: v => Layer.ValidateName(v) ?? (LayerEdits.FindByName(_document.State, v) is not null ? $"A layer named '{v}' already exists." : null))
        { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            _engine.Cancel();
            ShowResult(LayerEdits.Create(_document, dialog.Value, out _));
        }
    }

    private string NextLayerName()
    {
        for (var i = 1; ; i++)
        {
            var name = $"Layer{i}";
            if (LayerEdits.FindByName(_document.State, name) is null)
            {
                return name;
            }
        }
    }

    private void OnLayerSetCurrent(object sender, RoutedEventArgs e)
    {
        if (HighlightedLayer is { } layer)
        {
            _engine.Cancel();
            ShowResult(LayerEdits.SetCurrent(_document, layer.Id));
        }
    }

    private void OnLayerDoubleClick(object sender, MouseButtonEventArgs e) => OnLayerSetCurrent(sender, e);

    private void OnLayerRename(object sender, RoutedEventArgs e)
    {
        if (HighlightedLayer is not { } layer)
        {
            return;
        }

        if (layer.Id == LayerId.Zero)
        {
            ShowResult(EditResult.Fail("Layer 0 cannot be renamed."));
            return;
        }

        var dialog = new TextInputDialog("Rename layer", $"New name for '{layer.Name}'", layer.Name,
            validate: v => Layer.ValidateName(v)) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            _engine.Cancel();
            ShowResult(LayerEdits.Rename(_document, layer.Id, dialog.Value));
        }
    }

    private void OnLayerColor(object sender, RoutedEventArgs e)
    {
        if (HighlightedLayer is not { } layer)
        {
            return;
        }

        var dialog = new TextInputDialog("Layer colour", $"Colour for '{layer.Name}'", PropertyEditor.FormatColor(layer.Color),
            "Foreground (light on dark, dark on light), #RRGGBB or R,G,B such as 94,103,175.",
            ColorSuggestions.Where(c => c != "ByLayer"),
            v => PropertyEditor.TryParseColor(v, out var c) && c.Kind is CadColorKind.Rgb or CadColorKind.Foreground
                ? null
                : "Enter Foreground or a colour such as #4FB3D9 or 94,103,175.")
        { Owner = this };
        if (dialog.ShowDialog() == true && PropertyEditor.TryParseColor(dialog.Value, out var color))
        {
            _engine.Cancel();
            ShowResult(LayerEdits.SetColor(_document, layer.Id, color));
        }
    }

    private void OnLayerLinetype(object sender, RoutedEventArgs e)
    {
        if (HighlightedLayer is not { } layer)
        {
            return;
        }

        var names = Linetypes.BuiltIn.Select(p => p.Name).ToList();
        var dialog = new TextInputDialog("Layer linetype", $"Linetype for '{layer.Name}'", layer.Linetype,
            "Dash patterns are in millimetres, scaled by LTSCALE; viewports size them on paper.",
            names,
            v => Linetypes.Find(v.Trim()) is null ? $"Choose one of: {string.Join(", ", names)}." : null)
        { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            _engine.Cancel();
            ShowResult(LayerEdits.SetLinetype(_document, layer.Id, dialog.Value));
        }
    }

    private static readonly string[] LineweightSuggestions = ["Default", "0", "0.13", "0.18", "0.25", "0.35", "0.5", "0.7", "1", "1.4", "2"];

    private void OnLayerLineweight(object sender, RoutedEventArgs e)
    {
        if (HighlightedLayer is not { } layer)
        {
            return;
        }

        var dialog = new TextInputDialog("Layer lineweight", $"Lineweight for '{layer.Name}'", LayerEdits.FormatLineweight(layer.LineWeightMm),
            "Millimetres on paper, or Default for the plot profile's default weight. LWT in the status bar shows weights on screen.",
            LineweightSuggestions,
            v => LayerEdits.TryParseLineweight(v, out _) ? null : LayerEdits.LineweightRule)
        { Owner = this };
        if (dialog.ShowDialog() == true && LayerEdits.TryParseLineweight(dialog.Value, out var mm))
        {
            _engine.Cancel();
            ShowResult(LayerEdits.SetLineweight(_document, layer.Id, mm));
        }
    }

    private static readonly string[] TransparencySuggestions = ["0", "25", "50", "75", "90"];

    private void OnLayerTransparency(object sender, RoutedEventArgs e)
    {
        if (HighlightedLayer is not { } layer)
        {
            return;
        }

        var dialog = new TextInputDialog("Layer transparency", $"Transparency for '{layer.Name}'", layer.Transparency.ToString(CultureInfo.InvariantCulture),
            "Percent, 0 (opaque) to 90. Objects whose own transparency is ByLayer use it. Plots stay opaque.",
            TransparencySuggestions,
            v => LayerEdits.TryParseTransparency(v, allowByLayer: false, out _) ? null : LayerEdits.TransparencyRule)
        { Owner = this };
        if (dialog.ShowDialog() == true && LayerEdits.TryParseTransparency(dialog.Value, allowByLayer: false, out var percent) && percent is { } p)
        {
            _engine.Cancel();
            ShowResult(LayerEdits.SetTransparency(_document, layer.Id, p));
        }
    }

    private void OnLayerDelete(object sender, RoutedEventArgs e)
    {
        if (HighlightedLayer is { } layer)
        {
            _engine.Cancel();
            ShowResult(LayerEdits.Delete(_document, layer.Id));
        }
    }
}
