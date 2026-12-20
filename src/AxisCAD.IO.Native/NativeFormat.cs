using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.IO.Native;

/// <summary>A native file could not be read; the active document must stay unchanged.</summary>
public sealed class NativeFormatException : Exception
{
    public NativeFormatException()
    {
    }

    public NativeFormatException(string message)
        : base(message)
    {
    }

    public NativeFormatException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>A successfully read drawing.</summary>
public sealed record NativeDrawing(Guid DocumentId, DrawingState State);

/// <summary>A drawing read by RECOVER (D-065), with each part that was skipped or repaired.</summary>
public sealed record RecoveredDrawing(NativeDrawing Drawing, IReadOnlyList<string> Problems);

/// <summary>
/// Versioned JSON native format (.axcad), docs/DXF_AND_PRINTING.md "Native drawing contract".
/// Explicit reader/writer: no type names in the file, no reflection-based polymorphism, finite numbers only,
/// bounded sizes. Unknown properties within a supported schema version are ignored; newer versions are refused.
/// </summary>
public static class NativeFormat
{
    public const string FormatId = "AxisCAD";
    public const int CurrentSchemaVersion = 14; // 14: object groups and dimension breaks; 2: styles, text, dimensions, hatch; 3: blocks; 4: layouts and viewports; 5: linetype scale, construction lines; 6: display precision; 7: leaders and leader styles; 8: arc length and ordinate dimensions; 9: splines and wipeouts; 10: block attributes and tables; 11: transparency and annotation scale; 12: regions, gradients, images and external references; 13: parametric constraints

    /// <summary>
    /// The version written for a drawing that uses no leader features: such files stay readable by releases that
    /// only know schema 6 (D-044).
    /// </summary>
    public const int LeaderlessSchemaVersion = 6;

    /// <summary>The version that added leaders and leader styles.</summary>
    public const int LeaderSchemaVersion = 7;

    /// <summary>The version that added arc length and ordinate dimensions.</summary>
    public const int MoreDimensionsSchemaVersion = 8;

    /// <summary>The version that added splines and wipeouts.</summary>
    public const int SplineSchemaVersion = 9;

    /// <summary>The version that added block attributes and tables.</summary>
    public const int AttributeSchemaVersion = 10;

    /// <summary>The version that added transparency, the annotation scale and annotative styles (D-048).</summary>
    public const int TransparencySchemaVersion = 11;

    /// <summary>The version that added regions, gradient fills, attached images and external references (D-049–D-052).</summary>
    public const int AttachSchemaVersion = 12;

    /// <summary>The version that added parametric constraints (D-054).</summary>
    public const int ConstraintSchemaVersion = 13;

    /// <summary>The version that added object groups (D-066) and dimension breaks (D-067).</summary>
    public const int GroupSchemaVersion = 14;

    /// <summary>
    /// The schema version <see cref="Serialize"/> writes for <paramref name="state"/>: the oldest version that can
    /// hold everything the drawing uses, so drawings without newer features stay readable by older releases.
    /// </summary>
    public static int SchemaVersionFor(DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.Groups.IsEmpty || state.Entities.Values.Concat(state.Blocks.SelectMany(b => b.Entities)).Any(e => e is DimensionEntity { Breaks: not null }))
        {
            return GroupSchemaVersion;
        }

        if (!state.Constraints.IsEmpty)
        {
            return ConstraintSchemaVersion;
        }

        var all = state.Entities.Values.Concat(state.Blocks.Where(b => !b.IsExternal).SelectMany(b => b.Entities)).ToList();
        if (state.Blocks.Any(b => b.IsExternal) || all.Any(e => e is RegionEntity or ImageEntity or HatchEntity { Pattern.Kind: HatchPatternKind.Gradient }))
        {
            return AttachSchemaVersion;
        }

        if (all.Any(e => e.Transparency is not null || e is DimensionEntity { SizeFactor: not 1 } or LeaderEntity { SizeFactor: not 1 })
            || state.Layers.Any(l => l.Transparency != 0) || !state.AnnotationScale.Equals(1)
            || state.TextStyles.Any(t => t.Annotative) || state.DimStyles.Any(d => d.Annotative) || state.LeaderStyles.Any(l => l.Annotative))
        {
            return TransparencySchemaVersion;
        }

        if (all.Any(e => e is AttributeDefinitionEntity or TableEntity or InsertEntity { Attributes.Count: > 0 }))
        {
            return AttributeSchemaVersion;
        }

        if (all.Any(e => e is SplineEntity or WipeoutEntity))
        {
            return SplineSchemaVersion;
        }

        if (all.Any(e => e is DimensionEntity { Kind: DimensionKind.ArcLength or DimensionKind.Ordinate }))
        {
            return MoreDimensionsSchemaVersion;
        }

