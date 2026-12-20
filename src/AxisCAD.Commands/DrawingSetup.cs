using System.Globalization;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands;

/// <summary>
/// What NEW asks for (D-062): the units, the scale the drawing will be printed at and the paper. The new drawing gets
/// that annotation scale with annotative Standard styles, so text, dimensions and leaders come out at their paper size
/// when printed at that scale, and its first view shows the area the sheet covers.
/// </summary>
public sealed record DrawingSetup(LengthUnit Units, double Scale, PaperSize Paper, PaperOrientation Orientation)
{
    public static DrawingSetup Default(LengthUnit units) => new(units, 1, PaperSize.A3, PaperOrientation.Landscape);

    /// <summary>Scales offered for the units (typed scales such as 1:75 are accepted too).</summary>
    public static IReadOnlyList<string> ScaleChoices(LengthUnit units) => units is LengthUnit.Inch or LengthUnit.Foot
        ? ["1:1", "3\"=1'-0\"", "1-1/2\"=1'-0\"", "1\"=1'-0\"", "3/4\"=1'-0\"", "1/2\"=1'-0\"", "3/8\"=1'-0\"", "1/4\"=1'-0\"", "3/16\"=1'-0\"", "1/8\"=1'-0\"", "1/16\"=1'-0\"", "1:100", "1:200", "1:500"]
        : ["1:1", "1:2", "1:5", "1:10", "1:20", "1:25", "1:50", "1:100", "1:200", "1:250", "1:500", "1:1000", "2:1", "5:1", "10:1"];

    /// <summary>Reads a typed scale ("1:50", "50", "1/4\"=1'-0\"") into model units per paper unit.</summary>
    public static bool TryParseScale(string? text, LengthUnit units, out double scale, out string? error) =>
        AnnotationScaling.TryParse(text, units, out scale, out error);

    /// <summary>The paper's width and height in millimetres, as oriented.</summary>
    public (double Width, double Height) PaperMm => Orientation == PaperOrientation.Landscape
        ? (Math.Max(Paper.WidthMm, Paper.HeightMm), Math.Min(Paper.WidthMm, Paper.HeightMm))
        : (Math.Min(Paper.WidthMm, Paper.HeightMm), Math.Max(Paper.WidthMm, Paper.HeightMm));

    /// <summary>
    /// The model area the sheet covers at the scale, from the origin, in drawing units (a unitless drawing takes one
    /// unit per paper millimetre).
    /// </summary>
    public Bounds2 SheetArea
    {
        get
        {
            var perUnit = UnitConversion.MillimetersPerUnit(Units) ?? 1;
            var (w, h) = PaperMm;
            return new Bounds2(0, 0, w * Scale / perUnit, h * Scale / perUnit);
        }
    }

    /// <summary>"A3 landscape at 1:50 covers 21000 × 14850 mm."</summary>
    public string Describe()
    {
        var area = SheetArea;
        var unit = UnitConversion.Abbreviation(Units);
        var orientation = Orientation == PaperOrientation.Landscape ? "landscape" : "portrait";
        return string.Create(CultureInfo.InvariantCulture,
            $"{Paper.Name} {orientation} at {AnnotationScaling.Describe(Scale)} covers {area.Width:0.###} × {area.Height:0.###} {unit} of the drawing.");
    }

    /// <summary>Creates the new drawing (no undo history: this is its starting state).</summary>
    public CadDocument Create()
    {
        if (AnnotationScaling.Validate(Scale) is { } error)
        {
            throw new ArgumentException(error, nameof(Scale));
        }

        var state = DrawingState.CreateEmpty(Units);
        if (Scale != 1)
        {
            state = state with
            {
                AnnotationScale = Scale,
                TextStyles = [.. state.TextStyles.Select(t => t.Id == TextStyleId.Standard ? t with { Annotative = true } : t)],
                DimStyles = [.. state.DimStyles.Select(d => d.Id == DimStyleId.Standard ? d with { Annotative = true } : d)],
                LeaderStyles = [.. state.LeaderStyles.Select(l => l.Id == LeaderStyleId.Standard ? l with { Annotative = true } : l)],
            };
        }

        return new CadDocument(Guid.NewGuid(), state);
    }
}
