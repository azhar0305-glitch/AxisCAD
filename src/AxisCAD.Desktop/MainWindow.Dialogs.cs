using AxisCAD.Commands;
using AxisCAD.Commands.Input;
using AxisCAD.Commands.Properties;
using AxisCAD.Model;

namespace AxisCAD.Desktop;

/// <summary>
/// Settings dialogs (D-061): dimension, text and leader styles, units, drafting settings and options. Each opens as a
/// modal window; the command-line versions stay available as -DIMSTYLE, -STYLE, -MLEADERSTYLE, -UNITS and -OSNAP.
/// </summary>
public partial class MainWindow
{
    private void RegisterDialogCommands()
    {
        Register("DIMSTYLE", ["D", "DST"], "Dimension styles: create, edit and set the current style (dialog)", ShowDimStyleDialog);
        Register("STYLE", ["ST"], "Text styles: create, edit and set the current style (dialog)", ShowTextStyleDialog);
        Register("MLEADERSTYLE", ["MLS"], "Leader styles: create, edit and set the current style (dialog)", ShowLeaderStyleDialog);
        Register("UNITS", ["UN"], "Drawing units and display precision (dialog)", ShowUnitsDialog);
        Register("DSETTINGS", ["DS", "OSNAP", "OS"], "Drafting settings: snap, grid, ortho, polar tracking and object snaps (dialog)", ShowDraftingDialog);
        Register("OPTIONS", ["OP"], "Options: crosshair, axis icon, theme, properties panel and autosave (dialog)", ShowOptionsDialog);
    }

    private void Register(string name, string[] aliases, string summary, Action show) =>
        _registry.Register(new CommandDescriptor(name, aliases, summary, () => new UiActionCommand(name, show), Repeatable: false));

    private void ShowDimStyleDialog()
    {
        var state = _document.State;
        var draft = new StyleTableDraft<DimStyle, DimStyleId>(state.DimStyles, state.CurrentDimStyleId, d => d.Id, d => d.Name,
            (d, name) => d with { Id = DimStyleId.New(), Name = name });
        var units = state.Units;
        ShowStyleDialog(new StyleDialog<DimStyle, DimStyleId>("Dimension styles", draft, StyleDialogFields.Dimension(LengthFormatter.For(state)),
            (table, current) => StyleTableEdits.CommitDimStyles(_document, table, current),
            d => StyleDialogFields.DimensionSample(d, units)));
    }

    private void ShowTextStyleDialog()
    {
        var state = _document.State;
        var draft = new StyleTableDraft<TextStyle, TextStyleId>(state.TextStyles, state.CurrentTextStyleId, t => t.Id, t => t.Name,
            (t, name) => t with { Id = TextStyleId.New(), Name = name });
        ShowStyleDialog(new StyleDialog<TextStyle, TextStyleId>("Text styles", draft, StyleDialogFields.Text(LengthFormatter.For(state)),
            (table, current) => StyleTableEdits.CommitTextStyles(_document, table, current)));
    }

    private void ShowLeaderStyleDialog()
    {
        var state = _document.State;
        var draft = new StyleTableDraft<LeaderStyle, LeaderStyleId>(state.LeaderStyles, state.CurrentLeaderStyleId, l => l.Id, l => l.Name,
            (l, name) => l with { Id = LeaderStyleId.New(), Name = name });
        ShowStyleDialog(new StyleDialog<LeaderStyle, LeaderStyleId>("Leader styles", draft, StyleDialogFields.Leader(LengthFormatter.For(state)),
            (table, current) => StyleTableEdits.CommitLeaderStyles(_document, table, current)));
    }

    private void ShowUnitsDialog()
    {
        var state = _document.State;
        ShowStyleDialog(SettingsDialog.Create("Drawing units", UnitsChoice.From(state), SettingsForms.Units(),
            choice => SettingsForms.CommitUnits(_document, choice),
            choice => SettingsForms.UnitsSample(state, choice)));
    }

    private void ShowDraftingDialog()
    {
        var state = _document.State;
        ShowStyleDialog(SettingsDialog.Create("Drafting settings", DraftingChoice.From(state, _drafting), SettingsForms.Drafting(LengthFormatter.For(state)),
            choice => SettingsForms.CommitDrafting(_document, _drafting, choice)), savePreferences: true);
    }

    private void ShowOptionsDialog()
    {
        var current = new OptionsChoice(_drafting.CrosshairSizePercent, _drafting.CrosshairColor, _drafting.ShowAxisIcon, _dark,
            _autosaveInterval.TotalMinutes, Inspector.Visibility == System.Windows.Visibility.Visible, _zoomToNewObjects, _selectGroups);
        ShowStyleDialog(SettingsDialog.Create("Options", current, SettingsForms.Options(), ApplyOptions), savePreferences: true);
    }

    private EditResult ApplyOptions(OptionsChoice choice)
    {
        _drafting.CrosshairSizePercent = choice.CrosshairSizePercent;
        _drafting.CrosshairColor = choice.CrosshairColor;
        _drafting.ShowAxisIcon = choice.ShowAxisIcon;
        if (choice.DarkTheme != _dark)
        {
            ApplyTheme(choice.DarkTheme);
        }

        SetInspectorVisible(choice.ShowPropertiesPanel);
        _zoomToNewObjects = choice.ZoomToNewObjects;
        _selectGroups = choice.SelectGroups;
        _autosaveInterval = TimeSpan.FromMinutes(choice.AutosaveMinutes);
        ApplyAutosaveInterval();
        _preferences = _preferences with { AutosaveMinutes = _autosaveInterval.TotalMinutes };
        var autosave = _recovery is null ? " Autosave is unavailable: the recovery folder could not be created."
            : choice.AutosaveMinutes > 0 ? string.Empty : " Autosave is off.";
        return EditResult.Ok("Options applied." + autosave);
    }

    private void ShowStyleDialog<TStyle, TId>(StyleDialog<TStyle, TId> dialog, bool savePreferences = false)
        where TStyle : class
        where TId : struct
    {
        dialog.Owner = this;
        if (dialog.ShowDialog() != true)
        {
            SetStatus("Cancelled: nothing changed.");
            return;
        }

        if (savePreferences)
        {
            SavePreferences();
        }

        RefreshAll();
        InvalidateCanvas();
        SetStatus(dialog.ResultMessage ?? string.Empty);
    }
}
