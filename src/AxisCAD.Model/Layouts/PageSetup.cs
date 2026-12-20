using System.Collections.Immutable;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

public enum PaperOrientation
{
    Portrait,
    Landscape,
}

/// <summary>
/// A sheet size in millimetres, listed short side first (A4 is 210 × 297). Orientation decides which side is
/// horizontal on the page. Letter and Legal are their exact inch sizes converted to millimetres.
/// </summary>
public sealed record PaperSize(string Name, double WidthMm, double HeightMm)
{
    public const double MinSideMm = 10;

    /// <summary>Largest side accepted (PDF readers commonly limit pages to 200 in = 5080 mm).</summary>
    public const double MaxSideMm = 5000;

    public static PaperSize A0 { get; } = new("A0", 841, 1189);
    public static PaperSize A1 { get; } = new("A1", 594, 841);
    public static PaperSize A2 { get; } = new("A2", 420, 594);
    public static PaperSize A3 { get; } = new("A3", 297, 420);
    public static PaperSize A4 { get; } = new("A4", 210, 297);
    public static PaperSize Letter { get; } = new("Letter", 8.5 * 25.4, 11 * 25.4);
    public static PaperSize Legal { get; } = new("Legal", 8.5 * 25.4, 14 * 25.4);

    public static ImmutableArray<PaperSize> Standard { get; } = [A4, A3, A2, A1, A0, Letter, Legal];

    public static PaperSize? FindStandard(string? name) =>
        Standard.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>A custom size; the name records its dimensions.</summary>
    public static PaperSize Custom(double widthMm, double heightMm) =>
        new(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Custom {widthMm:0.###} x {heightMm:0.###} mm"), widthMm, heightMm);

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 64)
        {
            return "The paper size needs a name of at most 64 characters.";
        }

        foreach (var side in new[] { WidthMm, HeightMm })
        {
            if (!double.IsFinite(side) || side < MinSideMm || side > MaxSideMm)
            {
                return $"Paper sides must be between {MinSideMm:0} and {MaxSideMm:0} mm.";
            }
        }

        return null;
    }

    public override string ToString() => FindStandard(Name) is not null
        ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Name} ({WidthMm:0.#} × {HeightMm:0.#} mm)")
        : Name;
}

/// <summary>Unprintable border of a page in millimetres, measured from each edge.</summary>
public readonly record struct PaperMargins(double Left, double Bottom, double Right, double Top)
{
    public static PaperMargins Uniform(double mm) => new(mm, mm, mm, mm);

    public bool IsValid =>
        double.IsFinite(Left) && double.IsFinite(Bottom) && double.IsFinite(Right) && double.IsFinite(Top)
        && Left >= 0 && Bottom >= 0 && Right >= 0 && Top >= 0;
}

/// <summary>
/// Physical page of a layout or plot (PRT-01/02): paper, orientation, margins and the plot profile by name.
/// Paper coordinates are millimetres with the origin at the lower-left corner of the page.
/// </summary>
public sealed record PageSetup(PaperSize Paper, PaperOrientation Orientation, PaperMargins Margins, string PlotProfile)
{
    public const string DefaultProfile = "Color";

    /// <summary>A3 landscape, 10 mm margins, colour output.</summary>
    public static PageSetup Default { get; } = new(PaperSize.A3, PaperOrientation.Landscape, PaperMargins.Uniform(10), DefaultProfile);

    /// <summary>Page width as placed (after orientation), mm.</summary>
    public double PageWidth => Orientation == PaperOrientation.Landscape ? Math.Max(Paper.WidthMm, Paper.HeightMm) : Math.Min(Paper.WidthMm, Paper.HeightMm);

    /// <summary>Page height as placed (after orientation), mm.</summary>
    public double PageHeight => Orientation == PaperOrientation.Landscape ? Math.Min(Paper.WidthMm, Paper.HeightMm) : Math.Max(Paper.WidthMm, Paper.HeightMm);

    public Bounds2 PageBounds => new(0, 0, PageWidth, PageHeight);

    /// <summary>The area inside the margins.</summary>
    public Bounds2 PrintableBounds => new(Margins.Left, Margins.Bottom, PageWidth - Margins.Right, PageHeight - Margins.Top);

    public string? Validate()
    {
        if (Paper is null)
        {
            return "The page has no paper size.";
        }

        if (Paper.Validate() is { } paperError)
        {
            return paperError;
        }

        if (!Enum.IsDefined(Orientation))
        {
            return "Unknown paper orientation.";
        }

        if (!Margins.IsValid)
        {
            return "Margins must be zero or positive.";
        }

        var p = PrintableBounds;
        if (p.Width < PaperSize.MinSideMm || p.Height < PaperSize.MinSideMm)
        {
            return $"The margins leave less than {PaperSize.MinSideMm:0} mm to print on.";
        }

        return string.IsNullOrWhiteSpace(PlotProfile) || PlotProfile.Length > 64
            ? "The plot profile needs a name of at most 64 characters."
            : null;
    }
}
