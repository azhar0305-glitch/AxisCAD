using System.Collections.Immutable;
using System.Text.Json;

namespace AxisCAD.IO.Native;

/// <summary>
/// User preferences kept between sessions (UI-05): theme, drafting aids, autosave interval and recently used
/// drawings. Never stored in drawings. Snap modes are kept by name so the file does not depend on enum values.
/// </summary>
public sealed record UserPreferences
{
    public const int MaxRecentFiles = 10;

    public bool DarkTheme { get; init; } = true;
    public bool Grid { get; init; } = true;
    public bool GridSnap { get; init; }
    public bool Ortho { get; init; }
    public bool Polar { get; init; }
    public double PolarIncrementDegrees { get; init; } = 45;
    public bool ObjectSnap { get; init; } = true;

    /// <summary>Object snap tracking, dynamic input and isometric drafting (D-048).</summary>
    public bool ObjectTracking { get; init; }

    public bool DynamicInput { get; init; } = true;

    /// <summary>Show constraint markers and labels (D-054).</summary>
    public bool ShowConstraints { get; init; } = true;

    public bool Isometric { get; init; }

    /// <summary>"left", "top" or "right".</summary>
    public string IsoPlane { get; init; } = "top";

    /// <summary>Show layer lineweights on screen at their physical width (off: hairlines).</summary>
    public bool ShowLineweights { get; init; }

    /// <summary>Crosshair arm length as a percentage of the drawing area, 1 to 100; 100 reaches the edges (D-060).</summary>
    public int CrosshairSizePercent { get; init; } = MaxCrosshairSizePercent;

    /// <summary>Crosshair colour as "#RRGGBB", or null for the theme's colour (D-060).</summary>
    public string? CrosshairColor { get; init; }

    /// <summary>Show the X/Y axis icon in model space (D-060).</summary>
    public bool ShowAxisIcon { get; init; } = true;

    /// <summary>Zoom out when a command adds objects outside the view (D-062).</summary>
    public bool ZoomToNewObjects { get; init; } = true;

    /// <summary>Picking an object in a group picks the whole group (D-066).</summary>
    public bool SelectGroups { get; init; } = true;

    public const int MinCrosshairSizePercent = 1;
    public const int MaxCrosshairSizePercent = 100;

    /// <summary>Show the properties and layers panel at the right of the drawing (off by default).</summary>
    public bool ShowInspector { get; init; }

    /// <summary>The toolbar shows only its tabs, leaving the room to the drawing.</summary>
    public bool RibbonCollapsed { get; init; }

    /// <summary>Running object snap modes by name (null: the application default).</summary>
    public ImmutableArray<string>? SnapModes { get; init; }

    /// <summary>Autosave interval in minutes; 0 turns autosave off.</summary>
    public double AutosaveMinutes { get; init; } = 5;

    /// <summary>Full paths, most recent first, without duplicates (ignoring case).</summary>
    public ImmutableArray<string> RecentFiles { get; init; } = [];

    /// <summary>These preferences with <paramref name="path"/> moved to the top of the recent list.</summary>
    public UserPreferences WithRecent(string path)
    {
        var full = Path.GetFullPath(path);
        return this with
        {
            RecentFiles = [full, .. RecentFiles.Where(p => !string.Equals(p, full, StringComparison.OrdinalIgnoreCase)).Take(MaxRecentFiles - 1)],
        };
    }

    public UserPreferences WithoutRecent(string path) =>
        this with { RecentFiles = [.. RecentFiles.Where(p => !string.Equals(p, path, StringComparison.OrdinalIgnoreCase))] };
}

/// <summary>
/// Loads and saves <see cref="UserPreferences"/> as versioned JSON with safe replacement. A missing, unreadable or
/// newer file gives the defaults (and is left untouched); individual bad values fall back to their defaults.
/// </summary>
public static class PreferencesStore
{
    public const int CurrentVersion = 1;
    private const string FormatId = "AxisCAD.Preferences";
    private const int MaxFileBytes = 1 << 20;
    private const int MaxPathLength = 32_767;

    public static string DefaultPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AxisCAD", "Preferences.json");

    /// <summary>Reads preferences; <paramref name="problem"/> explains why defaults were used, if they were.</summary>
    public static UserPreferences Load(string path, out string? problem)
    {
        problem = null;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return new UserPreferences();
            }

