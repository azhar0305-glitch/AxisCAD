using System.Globalization;
using AxisCAD.Commands.Input;
using AxisCAD.Model;

namespace AxisCAD.Commands.Properties;

/// <summary>What the units dialog asks for (D-061): the units, what happens to existing objects, and the display precision.</summary>
public sealed record UnitsChoice(LengthUnit Units, bool Rescale, int? DecimalPlaces, int? FractionDenominator)
{
    public static UnitsChoice From(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new UnitsChoice(state.Units, Rescale: true, state.Precision.DecimalPlaces, state.Precision.FractionDenominator);
    }

    public DisplayPrecision Precision => new(DecimalPlaces, FractionDenominator);
}

/// <summary>The drafting settings dialog's values (D-061). Snap spacing is saved with the drawing; the rest are user settings.</summary>
public sealed record DraftingChoice(
    double SnapSpacing,
    bool GridSnap,
    bool Grid,
    AngleConstraint Constraint,
    double PolarIncrementDegrees,
    bool ObjectTracking,
    bool DynamicInput,
    bool ObjectSnap,
    ObjectSnapModes Modes)
{
    public static DraftingChoice From(DrawingState state, DraftingSettings settings)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(settings);
        var constraint = settings.Ortho ? AngleConstraint.Ortho : settings.Polar ? AngleConstraint.Polar : AngleConstraint.None;
        return new DraftingChoice(state.SnapSpacing, settings.GridSnap, settings.Grid, constraint, settings.PolarIncrementDegrees,
            settings.ObjectTracking, settings.DynamicInput, settings.ObjectSnap, settings.Modes);
    }
}

/// <summary>Ortho and polar tracking exclude each other, so the drafting dialog offers them as one choice.</summary>
public enum AngleConstraint
{
    None,
    Ortho,
    Polar,
}

/// <summary>The options dialog's values (D-061): display and application settings, none of them saved in drawings.</summary>
public sealed record OptionsChoice(
    int CrosshairSizePercent,
    CadColor? CrosshairColor,
    bool ShowAxisIcon,
    bool DarkTheme,
    double AutosaveMinutes,
    bool ShowPropertiesPanel,
    bool ZoomToNewObjects = true,
    bool SelectGroups = true)
{
    public const double MaxAutosaveMinutes = 1440;
}

/// <summary>
/// The fields of the units, drafting settings and options dialogs, and how their values are applied (D-061). Each
/// dialog edits one settings record with <see cref="StyleField{TStyle}"/> fields, as the style dialogs edit a style.
/// </summary>
public static class SettingsForms
{
    private static readonly (string Name, LengthUnit Unit)[] UnitNames =
    [
        ("Millimetres", LengthUnit.Millimeter),
        ("Centimetres", LengthUnit.Centimeter),
        ("Metres", LengthUnit.Meter),
        ("Inches", LengthUnit.Inch),
        ("Feet", LengthUnit.Foot),
        ("Unitless", LengthUnit.Unitless),
    ];

    private const string RescaleText = "Rescale to keep their size";
    private const string KeepNumbersText = "Keep the numbers";
    private const string ThemeDark = "Dark";
    private const string ThemeLight = "Light";

    public static string UnitName(LengthUnit unit) => UnitNames.First(n => n.Unit == unit).Name;

    public static IReadOnlyList<StyleField<UnitsChoice>> Units() =>
    [
        new("Units", StyleFieldKind.Choice, c => UnitName(c.Units),
            (c, text) => UnitNames.FirstOrDefault(n => n.Name == text) is { Name: not null } n ? (c with { Units = n.Unit }, null) : (null, "Units: choose one of the listed units."),
            Choices: [.. UnitNames.Select(n => n.Name)],
            Help: "The real-world length of one drawing unit."),
        new("Existing objects", StyleFieldKind.Choice, c => c.Rescale ? RescaleText : KeepNumbersText,
            (c, text) => text switch
            {
                RescaleText => (c with { Rescale = true }, null),
                KeepNumbersText => (c with { Rescale = false }, null),
                _ => (null, "Existing objects: choose one of the listed options."),
            },
            Choices: [RescaleText, KeepNumbersText],
            Help: "When the units change: rescale keeps every object's real size; keep the numbers leaves coordinates as they are. Unitless drawings always keep the numbers."),
        OptionalWhole<UnitsChoice>("Decimal places", c => c.DecimalPlaces, (c, v) => c with { DecimalPlaces = v },
            DisplayPrecision.IsValidDecimalPlaces, DisplayPrecision.DecimalPlacesRule,
            string.Create(CultureInfo.InvariantCulture, $"For millimetre, centimetre, metre and unitless drawings: 0 to {DisplayPrecision.MaxDecimalPlaces}. Leave blank for the default.")),
        OptionalWhole<UnitsChoice>("Smallest fraction, 1/n inch", c => c.FractionDenominator, (c, v) => c with { FractionDenominator = v },
            DisplayPrecision.IsValidFractionDenominator, DisplayPrecision.FractionRule,
            string.Create(CultureInfo.InvariantCulture, $"For inch and foot drawings: n is 1, 2, 4 … {DisplayPrecision.MaxFractionDenominator}. Leave blank for the default.")),
    ];

