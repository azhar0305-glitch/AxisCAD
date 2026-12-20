using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Input;

[Flags]
public enum ObjectSnapModes
{
    None = 0,
    Endpoint = 1,
    Midpoint = 2,
    Center = 4,
    Quadrant = 8,
    Intersection = 16,
    Perpendicular = 32,
    Nearest = 64,
    Node = 128,
    Tangent = 256,

    /// <summary>Where a block reference or text was placed (D-043).</summary>
    Insertion = 512,

    /// <summary>The area centroid of a closed polyline (D-043).</summary>
    GeometricCenter = 1024,

    /// <summary>Where two lines, arcs or circles would meet if extended (D-043).</summary>
    ApparentIntersection = 2048,

    /// <summary>Along the continuation of a line or arc picked up by hovering (D-043).</summary>
    Extension = 4096,

    /// <summary>Parallel to a line picked up by hovering, through the previous point (D-043).</summary>
    Parallel = 8192,

    All = Endpoint | Midpoint | Center | Quadrant | Intersection | Perpendicular | Nearest | Node | Tangent
        | Insertion | GeometricCenter | ApparentIntersection | Extension | Parallel,
}

/// <summary>
/// Per-session drafting aids (not stored in drawings). The status bar reflects this state, and the
/// cursor resolver reads it, so what the toggles show is what the engine does. ORTHO and polar tracking
/// are mutually exclusive: turning one on turns the other off.
/// </summary>
public sealed class DraftingSettings
{
    public const ObjectSnapModes DefaultModes =
        ObjectSnapModes.Endpoint | ObjectSnapModes.Midpoint | ObjectSnapModes.Center | ObjectSnapModes.Intersection | ObjectSnapModes.Node
        | ObjectSnapModes.Insertion;

    /// <summary>Modes added in D-043; a saved list without any of them predates them.</summary>
    private const ObjectSnapModes AddedInD043 = ObjectSnapModes.Insertion | ObjectSnapModes.GeometricCenter
        | ObjectSnapModes.ApparentIntersection | ObjectSnapModes.Extension | ObjectSnapModes.Parallel;

    /// <summary>
    /// Snap modes from saved names (unknown names ignored). Lists saved before D-043 snapped text and block insertion
    /// points as Node; such a list with Node on gets Insertion too, so those points keep snapping.
    /// </summary>
    public static ObjectSnapModes ParseModes(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var modes = ObjectSnapModes.None;
        foreach (var name in names)
        {
            if (Enum.TryParse<ObjectSnapModes>(name, ignoreCase: true, out var m) && Enum.IsDefined(m) && m is not ObjectSnapModes.All)
            {
                modes |= m;
            }
        }

        if ((modes & AddedInD043) == 0 && (modes & ObjectSnapModes.Node) != 0)
        {
            modes |= ObjectSnapModes.Insertion;
        }

        return modes;
    }

    private bool _ortho;
    private bool _polar;
    private bool _gridSnap;
    private bool _grid = true;
    private bool _objectSnap = true;
    private ObjectSnapModes _modes = DefaultModes;
    private double _polarIncrement = 45;
    private bool _objectTracking;
    private bool _dynamicInput = true;
    private bool _isometric;
    private bool _showConstraints = true;
    private IsoPlane _isoPlane = IsoPlane.Top;
    private int _crosshairSize = FullCrosshair;
    private CadColor? _crosshairColor;
    private bool _showAxisIcon = true;

    public event EventHandler? Changed;

    /// <summary>The crosshair size that reaches the edges of the drawing area.</summary>
    public const int FullCrosshair = 100;

    /// <summary>
    /// Crosshair arm length as a percentage of the drawing area, 1 to 100 (D-060): each arm is this share of the area's
    /// larger side long. 100 runs the lines from edge to edge.
    /// </summary>
    public int CrosshairSizePercent
    {
        get => _crosshairSize;
        set
        {
            if (value is < 1 or > FullCrosshair)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "The crosshair size must be a whole number from 1 to 100.");
            }