            if (info.Length > MaxFileBytes)
            {
                problem = "The preferences file is too large; defaults are used.";
                return new UserPreferences();
            }

            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("format", out var f) || f.ValueKind != JsonValueKind.String || f.GetString() != FormatId)
            {
                problem = "The preferences file is not recognised; defaults are used.";
                return new UserPreferences();
            }

            if (!root.TryGetProperty("version", out var v) || !v.TryGetInt32(out var version) || version < 1 || version > CurrentVersion)
            {
                problem = "The preferences file has an unsupported version; defaults are used and the file is not overwritten.";
                return new UserPreferences();
            }

            return Parse(root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            problem = $"The preferences could not be read ({ex.Message}); defaults are used.";
            return new UserPreferences();
        }
    }

    /// <summary>True when the file at <paramref name="path"/> may be replaced (absent, ours and not newer).</summary>
    public static bool CanOverwrite(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return true;
            }

            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            return !(doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("version", out var v) && v.TryGetInt32(out var version) && version > CurrentVersion);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return true; // unreadable or damaged: replacing it with valid preferences is the repair
        }
    }

    public static void Save(string path, UserPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        AtomicFileWriter.WriteAllBytes(path, Serialize(preferences));
    }

    public static byte[] Serialize(UserPreferences p)
    {
        ArgumentNullException.ThrowIfNull(p);
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("format", FormatId);
            w.WriteNumber("version", CurrentVersion);
            w.WriteString("theme", p.DarkTheme ? "dark" : "light");
            w.WriteBoolean("grid", p.Grid);
            w.WriteBoolean("gridSnap", p.GridSnap);
            w.WriteBoolean("ortho", p.Ortho);
            w.WriteBoolean("polar", p.Polar);
            w.WriteNumber("polarIncrementDegrees", p.PolarIncrementDegrees);
            w.WriteBoolean("objectSnap", p.ObjectSnap);
            w.WriteBoolean("objectTracking", p.ObjectTracking);
            w.WriteBoolean("dynamicInput", p.DynamicInput);
            w.WriteBoolean("showConstraints", p.ShowConstraints);
            w.WriteBoolean("isometric", p.Isometric);
            w.WriteString("isoPlane", p.IsoPlane);
            w.WriteBoolean("showLineweights", p.ShowLineweights);
            w.WriteBoolean("showInspector", p.ShowInspector);
            w.WriteBoolean("ribbonCollapsed", p.RibbonCollapsed);
            w.WriteNumber("crosshairSizePercent", p.CrosshairSizePercent);
            w.WriteBoolean("showAxisIcon", p.ShowAxisIcon);
            w.WriteBoolean("zoomToNewObjects", p.ZoomToNewObjects);
            w.WriteBoolean("selectGroups", p.SelectGroups);
            if (p.CrosshairColor is { } crosshairColor)
            {
                w.WriteString("crosshairColor", crosshairColor);
            }

            if (p.SnapModes is { } modes)
            {
                w.WriteStartArray("snapModes");
                foreach (var m in modes)
                {
                    w.WriteStringValue(m);
                }

                w.WriteEndArray();
            }

            w.WriteNumber("autosaveMinutes", p.AutosaveMinutes);
            w.WriteStartArray("recentFiles");
            foreach (var file in p.RecentFiles)
            {
                w.WriteStringValue(file);
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        return ms.ToArray();
    }

    private static UserPreferences Parse(JsonElement root)
    {
        var d = new UserPreferences();
        var modes = root.TryGetProperty("snapModes", out var m) && m.ValueKind == JsonValueKind.Array
            ? m.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).Where(s => s.Length is > 0 and < 64).Take(32).ToImmutableArray()
            : (ImmutableArray<string>?)null;
        var recent = root.TryGetProperty("recentFiles", out var r) && r.ValueKind == JsonValueKind.Array
            ? r.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!)
                .Where(s => s.Length is > 0 and <= MaxPathLength && Path.IsPathFullyQualified(s))
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(UserPreferences.MaxRecentFiles).ToImmutableArray()
            : [];
        var polar = Number(root, "polarIncrementDegrees", d.PolarIncrementDegrees);
        var autosave = Number(root, "autosaveMinutes", d.AutosaveMinutes);
        var crosshairSize = Number(root, "crosshairSizePercent", d.CrosshairSizePercent);
        var crosshairColor = root.TryGetProperty("crosshairColor", out var cc) && cc.ValueKind == JsonValueKind.String
            && AxisCAD.Model.CadColor.TryParseHex(cc.GetString(), out var parsedColor) ? parsedColor.ToHex() : d.CrosshairColor;
        return new UserPreferences
        {
            DarkTheme = !(root.TryGetProperty("theme", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() == "light"),
            Grid = Bool(root, "grid", d.Grid),
            GridSnap = Bool(root, "gridSnap", d.GridSnap),
            Ortho = Bool(root, "ortho", d.Ortho),
            Polar = Bool(root, "polar", d.Polar),
            PolarIncrementDegrees = polar is > 0 and <= 180 ? polar : d.PolarIncrementDegrees,
            ObjectSnap = Bool(root, "objectSnap", d.ObjectSnap),
            ObjectTracking = Bool(root, "objectTracking", d.ObjectTracking),
            DynamicInput = Bool(root, "dynamicInput", d.DynamicInput),
            ShowConstraints = Bool(root, "showConstraints", d.ShowConstraints),
            Isometric = Bool(root, "isometric", d.Isometric),
            IsoPlane = root.TryGetProperty("isoPlane", out var iso) && iso.ValueKind == JsonValueKind.String && iso.GetString() is "left" or "top" or "right"
                ? iso.GetString()! : d.IsoPlane,
            ShowLineweights = Bool(root, "showLineweights", d.ShowLineweights),
            ShowInspector = Bool(root, "showInspector", d.ShowInspector),
            RibbonCollapsed = Bool(root, "ribbonCollapsed", d.RibbonCollapsed),
            CrosshairSizePercent = crosshairSize is >= UserPreferences.MinCrosshairSizePercent and <= UserPreferences.MaxCrosshairSizePercent
                && crosshairSize == Math.Floor(crosshairSize) ? (int)crosshairSize : d.CrosshairSizePercent,
            CrosshairColor = crosshairColor,
            ShowAxisIcon = Bool(root, "showAxisIcon", d.ShowAxisIcon),
            ZoomToNewObjects = Bool(root, "zoomToNewObjects", d.ZoomToNewObjects),
            SelectGroups = Bool(root, "selectGroups", d.SelectGroups),
            SnapModes = modes,
            AutosaveMinutes = autosave is >= 0 and <= 24 * 60 ? autosave : d.AutosaveMinutes,
            RecentFiles = recent,
        };
    }

    private static bool Bool(JsonElement e, string name, bool fallback) =>
        e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;

    private static double Number(JsonElement e, string name, double fallback) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && double.IsFinite(d) ? d : fallback;
}