    /// <summary>How lengths will read with the chosen units and precision.</summary>
    public static string UnitsSample(DrawingState state, UnitsChoice choice)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(choice);
        var preview = state with { Units = choice.Units, Precision = choice.Precision };
        var f = LengthFormatter.For(preview);
        return $"A length of 1234.5678 units reads {f.Format(1234.5678)} ({f.DescribePrecision()}). Display only: stored geometry is never rounded.";
    }

    /// <summary>Applies the units dialog: the unit change and the precision together as one undo step.</summary>
    public static EditResult CommitUnits(CadDocument document, UnitsChoice choice)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(choice);
        var state = document.State;
        var precision = choice.Precision;
        if (precision.Validate() is { } invalid)
        {
            return EditResult.Fail(invalid);
        }

        var unitsChange = choice.Units != state.Units;
        if (!unitsChange && precision == state.Precision)
        {
            return EditResult.Ok("Nothing changed.");
        }

        // An empty drawing has nothing to rescale, and a unitless side has no physical size: the numbers are kept.
        var rescale = choice.Rescale && !state.Entities.IsEmpty && UnitChange.CanRescale(state.Units, choice.Units);
        try
        {
            using var tx = document.BeginTransaction(unitsChange ? "Units" : "Display precision");
            if (unitsChange)
            {
                UnitChange.Apply(tx, choice.Units, rescale);
            }

            tx.Update(s => s with { Precision = precision });
            tx.Commit();
        }
        catch (Exception ex) when (ex is TransactionException or NotSupportedException)
        {
            return EditResult.Fail(ex.Message);
        }

        var shows = $"Lengths show {LengthFormatter.For(document.State).DescribePrecision()}.";
        if (!unitsChange)
        {
            return EditResult.Ok(shows);
        }

        var how = state.Entities.IsEmpty ? string.Empty : rescale ? " (objects rescaled)" : " (numbers kept)";
        return EditResult.Ok($"Units set to {UnitConversion.Abbreviation(choice.Units)}{how}. {shows}");
    }

    public static IReadOnlyList<StyleField<DraftingChoice>> Drafting(LengthFormatter f)
    {
        ArgumentNullException.ThrowIfNull(f);
        List<StyleField<DraftingChoice>> fields =
        [
            new("Snap spacing", StyleFieldKind.Text, c => StyleDialogFields.Exact(f, c.SnapSpacing),
                (c, text) =>
                {
                    var r = InputParser.ParseLength(text, f.Units);
                    return !r.Success ? (null, $"Snap spacing: {r.Error}")
                        : !(r.Value > 0) || !double.IsFinite(r.Value) ? (null, "Snap spacing must be greater than zero.")
                        : (c with { SnapSpacing = r.Value }, null);
                },
                Help: "The step grid snap moves in. Saved with the drawing.",
                Group: "Drafting aids"),
            Check<DraftingChoice>("Grid snap (F9)", c => c.GridSnap, (c, v) => c with { GridSnap = v }),
            Check<DraftingChoice>("Show grid (F7)", c => c.Grid, (c, v) => c with { Grid = v }),
            new("Angle constraint", StyleFieldKind.Choice, c => ConstraintName(c.Constraint),
                (c, text) => text switch
                {
                    "None" => (c with { Constraint = AngleConstraint.None }, null),
                    "Ortho (F8)" => (c with { Constraint = AngleConstraint.Ortho }, null),
                    "Polar tracking (F10)" => (c with { Constraint = AngleConstraint.Polar }, null),
                    _ => (null, "Angle constraint: choose one of the listed options."),
                },
                Choices: ["None", "Ortho (F8)", "Polar tracking (F10)"],
                Help: "Ortho keeps lines horizontal or vertical; polar tracking guides them to multiples of the polar angle."),
            new("Polar angle (degrees)", StyleFieldKind.Text, c => c.PolarIncrementDegrees.ToString("0.####", CultureInfo.InvariantCulture),
                (c, text) =>
                {
                    var r = InputParser.ParseNumber(text);
                    return r.Success && r.Value > 0 && r.Value <= 180 && double.IsFinite(r.Value)
                        ? (c with { PolarIncrementDegrees = r.Value }, null)
                        : (null, "The polar angle must be greater than 0 and at most 180 degrees.");
                },
                Help: "Polar tracking guides to multiples of this angle, for example 15, 30, 45 or 90."),
            Check<DraftingChoice>("Object snap tracking (F11)", c => c.ObjectTracking, (c, v) => c with { ObjectTracking = v }),
            Check<DraftingChoice>("Dynamic input (F12)", c => c.DynamicInput, (c, v) => c with { DynamicInput = v }),
            Check<DraftingChoice>("Object snap (F3)", c => c.ObjectSnap, (c, v) => c with { ObjectSnap = v },
                "Turns all the object snaps on the right on or off together."),
        ];

        var first = true;
        foreach (var mode in Enum.GetValues<ObjectSnapModes>().Where(m => m is not ObjectSnapModes.None and not ObjectSnapModes.All))
        {
            fields.Add(Check<DraftingChoice>(ModeName(mode), c => c.Modes.HasFlag(mode),
                (c, v) => c with { Modes = v ? c.Modes | mode : c.Modes & ~mode }, group: first ? "Object snaps" : null));
            first = false;
        }

        return fields;
    }

    /// <summary>
    /// Applies the drafting settings dialog. A changed snap spacing is a drawing edit (its own undo step); the drafting
    /// aids are user settings and take effect at once.
    /// </summary>
    public static EditResult CommitDrafting(CadDocument document, DraftingSettings settings, DraftingChoice choice)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(choice);
        if (!(choice.SnapSpacing > 0) || !double.IsFinite(choice.SnapSpacing))
        {
            return EditResult.Fail("Snap spacing must be greater than zero.");
        }

        if (!(choice.PolarIncrementDegrees > 0 && choice.PolarIncrementDegrees <= 180))
        {
            return EditResult.Fail("The polar angle must be greater than 0 and at most 180 degrees.");
        }

        if (!choice.SnapSpacing.Equals(document.State.SnapSpacing))
        {
            try
            {
                using var tx = document.BeginTransaction("Snap spacing");
                tx.Update(s => s with { SnapSpacing = choice.SnapSpacing });
                tx.Commit();
            }
            catch (TransactionException ex)
            {
                return EditResult.Fail(ex.Message);
            }
        }

        settings.GridSnap = choice.GridSnap;
        settings.Grid = choice.Grid;
        settings.Ortho = choice.Constraint == AngleConstraint.Ortho;
        settings.Polar = choice.Constraint == AngleConstraint.Polar;
        settings.PolarIncrementDegrees = choice.PolarIncrementDegrees;
        settings.ObjectTracking = choice.ObjectTracking;
        settings.DynamicInput = choice.DynamicInput;
        settings.ObjectSnap = choice.ObjectSnap;
        settings.Modes = choice.Modes;
        return EditResult.Ok("Drafting settings applied.");
    }

    public static IReadOnlyList<StyleField<OptionsChoice>> Options() =>
    [
        new("Crosshair size (%)", StyleFieldKind.Text, c => c.CrosshairSizePercent.ToString(CultureInfo.InvariantCulture),
            (c, text) =>
            {
                var r = InputParser.ParseNumber(text);
                return r.Success && r.Value == Math.Floor(r.Value) && r.Value is >= 1 and <= DraftingSettings.FullCrosshair
                    ? (c with { CrosshairSizePercent = (int)r.Value }, null)
                    : (null, "The crosshair size must be a whole number from 1 to 100.");
            },
            Help: "Each arm's length as a share of the drawing area; 100 reaches the edges.",
            Group: "Display"),
        new("Crosshair colour", StyleFieldKind.Text, c => c.CrosshairColor?.ToHex() ?? string.Empty,
            (c, text) =>
            {
                if (text.Trim().Length == 0)
                {
                    return (c with { CrosshairColor = null }, null);
                }

                return PropertyEditor.TryParseColor(text, out var color) && color.Kind == CadColorKind.Rgb
                    ? (c with { CrosshairColor = color }, null)
                    : (null, "Crosshair colour must be #RRGGBB or R,G,B (each 0-255), or blank for the theme's colour.");
            },
            Help: "#RRGGBB or R,G,B, for example #FFFF00 for yellow. Leave blank for the theme's colour."),
        Check<OptionsChoice>("Show the X/Y axis icon", c => c.ShowAxisIcon, (c, v) => c with { ShowAxisIcon = v }),
        new("Theme", StyleFieldKind.Choice, c => c.DarkTheme ? ThemeDark : ThemeLight,
            (c, text) => text switch
            {
                ThemeDark => (c with { DarkTheme = true }, null),
                ThemeLight => (c with { DarkTheme = false }, null),
                _ => (null, "Theme: choose Dark or Light."),
            },
            Choices: [ThemeDark, ThemeLight]),
        Check<OptionsChoice>("Show the properties panel", c => c.ShowPropertiesPanel, (c, v) => c with { ShowPropertiesPanel = v },
            "The properties and layers panel on the right."),
        Check<OptionsChoice>("Zoom out to show new objects drawn outside the view", c => c.ZoomToNewObjects, (c, v) => c with { ZoomToNewObjects = v },
            "After a command adds objects that are not wholly in view, the view zooms out to show them. ZOOM P goes back."),
        Check<OptionsChoice>("Picking an object in a group picks the whole group", c => c.SelectGroups, (c, v) => c with { SelectGroups = v },
            "Groups are made with GROUP. Ctrl+Shift+A turns this on or off."),
        new("Autosave every (minutes)", StyleFieldKind.Text, c => c.AutosaveMinutes.ToString("0.##", CultureInfo.InvariantCulture),
            (c, text) =>
            {
                var r = InputParser.ParseNumber(text);
                return r.Success && r.Value >= 0 && r.Value <= OptionsChoice.MaxAutosaveMinutes
                    ? (c with { AutosaveMinutes = r.Value }, null)
                    : (null, "Enter autosave minutes from 0 to 1440.");
            },
            Help: "Changed drawings are copied to the recovery folder at this interval. 0 turns autosave off.",
            Group: "Files"),
    ];

    private static string ConstraintName(AngleConstraint c) => c switch
    {
        AngleConstraint.Ortho => "Ortho (F8)",
        AngleConstraint.Polar => "Polar tracking (F10)",
        _ => "None",
    };

    /// <summary>"GeometricCenter" → "Geometric center".</summary>
    public static string ModeName(ObjectSnapModes mode)
    {
        var name = mode.ToString();
        var chars = new List<char> { name[0] };
        foreach (var ch in name[1..])
        {
            if (char.IsUpper(ch))
            {
                chars.Add(' ');
                chars.Add(char.ToLowerInvariant(ch));
            }
            else
            {
                chars.Add(ch);
            }
        }

        return new string([.. chars]);
    }

    private static StyleField<T> OptionalWhole<T>(string label, Func<T, int?> get, Func<T, int?, T> set, Func<int, bool> valid, string rule, string help)
        where T : class =>
        new(label, StyleFieldKind.Text, c => get(c)?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            (c, text) =>
            {
                if (text.Trim().Length == 0)
                {
                    return (set(c, null), null);
                }

                var r = InputParser.ParseNumber(text);
                return r.Success && r.Value == Math.Floor(r.Value) && r.Value is >= 0 and <= int.MaxValue && valid((int)r.Value)
                    ? (set(c, (int)r.Value), null)
                    : (null, rule);
            },
            Help: help);

    private static StyleField<T> Check<T>(string label, Func<T, bool> get, Func<T, bool, T> set, string? help = null, string? group = null)
        where T : class =>
        new(label, StyleFieldKind.Check, c => get(c) ? "true" : "false",
            (c, text) => bool.TryParse(text, out var v) ? (set(c, v), null) : (null, $"{label}: expected true or false."),
            Help: help,
            Group: group);
}