        var defaultStyles = state.CurrentLeaderStyleId == LeaderStyleId.Standard
            && state.LeaderStyles.SequenceEqual([LeaderStyle.CreateStandard(state.Units)]);
        return defaultStyles && !all.Any(e => e is LeaderEntity) ? LeaderlessSchemaVersion : LeaderSchemaVersion;
    }
    public const string FileExtension = ".axcad";
    public const long MaxFileBytes = 100L * 1024 * 1024;
    public const int MaxStringLength = 1024;

    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        MaxDepth = 64,
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
    };

    public static void Save(string path, Guid documentId, DrawingState state)
    {
        var bytes = Serialize(documentId, state);
        AtomicFileWriter.WriteAllBytes(path, bytes, backupPath: path + ".bak");
    }

    public static NativeDrawing Load(string path)
    {
        using var stream = OpenForReading(path);
        return Read(stream);
    }

    /// <summary>
    /// RECOVER (D-065): reads a damaged drawing, skipping the parts that cannot be read and repairing references, so
    /// what is left can be opened and saved. Throws only when the file is not an AxisCAD drawing at all, is newer than
    /// this version, is not valid JSON, or is still invalid after repair.
    /// </summary>
    public static RecoveredDrawing Recover(string path)
    {
        using var stream = OpenForReading(path);
        return Recover(stream);
    }

    public static RecoveredDrawing Recover(Stream stream)
    {
        var problems = new List<string>();
        var drawing = ReadCore(stream, problems);
        return new RecoveredDrawing(drawing, problems);
    }

    private static FileStream OpenForReading(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            throw new NativeFormatException($"The file '{info.Name}' does not exist.");
        }

        if (info.Length > MaxFileBytes)
        {
            throw new NativeFormatException($"The file is larger than the {MaxFileBytes / (1024 * 1024)} MB limit.");
        }

        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    public static byte[] Serialize(Guid documentId, DrawingState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var error = state.Validate(Tolerance.Default);
        if (error is not null)
        {
            throw new InvalidOperationException($"Refusing to save an invalid drawing: {error}");
        }

        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("format", FormatId);
            var version = SchemaVersionFor(state);
            w.WriteNumber("schemaVersion", version);
            w.WriteString("documentId", documentId.ToString("D", CultureInfo.InvariantCulture));
            w.WriteString("units", UnitName(state.Units));

            w.WriteStartObject("settings");
            w.WriteString("currentLayer", state.CurrentLayerId.ToString());
            w.WriteNumber("snapSpacing", state.SnapSpacing);
            w.WriteNumber("linetypeScale", state.LinetypeScale);
            if (!state.AnnotationScale.Equals(1))
            {
                w.WriteNumber("annotationScale", state.AnnotationScale);
            }
            if (state.Precision.DecimalPlaces is { } places)
            {
                w.WriteNumber("decimalPlaces", places);
            }

            if (state.Precision.FractionDenominator is { } denominator)
            {
                w.WriteNumber("fractionDenominator", denominator);
            }
            w.WriteString("currentTextStyle", state.CurrentTextStyleId.ToString());
            w.WriteString("currentDimStyle", state.CurrentDimStyleId.ToString());
            if (version >= 7)
            {
                w.WriteString("currentLeaderStyle", state.CurrentLeaderStyleId.ToString());
            }

            if (state.ActiveLayoutId is { } active)
            {
                w.WriteString("activeLayout", active.ToString());
            }

            w.WriteEndObject();

            w.WriteStartArray("textStyles");
            foreach (var style in state.TextStyles)
            {
                WriteTextStyle(w, style);
            }

            w.WriteEndArray();

            w.WriteStartArray("dimStyles");
            foreach (var style in state.DimStyles)
            {
                WriteDimStyle(w, style);
            }

            w.WriteEndArray();

            if (version >= 7)
            {
                w.WriteStartArray("leaderStyles");
                foreach (var style in state.LeaderStyles)
                {
                    WriteLeaderStyle(w, style);
                }

                w.WriteEndArray();
            }

            w.WriteStartArray("blocks");
            foreach (var block in state.Blocks)
            {
                WriteBlock(w, block);
            }

            w.WriteEndArray();

            w.WriteStartArray("layers");
            foreach (var layer in state.Layers)
            {
                WriteLayer(w, layer);
            }

            w.WriteEndArray();

            w.WriteStartArray("entities"); // model space, in draw order
            foreach (var e in state.ModelEntities)
            {
                WriteEntity(w, e);
            }

            w.WriteEndArray();

            w.WriteStartArray("layouts");
            foreach (var layout in state.Layouts)
            {
                WriteLayout(w, layout, state);
            }

            w.WriteEndArray();
            if (!state.Constraints.IsEmpty)
            {
                w.WriteStartArray("constraints");
                foreach (var c in state.Constraints)
                {
                    WriteConstraint(w, c);
                }

                w.WriteEndArray();
            }

            if (!state.Groups.IsEmpty)
            {
                w.WriteStartArray("groups");
                foreach (var g in state.Groups)
                {
                    w.WriteStartObject();
                    w.WriteString("id", g.Id.ToString());
                    w.WriteString("name", g.Name);
                    w.WriteStartArray("members");
                    foreach (var id in g.Members)
                    {
                        w.WriteStringValue(id.ToString());
                    }

                    w.WriteEndArray();
                    w.WriteEndObject();
                }

                w.WriteEndArray();
            }

            w.WriteEndObject();
        }

        return ms.ToArray();
    }

    public static NativeDrawing Read(Stream stream) => ReadCore(stream, null);

    /// <summary>Reads a drawing; with <paramref name="problems"/> (RECOVER) damaged parts are skipped and listed there.</summary>
    private static NativeDrawing ReadCore(Stream stream, List<string>? problems)
    {
        ArgumentNullException.ThrowIfNull(stream);
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(stream, ReadOptions);
        }
        catch (JsonException ex)
        {
            throw new NativeFormatException($"The file is not valid AxisCAD JSON (line {ex.LineNumber + 1}).", ex);
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || GetString(root, "format", required: false) != FormatId)
            {
                throw new NativeFormatException("This is not an AxisCAD drawing.");
            }

            var version = GetInt(root, "schemaVersion");
            if (version > CurrentSchemaVersion)
            {
                throw new NativeFormatException(
                    $"This drawing uses format version {version}, which is newer than this AxisCAD supports ({CurrentSchemaVersion}). It was not opened, and it has not been changed.");
            }

            if (version < 1)
            {
                throw new NativeFormatException($"Unsupported format version {version}.");
            }

            var documentId = Salvage(problems, () => GetGuid(root, "documentId"), Guid.NewGuid(), "Document identifier");
            var units = Salvage(problems, () => ParseUnit(GetString(root, "units")!), LengthUnit.Millimeter, "Units (millimetres assumed)");
            var settings = ObjectOr(root, "settings", problems);
            var currentLayer = Salvage(problems, () => new LayerId(GetGuid(settings, "currentLayer")), LayerId.Zero, "Current layer");
            var snap = Salvage(problems, () => GetDouble(settings, "snapSpacing"), 10.0, "Snap spacing");
            var linetypeScale = version >= 5 ? Salvage(problems, () => GetDouble(settings, "linetypeScale"), 1.0, "Linetype scale") : 1.0; // schema 5 adds the linetype scale
            var precision = version >= 6 ? Salvage(problems, () => ReadPrecision(settings), DisplayPrecision.Default, "Display precision") : DisplayPrecision.Default; // schema 6 adds display precision
            var annotationScale = version >= TransparencySchemaVersion && settings.TryGetProperty("annotationScale", out _)
                ? Salvage(problems, () => GetDouble(settings, "annotationScale"), 1.0, "Annotation scale") : 1.0; // schema 11 adds the annotation scale

            var layers = ReadEach(ArrayOr(root, "layers", problems), l => ReadLayer(l, version), problems, "layer");

            // Schema 1 has no style tables: the defaults apply (migration).
            var textStyles = version >= 2
                ? ReadEach(ArrayOr(root, "textStyles", problems), ReadTextStyle, problems, "text style")
                : [TextStyle.CreateStandard()];
            var currentTextStyle = version >= 2 ? Salvage(problems, () => new TextStyleId(GetGuid(settings, "currentTextStyle")), TextStyleId.Standard, "Current text style") : TextStyleId.Standard;
            var dimStyles = version >= 2
                ? ReadEach(ArrayOr(root, "dimStyles", problems), ReadDimStyle, problems, "dimension style")
                : [DimStyle.CreateStandard(units)];
            var currentDimStyle = version >= 2 ? Salvage(problems, () => new DimStyleId(GetGuid(settings, "currentDimStyle")), DimStyleId.Standard, "Current dimension style") : DimStyleId.Standard;

            // Schema 7 adds leader styles; older files get the default Standard style.
            var leaderStyles = version >= 7
                ? ReadEach(ArrayOr(root, "leaderStyles", problems), ReadLeaderStyle, problems, "leader style")
                : [LeaderStyle.CreateStandard(units)];
            var currentLeaderStyle = version >= 7 ? Salvage(problems, () => new LeaderStyleId(GetGuid(settings, "currentLeaderStyle")), LeaderStyleId.Standard, "Current leader style") : LeaderStyleId.Standard;
            if (problems is not null)
            {
                // Objects that use a missing Standard style are kept: the repair adds the style back.
                textStyles = textStyles.Any(t => t.Id == TextStyleId.Standard) ? textStyles : textStyles.Insert(0, TextStyle.CreateStandard());
                dimStyles = dimStyles.Any(d => d.Id == DimStyleId.Standard) ? dimStyles : dimStyles.Insert(0, DimStyle.CreateStandard(units));
                leaderStyles = leaderStyles.Any(l => l.Id == LeaderStyleId.Standard) ? leaderStyles : leaderStyles.Insert(0, LeaderStyle.CreateStandard(units));
            }

            var context = new ReadContext(
                textStyles.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First()),
                dimStyles.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First()),
                units)
            {
                Version = version,
                LeaderStyles = leaderStyles.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First()),
                Problems = problems,
            };

            // Schema 3 adds block definitions; older files have none.
            var blocks = version >= 3
                ? Salvage(problems, () => ReadBlocks(GetArray(root, "blocks"), context), [], "Block definitions (inserts of them are removed)")
                : [];
            context = context with { Blocks = blocks.ToDictionary(b => b.Id) };

            var entitiesElement = ArrayOr(root, "entities", problems);
            if (entitiesElement.GetArrayLength() > DrawingState.MaxEntities)
            {
                throw new NativeFormatException($"The drawing has more than {DrawingState.MaxEntities:N0} entities.");
            }

            var entities = ImmutableDictionary.CreateBuilder<EntityId, Entity>();
            var order = ReadSpace(entitiesElement, context, entities, "Entity");

            // Schema 4 adds paper-space layouts; older files have only model space.
            var layouts = ImmutableList<Layout>.Empty;
            LayoutId? activeLayout = null;
            if (version >= 4)
            {
                var layoutsElement = ArrayOr(root, "layouts", problems);
                if (layoutsElement.GetArrayLength() > Layout.MaxLayouts)
                {
                    throw new NativeFormatException($"The drawing has more than {Layout.MaxLayouts} layouts.");
                }

                var paperContext = context with { Units = LengthUnit.Millimeter }; // paper dimensions measure millimetres
                var layoutIndex = 0;
                layouts = ReadEach(layoutsElement, item => ReadLayout(item, ++layoutIndex, paperContext, entities), problems, "layout");
                activeLayout = Salvage(problems, () => GetString(settings, "activeLayout", required: false) is { } activeText
                    ? Guid.TryParseExact(activeText, "D", out var g) ? new LayoutId(g)
                        : throw new NativeFormatException("'activeLayout' is not a valid identifier")
                    : (LayoutId?)null, null, "Active layout");
            }

            var state = new DrawingState
            {
                Units = units,
                Layers = layers,
                Entities = entities.ToImmutable(),
                DrawOrder = order,
                CurrentLayerId = currentLayer,
                SnapSpacing = snap,
                LinetypeScale = linetypeScale,
                Precision = precision,
                AnnotationScale = annotationScale,
                TextStyles = textStyles,
                CurrentTextStyleId = currentTextStyle,
                DimStyles = dimStyles,
                CurrentDimStyleId = currentDimStyle,
                LeaderStyles = leaderStyles,
                CurrentLeaderStyleId = currentLeaderStyle,
                Blocks = blocks,
                Layouts = layouts,
                ActiveLayoutId = activeLayout,
                Constraints = root.TryGetProperty("constraints", out var constraintsElement)
                    ? Salvage(problems, () => version >= ConstraintSchemaVersion
                        ? ReadConstraints(constraintsElement)
                        : throw new NativeFormatException($"constraints need schema version {ConstraintSchemaVersion} or later"), [], "Constraints")
                    : [],
                Groups = root.TryGetProperty("groups", out var groupsElement)
                    ? Salvage(problems, () => version >= GroupSchemaVersion
                        ? ReadGroups(groupsElement)
                        : throw new NativeFormatException($"groups need schema version {GroupSchemaVersion} or later"), [], "Groups")
                    : [],
            };

            if (problems is not null)
            {
                var report = DrawingRepair.Repair(state, Tolerance.Default);
                problems.AddRange(report.Fixes);
                return report.State is { } repaired
                    ? new NativeDrawing(documentId, repaired)
                    : throw new NativeFormatException($"The drawing could not be repaired: {report.Unfixable}");
            }

            var error = state.Validate(Tolerance.Default);
            if (error is not null)
            {
                throw new NativeFormatException($"The drawing is damaged: {error}");
            }

            return new NativeDrawing(documentId, state);
        }
    }

    private static ImmutableList<Group> ReadGroups(JsonElement array)
    {
        if (array.ValueKind != JsonValueKind.Array)
        {
            throw new NativeFormatException("'groups' must be an array");
        }

        if (array.GetArrayLength() > Grouping.MaxGroups)
        {
            throw new NativeFormatException($"The drawing has more than {Grouping.MaxGroups:N0} groups.");
        }

        var list = ImmutableList.CreateBuilder<Group>();
        foreach (var g in array.EnumerateArray())
        {
            var members = GetArray(g, "members");
            if (members.GetArrayLength() > DrawingState.MaxEntities)
            {
                throw new NativeFormatException("A group lists too many objects.");
            }

            list.Add(new Group(new GroupId(GetGuid(g, "id")), GetString(g, "name", maxLength: Group.MaxNameLength)!,
                [.. members.EnumerateArray().Select(m => m.ValueKind == JsonValueKind.String && Guid.TryParseExact(m.GetString(), "D", out var id)
                    ? new EntityId(id)
                    : throw new NativeFormatException("A group member is not a valid identifier."))]));
        }

        return list.ToImmutable();
    }

    private static readonly JsonElement EmptyArray = ParseElement("[]");
    private static readonly JsonElement EmptyObject = ParseElement("{}");

    private static JsonElement ParseElement(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    /// <summary>What a damaged part of a file can throw while it is read.</summary>
    private static bool IsDamage(Exception ex) =>
        ex is NativeFormatException or InvalidOperationException or ArgumentException or FormatException or KeyNotFoundException;

    /// <summary>Reads a value; when recovering, a damaged one is listed and replaced by <paramref name="fallback"/>.</summary>
    private static T Salvage<T>(List<string>? problems, Func<T> read, T fallback, string what)
    {
        if (problems is null)
        {
            return read();
        }

        try
        {
            return read();
        }
        catch (Exception ex) when (IsDamage(ex))
        {
            problems.Add($"{what} could not be read: {ex.Message}");
            return fallback;
        }
    }

    private static JsonElement ArrayOr(JsonElement obj, string name, List<string>? problems) =>
        Salvage(problems, () => GetArray(obj, name), EmptyArray, $"'{name}'");

    private static JsonElement ObjectOr(JsonElement obj, string name, List<string>? problems) =>
        Salvage(problems, () => GetObject(obj, name), EmptyObject, $"'{name}'");

    /// <summary>Reads each item; when recovering, a damaged item is listed and skipped.</summary>
    private static ImmutableList<T> ReadEach<T>(JsonElement array, Func<JsonElement, T> read, List<string>? problems, string what)
    {
        var list = ImmutableList.CreateBuilder<T>();
        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            index++;
            if (problems is null)
            {
                list.Add(read(item));
                continue;
            }

            try
            {
                list.Add(read(item));
            }
            catch (Exception ex) when (IsDamage(ex))
            {
                problems.Add($"Skipped {what} {index}: {ex.Message}");
            }
        }

        return list.ToImmutable();
    }

    private static readonly (ConstraintKind Kind, string Name)[] ConstraintKinds =
    [
        (ConstraintKind.Coincident, "coincident"), (ConstraintKind.PointOnObject, "pointOnObject"), (ConstraintKind.Horizontal, "horizontal"),
        (ConstraintKind.Vertical, "vertical"), (ConstraintKind.Parallel, "parallel"), (ConstraintKind.Perpendicular, "perpendicular"),
        (ConstraintKind.Collinear, "collinear"), (ConstraintKind.Tangent, "tangent"), (ConstraintKind.Concentric, "concentric"),
        (ConstraintKind.Equal, "equal"), (ConstraintKind.Fix, "fix"), (ConstraintKind.Distance, "distance"),
        (ConstraintKind.HorizontalDistance, "horizontalDistance"), (ConstraintKind.VerticalDistance, "verticalDistance"),
        (ConstraintKind.Radius, "radius"), (ConstraintKind.Diameter, "diameter"), (ConstraintKind.Angle, "angle"),
    ];

    private static readonly (GeometryPart Part, string Name)[] GeometryParts =
    [
        (GeometryPart.Object, "object"), (GeometryPart.Start, "start"), (GeometryPart.End, "end"), (GeometryPart.Center, "center"),
        (GeometryPart.Vertex, "vertex"), (GeometryPart.Segment, "segment"), (GeometryPart.Location, "location"),
    ];

    private static void WriteConstraint(Utf8JsonWriter w, Constraint c)
    {
        w.WriteStartObject();
        w.WriteString("id", c.Id.ToString());
        w.WriteString("kind", ConstraintKinds.First(k => k.Kind == c.Kind).Name);
        w.WriteStartArray("refs");
        foreach (var r in c.Refs)
        {
            w.WriteStartObject();
            w.WriteString("entity", r.Entity.ToString());
            w.WriteString("part", GeometryParts.First(p => p.Part == r.Part).Name);
            if (r.Part is GeometryPart.Vertex or GeometryPart.Segment)
            {
                w.WriteNumber("index", r.Index);
            }

            w.WriteEndObject();
        }

        w.WriteEndArray();
        if (c.Sense != 1)
        {
            w.WriteNumber("sense", c.Sense);
        }

        if (c.Kind == ConstraintKind.Fix)
        {
            w.WriteNumber("x", c.Values[0]);
            w.WriteNumber("y", c.Values[1]);
        }

        if (c.IsDimensional)
        {
            w.WriteString("name", c.Name);
            w.WriteNumber("value", c.Value); // drawing units; radians for angles
            WritePoint(w, "location", c.Location);
        }

        w.WriteEndObject();
    }

    private static ImmutableList<Constraint> ReadConstraints(JsonElement array)
    {
        if (array.ValueKind != JsonValueKind.Array)
        {
            throw new NativeFormatException("'constraints' must be an array");
        }

        if (array.GetArrayLength() > DrawingState.MaxConstraints)
        {
            throw new NativeFormatException($"The drawing has more than {DrawingState.MaxConstraints:N0} constraints.");
        }

        var list = ImmutableList.CreateBuilder<Constraint>();
        foreach (var e in array.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object)
            {
                throw new NativeFormatException("a constraint must be an object");
            }

            var kindName = GetString(e, "kind");
            var kind = ConstraintKinds.FirstOrDefault(k => k.Name == kindName);
            if (kind.Name is null)
            {
                throw new NativeFormatException($"unknown constraint kind '{kindName}'");
            }

            var refsJson = GetArray(e, "refs");
            if (refsJson.GetArrayLength() > 2)
            {
                throw new NativeFormatException("a constraint has too many references");
            }

            var refs = ImmutableArray.CreateBuilder<GeometryRef>();
            foreach (var r in refsJson.EnumerateArray())
            {
                if (r.ValueKind != JsonValueKind.Object)
                {
                    throw new NativeFormatException("a constraint reference must be an object");
                }

                var partName = GetString(r, "part");
                var part = GeometryParts.FirstOrDefault(p => p.Name == partName);
                if (part.Name is null)
                {
                    throw new NativeFormatException($"unknown constraint reference part '{partName}'");
                }

                var index = part.Part is GeometryPart.Vertex or GeometryPart.Segment ? GetInt(r, "index") : 0;
                refs.Add(new GeometryRef(new EntityId(GetGuid(r, "entity")), part.Part, index));
            }

            var c = new Constraint(new ConstraintId(GetGuid(e, "id")), kind.Kind, refs.ToImmutable())
            {
                Sense = e.TryGetProperty("sense", out _) ? GetInt(e, "sense") : 1,
            };
            if (kind.Kind == ConstraintKind.Fix)
            {
                c = c with { Values = [GetDouble(e, "x"), GetDouble(e, "y")] };
            }

            if (c.IsDimensional)
            {
                c = c with { Name = GetString(e, "name", maxLength: Constraint.MaxNameLength), Value = GetDouble(e, "value"), Location = GetPoint(e, "location") };
            }

            list.Add(c);
        }

        return list.ToImmutable();
    }

    /// <summary>Reads one space's entities into the shared table; identifiers must be unique across all spaces.</summary>
    private static ImmutableList<EntityId> ReadSpace(JsonElement array, ReadContext context, ImmutableDictionary<EntityId, Entity>.Builder entities, string what)
    {
        if (entities.Count + array.GetArrayLength() > DrawingState.MaxEntities)
        {
            throw new NativeFormatException($"The drawing has more than {DrawingState.MaxEntities:N0} entities.");
        }

        var order = ImmutableList.CreateBuilder<EntityId>();
        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            index++;
            Entity entity;
            try
            {
                entity = ReadEntity(item, index, context);
            }
            catch (Exception ex) when (context.Problems is not null && IsDamage(ex))
            {
                context.Problems.Add(what == "Entity" ? $"Skipped damaged object: {ex.Message}" : $"{what}: skipped damaged object: {ex.Message}");
                continue;
            }
            catch (NativeFormatException ex) when (what != "Entity")
            {
                throw new NativeFormatException($"{what}: {ex.Message}", ex);
            }

            if (!entities.TryAdd(entity.Id, entity))
            {
                if (context.Problems is not null)
                {
                    context.Problems.Add($"Skipped object {index}{(what == "Entity" ? "" : $" of {what}")}: its identifier repeats another object's.");
                    continue;
                }

                var message = $"entity {index} repeats an identifier already used in this file.";
                throw new NativeFormatException(what == "Entity" ? $"Entity {index} repeats an identifier already used in this file." : $"{what}: {message}");
            }

            order.Add(entity.Id);
        }

        return order.ToImmutable();
    }

    private static void WriteLayout(Utf8JsonWriter w, Layout layout, DrawingState state)
    {
        w.WriteStartObject();
        w.WriteString("id", layout.Id.ToString());
        w.WriteString("name", layout.Name);
        var page = layout.Page;
        w.WriteStartObject("page");
        w.WriteString("paper", page.Paper.Name);
        w.WriteNumber("paperWidthMm", page.Paper.WidthMm);
        w.WriteNumber("paperHeightMm", page.Paper.HeightMm);
        w.WriteString("orientation", page.Orientation == PaperOrientation.Landscape ? "landscape" : "portrait");
        w.WriteStartArray("marginsMm"); // left, bottom, right, top
        w.WriteNumberValue(page.Margins.Left);
        w.WriteNumberValue(page.Margins.Bottom);
        w.WriteNumberValue(page.Margins.Right);
        w.WriteNumberValue(page.Margins.Top);
        w.WriteEndArray();
        w.WriteString("plotProfile", page.PlotProfile);
        w.WriteEndObject();
        w.WriteStartArray("entities"); // paper space in millimetres, in draw order
        foreach (var id in layout.PaperOrder)
        {
            WriteEntity(w, state.Entities[id]);
        }

        w.WriteEndArray();
        w.WriteEndObject();
    }

    private static Layout ReadLayout(JsonElement e, int index, ReadContext context, ImmutableDictionary<EntityId, Entity>.Builder entities)
    {
        if (e.ValueKind != JsonValueKind.Object)
        {
            throw new NativeFormatException($"Layout {index} is not an object.");
        }

        try
        {
            var p = GetObject(e, "page");
            var margins = GetArray(p, "marginsMm");
            if (margins.GetArrayLength() != 4)
            {
                throw new NativeFormatException("'marginsMm' must be [left, bottom, right, top]");
            }

            var page = new PageSetup(
                new PaperSize(GetString(p, "paper")!, GetDouble(p, "paperWidthMm"), GetDouble(p, "paperHeightMm")),
                GetString(p, "orientation") switch
                {
                    "portrait" => PaperOrientation.Portrait,
                    "landscape" => PaperOrientation.Landscape,
                    var o => throw new NativeFormatException($"unknown orientation '{o}'"),
                },
                new PaperMargins(Finite(margins[0]), Finite(margins[1]), Finite(margins[2]), Finite(margins[3])),
                GetString(p, "plotProfile")!);
            var name = GetString(e, "name")!;
            var order = ReadSpace(GetArray(e, "entities"), context, entities, $"Layout '{name}'");
            return new Layout(new LayoutId(GetGuid(e, "id")), name, page, order);
        }
        catch (NativeFormatException ex) when (!ex.Message.StartsWith("Layout", StringComparison.Ordinal))
        {
            throw new NativeFormatException($"Layout {index}: {ex.Message}", ex);
        }
    }

    private static void WriteLayer(Utf8JsonWriter w, Layer layer)
    {
        w.WriteStartObject();
        w.WriteString("id", layer.Id.ToString());
        w.WriteString("name", layer.Name);
        w.WriteString("color", ColorName(layer.Color));
        w.WriteBoolean("visible", layer.IsVisible);
        w.WriteBoolean("frozen", layer.IsFrozen);
        w.WriteBoolean("locked", layer.IsLocked);
        w.WriteBoolean("plot", layer.IsPlottable);
        if (layer.LineWeightMm is { } lw)
        {
            w.WriteNumber("lineWeightMm", lw);
        }

        w.WriteString("linetype", layer.Linetype);
        if (layer.Transparency != 0)
        {
            w.WriteNumber("transparency", layer.Transparency);
        }

        w.WriteEndObject();
    }

    private static Layer ReadLayer(JsonElement e, int version) => new(new LayerId(GetGuid(e, "id")), GetString(e, "name")!)
    {
        Color = ParseColor(GetString(e, "color")!),
        IsVisible = GetBool(e, "visible"),
        IsFrozen = GetBool(e, "frozen"),
        IsLocked = GetBool(e, "locked"),
        IsPlottable = GetBool(e, "plot"),
        LineWeightMm = e.TryGetProperty("lineWeightMm", out _) ? GetDouble(e, "lineWeightMm") : null,
        Linetype = GetString(e, "linetype")!,
        Transparency = version >= TransparencySchemaVersion && e.TryGetProperty("transparency", out _) ? GetInt(e, "transparency") : 0,
    };

    private sealed record ReadContext(
        IReadOnlyDictionary<TextStyleId, TextStyle> TextStyles,
        IReadOnlyDictionary<DimStyleId, DimStyle> DimStyles,
        LengthUnit Units)
    {
        /// <summary>Schema version of the file being read (entity types are checked against it).</summary>
        public int Version { get; init; } = CurrentSchemaVersion;

        public IReadOnlyDictionary<LeaderStyleId, LeaderStyle> LeaderStyles { get; init; } = new Dictionary<LeaderStyleId, LeaderStyle>();

        /// <summary>While recovering (D-065): where skipped objects are listed; null when reading normally.</summary>
        public List<string>? Problems { get; init; }

        /// <summary>Resolved block definitions (after the blocks table is read).</summary>
        public IReadOnlyDictionary<BlockId, BlockDefinition> Blocks { get; init; } = new Dictionary<BlockId, BlockDefinition>();

        /// <summary>While the blocks table is read: resolves a nested reference, reading its definition first.</summary>
        public Func<BlockId, BlockDefinition>? ResolveBlock { get; init; }
    }

    private const int MaxBlocks = 100_000;

    private static void WriteBlock(Utf8JsonWriter w, BlockDefinition b)
    {
        w.WriteStartObject();
        w.WriteString("id", b.Id.ToString());
        w.WriteString("name", b.Name);
        WritePoint(w, "basePoint", b.BasePoint);
        if (b.ExternalPath is { } external)
        {
            w.WriteString("external", external); // contents come from the file when the drawing opens (D-052)
        }

        w.WriteStartArray("entities");
        foreach (var e in b.IsExternal ? [] : b.Entities)
        {
            WriteEntity(w, e);
        }

        w.WriteEndArray();
        w.WriteEndObject();
    }

    /// <summary>
    /// Reads the block table. Definitions refer to each other by id in any order; each is read once, after the
    /// blocks it contains. A definition that contains itself (directly or through others), nesting deeper than
    /// <see cref="BlockDefinition.MaxNesting"/>, or a missing definition is rejected (D-023).
    /// </summary>
    private static ImmutableList<BlockDefinition> ReadBlocks(JsonElement array, ReadContext context)
    {
        if (array.GetArrayLength() > MaxBlocks)
        {
            throw new NativeFormatException($"The drawing has more than {MaxBlocks:N0} block definitions.");
        }

        var raw = new Dictionary<BlockId, JsonElement>();
        var order = new List<BlockId>();
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw new NativeFormatException("A block definition is not an object.");
            }

            var id = new BlockId(GetGuid(item, "id"));
            if (!raw.TryAdd(id, item))
            {
                throw new NativeFormatException("Two block definitions share an identifier.");
            }

            order.Add(id);
        }

        var done = new Dictionary<BlockId, BlockDefinition>();
        var active = new List<BlockId>();

        BlockDefinition Resolve(BlockId id)
        {
            if (done.TryGetValue(id, out var ready))
            {
                return ready;
            }

            if (!raw.TryGetValue(id, out var e))
            {
                throw new NativeFormatException("a block reference refers to a block definition that does not exist");
            }

            var name = GetString(e, "name") ?? string.Empty;
            if (active.Contains(id))
            {
                throw new NativeFormatException($"Block '{name}' contains itself.");
            }

            if (active.Count >= BlockDefinition.MaxNesting)
            {
                throw new NativeFormatException($"Blocks are nested more than {BlockDefinition.MaxNesting} levels deep.");
            }

            active.Add(id);
            var inner = context with { ResolveBlock = Resolve };
            var entitiesJson = GetArray(e, "entities");
            if (entitiesJson.GetArrayLength() > BlockDefinition.MaxEntities)
            {
                throw new NativeFormatException($"Block '{name}' has more than {BlockDefinition.MaxEntities:N0} objects.");
            }

            var entities = ImmutableArray.CreateBuilder<Entity>();
            var index = 0;
            foreach (var item in entitiesJson.EnumerateArray())
            {
                index++;
                try
                {
                    entities.Add(ReadEntity(item, index, inner));
                }
                catch (NativeFormatException ex) when (!ex.Message.StartsWith("Block", StringComparison.Ordinal))
                {
                    throw new NativeFormatException($"Block '{name}': {ex.Message}", ex);
                }
            }

            active.RemoveAt(active.Count - 1);
            var external = context.Version >= AttachSchemaVersion && e.TryGetProperty("external", out _) ? GetString(e, "external", maxLength: 1024) : null;
            var definition = new BlockDefinition(id, name, GetPoint(e, "basePoint"), external is null ? entities.ToImmutable() : [])
            {
                ExternalPath = external,
                ExternalProblem = external is null ? null : "Not loaded yet.",
            };
            done[id] = definition;
            return definition;
        }

        return [.. order.Select(Resolve)];
    }

    private static InsertEntity ReadInsert(JsonElement e, EntityId id, LayerId layer, ReadContext context)
    {
        var blockId = new BlockId(GetGuid(e, "block"));
        var block = context.ResolveBlock is { } resolve ? resolve(blockId)
            : context.Blocks.TryGetValue(blockId, out var b) ? b
            : throw new NativeFormatException("the block definition does not exist");
        var values = AttributeValues.Empty;
        if (context.Version >= AttributeSchemaVersion && e.TryGetProperty("attributes", out var attributes))
        {
            if (attributes.ValueKind != JsonValueKind.Object)
            {
                throw new NativeFormatException("'attributes' is not an object");
            }

            foreach (var p in attributes.EnumerateObject())
            {
                if (p.Value.ValueKind != JsonValueKind.String || p.Value.GetString()!.Length > AttributeDefinitionEntity.MaxValueLength)
                {
                    throw new NativeFormatException($"attribute '{p.Name}' is not a valid value");
                }

                values = values.With(p.Name, p.Value.GetString()!);
            }
        }

        return new InsertEntity(id, layer, block, GetPoint(e, "position"))
        {
            Scale = GetDouble(e, "scale"),
            Rotation = GetDouble(e, "rotation"),
            Mirrored = GetBool(e, "mirrored"),
            Attributes = values,
        };
    }

    private static AttributeDefinitionEntity ReadAttributeDefinition(JsonElement e, EntityId id, LayerId layer, ReadContext context)
    {
        var styleId = new TextStyleId(GetGuid(e, "style"));
        if (!context.TextStyles.TryGetValue(styleId, out var style))
        {
            throw new NativeFormatException("the text style does not exist");
        }

        return new AttributeDefinitionEntity(id, layer, GetString(e, "tag", maxLength: AttributeDefinitionEntity.MaxTagLength)!, GetPoint(e, "position"),
            GetDouble(e, "height"), GetDouble(e, "rotation"), style)
        {
            PromptText = GetString(e, "prompt", maxLength: AttributeDefinitionEntity.MaxValueLength)!,
            DefaultValue = GetString(e, "default", maxLength: AttributeDefinitionEntity.MaxValueLength)!,
            Invisible = GetBool(e, "invisible"),
            HAlign = ReadHAlign(e),
            VAlign = ReadVAlign(e),
        };
    }

    private static TableEntity ReadTable(JsonElement e, EntityId id, LayerId layer, ReadContext context)
    {
        var styleId = new TextStyleId(GetGuid(e, "style"));
        if (!context.TextStyles.TryGetValue(styleId, out var style))
        {
            throw new NativeFormatException("the text style does not exist");
        }

        var cellArray = GetArray(e, "cells");
        if (cellArray.GetArrayLength() > TableEntity.MaxRows * TableEntity.MaxColumns)
        {
            throw new NativeFormatException("too many table cells");
        }

        var cells = ImmutableArray.CreateBuilder<string>(cellArray.GetArrayLength());
        foreach (var c in cellArray.EnumerateArray())
        {
            if (c.ValueKind != JsonValueKind.String || c.GetString()!.Length > TableEntity.MaxCellLength)
            {
                throw new NativeFormatException("a table cell is not valid text");
            }

            cells.Add(c.GetString()!);
        }

        return new TableEntity(id, layer, GetPoint(e, "position"), ReadNumbers(e, "columnWidths", TableEntity.MaxColumns),
            ReadNumbers(e, "rowHeights", TableEntity.MaxRows), cells.MoveToImmutable(), GetDouble(e, "textHeight"), style)
        {
            Rotation = GetDouble(e, "rotation"),
            CellAlign = GetString(e, "cellAlign") switch
            {
                "left" => TextHAlign.Left,
                "center" => TextHAlign.Center,
                "right" => TextHAlign.Right,
                var s => throw new NativeFormatException($"unknown cell alignment '{s}'"),
            },
        };
    }

    private static TextHAlign ReadHAlign(JsonElement e) => GetString(e, "hAlign") switch
    {
        "left" => TextHAlign.Left,
        "center" => TextHAlign.Center,
        "right" => TextHAlign.Right,
        var s => throw new NativeFormatException($"unknown text alignment '{s}'"),
    };

    private static TextVAlign ReadVAlign(JsonElement e) => GetString(e, "vAlign") switch
    {
        "baseline" => TextVAlign.Baseline,
        "bottom" => TextVAlign.Bottom,
        "middle" => TextVAlign.Middle,
        "top" => TextVAlign.Top,
        var s => throw new NativeFormatException($"unknown text alignment '{s}'"),
    };

    private static void WriteAlign(Utf8JsonWriter w, TextHAlign h, TextVAlign v)
    {
        w.WriteString("hAlign", h switch { TextHAlign.Center => "center", TextHAlign.Right => "right", _ => "left" });
        w.WriteString("vAlign", v switch
        {
            TextVAlign.Bottom => "bottom",
            TextVAlign.Middle => "middle",
            TextVAlign.Top => "top",
            _ => "baseline",
        });
    }

    private static void WriteDimStyle(Utf8JsonWriter w, DimStyle s)
    {
        w.WriteStartObject();
        w.WriteString("id", s.Id.ToString());
        w.WriteString("name", s.Name);
        w.WriteNumber("textHeight", s.TextHeight);
        w.WriteNumber("arrowSize", s.ArrowSize);
        w.WriteString("arrow", s.Arrow == ArrowKind.Tick ? "tick" : "closed");
        w.WriteNumber("extensionOffset", s.ExtensionOffset);
        w.WriteNumber("extensionExtend", s.ExtensionExtend);
        w.WriteNumber("textGap", s.TextGap);
        w.WriteNumber("precision", s.Precision);
        w.WriteNumber("anglePrecision", s.AnglePrecision);
        w.WriteNumber("scale", s.Scale);
        WriteAnnotative(w, s.Annotative);
        w.WriteEndObject();
    }

    /// <summary>Written only when set, so styles without it read the same in schema 10 (D-048).</summary>
    private static void WriteAnnotative(Utf8JsonWriter w, bool annotative)
    {
        if (annotative)
        {
            w.WriteBoolean("annotative", true);
        }
    }

    private static bool ReadAnnotative(JsonElement e) => e.TryGetProperty("annotative", out _) && GetBool(e, "annotative");

    private static void WriteSizeFactor(Utf8JsonWriter w, double factor)
    {
        if (!factor.Equals(1))
        {
            w.WriteNumber("sizeFactor", factor);
        }
    }

    private static double ReadSizeFactor(JsonElement e) => e.TryGetProperty("sizeFactor", out _) ? GetDouble(e, "sizeFactor") : 1;

    private static DimStyle ReadDimStyle(JsonElement e) => new(new DimStyleId(GetGuid(e, "id")), GetString(e, "name")!)
    {
        TextHeight = GetDouble(e, "textHeight"),
        ArrowSize = GetDouble(e, "arrowSize"),
        Arrow = GetString(e, "arrow") switch
        {
            "closed" => ArrowKind.Closed,
            "tick" => ArrowKind.Tick,
            var a => throw new NativeFormatException($"unknown arrow '{a}'"),
        },
        ExtensionOffset = GetDouble(e, "extensionOffset"),
        ExtensionExtend = GetDouble(e, "extensionExtend"),
        TextGap = GetDouble(e, "textGap"),
        Precision = GetInt(e, "precision"),
        AnglePrecision = GetInt(e, "anglePrecision"),
        Scale = GetDouble(e, "scale"),
        Annotative = ReadAnnotative(e),
    };

    private static readonly (LeaderArrow Arrow, string Name)[] LeaderArrows =
        [(LeaderArrow.Closed, "closed"), (LeaderArrow.Open, "open"), (LeaderArrow.Dot, "dot"), (LeaderArrow.None, "none")];

    private static void WriteLeaderStyle(Utf8JsonWriter w, LeaderStyle s)
    {
        w.WriteStartObject();
        w.WriteString("id", s.Id.ToString());
        w.WriteString("name", s.Name);
        w.WriteString("arrow", LeaderArrows.First(a => a.Arrow == s.Arrow).Name);
        w.WriteNumber("arrowSize", s.ArrowSize);
        w.WriteNumber("textHeight", s.TextHeight);
        w.WriteNumber("landingLength", s.LandingLength);
        w.WriteNumber("textGap", s.TextGap);
        WriteAnnotative(w, s.Annotative);
        w.WriteEndObject();
    }

    private static LeaderStyle ReadLeaderStyle(JsonElement e)
    {
        var arrow = GetString(e, "arrow");
        return new LeaderStyle(new LeaderStyleId(GetGuid(e, "id")), GetString(e, "name")!)
        {
            Arrow = LeaderArrows.FirstOrDefault(a => a.Name == arrow) is { Name: not null } match ? match.Arrow
                : throw new NativeFormatException($"unknown leader arrow '{arrow}'"),
            ArrowSize = GetDouble(e, "arrowSize"),
            TextHeight = GetDouble(e, "textHeight"),
            LandingLength = GetDouble(e, "landingLength"),
            TextGap = GetDouble(e, "textGap"),
            Annotative = ReadAnnotative(e),
        };
    }

    private static void WriteLeader(Utf8JsonWriter w, LeaderEntity l)
    {
        w.WriteStartArray("lines"); // each: arrow tip first, then bends; every line ends at the landing
        foreach (var line in l.Lines)
        {
            w.WriteStartArray();
            foreach (var p in line.Points)
            {
                w.WriteStartArray();
                w.WriteNumberValue(p.X);
                w.WriteNumberValue(p.Y);
                w.WriteEndArray();
            }

            w.WriteEndArray();
        }

        w.WriteEndArray();
        WritePoint(w, "landing", l.Landing);
        WriteSizeFactor(w, l.SizeFactor);
        w.WriteString("content", l.Content);
        w.WriteNumber("rotation", l.Rotation); // radians
        w.WriteString("style", l.Style.Id.ToString());
        w.WriteString("textStyle", l.TextStyle.Id.ToString());
    }

    private static LeaderEntity ReadLeader(JsonElement e, EntityId id, LayerId layer, ReadContext context)
    {
        if (!context.LeaderStyles.TryGetValue(new LeaderStyleId(GetGuid(e, "style")), out var style))
        {
            throw new NativeFormatException("the leader style does not exist");
        }

        if (!context.TextStyles.TryGetValue(new TextStyleId(GetGuid(e, "textStyle")), out var textStyle))
        {
            throw new NativeFormatException("the text style does not exist");
        }

        var linesElement = GetArray(e, "lines");
        if (linesElement.GetArrayLength() is 0 or > LeaderEntity.MaxLines)
        {
            throw new NativeFormatException($"a leader needs 1–{LeaderEntity.MaxLines} leader lines");
        }

        var lines = ImmutableArray.CreateBuilder<LeaderLine>();
        foreach (var lineElement in linesElement.EnumerateArray())
        {
            if (lineElement.ValueKind != JsonValueKind.Array || lineElement.GetArrayLength() is 0 or > LeaderLine.MaxPoints)
            {
                throw new NativeFormatException($"a leader line needs 1–{LeaderLine.MaxPoints} points");
            }

            var points = ImmutableArray.CreateBuilder<Point2>();
            foreach (var p in lineElement.EnumerateArray())
            {
                if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() != 2)
                {
                    throw new NativeFormatException("a leader point must be [x, y]");
                }

                points.Add(new Point2(Finite(p[0]), Finite(p[1])));
            }

            lines.Add(new LeaderLine(points.ToImmutable()));
        }

        return new LeaderEntity(id, layer, lines.ToImmutable(), GetPoint(e, "landing"),
            GetString(e, "content", maxLength: TextEntity.MaxLength)!, GetDouble(e, "rotation"), style, textStyle)
        {
            SizeFactor = ReadSizeFactor(e),
        };
    }

    private static readonly (DimensionKind Kind, string Name)[] DimKinds =
    [
        (DimensionKind.Linear, "linear"), (DimensionKind.Aligned, "aligned"), (DimensionKind.Angular, "angular"),
        (DimensionKind.Radius, "radius"), (DimensionKind.Diameter, "diameter"),
        (DimensionKind.ArcLength, "arcLength"), (DimensionKind.Ordinate, "ordinate"),
    ];

    private static readonly (DimFeature Feature, string Name)[] DimFeatures =
    [
        (DimFeature.Start, "start"), (DimFeature.End, "end"), (DimFeature.Mid, "mid"), (DimFeature.Center, "center"),
        (DimFeature.Vertex, "vertex"), (DimFeature.Node, "node"), (DimFeature.Curve, "curve"), (DimFeature.Segment, "segment"),
    ];

    private static void WriteDimension(Utf8JsonWriter w, DimensionEntity d)
    {
        w.WriteString("kind", DimKinds.First(k => k.Kind == d.Kind).Name);
        WritePoint(w, "p1", d.P1);
        WritePoint(w, "p2", d.P2);
        WritePoint(w, "p3", d.P3);
        WritePoint(w, "linePoint", d.LinePoint);
        w.WriteNumber("rotation", d.Rotation);
        w.WriteString("style", d.Style.Id.ToString());
        WriteSizeFactor(w, d.SizeFactor);
        if (d.Override is { } o)
        {
            w.WriteString("override", o);
        }

        w.WriteBoolean("detached", d.IsDetached);
        WriteRef(w, "ref1", d.Ref1);
        WriteRef(w, "ref2", d.Ref2);
        if (d.Breaks is { } breaks)
        {
            WritePoints(w, "breaks", breaks.Points);
        }
    }

    private static void WriteRef(Utf8JsonWriter w, string name, DimRef? r)
    {
        if (r is not { } v)
        {
            return;
        }

        w.WriteStartObject(name);
        w.WriteString("entity", v.Entity.ToString());
        w.WriteString("feature", DimFeatures.First(f => f.Feature == v.Feature).Name);
        w.WriteNumber("index", v.Index);
        w.WriteEndObject();
    }

    private static DimRef? ReadRef(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var r))
        {
            return null;
        }

        if (r.ValueKind != JsonValueKind.Object)
        {
            throw new NativeFormatException($"'{name}' must be an object");
        }

        var feature = GetString(r, "feature");
        var match = DimFeatures.FirstOrDefault(f => f.Name == feature);
        if (match.Name is null)
        {
            throw new NativeFormatException($"unknown dimension feature '{feature}'");
        }

        return new DimRef(new EntityId(GetGuid(r, "entity")), match.Feature, GetInt(r, "index"));
    }

    private static DimensionEntity ReadDimension(JsonElement e, EntityId id, LayerId layer, ReadContext context)
    {
        var kindName = GetString(e, "kind");
        var kind = DimKinds.FirstOrDefault(k => k.Name == kindName);
        if (kind.Name is null || (kind.Kind is DimensionKind.ArcLength or DimensionKind.Ordinate && context.Version < MoreDimensionsSchemaVersion))
        {
            throw new NativeFormatException($"unknown dimension kind '{kindName}'");
        }

        if (!context.DimStyles.TryGetValue(new DimStyleId(GetGuid(e, "style")), out var style))
        {
            throw new NativeFormatException("the dimension style does not exist");
        }

        return new DimensionEntity(id, layer, kind.Kind, GetPoint(e, "p1"), GetPoint(e, "p2"), GetPoint(e, "p3"), GetPoint(e, "linePoint"), style, context.Units)
        {
            Rotation = GetDouble(e, "rotation"),
            Override = GetString(e, "override", required: false),
            IsDetached = GetBool(e, "detached"),
            SizeFactor = ReadSizeFactor(e),
            Ref1 = ReadRef(e, "ref1"),
            Ref2 = ReadRef(e, "ref2"),
            Breaks = context.Version >= GroupSchemaVersion && e.TryGetProperty("breaks", out _)
                ? new DimBreaks(ReadPoints(e, "breaks", DimBreaks.MaxPoints))
                : null,
        };
    }

    private static void WriteTextStyle(Utf8JsonWriter w, TextStyle s)
    {
        w.WriteStartObject();
        w.WriteString("id", s.Id.ToString());
        w.WriteString("name", s.Name);
        w.WriteString("font", s.FontName);
        w.WriteNumber("height", s.Height);
        w.WriteNumber("widthFactor", s.WidthFactor);
        w.WriteNumber("oblique", s.ObliqueAngle); // radians
        WriteAnnotative(w, s.Annotative);
        w.WriteEndObject();
    }

    private static TextStyle ReadTextStyle(JsonElement e) => new(new TextStyleId(GetGuid(e, "id")), GetString(e, "name")!)
    {
        FontName = GetString(e, "font")!,
        Height = GetDouble(e, "height"),
        WidthFactor = GetDouble(e, "widthFactor"),
        ObliqueAngle = GetDouble(e, "oblique"),
        Annotative = ReadAnnotative(e),
    };

    private static void WriteEntity(Utf8JsonWriter w, Entity entity)
    {
        w.WriteStartObject();
        w.WriteString("type", entity switch
        {
            LineEntity => "line",
            PointEntity => "point",
            CircleEntity => "circle",
            ArcEntity => "arc",
            EllipseEntity => "ellipse",
            PolylineEntity => "polyline",
            TextEntity => "text",
            DimensionEntity => "dimension",
            LeaderEntity => "leader",
            HatchEntity => "hatch",
            SplineEntity => "spline",
            WipeoutEntity => "wipeout",
            RegionEntity => "region",
            ImageEntity => "image",
            InsertEntity => "insert",
            AttributeDefinitionEntity => "attdef",
            TableEntity => "table",
            ViewportEntity => "viewport",
            ConstructionLineEntity { IsRay: true } => "ray",
            ConstructionLineEntity => "xline",
            _ => throw new NotSupportedException($"Cannot save entity type {entity.TypeName}."),
        });
        w.WriteString("id", entity.Id.ToString());
        w.WriteString("layer", entity.LayerId.ToString());
        w.WriteString("color", ColorName(entity.Color));
        if (entity.Transparency is { } transparency)
        {
            w.WriteNumber("transparency", transparency);
        }

        switch (entity)
        {
            case LineEntity l:
                WritePoint(w, "start", l.Start);
                WritePoint(w, "end", l.End);
                break;
            case PointEntity p:
                WritePoint(w, "location", p.Location);
                break;
            case CircleEntity c:
                WritePoint(w, "center", c.Center);
                w.WriteNumber("radius", c.Radius);
                break;
            case ArcEntity a:
                WritePoint(w, "center", a.Center);
                w.WriteNumber("radius", a.Radius);
                w.WriteNumber("startAngle", a.StartAngle); // radians, counterclockwise
                w.WriteNumber("sweep", a.Sweep);           // radians, 0 < sweep < 2π
                break;
            case EllipseEntity el:
                WritePoint(w, "center", el.Center);
                w.WriteStartArray("majorAxis");            // vector from the centre to a major-axis end
                w.WriteNumberValue(el.MajorAxis.X);
                w.WriteNumberValue(el.MajorAxis.Y);
                w.WriteEndArray();
                w.WriteNumber("ratio", el.Ratio);          // minor / major, 0 < ratio <= 1
                w.WriteNumber("startParam", el.StartParam); // eccentric angle, radians, counterclockwise
                w.WriteNumber("sweep", el.Sweep);          // radians; 2π = full ellipse
                break;
            case PolylineEntity pl:
                w.WriteBoolean("closed", pl.IsClosed);
                w.WriteStartArray("vertices");
                foreach (var v in pl.Vertices)
                {
                    w.WriteStartArray();
                    w.WriteNumberValue(v.Position.X);
                    w.WriteNumberValue(v.Position.Y);
                    w.WriteNumberValue(v.Bulge);
                    w.WriteEndArray();
                }

                w.WriteEndArray();
                break;
            case TextEntity text:
                WritePoint(w, "position", text.Position);
                w.WriteString("content", text.Content);
                w.WriteNumber("height", text.Height);
                w.WriteNumber("rotation", text.Rotation); // radians
                w.WriteString("style", text.Style.Id.ToString());
                WriteAlign(w, text.HAlign, text.VAlign);
                w.WriteNumber("wrapWidth", text.WrapWidth);
                break;
            case TableEntity table:
                WritePoint(w, "position", table.Position);
                w.WriteNumber("rotation", table.Rotation); // radians
                w.WriteNumber("textHeight", table.TextHeight);
                w.WriteString("style", table.Style.Id.ToString());
                w.WriteString("cellAlign", table.CellAlign switch { TextHAlign.Left => "left", TextHAlign.Right => "right", _ => "center" });
                w.WriteStartArray("columnWidths");
                foreach (var x in table.ColumnWidths)
                {
                    w.WriteNumberValue(x);
                }

                w.WriteEndArray();
                w.WriteStartArray("rowHeights");
                foreach (var x in table.RowHeights)
                {
                    w.WriteNumberValue(x);
                }

                w.WriteEndArray();
                w.WriteStartArray("cells"); // row by row
                foreach (var cell in table.Cells)
                {
                    w.WriteStringValue(cell);
                }

                w.WriteEndArray();
                break;
            case AttributeDefinitionEntity a:
                w.WriteString("tag", a.Tag);
                w.WriteString("prompt", a.PromptText);
                w.WriteString("default", a.DefaultValue);
                w.WriteBoolean("invisible", a.Invisible);
                WritePoint(w, "position", a.Position);
                w.WriteNumber("height", a.Height);
                w.WriteNumber("rotation", a.Rotation); // radians
                w.WriteString("style", a.Style.Id.ToString());
                WriteAlign(w, a.HAlign, a.VAlign);
                break;
            case DimensionEntity dim:
                WriteDimension(w, dim);
                break;
            case LeaderEntity leader:
                WriteLeader(w, leader);
                break;
            case HatchEntity hatch:
                WriteHatch(w, hatch);
                break;
            case SplineEntity s:
                w.WriteNumber("degree", s.Degree);
                WritePoints(w, "controlPoints", s.ControlPoints);
                w.WriteStartArray("knots");
                foreach (var k in s.Knots)
                {
                    w.WriteNumberValue(k);
                }

                w.WriteEndArray();
                if (s.IsRational)
                {
                    w.WriteStartArray("weights");
                    foreach (var x in s.Weights)
                    {
                        w.WriteNumberValue(x);
                    }

                    w.WriteEndArray();
                }

                if (!s.FitPoints.IsEmpty)
                {
                    WritePoints(w, "fitPoints", s.FitPoints);
                }

                break;
            case WipeoutEntity wipe:
                WritePoints(w, "vertices", wipe.Vertices);
                w.WriteBoolean("frame", wipe.ShowFrame);
                break;
            case RegionEntity region:
                WriteRegion(w, region);
                break;
            case ImageEntity image:
                w.WriteString("path", image.Path);
                WritePoint(w, "origin", image.Origin);        // lower-left corner
                WritePoint(w, "u", new Point2(image.U.X, image.U.Y)); // bottom edge
                WritePoint(w, "v", new Point2(image.V.X, image.V.Y)); // left edge
                w.WriteNumber("pixelWidth", image.PixelWidth);
                w.WriteNumber("pixelHeight", image.PixelHeight);
                w.WriteBoolean("frame", image.ShowFrame);
                break;
            case InsertEntity insert:
                w.WriteString("block", insert.Block.Id.ToString());
                WritePoint(w, "position", insert.Position);
                w.WriteNumber("scale", insert.Scale);
                w.WriteNumber("rotation", insert.Rotation); // radians
                w.WriteBoolean("mirrored", insert.Mirrored);
                if (insert.Attributes.Count > 0)
                {
                    w.WriteStartObject("attributes");
                    foreach (var (tag, value) in insert.Attributes)
                    {
                        w.WriteString(tag, value);
                    }

                    w.WriteEndObject();
                }

                break;
            case ViewportEntity vp:
                WritePoint(w, "center", vp.Center);       // paper mm
                w.WriteNumber("width", vp.Width);         // paper mm
                w.WriteNumber("height", vp.Height);       // paper mm
                WritePoint(w, "viewCenter", vp.ViewCenter); // drawing units
                w.WriteNumber("scale", vp.Scale);         // paper mm per drawing unit
                w.WriteBoolean("locked", vp.IsLocked);
                break;
            case ConstructionLineEntity cl:
                WritePoint(w, "base", cl.Base);
                w.WriteStartArray("direction"); // unit vector
                w.WriteNumberValue(cl.Direction.X);
                w.WriteNumberValue(cl.Direction.Y);
                w.WriteEndArray();
                break;
        }

        w.WriteEndObject();
    }

    private static readonly (HatchPatternKind Kind, string Name)[] HatchKinds =
        [(HatchPatternKind.Solid, "solid"), (HatchPatternKind.Lines, "lines"), (HatchPatternKind.Cross, "cross"), (HatchPatternKind.Gradient, "gradient")];

    private static readonly (GradientShape Shape, string Name)[] GradientShapes =
        [(GradientShape.Linear, "linear"), (GradientShape.Cylinder, "cylinder"), (GradientShape.Radial, "radial")];

    /// <summary>Region loops as lists of pieces; arcs keep their exact end points.</summary>
    private static void WriteRegion(Utf8JsonWriter w, RegionEntity r)
    {
        w.WriteStartArray("loops");
        foreach (var loop in r.Loops)
        {
            w.WriteStartArray();
            foreach (var c in loop.Pieces)
            {
                w.WriteStartObject();
                switch (c.Kind)
                {
                    case CurveKind.Segment:
                        w.WriteString("kind", "line");
                        WritePoint(w, "start", c.Start);
                        WritePoint(w, "end", c.End);
                        break;
                    case CurveKind.Arc:
                        w.WriteString("kind", "arc");
                        WritePoint(w, "center", c.Arc.Center);
                        w.WriteNumber("radius", c.Arc.Radius);
                        w.WriteNumber("startAngle", c.Arc.StartAngle);
                        w.WriteNumber("sweep", c.Arc.Sweep); // signed: positive counterclockwise
                        WritePoint(w, "start", c.Start);
                        WritePoint(w, "end", c.End);
                        break;
                    case CurveKind.Circle:
                        w.WriteString("kind", "circle");
                        WritePoint(w, "center", c.Arc.Center);
                        w.WriteNumber("radius", c.Arc.Radius);
                        break;
                    default:
                        w.WriteString("kind", "ellipse");
                        WritePoint(w, "center", c.Ellipse.Center);
                        WritePoint(w, "majorAxis", new Point2(c.Ellipse.MajorAxis.X, c.Ellipse.MajorAxis.Y));
                        w.WriteNumber("ratio", c.Ellipse.Ratio);
                        w.WriteNumber("startParam", c.Ellipse.StartParam);
                        w.WriteNumber("sweep", c.Ellipse.Sweep); // signed
                        break;
                }

                w.WriteEndObject();
            }

            w.WriteEndArray();
        }

        w.WriteEndArray();
    }

    private static RegionEntity ReadRegion(JsonElement e, EntityId id, LayerId layer)
    {
        var loopsJson = GetArray(e, "loops");
        if (loopsJson.GetArrayLength() > RegionEntity.MaxLoops)
        {
            throw new NativeFormatException("too many region loops");
        }

        var loops = ImmutableArray.CreateBuilder<RegionLoop>();
        var total = 0;
        foreach (var l in loopsJson.EnumerateArray())
        {
            if (l.ValueKind != JsonValueKind.Array)
            {
                throw new NativeFormatException("a region loop must be an array");
            }

            total += l.GetArrayLength();
            if (total > RegionEntity.MaxPieces)
            {
                throw new NativeFormatException("too many region pieces");
            }

            var pieces = ImmutableArray.CreateBuilder<Curve2>();
            foreach (var c in l.EnumerateArray())
            {
                if (c.ValueKind != JsonValueKind.Object)
                {
                    throw new NativeFormatException("a region piece must be an object");
                }

                pieces.Add(GetString(c, "kind") switch
                {
                    "line" => Curve2.Segment(GetPoint(c, "start"), GetPoint(c, "end")),
                    "arc" => Curve2.FromArc(new Arc2(GetPoint(c, "center"), GetDouble(c, "radius"), GetDouble(c, "startAngle"), GetDouble(c, "sweep")), GetPoint(c, "start"), GetPoint(c, "end")),
                    "circle" => Curve2.Circle(GetPoint(c, "center"), GetDouble(c, "radius")),
                    "ellipse" => Curve2.FromEllipse(new Ellipse2(GetPoint(c, "center"), GetVector(c, "majorAxis"), GetDouble(c, "ratio"), GetDouble(c, "startParam"), GetDouble(c, "sweep"))),
                    var k => throw new NativeFormatException($"unknown region piece '{k}'"),
                });
            }

            loops.Add(new RegionLoop(pieces.ToImmutable()));
        }

        return new RegionEntity(id, layer, loops.ToImmutable());
    }

    private static void WriteHatch(Utf8JsonWriter w, HatchEntity h)
    {
        w.WriteStartObject("pattern");
        w.WriteString("kind", HatchKinds.First(k => k.Kind == h.Pattern.Kind).Name);
        w.WriteNumber("angle", h.Pattern.Angle); // radians
        w.WriteNumber("spacing", h.Pattern.Spacing);
        w.WriteNumber("scale", h.Pattern.Scale);
        WritePoint(w, "origin", h.Pattern.Origin);
        if (h.Pattern.Kind == HatchPatternKind.Gradient)
        {
            w.WriteString("gradient", GradientShapes.First(g => g.Shape == h.Pattern.Gradient).Name);
            w.WriteString("gradientColor", h.Pattern.GradientColor.ToHex());
        }

        w.WriteEndObject();
        w.WriteStartArray("loops");
        foreach (var loop in h.Loops)
        {
            w.WriteStartObject();
            if (loop.Ellipse is { } el)
            {
                WritePoint(w, "center", el.Center);
                w.WriteStartArray("majorAxis");
                w.WriteNumberValue(el.MajorAxis.X);
                w.WriteNumberValue(el.MajorAxis.Y);
                w.WriteEndArray();
                w.WriteNumber("ratio", el.Ratio);
            }
            else
            {
                w.WriteStartArray("vertices");
                foreach (var v in loop.Vertices)
                {
                    w.WriteStartArray();
                    w.WriteNumberValue(v.Position.X);
                    w.WriteNumberValue(v.Position.Y);
                    w.WriteNumberValue(v.Bulge);
                    w.WriteEndArray();
                }

                w.WriteEndArray();
            }

            w.WriteEndObject();
        }

        w.WriteEndArray();
        w.WriteStartArray("boundaries");
        foreach (var b in h.Boundaries)
        {
            w.WriteStringValue(b.ToString());
        }

        w.WriteEndArray();
        w.WriteBoolean("detached", h.IsDetached);
    }

    private static HatchEntity ReadHatch(JsonElement e, EntityId id, LayerId layer, int version)
    {
        if (!e.TryGetProperty("pattern", out var p) || p.ValueKind != JsonValueKind.Object)
        {
            throw new NativeFormatException("'pattern' must be an object");
        }

        var kindName = GetString(p, "kind");
        var kind = HatchKinds.FirstOrDefault(k => k.Name == kindName);
        if (kind.Name is null || (kind.Kind == HatchPatternKind.Gradient && version < AttachSchemaVersion))
        {
            throw new NativeFormatException($"unknown hatch pattern '{kindName}'");
        }

        var pattern = new HatchPattern(kind.Kind, GetDouble(p, "angle"), GetDouble(p, "spacing"), GetDouble(p, "scale"), GetPoint(p, "origin"));
        if (kind.Kind == HatchPatternKind.Gradient)
        {
            var shapeName = GetString(p, "gradient");
            var shape = GradientShapes.FirstOrDefault(g => g.Name == shapeName);
            if (shape.Name is null || !CadColor.TryParseHex(GetString(p, "gradientColor"), out var end))
            {
                throw new NativeFormatException("the gradient shape or colour is not valid");
            }

            pattern = pattern with { Gradient = shape.Shape, GradientColor = end };
        }
        var loopsJson = GetArray(e, "loops");
        if (loopsJson.GetArrayLength() > HatchEntity.MaxLoops)
        {
            throw new NativeFormatException("too many hatch loops");
        }

        var loops = ImmutableArray.CreateBuilder<HatchLoop>();
        foreach (var l in loopsJson.EnumerateArray())
        {
            if (l.ValueKind != JsonValueKind.Object)
            {
                throw new NativeFormatException("a hatch loop must be an object");
            }

            loops.Add(l.TryGetProperty("vertices", out _)
                ? new HatchLoop(ReadVertices(GetArray(l, "vertices")))
                : HatchLoop.FromCurve(Ellipse2.Full(GetPoint(l, "center"), GetVector(l, "majorAxis"), GetDouble(l, "ratio"))));
        }

        var boundaries = ImmutableArray.CreateBuilder<EntityId>();
        foreach (var b in GetArray(e, "boundaries").EnumerateArray())
        {
            if (b.ValueKind != JsonValueKind.String || !Guid.TryParse(b.GetString(), out var g))
            {
                throw new NativeFormatException("a hatch boundary must be an entity id");
            }

            boundaries.Add(new EntityId(g));
        }

        return new HatchEntity(id, layer, loops.ToImmutable(), pattern)
        {
            Boundaries = boundaries.ToImmutable(),
            IsDetached = GetBool(e, "detached"),
        };
    }

    private static TextEntity ReadText(JsonElement e, EntityId id, LayerId layer, ReadContext context)
    {
        var styleId = new TextStyleId(GetGuid(e, "style"));
        if (!context.TextStyles.TryGetValue(styleId, out var style))
        {
            throw new NativeFormatException("the text style does not exist");
        }

        return new TextEntity(id, layer, GetPoint(e, "position"), GetString(e, "content", maxLength: TextEntity.MaxLength)!,
            GetDouble(e, "height"), GetDouble(e, "rotation"), style)
        {
            HAlign = ReadHAlign(e),
            VAlign = ReadVAlign(e),
            WrapWidth = GetDouble(e, "wrapWidth"),
        };
    }

    private static Entity ReadEntity(JsonElement e, int index, ReadContext context)
    {
        if (e.ValueKind != JsonValueKind.Object)
        {
            throw new NativeFormatException($"Entity {index} is not an object.");
        }

        try
        {
            var type = GetString(e, "type");
            var id = new EntityId(GetGuid(e, "id"));
            var layer = new LayerId(GetGuid(e, "layer"));
            var color = ParseColor(GetString(e, "color")!);
            Entity entity = type switch
            {
                "line" => new LineEntity(id, layer, GetPoint(e, "start"), GetPoint(e, "end")),
                "point" => new PointEntity(id, layer, GetPoint(e, "location")),
                "circle" => new CircleEntity(id, layer, GetPoint(e, "center"), GetDouble(e, "radius")),
                "arc" => new ArcEntity(id, layer, GetPoint(e, "center"), GetDouble(e, "radius"), GetDouble(e, "startAngle"), GetDouble(e, "sweep")),
                "ellipse" => new EllipseEntity(id, layer, GetPoint(e, "center"), GetVector(e, "majorAxis"), GetDouble(e, "ratio"), GetDouble(e, "startParam"), GetDouble(e, "sweep")),
                "polyline" => new PolylineEntity(id, layer, ReadVertices(GetArray(e, "vertices")), GetBool(e, "closed")),
                "text" => ReadText(e, id, layer, context),
                "dimension" => ReadDimension(e, id, layer, context),
                "leader" when context.Version >= LeaderSchemaVersion => ReadLeader(e, id, layer, context),
                "hatch" => ReadHatch(e, id, layer, context.Version),
                "region" when context.Version >= AttachSchemaVersion => ReadRegion(e, id, layer),
                "image" when context.Version >= AttachSchemaVersion => new ImageEntity(id, layer, GetString(e, "path", maxLength: ImageEntity.MaxPathLength)!,
                    GetPoint(e, "origin"), GetVector(e, "u"), GetVector(e, "v"), GetInt(e, "pixelWidth"), GetInt(e, "pixelHeight"))
                {
                    ShowFrame = GetBool(e, "frame"),
                },
                "spline" when context.Version >= SplineSchemaVersion => new SplineEntity(id, layer, GetInt(e, "degree"), ReadPoints(e, "controlPoints", SplineEntity.MaxControlPoints),
                    ReadNumbers(e, "knots", SplineEntity.MaxControlPoints + SplineEntity.MaxDegree + 1))
                {
                    Weights = e.TryGetProperty("weights", out _) ? ReadNumbers(e, "weights", SplineEntity.MaxControlPoints) : [],
                    FitPoints = e.TryGetProperty("fitPoints", out _) ? ReadPoints(e, "fitPoints", SplineEntity.MaxControlPoints) : [],
                },
                "wipeout" when context.Version >= SplineSchemaVersion => new WipeoutEntity(id, layer, ReadPoints(e, "vertices", WipeoutEntity.MaxVertices))
                {
                    ShowFrame = GetBool(e, "frame"),
                },
                "insert" => ReadInsert(e, id, layer, context),
                "attdef" when context.Version >= AttributeSchemaVersion => ReadAttributeDefinition(e, id, layer, context),
                "table" when context.Version >= AttributeSchemaVersion => ReadTable(e, id, layer, context),
                "viewport" => new ViewportEntity(id, layer, GetPoint(e, "center"), GetDouble(e, "width"), GetDouble(e, "height"), GetPoint(e, "viewCenter"), GetDouble(e, "scale"))
                {
                    IsLocked = GetBool(e, "locked"),
                },
                "xline" or "ray" when context.Version >= 5 => new ConstructionLineEntity(id, layer, GetPoint(e, "base"), GetVector(e, "direction"), type == "ray"),
                _ => throw new NativeFormatException($"unknown entity type '{type}'"),
            };
            return entity with
            {
                Color = color,
                Transparency = context.Version >= TransparencySchemaVersion && e.TryGetProperty("transparency", out _) ? GetInt(e, "transparency") : null,
            };
        }
        catch (NativeFormatException ex)
        {
            throw new NativeFormatException($"Entity {index}: {ex.Message}", ex);
        }
    }

    private static void WritePoints(Utf8JsonWriter w, string name, IEnumerable<Point2> points)
    {
        w.WriteStartArray(name);
        foreach (var p in points)
        {
            w.WriteStartArray();
            w.WriteNumberValue(p.X);
            w.WriteNumberValue(p.Y);
            w.WriteEndArray();
        }

        w.WriteEndArray();
    }

    private static ImmutableArray<Point2> ReadPoints(JsonElement e, string name, int max)
    {
        var array = GetArray(e, name);
        if (array.GetArrayLength() > max)
        {
            throw new NativeFormatException($"too many entries in '{name}'");
        }

        var b = ImmutableArray.CreateBuilder<Point2>(array.GetArrayLength());
        foreach (var p in array.EnumerateArray())
        {
            if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() != 2)
            {
                throw new NativeFormatException($"each entry of '{name}' must be [x, y]");
            }

            b.Add(new Point2(Finite(p[0]), Finite(p[1])));
        }

        return b.MoveToImmutable();
    }

    private static ImmutableArray<double> ReadNumbers(JsonElement e, string name, int max)
    {
        var array = GetArray(e, name);
        if (array.GetArrayLength() > max)
        {
            throw new NativeFormatException($"too many entries in '{name}'");
        }

        var b = ImmutableArray.CreateBuilder<double>(array.GetArrayLength());
        foreach (var x in array.EnumerateArray())
        {
            b.Add(Finite(x));
        }

        return b.MoveToImmutable();
    }

    private static ImmutableArray<PolylineVertex> ReadVertices(JsonElement array)
    {
        if (array.GetArrayLength() > 1_000_000)
        {
            throw new NativeFormatException("too many polyline vertices");
        }

        var b = ImmutableArray.CreateBuilder<PolylineVertex>(array.GetArrayLength());
        foreach (var v in array.EnumerateArray())
        {
            if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() != 3)
            {
                throw new NativeFormatException("a polyline vertex must be [x, y, bulge]");
            }

            b.Add(new PolylineVertex(new Point2(Finite(v[0]), Finite(v[1])), Finite(v[2])));
        }

        return b.MoveToImmutable();
    }

    private static void WritePoint(Utf8JsonWriter w, string name, Point2 p)
    {
        w.WriteStartArray(name);
        w.WriteNumberValue(p.X);
        w.WriteNumberValue(p.Y);
        w.WriteEndArray();
    }

    private static Point2 GetPoint(JsonElement e, string name)
    {
        var a = GetArray(e, name);
        if (a.GetArrayLength() != 2)
        {
            throw new NativeFormatException($"'{name}' must be [x, y]");
        }

        return new Point2(Finite(a[0]), Finite(a[1]));
    }

    private static Vector2 GetVector(JsonElement e, string name)
    {
        var p = GetPoint(e, name);
        return new Vector2(p.X, p.Y);
    }

    private static double Finite(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Number || !e.TryGetDouble(out var v) || !double.IsFinite(v))
        {
            throw new NativeFormatException("a coordinate is not a finite number");
        }

        return v;
    }

    private static JsonElement Get(JsonElement e, string name, JsonValueKind kind)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind != kind)
        {
            throw new NativeFormatException($"missing or invalid '{name}'");
        }

        return v;
    }

    private static JsonElement GetObject(JsonElement e, string name) => Get(e, name, JsonValueKind.Object);

    private static JsonElement GetArray(JsonElement e, string name) => Get(e, name, JsonValueKind.Array);

    private static string? GetString(JsonElement e, string name, bool required = true, int maxLength = MaxStringLength)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.String)
        {
            return required ? throw new NativeFormatException($"missing or invalid '{name}'") : null;
        }

        var s = v.GetString()!;
        return s.Length > maxLength ? throw new NativeFormatException($"'{name}' is too long") : s;
    }

    private static bool GetBool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean()
            : throw new NativeFormatException($"missing or invalid '{name}'");

    /// <summary>Optional display precision (absent values mean the units' default); validated like the model.</summary>
    private static DisplayPrecision ReadPrecision(JsonElement settings)
    {
        var precision = new DisplayPrecision(
            settings.TryGetProperty("decimalPlaces", out _) ? GetInt(settings, "decimalPlaces") : null,
            settings.TryGetProperty("fractionDenominator", out _) ? GetInt(settings, "fractionDenominator") : null);
        return precision.Validate() is { } error ? throw new NativeFormatException(error) : precision;
    }

    private static int GetInt(JsonElement e, string name) =>
        Get(e, name, JsonValueKind.Number).TryGetInt32(out var i) ? i : throw new NativeFormatException($"'{name}' must be an integer");

    private static double GetDouble(JsonElement e, string name) => Finite(Get(e, name, JsonValueKind.Number));

    private static Guid GetGuid(JsonElement e, string name) =>
        Guid.TryParseExact(GetString(e, name), "D", out var g) ? g : throw new NativeFormatException($"'{name}' is not a valid identifier");

    private static string UnitName(LengthUnit u) => u switch
    {
        LengthUnit.Unitless => "unitless",
        LengthUnit.Millimeter => "millimeter",
        LengthUnit.Centimeter => "centimeter",
        LengthUnit.Meter => "meter",
        LengthUnit.Inch => "inch",
        LengthUnit.Foot => "foot",
        _ => throw new ArgumentOutOfRangeException(nameof(u)),
    };

    private static LengthUnit ParseUnit(string s) => s switch
    {
        "unitless" => LengthUnit.Unitless,
        "millimeter" => LengthUnit.Millimeter,
        "centimeter" => LengthUnit.Centimeter,
        "meter" => LengthUnit.Meter,
        "inch" => LengthUnit.Inch,
        "foot" => LengthUnit.Foot,
        _ => throw new NativeFormatException($"unknown units '{s}'"),
    };

    private static string ColorName(CadColor c) => c.Kind switch
    {
        CadColorKind.ByLayer => "byLayer",
        CadColorKind.ByBlock => "byBlock",
        CadColorKind.Foreground => "foreground",
        _ => c.ToHex(),
    };

    private static CadColor ParseColor(string s) => s switch
    {
        "byLayer" => CadColor.ByLayer,
        "byBlock" => CadColor.ByBlock,
        "foreground" => CadColor.Foreground,
        _ => CadColor.TryParseHex(s, out var c) ? c : throw new NativeFormatException($"invalid colour '{s}'"),
    };
}
