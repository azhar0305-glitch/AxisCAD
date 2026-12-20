using System.Collections.Immutable;
using System.Text.Json;
using AxisCAD.IO.Native;

namespace AxisCAD.Plotting;

/// <summary>A plot profile file could not be read.</summary>
public sealed class PlotProfileException : Exception
{
    public PlotProfileException()
    {
    }

    public PlotProfileException(string message)
        : base(message)
    {
    }

    public PlotProfileException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// User plot profiles, one JSON file each (<c>name.axplot.json</c>) in a folder, by default
/// %APPDATA%\AxisCAD\PlotProfiles. The built-in profiles are not stored. Files are replaced atomically; a damaged
/// file is reported and skipped, never overwritten silently.
/// </summary>
public sealed class PlotProfileStore(string directory)
{
    public const string FormatId = "AxisCAD.PlotProfile";
    public const int SchemaVersion = 1;
    public const string Extension = ".axplot.json";
    private const long MaxFileBytes = 1024 * 1024;

    public string Directory { get; } = directory;

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AxisCAD", "PlotProfiles");

    /// <summary>Built-in profiles first, then readable user profiles by name. Unreadable files are listed in <paramref name="problems"/>.</summary>
    public ImmutableArray<PlotProfile> List(ICollection<string>? problems = null)
    {
        var result = ImmutableArray.CreateBuilder<PlotProfile>();
        result.AddRange(PlotProfile.BuiltIn);
        if (!System.IO.Directory.Exists(Directory))
        {
            return result.ToImmutable();
        }

        foreach (var file in System.IO.Directory.EnumerateFiles(Directory, "*" + Extension).Order(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var profile = Read(File.ReadAllBytes(file));
                if (result.Any(p => string.Equals(p.Name, profile.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    problems?.Add($"{Path.GetFileName(file)}: a profile named '{profile.Name}' already exists.");
                    continue;
                }

                result.Add(profile);
            }
            catch (Exception ex) when (ex is PlotProfileException or IOException or UnauthorizedAccessException)
            {
                problems?.Add($"{Path.GetFileName(file)}: {ex.Message}");
            }
        }

        return result.ToImmutable();
    }

    /// <summary>The profile with this name (built-in or stored), or null.</summary>
    public PlotProfile? Find(string name) =>
        List().FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    public void Save(PlotProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.IsBuiltIn || PlotProfile.BuiltIn.Any(b => string.Equals(b.Name, profile.Name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new PlotProfileException($"'{profile.Name}' is a built-in profile and cannot be replaced.");
        }

        if (profile.Validate() is { } error)
        {
            throw new PlotProfileException(error);
        }

        System.IO.Directory.CreateDirectory(Directory);
        AtomicFileWriter.WriteAllBytes(PathOf(profile.Name), Serialize(profile));
    }

    public void Delete(string name)
    {
        if (PlotProfile.BuiltIn.Any(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new PlotProfileException($"'{name}' is a built-in profile and cannot be deleted.");
        }

        var path = PathOf(name);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private string PathOf(string name) =>
        PlotProfile.ValidateName(name) is { } error ? throw new PlotProfileException(error) : Path.Combine(Directory, name + Extension);

    public static byte[] Serialize(PlotProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("format", FormatId);
            w.WriteNumber("schemaVersion", SchemaVersion);
            w.WriteString("name", profile.Name);
            w.WriteString("mode", profile.Mode switch
            {
                PlotColorMode.Grayscale => "grayscale",
                PlotColorMode.Monochrome => "monochrome",
                _ => "color",
            });
            w.WriteBoolean("printLineweights", profile.PrintLineweights);
            w.WriteNumber("defaultLineweightMm", profile.DefaultLineweightMm);
            w.WriteStartArray("pens");
            foreach (var pen in profile.Pens)
            {
                w.WriteStartObject();
                w.WriteString("source", pen.Source);
                if (pen.Output is { } c)
                {
                    w.WriteString("color", c.ToHex());
                }

                if (pen.WeightMm is { } weight)
                {
                    w.WriteNumber("weightMm", weight);
                }

                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        return ms.ToArray();
    }

    public static PlotProfile Read(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Length > MaxFileBytes)
        {
            throw new PlotProfileException("The profile file is too large.");
        }

        // Accept a UTF-8 byte order mark (text editors add one).
        if (bytes.Span.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            bytes = bytes[3..];
        }

        try
        {
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Str(root, "format") != FormatId)
            {
                throw new PlotProfileException("This is not an AxisCAD plot profile.");
            }

            if (!root.TryGetProperty("schemaVersion", out var v) || !v.TryGetInt32(out var version) || version < 1)
            {
                throw new PlotProfileException("The profile has no valid schema version.");
            }

            if (version > SchemaVersion)
            {
                throw new PlotProfileException($"The profile uses format version {version}, newer than this AxisCAD supports ({SchemaVersion}).");
            }

            var mode = Str(root, "mode") switch
            {
                "color" => PlotColorMode.Color,
                "grayscale" => PlotColorMode.Grayscale,
                "monochrome" => PlotColorMode.Monochrome,
                var m => throw new PlotProfileException($"Unknown colour mode '{m}'."),
            };
            var pens = ImmutableArray.CreateBuilder<PenOverride>();
            if (!root.TryGetProperty("pens", out var penArray) || penArray.ValueKind != JsonValueKind.Array)
            {
                throw new PlotProfileException("Missing pen table.");
            }

            foreach (var p in penArray.EnumerateArray())
            {
                if (p.ValueKind != JsonValueKind.Object)
                {
                    throw new PlotProfileException("A pen row is not an object.");
                }

                PlotColor? color = null;
                if (p.TryGetProperty("color", out _))
                {
                    color = PlotColor.TryParseHex(Str(p, "color"), out var c) ? c : throw new PlotProfileException("A pen colour is not #RRGGBB.");
                }

                pens.Add(new PenOverride(Str(p, "source"), color, p.TryGetProperty("weightMm", out _) ? Num(p, "weightMm") : null));
            }

            var profile = new PlotProfile(Str(root, "name"), mode)
            {
                PrintLineweights = root.TryGetProperty("printLineweights", out var lw) && lw.ValueKind is JsonValueKind.True or JsonValueKind.False
                    ? lw.GetBoolean()
                    : throw new PlotProfileException("Missing 'printLineweights'."),
                DefaultLineweightMm = Num(root, "defaultLineweightMm"),
                Pens = pens.ToImmutable(),
            };
            return profile.Validate() is { } error ? throw new PlotProfileException(error) : profile;
        }
        catch (JsonException ex)
        {
            throw new PlotProfileException("The profile is not valid JSON.", ex);
        }
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: <= 256 } s
            ? s
            : throw new PlotProfileException($"Missing or invalid '{name}'.");

    private static double Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && double.IsFinite(d)
            ? d
            : throw new PlotProfileException($"Missing or invalid '{name}'.");
}
