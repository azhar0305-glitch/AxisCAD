using AxisCAD.Commands.Input;
using AxisCAD.Commands.Properties;
using AxisCAD.Model;

namespace AxisCAD.Commands.Tests;

/// <summary>
/// D-061: the style, units, drafting settings and options dialogs' logic. Each style dialog commits its whole table as
/// one undo step; the units dialog changes units and precision together; nothing changes until OK.
/// </summary>
public sealed class SettingsDialogTests
{
    private static (CadDocument Doc, CommandEngine Engine) Drawing(LengthUnit units = LengthUnit.Millimeter)
    {
        var doc = new CadDocument(units);
        return (doc, new CommandEngine(doc, CommandCatalog.CreateDefault()));
    }

    private static void Type(CommandEngine e, params string[] inputs)
    {
        foreach (var i in inputs)
        {
            e.SubmitText(i);
        }
    }

    private static StyleTableDraft<DimStyle, DimStyleId> DimDraft(DrawingState s) =>
        new(s.DimStyles, s.CurrentDimStyleId, d => d.Id, d => d.Name, (d, name) => d with { Id = DimStyleId.New(), Name = name });

    /// <summary>Applies text to a field of a settings record, failing the test if the field rejects it.</summary>
    private static T Set<T>(IReadOnlyList<StyleField<T>> fields, T value, string label, string text)
        where T : class
    {
        var (updated, error) = Field(fields, label).Set(value, text);
        Assert.Null(error);
        return Assert.IsType<T>(updated);
    }

    private static StyleField<T> Field<T>(IReadOnlyList<StyleField<T>> fields, string label)
        where T : class => fields.Single(f => f.Label == label);

    [Fact]
    public void Dimension_style_dialog_edits_restyle_existing_dimensions_in_one_undo_step()
    {
        var (doc, e) = Drawing();
        Type(e, "DLI", "0,0", "3600,0", "1800,-500");
        var undoBefore = doc.UndoCount;
        var draft = DimDraft(doc.State);
        var fields = StyleDialogFields.Dimension(LengthFormatter.For(doc.State));

        Assert.Null(draft.Set(Field(fields, "Overall scale"), "50"));
        Assert.Null(draft.Set(Field(fields, "Text height"), "3"));
        var copy = draft.AddCopyOfSelected();
        Assert.Equal("Standard copy", copy.Name);
        Assert.Null(draft.Set(Field(fields, "Name"), "Plans 1:50"));
        draft.MakeSelectedCurrent();
        Assert.Equal(undoBefore, doc.UndoCount); // nothing reached the drawing before OK

        var result = StyleTableEdits.CommitDimStyles(doc, draft.Styles, draft.Current);

        Assert.True(result.Success, result.Message);
        Assert.Equal(undoBefore + 1, doc.UndoCount);
        Assert.Equal("Plans 1:50", doc.State.DimStyles.Single(d => d.Id == doc.State.CurrentDimStyleId).Name);
        var dim = Assert.Single(doc.State.Entities.Values.OfType<DimensionEntity>());
        Assert.Equal(50, dim.Style.Scale);
        Assert.Equal(3, dim.Style.TextHeight);

        doc.Undo();
        Assert.Equal(DimStyleId.Standard, doc.State.CurrentDimStyleId);
        Assert.Single(doc.State.DimStyles);
        Assert.Equal(1, Assert.Single(doc.State.Entities.Values.OfType<DimensionEntity>()).Style.Scale);
    }

    [Fact]
    public void Standard_keeps_its_name_and_names_must_be_unique()
    {
        var (doc, _) = Drawing();
        var draft = DimDraft(doc.State);
        var fields = StyleDialogFields.Dimension(LengthFormatter.For(doc.State));
        Assert.Contains("cannot be changed", draft.Set(Field(fields, "Name"), "Mine"), StringComparison.Ordinal);

        draft.AddCopyOfSelected();
        Assert.Null(draft.Set(Field(fields, "Name"), "STANDARD"));
        var result = StyleTableEdits.CommitDimStyles(doc, draft.Styles, draft.Current);
        Assert.False(result.Success);
        Assert.Single(doc.State.DimStyles);

        var renamed = doc.State.DimStyles[0] with { Name = "Other" };
        Assert.False(StyleTableEdits.CommitDimStyles(doc, [renamed], DimStyleId.Standard).Success);
    }

