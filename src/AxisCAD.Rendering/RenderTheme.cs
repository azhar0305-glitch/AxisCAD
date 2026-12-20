using SkiaSharp;

namespace AxisCAD.Rendering;

/// <summary>Canvas colours. Crosshair and snap colours are configurable (REFERENCE_GUIDE design tokens).</summary>
public sealed record RenderTheme
{
    public required SKColor Background { get; init; }
    public required SKColor GridMinor { get; init; }
    public required SKColor GridMajor { get; init; }
    public required SKColor AxisX { get; init; }
    public required SKColor AxisY { get; init; }
    public required SKColor Foreground { get; init; }
    public required SKColor Selection { get; init; }
    public required SKColor Preview { get; init; }
    public required SKColor Crosshair { get; init; }
    public required SKColor WindowStroke { get; init; }
    public required SKColor WindowFill { get; init; }
    public required SKColor CrossingStroke { get; init; }
    public required SKColor CrossingFill { get; init; }
    public required SKColor SnapMarker { get; init; }
    public required SKColor Tracking { get; init; }
    public required SKColor Grip { get; init; }
    public required SKColor GripHot { get; init; }

    /// <summary>Constraint markers and dimensional constraint labels (D-054).</summary>
    public required SKColor Constraint { get; init; }

    public static RenderTheme Dark { get; } = new()
    {
        SnapMarker = new SKColor(0xF2, 0xB1, 0x34),
        Tracking = new SKColor(0x9F, 0xB4, 0xC8),
        Grip = new SKColor(0x4F, 0x8C, 0xF0),
        GripHot = new SKColor(0xF0, 0x5A, 0x4F),
        Constraint = new SKColor(0xC4, 0x9A, 0xF5),
        Background = new SKColor(0x10, 0x16, 0x1D),
        GridMinor = new SKColor(0x1A, 0x23, 0x2D),
        GridMajor = new SKColor(0x24, 0x31, 0x3E),
        AxisX = new SKColor(0xC0, 0x5A, 0x62),
        AxisY = new SKColor(0x4E, 0xA8, 0x6A),
        Foreground = new SKColor(0xE8, 0xEE, 0xF4),
        Selection = new SKColor(0x67, 0xA7, 0xFF),
        Preview = new SKColor(0x27, 0xC1, 0xB4),
        Crosshair = new SKColor(0xD0, 0xD8, 0xE0),
        WindowStroke = new SKColor(0x67, 0xA7, 0xFF),
        WindowFill = new SKColor(0x67, 0xA7, 0xFF, 0x26),
        CrossingStroke = new SKColor(0x5F, 0xD0, 0x8A),
        CrossingFill = new SKColor(0x5F, 0xD0, 0x8A, 0x26),
    };

    public static RenderTheme Light { get; } = new()
    {
        SnapMarker = new SKColor(0xC2, 0x6A, 0x00),
        Tracking = new SKColor(0x5A, 0x6B, 0x7C),
        Grip = new SKColor(0x1F, 0x6F, 0xE0),
        GripHot = new SKColor(0xD0, 0x30, 0x28),
        Constraint = new SKColor(0x74, 0x3A, 0xB5),
        Background = new SKColor(0xFA, 0xFB, 0xFC),
        GridMinor = new SKColor(0xEC, 0xEF, 0xF2),
        GridMajor = new SKColor(0xD6, 0xDC, 0xE2),
        AxisX = new SKColor(0xC2, 0x3B, 0x47),
        AxisY = new SKColor(0x2E, 0x8B, 0x4E),
        Foreground = new SKColor(0x14, 0x1A, 0x21),
        Selection = new SKColor(0x1F, 0x6F, 0xE0),
        Preview = new SKColor(0x0E, 0x8C, 0x82),
        Crosshair = new SKColor(0x3A, 0x45, 0x50),
        WindowStroke = new SKColor(0x1F, 0x6F, 0xE0),
        WindowFill = new SKColor(0x1F, 0x6F, 0xE0, 0x1F),
        CrossingStroke = new SKColor(0x1E, 0x9A, 0x55),
        CrossingFill = new SKColor(0x1E, 0x9A, 0x55, 0x1F),
    };

    /// <summary>Objects on a layout sheet: dark ink on white paper in either UI theme.</summary>
    public static RenderTheme Paper { get; } = Light with { Background = SKColors.White, GridMajor = new SKColor(0xB8, 0xC0, 0xC8) };
}