            Set(ref _crosshairSize, value);
        }
    }

    /// <summary>Show the X/Y axis icon in model space: at the origin when it fits there, otherwise at the lower-left corner (D-060).</summary>
    public bool ShowAxisIcon
    {
        get => _showAxisIcon;
        set => Set(ref _showAxisIcon, value);
    }

    /// <summary>The crosshair colour, or null for the theme's colour (D-060). Only explicit RGB colours are accepted.</summary>
    public CadColor? CrosshairColor
    {
        get => _crosshairColor;
        set
        {
            if (value is { Kind: not CadColorKind.Rgb })
            {
                throw new ArgumentException("The crosshair colour must be an RGB colour.", nameof(value));
            }

            Set(ref _crosshairColor, value);
        }
    }

    /// <summary>Object snap tracking: guides from snap points picked up by hovering (D-048).</summary>
    public bool ObjectTracking
    {
        get => _objectTracking;
        set => Set(ref _objectTracking, value);
    }

    /// <summary>Dynamic input: the prompt, typed input and length/angle shown beside the pointer (D-048).</summary>
    public bool DynamicInput
    {
        get => _dynamicInput;
        set => Set(ref _dynamicInput, value);
    }

    /// <summary>Isometric drafting: ORTHO, grid snap, the grid and isocircles follow <see cref="IsoPlane"/> (D-048).</summary>
    public bool Isometric
    {
        get => _isometric;
        set => Set(ref _isometric, value);
    }

    /// <summary>Show constraint markers and dimensional constraint labels on screen (D-054; never plotted).</summary>
    public bool ShowConstraints
    {
        get => _showConstraints;
        set => Set(ref _showConstraints, value);
    }

    public IsoPlane IsoPlane
    {
        get => _isoPlane;
        set
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            Set(ref _isoPlane, value);
        }
    }

    /// <summary>The isometric plane in effect, or null when isometric drafting is off.</summary>
    public IsoPlane? ActiveIsoPlane => _isometric ? _isoPlane : null;

    public bool Ortho
    {
        get => _ortho;
        set
        {
            if (Set(ref _ortho, value) && value)
            {
                Set(ref _polar, false);
            }
        }
    }

    public bool Polar
    {
        get => _polar;
        set
        {
            if (Set(ref _polar, value) && value)
            {
                Set(ref _ortho, false);
            }
        }
    }

    public bool GridSnap
    {
        get => _gridSnap;
        set => Set(ref _gridSnap, value);
    }

    public bool Grid
    {
        get => _grid;
        set => Set(ref _grid, value);
    }

    public bool ObjectSnap
    {
        get => _objectSnap;
        set => Set(ref _objectSnap, value);
    }

    public ObjectSnapModes Modes
    {
        get => _modes;
        set => Set(ref _modes, value & ObjectSnapModes.All);
    }

    /// <summary>Polar tracking increment in degrees, in (0, 180].</summary>
    public double PolarIncrementDegrees
    {
        get => _polarIncrement;
        set
        {
            if (!(value > 0 && value <= 180) || !double.IsFinite(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), "The polar increment must be greater than 0 and at most 180 degrees.");
            }

            Set(ref _polarIncrement, value);
        }
    }

    public double PolarIncrementRadians => Angles.DegreesToRadians(_polarIncrement);

    /// <summary>Last OFFSET distance in drawing units (null until one is entered).</summary>
    public double? OffsetDistance { get; set; }

    /// <summary>FILLET radius in drawing units (0 makes a sharp corner).</summary>
    public double FilletRadius { get; set; }

    /// <summary>CHAMFER distances along the first and second object.</summary>
    public double ChamferFirst { get; set; }

    public double ChamferSecond { get; set; }

    /// <summary>Last text height entered in drawing units (null until one is entered).</summary>
    public double? TextHeight { get; set; }

    /// <summary>Last hatch pattern used (null until HATCH sets one; spacing is then derived from the drawing units).</summary>
    public HatchPattern? Hatch { get; set; }

    /// <summary>Last block inserted (INSERT offers it as the default).</summary>
    public string? LastBlockName { get; set; }

    /// <summary>Whether FILLET/CHAMFER trim or extend the selected objects to the new corner.</summary>
    public bool CornerTrim { get; set; } = true;

    private bool Set<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }
}