    [Fact]
    public void Committing_an_unchanged_table_adds_no_undo_step_and_styles_cannot_be_removed()
    {
        var (doc, _) = Drawing();
        var draft = DimDraft(doc.State);
        var undo = doc.UndoCount;
        var result = StyleTableEdits.CommitDimStyles(doc, draft.Styles, draft.Current);
        Assert.True(result.Success);
        Assert.Equal("Nothing changed.", result.Message);
        Assert.Equal(undo, doc.UndoCount);

        draft.AddCopyOfSelected();
        Assert.True(StyleTableEdits.CommitDimStyles(doc, draft.Styles, draft.Current).Success);
        Assert.False(StyleTableEdits.CommitDimStyles(doc, [doc.State.DimStyles[0]], DimStyleId.Standard).Success);
        Assert.Equal(2, doc.State.DimStyles.Count);
    }

    [Fact]
    public void Style_fields_reject_bad_values_with_a_message_and_keep_the_style()
    {
        var (doc, _) = Drawing();
        var draft = DimDraft(doc.State);
        var fields = StyleDialogFields.Dimension(LengthFormatter.For(doc.State));
        var before = draft.SelectedStyle;
        Assert.NotNull(draft.Set(Field(fields, "Text height"), "-2"));
        Assert.NotNull(draft.Set(Field(fields, "Text height"), "abc"));
        Assert.NotNull(draft.Set(Field(fields, "Decimal places"), "7"));
        Assert.Same(before, draft.SelectedStyle);
    }

    [Fact]
    public void Text_and_leader_style_tables_commit_through_the_same_rules()
    {
        var (doc, _) = Drawing();
        var s = doc.State;
        var text = new StyleTableDraft<TextStyle, TextStyleId>(s.TextStyles, s.CurrentTextStyleId, t => t.Id, t => t.Name, (t, n) => t with { Id = TextStyleId.New(), Name = n });
        text.AddCopyOfSelected();
        Assert.Null(text.Set(Field(StyleDialogFields.Text(LengthFormatter.For(s)), "Height"), "2.5"));
        text.MakeSelectedCurrent();
        Assert.True(StyleTableEdits.CommitTextStyles(doc, text.Styles, text.Current).Success);
        Assert.Equal(2.5, doc.State.TextStyles.Single(t => t.Id == doc.State.CurrentTextStyleId).Height);

        s = doc.State;
        var leader = new StyleTableDraft<LeaderStyle, LeaderStyleId>(s.LeaderStyles, s.CurrentLeaderStyleId, l => l.Id, l => l.Name, (l, n) => l with { Id = LeaderStyleId.New(), Name = n });
        Assert.Null(leader.Set(Field(StyleDialogFields.Leader(LengthFormatter.For(s)), "Arrow kind"), "Dot"));
        Assert.True(StyleTableEdits.CommitLeaderStyles(doc, leader.Styles, leader.Current).Success);
        Assert.Equal(LeaderArrow.Dot, doc.State.LeaderStyles.Single().Arrow);
    }

    [Fact]
    public void Units_dialog_changes_units_and_precision_in_one_undo_step()
    {
        var (doc, e) = Drawing(LengthUnit.Foot);
        Type(e, "LINE", "0,0", "12,0", "");
        var undo = doc.UndoCount;
        var choice = UnitsChoice.From(doc.State);
        var fields = SettingsForms.Units();
        choice = Set(fields, choice, "Units", "Inches");
        choice = Set(fields, choice, "Smallest fraction, 1/n inch", "8");

        var result = SettingsForms.CommitUnits(doc, choice);

        Assert.True(result.Success, result.Message);
        Assert.StartsWith("Units set to in (objects rescaled).", result.Message, StringComparison.Ordinal);
        Assert.Equal(undo + 1, doc.UndoCount);
        Assert.Equal(LengthUnit.Inch, doc.State.Units);
        Assert.Equal(8, doc.State.Precision.FractionDenominator);
        Assert.Equal(144, doc.State.Entities.Values.OfType<LineEntity>().Single().End.X, 1e-9);

        doc.Undo();
        Assert.Equal(LengthUnit.Foot, doc.State.Units);
        Assert.Null(doc.State.Precision.FractionDenominator);
    }

