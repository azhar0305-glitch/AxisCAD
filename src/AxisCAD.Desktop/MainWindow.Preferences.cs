using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using AxisCAD.Commands.Input;
using AxisCAD.IO.Native;

namespace AxisCAD.Desktop;

/// <summary>
/// Preferences kept between sessions (theme, drafting aids, autosave interval) and the recent drawings list, in
/// %APPDATA%\AxisCAD\Preferences.json. --preferences=PATH uses another file (scripted tests); --no-preferences
/// neither reads nor writes one.
/// </summary>
public partial class MainWindow
{
    private string? _preferencesPath = PreferencesStore.DefaultPath;
    private UserPreferences _preferences = new();
    private bool _preferencesWritable = true;
    private bool _showLineweights;

    /// <summary>Loads preferences before the first drawing opens (the autosave interval and theme apply at once).</summary>
    private void LoadPreferences()
    {
        foreach (var arg in Environment.GetCommandLineArgs().Skip(1))
        {
            if (arg.Equals("--no-preferences", StringComparison.OrdinalIgnoreCase))
            {
                _preferencesPath = null;
            }
            else if (arg.StartsWith("--preferences=", StringComparison.OrdinalIgnoreCase) && arg.Length > "--preferences=".Length)
            {
                _preferencesPath = Path.GetFullPath(arg["--preferences=".Length..].Trim('"'));
            }
        }

        if (_preferencesPath is null)
        {
            return;
        }

        _preferences = PreferencesStore.Load(_preferencesPath, out var problem);
        _preferencesWritable = PreferencesStore.CanOverwrite(_preferencesPath);
        if (problem is not null)
        {
            AppLog.Write("preferences-defaults-used"); // the reason is shown in the status bar, not logged with paths
            Loaded += (_, _) => SetStatus(problem, error: true);
        }

        var p = _preferences;
        _drafting.Grid = p.Grid;
        _drafting.GridSnap = p.GridSnap;
        _drafting.ObjectSnap = p.ObjectSnap;
        _drafting.PolarIncrementDegrees = p.PolarIncrementDegrees;
        _drafting.Ortho = p.Ortho;
        _drafting.Polar = p.Polar && !p.Ortho;
        _drafting.ObjectTracking = p.ObjectTracking;
        _drafting.DynamicInput = p.DynamicInput;
        _drafting.ShowConstraints = p.ShowConstraints;
        _drafting.IsoPlane = p.IsoPlane switch { "left" => IsoPlane.Left, "right" => IsoPlane.Right, _ => IsoPlane.Top };
        _drafting.Isometric = p.Isometric;
        _drafting.CrosshairSizePercent = p.CrosshairSizePercent;
        _drafting.CrosshairColor = p.CrosshairColor is { } hex && Model.CadColor.TryParseHex(hex, out var crosshair) ? crosshair : null;
        _drafting.ShowAxisIcon = p.ShowAxisIcon;
        if (p.SnapModes is { } names)
        {
            _drafting.Modes = DraftingSettings.ParseModes(names);
        }

        _showLineweights = p.ShowLineweights;
        _zoomToNewObjects = p.ZoomToNewObjects;
        _selectGroups = p.SelectGroups;
        _autosaveInterval = TimeSpan.FromMinutes(p.AutosaveMinutes);
        if (!p.DarkTheme)
        {
            ApplyTheme(dark: false);
        }
    }

    /// <summary>Writes the current preferences (best effort: a failure is logged and shown, never fatal).</summary>
    private void SavePreferences()
    {
        _preferences = _preferences with
        {
            DarkTheme = _dark,
            Grid = _drafting.Grid,
            GridSnap = _drafting.GridSnap,
            Ortho = _drafting.Ortho,
            Polar = _drafting.Polar,
            PolarIncrementDegrees = _drafting.PolarIncrementDegrees,
            ObjectSnap = _drafting.ObjectSnap,
            ObjectTracking = _drafting.ObjectTracking,
            DynamicInput = _drafting.DynamicInput,
            ShowConstraints = _drafting.ShowConstraints,
            Isometric = _drafting.Isometric,
            IsoPlane = _drafting.IsoPlane.ToString().ToLowerInvariant(),
            CrosshairSizePercent = _drafting.CrosshairSizePercent,
            CrosshairColor = _drafting.CrosshairColor?.ToHex(),
            ShowAxisIcon = _drafting.ShowAxisIcon,
            ShowLineweights = _showLineweights,
            ZoomToNewObjects = _zoomToNewObjects,
            SelectGroups = _selectGroups,
            // RibbonCollapsed is set only by the user's own hide/show click (not by the automatic hiding on short windows).
            ShowInspector = _toolToggles.Count > 0 ? Inspector.Visibility == Visibility.Visible : _preferences.ShowInspector,
            SnapModes = [.. Enum.GetValues<ObjectSnapModes>().Where(m => m is not ObjectSnapModes.None and not ObjectSnapModes.All && _drafting.Modes.HasFlag(m)).Select(m => m.ToString())],
        };
        if (_preferencesPath is null || !_preferencesWritable)
        {
            return;
        }

        try
        {
            PreferencesStore.Save(_preferencesPath, _preferences);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("preferences-save-failed", ex);
            SetStatus($"Preferences could not be saved: {ex.Message}", error: true);
        }
    }

    /// <summary>LWT: layer lineweights on screen at their physical width, or hairlines (display only, LAY-02).</summary>
    private void OnLineweightToggle(object sender, RoutedEventArgs e)
    {
        _showLineweights = !_showLineweights;
        RefreshDraftingToggles();
        SetStatus(_showLineweights ? "Lineweights shown at their printed width" : "Lineweights off: all lines drawn thin");
    }

    private void RememberRecent(string path)
    {
        _preferences = _preferences.WithRecent(path);
        SavePreferences();
    }

    private void OnRecentButton(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = _recentButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        if (_preferences.RecentFiles.IsEmpty)
        {
            menu.Items.Add(new MenuItem { Header = "No recent drawings", IsEnabled = false });
        }

        var number = 1;
        foreach (var path in _preferences.RecentFiles)
        {
            var item = new MenuItem
            {
                Header = $"_{number % 10} {Path.GetFileName(path)}",
                ToolTip = path,
            };
            AutomationProperties.SetName(item, $"Recent drawing {Path.GetFileName(path)}");
            item.Click += (_, _) => OpenRecent(path);
            menu.Items.Add(item);
            number++;
        }

        if (!_preferences.RecentFiles.IsEmpty)
        {
            menu.Items.Add(new Separator());
            var clear = new MenuItem { Header = "Clear list" };
            AutomationProperties.SetName(clear, "Clear recent drawings");
            clear.Click += (_, _) =>
            {
                _preferences = _preferences with { RecentFiles = [] };
                SavePreferences();
                SetStatus("Recent drawings list cleared (the files are not affected).");
            };
            menu.Items.Add(clear);
        }

        menu.IsOpen = true;
    }

    private void OpenRecent(string path)
    {
        if (!File.Exists(path))
        {
            var answer = MessageBox.Show(this, $"{path}\n\nThis drawing no longer exists at that location. Remove it from the recent list?",
                "Recent drawings", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (answer == MessageBoxResult.Yes)
            {
                _preferences = _preferences.WithoutRecent(path);
                SavePreferences();
            }

            return;
        }

        _engine.Cancel();
        OpenPath(path);
        Canvas.Focus();
    }
}