    [Fact]
    public void Units_dialog_keeps_numbers_when_asked_or_when_unitless_and_rejects_bad_precision()
    {
        var (doc, e) = Drawing();
        Type(e, "LINE", "0,0", "100,0", "");
        var choice = UnitsChoice.From(doc.State) with { Units = LengthUnit.Unitless, Rescale = true };
        Assert.True(SettingsForms.CommitUnits(doc, choice).Message.Contains("(numbers kept)", StringComparison.Ordinal));
        Assert.Equal(100, doc.State.Entities.Values.OfType<LineEntity>().Single().End.X);

        var decimals = Field(SettingsForms.Units(), "Decimal places");
        Assert.Equal(DisplayPrecision.DecimalPlacesRule, decimals.Set(choice, "9").Error);
        Assert.Null(decimals.Set(choice, " ").Style!.DecimalPlaces);
        var undo = doc.UndoCount;
        Assert.Equal("Nothing changed.", SettingsForms.CommitUnits(doc, UnitsChoice.From(doc.State)).Message);
        Assert.Equal(undo, doc.UndoCount);
    }

    [Fact]
    public void Drafting_dialog_sets_snap_spacing_as_an_edit_and_the_aids_as_settings()
    {
        var (doc, _) = Drawing();
        var settings = new DraftingSettings();
        var choice = DraftingChoice.From(doc.State, settings);
        var fields = SettingsForms.Drafting(LengthFormatter.For(doc.State));
        var snaps = fields.SkipWhile(f => f.Group != "Object snaps").ToList();
        Assert.Equal(14, snaps.Count);
        Assert.All(snaps, f => Assert.Equal(StyleFieldKind.Check, f.Kind));
        choice = Set(fields, choice, "Snap spacing", "25");
        choice = Set(fields, choice, "Angle constraint", "Polar tracking (F10)");
        choice = Set(fields, choice, "Polar angle (degrees)", "15");
        choice = Set(fields, choice, "Extension", "true");
        choice = Set(fields, choice, "Endpoint", "false");
        Assert.NotNull(Field(fields, "Polar angle (degrees)").Set(choice, "200").Error);

        var undo = doc.UndoCount;
        Assert.True(SettingsForms.CommitDrafting(doc, settings, choice).Success);
        Assert.Equal(25, doc.State.SnapSpacing);
        Assert.Equal(undo + 1, doc.UndoCount);
        Assert.True(settings.Polar);
        Assert.False(settings.Ortho);
        Assert.Equal(15, settings.PolarIncrementDegrees);
        Assert.True(settings.Modes.HasFlag(ObjectSnapModes.Extension));
        Assert.False(settings.Modes.HasFlag(ObjectSnapModes.Endpoint));

        Assert.True(SettingsForms.CommitDrafting(doc, settings, DraftingChoice.From(doc.State, settings)).Success);
        Assert.Equal(undo + 1, doc.UndoCount); // unchanged snap spacing adds no undo step
    }

    [Fact]
    public void Options_fields_validate_crosshair_and_autosave()
    {
        var choice = new OptionsChoice(100, null, true, true, 5, true);
        var fields = SettingsForms.Options();
        Assert.Equal(25, Field(fields, "Crosshair size (%)").Set(choice, "25").Style!.CrosshairSizePercent);
        Assert.NotNull(Field(fields, "Crosshair size (%)").Set(choice, "0").Error);
        Assert.NotNull(Field(fields, "Crosshair size (%)").Set(choice, "12.5").Error);
        Assert.Equal(CadColor.FromRgb(255, 255, 0), Field(fields, "Crosshair colour").Set(choice, "#FFFF00").Style!.CrosshairColor);
        Assert.Null(Field(fields, "Crosshair colour").Set(choice with { CrosshairColor = CadColor.FromRgb(1, 2, 3) }, "").Style!.CrosshairColor);
        Assert.NotNull(Field(fields, "Crosshair colour").Set(choice, "ByLayer").Error);
        Assert.False(Field(fields, "Theme").Set(choice, "Light").Style!.DarkTheme);
        Assert.NotNull(Field(fields, "Autosave every (minutes)").Set(choice, "2000").Error);
        Assert.Equal(0, Field(fields, "Autosave every (minutes)").Set(choice, "0").Style!.AutosaveMinutes);
    }

    [Fact]
    public void Command_line_versions_stay_available_with_a_leading_dash()
    {
        var registry = CommandCatalog.CreateDefault();
        foreach (var name in new[] { "-DIMSTYLE", "-D", "-STYLE", "-ST", "-MLEADERSTYLE", "-MLS", "-UNITS", "-UN", "-OSNAP", "-OS" })
        {
            Assert.True(registry.TryResolve(name, out _), name);
        }

        Assert.Equal("Geometric center", SettingsForms.ModeName(ObjectSnapModes.GeometricCenter));
    }
}
