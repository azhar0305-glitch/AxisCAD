using System.Collections.Immutable;
using ACadSharp;
using ACadSharp.Blocks;
using ACadSharp.Entities;
using ACadSharp.Tables;
using AxisCAD.Geometry;
using AxisCAD.Model;
using CSMath;
using AcadDocument = ACadSharp.CadDocument;
using AEntity = ACadSharp.Entities.Entity;
using MEntity = AxisCAD.Model.Entity;
using MLayer = AxisCAD.Model.Layer;
using MTextStyle = AxisCAD.Model.TextStyle;
using HatchPattern = AxisCAD.Model.HatchPattern;
using Tolerance = AxisCAD.Geometry.Tolerance;
using TextEntity = AxisCAD.Model.TextEntity;

namespace AxisCAD.IO.Dxf;

/// <summary>
/// Converts a parsed DXF document into a drawing state, reporting every record that is degraded or skipped. Model
/// space only; block definitions are converted when used. Objects with a (0,0,−1) extrusion are mirrored into the
/// plan exactly; other extrusion directions are 3D and skipped.
/// </summary>
internal sealed class DxfToModel
{
    private const string StandardName = "Standard";
    private static readonly Transform2 MirrorX = new(-1, 0, 0, 1, 0, 0);

    private readonly AcadDocument _source;
    private readonly DxfReport _report;
    private readonly DxfImportOptions _options;
    private readonly CancellationToken _cancel;
    private readonly Tolerance _tolerance = Tolerance.Default;
    private readonly Dictionary<string, MLayer> _layers = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<MLayer> _layerList = [];
    private readonly Dictionary<string, MTextStyle> _textStyles = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<MTextStyle> _textStyleList = [];
    private readonly Dictionary<string, DimStyle> _dimStyles = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<DimStyle> _dimStyleList = [];
    private readonly List<LeaderStyle> _leaderStyleList = [];
    private readonly Dictionary<BlockRecord, BlockDefinition?> _blocks = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<BlockRecord, string> _blockFailures = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<BlockRecord> _converting = new(ReferenceEqualityComparer.Instance);
    private readonly List<BlockDefinition> _blockList = [];
    private readonly HashSet<string> _blockNames = new(StringComparer.OrdinalIgnoreCase);
    private LengthUnit _units;
    private int _converted;

    /// <summary>True gradient colours from the file text by hatch handle (see <see cref="DxfGradientColors"/>).</summary>
    public IReadOnlyDictionary<ulong, IReadOnlyList<int>> GradientColors { get; init; } = new Dictionary<ulong, IReadOnlyList<int>>();

    public DxfToModel(AcadDocument source, DxfReport report, DxfImportOptions options, CancellationToken cancel)
    {
        _source = source;
        _report = report;
        _options = options;
        _cancel = cancel;
    }

    public bool UnitsUncertain { get; private set; }

    public DrawingState Convert()
    {
        _units = ResolveUnits();
        _report.Units = _units;
        ReadLayers();
        ReadTextStyles();
        ReadDimStyles();

        var entities = new List<MEntity>();
        foreach (var e in _source.Entities)
        {
            entities.AddRange(ConvertEntity(e));
            if (entities.Count > _options.MaxEntities)
            {
                throw new DxfImportException($"The file has more than {_options.MaxEntities:N0} objects, the import limit.");
            }
        }

        ReportPaperSpace();
        _report.Converted = _converted;
        var current = _layers.TryGetValue(_source.Header.CurrentLayerName ?? MLayer.ZeroName, out var cl) && !cl.IsFrozen ? cl.Id : LayerId.Zero;
        var linetypeScale = _source.Header.LineTypeScale;
        if (Linetypes.ValidateScale(linetypeScale) is not null)
        {
            _report.Warn("The file's linetype scale ($LTSCALE) is out of range; 1 is used.");
            linetypeScale = 1;
        }

        return DrawingState.CreateEmpty(_units) with
        {
            LinetypeScale = linetypeScale,
            Layers = [.. _layerList],
            Entities = entities.ToImmutableDictionary(e => e.Id),
            DrawOrder = [.. entities.Select(e => e.Id)],
            CurrentLayerId = current,
            TextStyles = [.. _textStyleList],
            DimStyles = [.. _dimStyleList],
            LeaderStyles = _leaderStyleList.Count > 0 ? [.. _leaderStyleList] : [LeaderStyle.CreateStandard(_units)],
            Blocks = [.. _blockList],
        };
    }

    // ---------------------------------------------------------------- tables

    private LengthUnit ResolveUnits()
    {
        var declared = _source.Header.InsUnits;
        var mapped = DxfMapping.ToUnits(declared);
        if (_options.Units is { } chosen)
        {
            _report.Warn($"Units read as {UnitConversion.Abbreviation(chosen)} as chosen (the file declares {declared}); numbers are unchanged.");
            return chosen;
        }

        if (mapped is null)
        {
            UnitsUncertain = true;
            _report.Warn($"The file's units ({declared}) have no AxisCAD equivalent: the drawing is unitless and numbers are unchanged.");
            return LengthUnit.Unitless;
        }

        if (mapped == LengthUnit.Unitless)
        {
            UnitsUncertain = true;
            _report.Warn("The file declares no units ($INSUNITS 0): the drawing is unitless. Choose units to give it a physical size; numbers are unchanged.");
        }

        return mapped.Value;
    }

    private void ReadLayers()
    {
        var nonContinuous = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in _source.Layers)
        {
            var isZero = l.Name == MLayer.ZeroName;
            var name = isZero ? MLayer.ZeroName : UniqueLayerName(l.Name);
            var color = DxfMapping.ToColor(l.Color);
            if (color.Kind is CadColorKind.ByLayer or CadColorKind.ByBlock)
            {
                color = CadColor.Foreground;
            }

            var linetype = l.LineType?.Name;
            if (string.IsNullOrWhiteSpace(linetype) || linetype.Equals("ByLayer", StringComparison.OrdinalIgnoreCase)
                || linetype.Equals("ByBlock", StringComparison.OrdinalIgnoreCase))
            {
                linetype = "Continuous";
            }

            if (Linetypes.Find(linetype) is { } builtIn)
            {
                linetype = builtIn.Name; // drawn with AxisCAD's own pattern of that name
            }
            else
            {
                nonContinuous.Add(linetype);
            }

            var weight = DxfMapping.ToLineWeight(l.LineWeight);
            var layer = new MLayer(isZero ? LayerId.Zero : LayerId.New(), name)
            {
                Color = color,
                IsVisible = l.IsOn,
                IsFrozen = l.Flags.HasFlag(LayerFlags.Frozen),
                IsLocked = l.Flags.HasFlag(LayerFlags.Locked),
                IsPlottable = l.PlotFlag,
                LineWeightMm = weight is > 10 ? 10 : weight,
                Linetype = linetype,
                Transparency = DxfMapping.LayerTransparency(l),
            };
            if (layer.Validate() is { } error)
            {
                _report.Warn($"Layer '{l.Name}' was replaced by a plain layer: {error}");
                layer = new MLayer(layer.Id, name);
            }

            if (_layers.TryAdd(l.Name, layer))
            {
                _layerList.Add(layer);
            }
        }

        if (!_layers.ContainsKey(MLayer.ZeroName))
        {
            var zero = MLayer.CreateZero();
            _layers[MLayer.ZeroName] = zero;
            _layerList.Insert(0, zero);
        }

        if (_layerList.All(l => l.IsFrozen))
        {
            var i = _layerList.FindIndex(l => l.Id == LayerId.Zero);
            _layerList[i] = _layerList[i] with { IsFrozen = false };
            _layers[MLayer.ZeroName] = _layerList[i];
            _report.Warn("Every layer was frozen; layer 0 was thawed so the drawing has a current layer.");
        }

        if (nonContinuous.Count > 0)
        {
            _report.Warn($"Linetypes {string.Join(", ", nonContinuous)} are kept by name but drawn continuous: only the built-in patterns ({string.Join(", ", Linetypes.BuiltIn.Skip(1).Select(p => p.Name))}) are drawn dashed.");
        }
    }

    private string UniqueLayerName(string raw)
    {
        var name = new string([.. raw.Select(c => char.IsControl(c) || "<>/\\\":;?*|=`".Contains(c, StringComparison.Ordinal) ? '_' : c)]).Trim();
        if (name.Length == 0)
        {
            name = "Layer";
        }

        if (name.Length > MLayer.MaxNameLength)
        {
            name = name[..MLayer.MaxNameLength];
        }

        var unique = name;
        for (var n = 2; _layerList.Any(l => l.Name.Equals(unique, StringComparison.OrdinalIgnoreCase)); n++)
        {
            unique = $"{name} ({n})";
        }

        if (unique != raw)
        {
            _report.Warn($"Layer '{raw}' was renamed '{unique}' (AxisCAD layer names cannot contain that character or repeat).");
        }

        return unique;
    }

    private void ReadTextStyles()
    {
        var fonts = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in _source.TextStyles)
        {
            if (s.IsShapeFile || string.IsNullOrWhiteSpace(s.Name) || _textStyles.ContainsKey(s.Name.Trim()))
            {
                continue;
            }

            var standard = s.Name.Equals(StandardName, StringComparison.OrdinalIgnoreCase);
            var style = new MTextStyle(standard ? TextStyleId.Standard : TextStyleId.New(), standard ? StandardName : s.Name.Trim())
            {
                Height = s.Height > 0 && double.IsFinite(s.Height) ? s.Height : 0,
                WidthFactor = s.Width > 0 && double.IsFinite(s.Width) ? Math.Clamp(s.Width, 0.01, 100) : 1,
                ObliqueAngle = double.IsFinite(s.ObliqueAngle) ? Math.Clamp(Angles.NormalizeSigned(s.ObliqueAngle), -1.48, 1.48) : 0,
            };
            if (style.Validate() is { } error)
            {
                _report.Warn($"Text style '{s.Name}' was not imported ({error}); its text uses Standard.");
                continue;
            }

            if (!string.IsNullOrWhiteSpace(s.Filename))
            {
                fonts.Add(s.Filename.Trim());
            }

            _textStyles[style.Name] = style;
            _textStyleList.Add(style);
        }

        if (!_textStyles.ContainsKey(StandardName))
        {
            var standard = MTextStyle.CreateStandard();
            _textStyles[StandardName] = standard;
            _textStyleList.Insert(0, standard);
        }

        if (fonts.Count > 0)
        {
            _report.Warn($"Fonts {string.Join(", ", fonts)} are replaced by the built-in {StrokeFont.Name} font; text widths can differ.");
        }
    }

    private void ReadDimStyles()
    {
        foreach (var d in _source.DimensionStyles)
        {
            if (string.IsNullOrWhiteSpace(d.Name) || _dimStyles.ContainsKey(d.Name.Trim()))
            {
                continue;
            }

            var standard = d.Name.Equals(StandardName, StringComparison.OrdinalIgnoreCase);
            var tick = d.TickSize > 0;
            var style = new DimStyle(standard ? DimStyleId.Standard : DimStyleId.New(), standard ? StandardName : d.Name.Trim())
            {
                TextHeight = d.TextHeight,
                ArrowSize = tick ? d.TickSize : d.ArrowSize,
                Arrow = tick ? ArrowKind.Tick : ArrowKind.Closed,
                ExtensionOffset = d.ExtensionLineOffset,
                ExtensionExtend = d.ExtensionLineExtension,
                TextGap = Math.Abs(d.DimensionLineGap),
                Precision = Math.Clamp((int)d.DecimalPlaces, 0, DimStyle.MaxPrecision),
                AnglePrecision = Math.Clamp((int)d.AngularDecimalPlaces, 0, 4),
                Scale = d.ScaleFactor > 0 && double.IsFinite(d.ScaleFactor) ? d.ScaleFactor : 1,
            };
            if (style.Validate() is { } error)
            {
                _report.Warn($"Dimension style '{d.Name}' was not imported ({error}); its dimensions use Standard.");
                continue;
            }

            _dimStyles[style.Name] = style;
            _dimStyleList.Add(style);
        }

        if (!_dimStyles.ContainsKey(StandardName))
        {
            var standard = DimStyle.CreateStandard(_units);
            _dimStyles[StandardName] = standard;
            _dimStyleList.Insert(0, standard);
        }
    }

    private void ReportPaperSpace()
    {
        foreach (var record in _source.BlockRecords)
        {
            if (!record.Name.StartsWith("*Paper_Space", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var e in record.Entities)
            {
                if (e is not Viewport)
                {
                    _report.Skipped(e.ObjectName, "in a paper-space layout (layouts are not supported yet)", DxfImporter.Hex(e.Handle));
                }
            }
        }
    }

    // ---------------------------------------------------------------- entities

    /// <summary>Per-record conversion notes: one skip reason or any number of degradations.</summary>
    private sealed class Note
    {
        public string? SkipReason { get; private set; }

        public List<string> Degraded { get; } = [];

        public void Skip(string reason) => SkipReason ??= reason;

        public void Degrade(string reason)
        {
            if (!Degraded.Contains(reason))
            {
                Degraded.Add(reason);
            }
        }
    }

    private List<MEntity> ConvertEntity(AEntity e)
    {
        _cancel.ThrowIfCancellationRequested();
        _report.Total++;
        var note = new Note();
        List<MEntity> result;
        try
        {
            result = e.IsInvisible ? Skip(note, "invisible object") : Dispatch(e, note);
        }
        catch (NotSupportedException ex)
        {
            result = Skip(note, ex.Message);
        }

        // Every result must be valid on its own; table references are checked with the whole drawing.
        for (var i = result.Count - 1; i >= 0; i--)
        {
            if (result[i].Validate(_tolerance) is { } error)
            {
                note.Skip(error);
                result.RemoveAt(i);
            }
        }

        var handle = DxfImporter.Hex(e.Handle);
        if (result.Count == 0)
        {
            _report.Skipped(e.ObjectName, note.SkipReason ?? "not supported", handle);
            return result;
        }

        _converted++;
        foreach (var reason in note.Degraded)
        {
            _report.Degraded(e.ObjectName, reason, handle);
        }

        return result;
    }

    private static List<MEntity> Skip(Note note, string reason)
    {
        note.Skip(reason);
        return [];
    }

    private List<MEntity> Dispatch(AEntity e, Note note)
    {
        var layer = LayerOf(e, note);
        MEntity? m = e switch
        {
            Line l => FromLine(l, layer, note),
            XLine x => FromConstructionLine(x.FirstPoint, x.Direction, isRay: false, layer, note),
            Ray r => FromConstructionLine(r.StartPoint, r.Direction, isRay: true, layer, note),
            ACadSharp.Entities.Point p => FromPoint(p, layer, note),
            Arc a => FromArc(a, layer, note),
            Circle c => FromCircle(c, layer, note),
            Ellipse el => FromEllipse(el, layer, note),
            LwPolyline pl => FromLwPolyline(pl, layer, note),
            Polyline2D p2 => FromPolyline2D(p2, layer, note),
            ACadSharp.Entities.TextEntity t when e is not AttributeBase => FromText(t, layer, note),
            MText mt => FromMText(mt, layer, note),
            Hatch h => FromHatch(h, layer, note),
            Dimension d => FromDimension(d, layer, note),
            MultiLeader ml => FromMultiLeader(ml, layer, note),
            Leader ld => FromLeader(ld, layer, note),
            Insert => null,
            Spline s => FromSpline(s, layer, note),
            AttributeDefinition ad => FromAttributeDefinition(ad, layer, note),
            Region => Unsupported(note, "regions are stored as solid-modelling (ACIS) data, which AxisCAD cannot read; explode them to curves before saving the DXF"),
            Polyline3D or PolyfaceMesh or PolygonMesh or Mesh or Face3D or Solid3D or CadBody or ModelerGeometry
                => Unsupported(note, "3D objects are not supported"),
            Wipeout => Unsupported(note, "wipeouts are not imported (their outline is stored in image pixel coordinates, which AxisCAD cannot yet check)"),
            RasterImage img => FromImage(img, layer, note),
            PdfUnderlay => Unsupported(note, "underlays are not supported"),
            ProxyEntity or UnknownEntity => Unsupported(note, "proxy or unknown object (no geometry AxisCAD can use)"),
            _ => Unsupported(note, "this object type is not supported yet"),
        };

        if (e is Insert insert)
        {
            return FromInsert(insert, layer, note);
        }

        if (m is null)
        {
            return [];
        }

        return [ApplyCommon(m, e, note)];
    }

    private static MEntity? Unsupported(Note note, string reason)
    {
        note.Skip(reason);
        return null;
    }

    private LayerId LayerOf(AEntity e, Note note)
    {
        if (e.Layer?.Name is { } name && _layers.TryGetValue(name, out var layer))
        {
            return layer.Id;
        }

        note.Degrade("unknown layer; placed on layer 0");
        return LayerId.Zero;
    }

    private MEntity ApplyCommon(MEntity m, AEntity e, Note note)
    {
        var lt = e.LineType?.Name;
        if (lt is not null && !lt.Equals("ByLayer", StringComparison.OrdinalIgnoreCase) && !lt.Equals("ByBlock", StringComparison.OrdinalIgnoreCase)
            && !(lt.Equals("Continuous", StringComparison.OrdinalIgnoreCase)
                 && _layerList.FirstOrDefault(l => l.Id == m.LayerId)?.Linetype.Equals("Continuous", StringComparison.OrdinalIgnoreCase) != false))
        {
            note.Degrade($"own linetype {lt} ignored (layer linetype used)");
        }

        if (e.LineWeight is not (LineWeightType.ByLayer or LineWeightType.ByBlock or LineWeightType.Default))
        {
            note.Degrade("own lineweight ignored (layer lineweight used)");
        }

        return m with { Color = DxfMapping.ToColor(e.Color), Transparency = DxfMapping.ToTransparency(e.Transparency) };
    }

    private static Point2 P(XYZ v) => new(v.X, v.Y);

    private static Point2 P(XY v) => new(v.X, v.Y);

    /// <summary>+1 for a (0,0,1) extrusion, −1 for (0,0,−1), 0 for any other (3D) direction.</summary>
    private static int PlanSign(XYZ n)
    {
        var length = Math.Sqrt((n.X * n.X) + (n.Y * n.Y) + (n.Z * n.Z));
        if (!(length > 0) || !double.IsFinite(length))
        {
            return 1;
        }

        return Math.Abs(n.X) / length < 1e-9 && Math.Abs(n.Y) / length < 1e-9 ? Math.Sign(n.Z) : 0;
    }

    /// <summary>Object coordinates of a (0,0,−1) extrusion are mirrored in X (arbitrary axis algorithm).</summary>
    private static MEntity Orient(MEntity m, int sign) => sign < 0 ? m.Transform(MirrorX) : m;

    private static void Elevation(double z, Note note)
    {
        if (z != 0 && double.IsFinite(z))
        {
            note.Degrade("elevation (Z) ignored");
        }
    }

    private static void Thickness(double t, Note note)
    {
        if (t != 0)
        {
            note.Degrade("thickness (3D extrusion) ignored");
        }
    }

    private MEntity? FromLine(Line l, LayerId layer, Note note)
    {
        if (Math.Abs(l.StartPoint.Z - l.EndPoint.Z) > _tolerance.Linear)
        {
            return Unsupported(note, "3D line (not parallel to the XY plane)");
        }

        Elevation(l.StartPoint.Z, note);
        Thickness(l.Thickness, note);
        return new LineEntity(EntityId.New(), layer, P(l.StartPoint), P(l.EndPoint));
    }

    private MEntity? FromConstructionLine(XYZ start, XYZ direction, bool isRay, LayerId layer, Note note)
    {
        if (Math.Abs(direction.Z) > 1e-9)
        {
            return Unsupported(note, "3D construction line (not parallel to the XY plane)");
        }

        Elevation(start.Z, note);
        return new Vector2(direction.X, direction.Y).TryNormalize(1e-12, out var u) && P(start).IsFinite
            ? new ConstructionLineEntity(EntityId.New(), layer, P(start), u, isRay)
            : Unsupported(note, "construction line without a direction");
    }

    /// <summary>
    /// SPLINE: control points, knots and weights become an AxisCAD spline as they are; a spline given only by fit
    /// points is fitted by AxisCAD (end tangents are not kept). Splines that leave the drawing plane are refused.
    /// </summary>
    private MEntity? FromSpline(Spline s, LayerId layer, Note note)
    {
        var all = s.ControlPoints.Concat(s.FitPoints).ToList();
        if (all.Count == 0)
        {
            return Unsupported(note, "the spline has no points");
        }

        var z = all[0].Z;
        if (all.Any(p => Math.Abs(p.Z - z) > _tolerance.Linear))
        {
            return Unsupported(note, "the spline is not flat in the drawing plane");
        }

        Elevation(z, note);
        var n = s.ControlPoints.Count;
        if (n >= s.Degree + 1 && s.Degree is >= 1 and <= SplineEntity.MaxDegree && s.Knots.Count == n + s.Degree + 1)
        {
            var weights = s.Weights.Count == n && s.Weights.Any(w => w != 1) ? s.Weights.ToImmutableArray() : [];
            return new SplineEntity(EntityId.New(), layer, s.Degree, [.. s.ControlPoints.Select(P)], [.. s.Knots]) { Weights = weights };
        }

        if (s.FitPoints.Count >= 2)
        {
            note.Degrade("fitted through its fit points by AxisCAD; end tangents were not kept");
            var closed = s.Flags.HasFlag(SplineFlags.Closed) || s.Flags1.HasFlag(SplineFlags1.Closed);
            return SplineFit.ThroughPoints(EntityId.New(), layer, [.. s.FitPoints.Select(P)], closed)
                ?? Unsupported(note, "the spline's fit points do not make a curve");
        }

        return Unsupported(note, "the spline's control points and knots do not match");
    }

    private static PointEntity FromPoint(ACadSharp.Entities.Point p, LayerId layer, Note note)
    {
        Elevation(p.Location.Z, note);
        Thickness(p.Thickness, note);
        return new PointEntity(EntityId.New(), layer, P(p.Location));
    }

    private static MEntity? FromCircle(Circle c, LayerId layer, Note note)
    {
        var sign = PlanSign(c.Normal);
        if (sign == 0)
        {
            return Unsupported(note, "not in plan view (tilted extrusion direction)");
        }

        Elevation(c.Center.Z, note);
        Thickness(c.Thickness, note);
        return Orient(new CircleEntity(EntityId.New(), layer, P(c.Center), c.Radius), sign);
    }

    private static MEntity? FromArc(Arc a, LayerId layer, Note note)
    {
        var sign = PlanSign(a.Normal);
        if (sign == 0)
        {
            return Unsupported(note, "not in plan view (tilted extrusion direction)");
        }

        var sweep = Angles.Normalize(a.EndAngle - a.StartAngle);
        if (!(sweep > 0))
        {
            return Unsupported(note, "start and end angles are equal");
        }

        Elevation(a.Center.Z, note);
        Thickness(a.Thickness, note);
        return Orient(new ArcEntity(EntityId.New(), layer, P(a.Center), a.Radius, Angles.Normalize(a.StartAngle), sweep), sign);
    }

    private static MEntity? FromEllipse(Ellipse e, LayerId layer, Note note)
    {
        var sign = PlanSign(e.Normal);
        if (sign == 0 || Math.Abs(e.MajorAxisEndPoint.Z) > 1e-9 * Math.Max(1, e.MajorAxis))
        {
            return Unsupported(note, "not in plan view (tilted extrusion direction)");
        }

        if (!(e.RadiusRatio > 0) || !double.IsFinite(e.RadiusRatio))
        {
            return Unsupported(note, "ellipse with an invalid axis ratio");
        }

        Elevation(e.Center.Z, note);
        Thickness(e.Thickness, note);
        var raw = e.EndParameter - e.StartParameter;
        var full = e.IsFullEllipse || Math.Abs(Math.Abs(raw) - Angles.TwoPi) < 1e-9;
        var sweep = full ? Angles.TwoPi : Angles.Normalize(raw);
        if (!(sweep > 0))
        {
            return Unsupported(note, "start and end parameters are equal");
        }

        // With a (0,0,−1) extrusion the minor axis points the other way: P(t) becomes our P(−t).
        var start = full ? 0 : sign < 0 ? -(e.StartParameter + sweep) : e.StartParameter;
        var major = new Vector2(e.MajorAxisEndPoint.X, e.MajorAxisEndPoint.Y);
        return EllipseEntity.Create(EntityId.New(), layer, new Ellipse2(P(e.Center), major, e.RadiusRatio, start, sweep));
    }

    private MEntity? FromLwPolyline(LwPolyline pl, LayerId layer, Note note)
    {
        var sign = PlanSign(pl.Normal);
        if (sign == 0)
        {
            return Unsupported(note, "not in plan view (tilted extrusion direction)");
        }

        Elevation(pl.Elevation, note);
        Thickness(pl.Thickness, note);
        if (pl.ConstantWidth != 0 || pl.Vertices.Any(v => v.StartWidth != 0 || v.EndWidth != 0))
        {
            note.Degrade("segment widths ignored");
        }

        var vertices = pl.Vertices.Select(v => new PolylineVertex(P(v.Location), v.Bulge)).ToList();
        return BuildPolyline(vertices, pl.IsClosed, layer, sign, note);
    }

    private MEntity? FromPolyline2D(Polyline2D pl, LayerId layer, Note note)
    {
        var sign = PlanSign(pl.Normal);
        if (sign == 0)
        {
            return Unsupported(note, "not in plan view (tilted extrusion direction)");
        }

        if ((pl.Flags & (PolylineFlags.CurveFit | PolylineFlags.SplineFit)) != 0)
        {
            note.Degrade("curve-fit polyline imported as its fitted vertices");
        }

        if (pl.StartWidth != 0 || pl.EndWidth != 0 || pl.Vertices.Any(v => v.StartWidth != 0 || v.EndWidth != 0))
        {
            note.Degrade("segment widths ignored");
        }

        var vertices = pl.Vertices
            .Where(v => !v.Flags.HasFlag(VertexFlags.SplineFrameControlPoint))
            .Select(v => new PolylineVertex(P(v.Location), v.Bulge))
            .ToList();
        return BuildPolyline(vertices, pl.IsClosed, layer, sign, note);
    }

    private MEntity? BuildPolyline(List<PolylineVertex> vertices, bool closed, LayerId layer, int sign, Note note)
    {
        if (vertices.Count == 0)
        {
            return Unsupported(note, "polyline without vertices");
        }

        if (Normalize(vertices, closed, _tolerance.Linear))
        {
            note.Degrade("repeated vertices removed");
        }

        if (vertices.Count < 2)
        {
            return Unsupported(note, "polyline with fewer than two distinct vertices");
        }

        return Orient(new PolylineEntity(EntityId.New(), layer, [.. vertices], closed), sign);
    }

    /// <summary>Drops zero-length segments (and a closing vertex that repeats the first). Returns true when any vertex was removed.</summary>
    internal static bool Normalize(List<PolylineVertex> vertices, bool closed, double tolerance)
    {
        var removed = false;
        for (var i = 1; i < vertices.Count; i++)
        {
            if (vertices[i].Position.DistanceTo(vertices[i - 1].Position) <= tolerance)
            {
                // The zero-length segment's bulge is meaningless; the later vertex's bulge continues.
                vertices[i - 1] = vertices[i - 1] with { Bulge = vertices[i].Bulge };
                vertices.RemoveAt(i--);
                removed = true;
            }
        }

        if (closed && vertices.Count > 1 && vertices[^1].Position.DistanceTo(vertices[0].Position) <= tolerance)
        {
            vertices.RemoveAt(vertices.Count - 1);
            removed = true;
        }

        return removed;
    }

    // ---------------------------------------------------------------- leaders (D-044)

    /// <summary>
    /// A leader style with these sizes: the file's style name when free or already equal, otherwise the name with a
    /// number. The first style named Standard (or the first leader without a style name) defines Standard.
    /// </summary>
    private LeaderStyle LeaderStyleFor(string? name, LeaderArrow arrow, double arrowSize, double textHeight, double landing, double gap)
    {
        if (_leaderStyleList.Count == 0)
        {
            _leaderStyleList.Add(LeaderStyle.CreateStandard(_units));
        }

        var standard = LeaderStyle.CreateStandard(_units);
        var wanted = new LeaderStyle(LeaderStyleId.New(), "x")
        {
            Arrow = arrow,
            ArrowSize = arrowSize > 0 && double.IsFinite(arrowSize) ? arrowSize : standard.ArrowSize,
            TextHeight = textHeight > 0 && double.IsFinite(textHeight) ? textHeight : standard.TextHeight,
            LandingLength = landing >= 0 && double.IsFinite(landing) ? landing : standard.LandingLength,
            TextGap = gap >= 0 && double.IsFinite(gap) ? gap : standard.TextGap,
        };
        bool Same(LeaderStyle s) => s with { Id = wanted.Id, Name = wanted.Name } == wanted;
        var baseName = string.IsNullOrWhiteSpace(name) ? StandardName : name.Trim();
        for (var n = 1; ; n++)
        {
            var candidate = n == 1 ? baseName : $"{baseName} {n}";
            var existing = _leaderStyleList.FirstOrDefault(s => s.Name.Equals(candidate, StringComparison.OrdinalIgnoreCase));
            if (existing is not null && Same(existing))
            {
                return existing;
            }

            if (existing is not null && existing.Id == LeaderStyleId.Standard && !_standardLeaderDefined)
            {
                // The file's own Standard replaces the default sizes once.
                _standardLeaderDefined = true;
                var defined = wanted with { Id = LeaderStyleId.Standard, Name = StandardName };
                _leaderStyleList[_leaderStyleList.IndexOf(existing)] = defined;
                return defined;
            }

            if (existing is null)
            {
                var added = wanted with { Name = candidate };
                _leaderStyleList.Add(added);
                return added;
            }
        }
    }

    private bool _standardLeaderDefined;

    private MEntity? FromMultiLeader(MultiLeader ml, LayerId layer, Note note)
    {
        if (ml.ContextData is not { } cd)
        {
            return Unsupported(note, "multileader without geometry");
        }

        if (PlanSign(cd.TextNormal) != 1)
        {
            return Unsupported(note, "multileader not facing up (mirrored or 3D)");
        }

        var roots = cd.LeaderRoots.Where(root => root.Lines.Any(l => l.Points.Count > 0)).ToList();
        if (roots.Count == 0)
        {
            return Unsupported(note, "multileader without leader lines");
        }

        var root = roots[0];
        var landing = P(root.ConnectionPoint);
        if (roots.Skip(1).Any(r => P(r.ConnectionPoint).DistanceTo(landing) > _tolerance.Linear))
        {
            note.Degrade("leader lines from both sides joined at one landing");
        }

        var lines = new List<LeaderLine>();
        foreach (var line in roots.SelectMany(r => r.Lines).Where(l => l.Points.Count > 0).Take(LeaderEntity.MaxLines))
        {
            lines.Add(new LeaderLine([.. line.Points.Take(LeaderLine.MaxPoints).Select(P)]));
        }

        if (ml.PathType == MultiLeaderPathType.Spline)
        {
            note.Degrade("curved (spline) leader lines drawn straight");
        }

        var content = string.Empty;
        if (ml.ContentType == ACadSharp.Objects.LeaderContentType.MText && cd.HasTextContents)
        {
            var decoded = DxfText.DecodeMText(cd.TextLabel ?? string.Empty, out var formatting);
            content = TextEntity.NormalizeContent(DxfText.DecodeSpecial(decoded, out var dropped)).Trim('\n');
            if (formatting || dropped)
            {
                note.Degrade("inline formatting removed");
            }
        }
        else if (ml.ContentType is ACadSharp.Objects.LeaderContentType.Block or ACadSharp.Objects.LeaderContentType.Tolerance)
        {
            note.Degrade("block or tolerance content left out (leader kept)");
        }

        const LeaderArrow arrow = LeaderArrow.Closed;
        if (ml.Arrowhead is not null)
        {
            note.Degrade("custom arrowhead drawn as a closed arrow");
        }

        var dogleg = ml.EnableDogleg && ml.EnableLanding;
        var direction = new Vector2(root.Direction.X, root.Direction.Y);
        var rotation = direction.TryNormalize(0, out var u) ? (u.X < -1e-9 || (Math.Abs(u.X) <= 1e-9 && u.Y < 0) ? (-u).Angle : u.Angle) : 0;
        var style = LeaderStyleFor(ml.Style?.Name, arrow, cd.ArrowheadSize, cd.TextHeight, dogleg ? root.LandingDistance : 0, cd.LandingGap);
        Elevation(root.ConnectionPoint.Z, note);
        if (content.Length > TextEntity.MaxLength)
        {
            return Unsupported(note, "text longer than 32,768 characters");
        }

        return new LeaderEntity(EntityId.New(), layer, [.. lines], landing, content, rotation, style, StyleOf(cd.TextStyle, note));
    }

    /// <summary>
    /// A classic LEADER: its first vertex is the arrow tip and its last the landing. Its note is a separate MTEXT in
    /// the file, which comes in as its own text.
    /// </summary>
    private MEntity? FromLeader(Leader ld, LayerId layer, Note note)
    {
        if (PlanSign(ld.Normal) != 1)
        {
            return Unsupported(note, "leader not facing up (mirrored or 3D)");
        }

        var points = ld.Vertices.Select(P).ToList();
        if (points.Count < 2)
        {
            return Unsupported(note, "leader with fewer than two points");
        }

        if (ld.PathType == LeaderPathType.Spline)
        {
            note.Degrade("curved (spline) leader drawn straight");
        }

        if (ld.AssociatedAnnotation is not null)
        {
            note.Degrade("its note stays a separate text");
        }

        var dim = ld.Style?.Name is { } n && _dimStyles.TryGetValue(n.Trim(), out var ds) ? ds : _dimStyles[StandardName];
        var style = LeaderStyleFor("Leader " + dim.Name, ld.ArrowHeadEnabled ? LeaderArrow.Closed : LeaderArrow.None,
            dim.ArrowSize * dim.Scale, dim.TextHeight * dim.Scale, 0, dim.TextGap * dim.Scale);
        var landing = points[^1];
        var line = points.Take(Math.Min(points.Count - 1, LeaderLine.MaxPoints)).ToList();
        Elevation(ld.Vertices[0].Z, note);
        return new LeaderEntity(EntityId.New(), layer, [new LeaderLine([.. line])], landing, string.Empty, 0, style, _textStyles[StandardName]);
    }

    // ---------------------------------------------------------------- text

    private MTextStyle StyleOf(ACadSharp.Tables.TextStyle? style, Note note)
    {
        if (style?.Name is { } name && _textStyles.TryGetValue(name.Trim(), out var s))
        {
            return s;
        }

        if (style is not null && !style.IsShapeFile)
        {
            note.Degrade("text style not imported; Standard used");
        }

        return _textStyles[StandardName];
    }

    /// <summary>An ATTDEF (D-047): its text placement, with the tag, question, default value and visibility.</summary>
    private MEntity? FromAttributeDefinition(AttributeDefinition a, LayerId layer, Note note)
    {
        var tag = AttributeTag(a.Tag, note);
        if (tag is null)
        {
            return Unsupported(note, "the attribute has no tag");
        }

        if (FromText(a, layer, note, label: tag) is not TextEntity t)
        {
            return null;
        }

        if ((a.Flags & AttributeFlags.Constant) != 0)
        {
            note.Degrade("constant attribute imported as an ordinary one (its value is the default)");
        }

        if (a.AttributeType != AttributeType.SingleLine)
        {
            note.Degrade("multi-line attribute imported as a single line");
        }

        return new AttributeDefinitionEntity(t.Id, layer, tag, t.Position, t.Height, t.Rotation, t.Style)
        {
            PromptText = AttributeText(a.Prompt),
            DefaultValue = AttributeText(a.Value),
            Invisible = (a.Flags & AttributeFlags.Hidden) != 0,
            HAlign = t.HAlign,
            VAlign = t.VAlign,
        };
    }

    /// <summary>A tag AxisCAD accepts: upper case, spaces replaced by underscores (reported); null when empty.</summary>
    private static string? AttributeTag(string? tag, Note note)
    {
        var t = AttributeDefinitionEntity.NormalizeTag(tag ?? string.Empty);
        if (t.Length == 0)
        {
            return null;
        }

        if (t.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            note.Degrade($"spaces in attribute tag '{t}' replaced by underscores");
            t = new string([.. t.Select(c => char.IsWhiteSpace(c) || char.IsControl(c) ? '_' : c)]);
        }

        return t.Length > AttributeDefinitionEntity.MaxTagLength ? t[..AttributeDefinitionEntity.MaxTagLength] : t;
    }

    /// <summary>An attribute value or question as one line within the length limit.</summary>
    private static string AttributeText(string? value)
    {
        var text = TextEntity.NormalizeContent(DxfText.DecodeSpecial(value ?? string.Empty, out _)).Replace('\n', ' ');
        text = new string([.. text.Where(c => !char.IsControl(c))]).Trim();
        return text.Length > AttributeDefinitionEntity.MaxValueLength ? text[..AttributeDefinitionEntity.MaxValueLength] : text;
    }

    private MEntity? FromText(ACadSharp.Entities.TextEntity t, LayerId layer, Note note, string? label = null)
    {
        if (PlanSign(t.Normal) != 1)
        {
            return Unsupported(note, "text not facing up (mirrored or 3D)");
        }

        var dropped = false;
        var content = label ?? TextEntity.NormalizeContent(DxfText.DecodeSpecial(t.Value ?? string.Empty, out dropped));
        if (dropped)
        {
            note.Degrade("underline/overline removed");
        }

        if (content.Trim().Length == 0)
        {
            return Unsupported(note, "empty text");
        }

        if (!(t.Height > 0))
        {
            return Unsupported(note, "text height is zero");
        }

        var style = StyleOf(t.Style, note);
        if (Math.Abs(t.WidthFactor - style.WidthFactor) > 1e-6 || Math.Abs(t.ObliqueAngle - style.ObliqueAngle) > 1e-6)
        {
            note.Degrade("width factor or oblique angle differs from its style; the style's values are used");
        }

        Elevation(t.InsertPoint.Z, note);
        Thickness(t.Thickness, note);

        var h = t.HorizontalAlignment;
        var v = t.VerticalAlignment;
        var (ha, va) = (TextHAlign.Left, TextVAlign.Baseline);
        var position = P(t.InsertPoint);
        if (h is TextHorizontalAlignment.Aligned or TextHorizontalAlignment.Fit)
        {
            note.Degrade("aligned/fit text placed at its start point with its own height");
        }
        else if (h == TextHorizontalAlignment.Middle)
        {
            (ha, va) = (TextHAlign.Center, TextVAlign.Middle);
            position = P(t.AlignmentPoint);
        }
        else
        {
            ha = h switch { TextHorizontalAlignment.Center => TextHAlign.Center, TextHorizontalAlignment.Right => TextHAlign.Right, _ => TextHAlign.Left };
            va = v switch { TextVerticalAlignmentType.Bottom => TextVAlign.Bottom, TextVerticalAlignmentType.Middle => TextVAlign.Middle, TextVerticalAlignmentType.Top => TextVAlign.Top, _ => TextVAlign.Baseline };
            if (ha != TextHAlign.Left || va != TextVAlign.Baseline)
            {
                position = P(t.AlignmentPoint);
            }
        }

        if (content.Length > TextEntity.MaxLength)
        {
            return Unsupported(note, "text longer than 32,768 characters");
        }

        return new TextEntity(EntityId.New(), layer, position, content, t.Height, t.Rotation, style) { HAlign = ha, VAlign = va };
    }

    private MEntity? FromMText(MText m, LayerId layer, Note note)
    {
        if (PlanSign(m.Normal) != 1)
        {
            return Unsupported(note, "text not facing up (mirrored or 3D)");
        }

        var decoded = DxfText.DecodeMText(m.Value ?? string.Empty, out var formatting);
        var content = TextEntity.NormalizeContent(DxfText.DecodeSpecial(decoded, out var dropped));
        if (formatting || dropped)
        {
            note.Degrade("inline formatting removed");
        }

        if (content.Trim().Length == 0)
        {
            return Unsupported(note, "empty text");
        }

        if (!(m.Height > 0))
        {
            return Unsupported(note, "text height is zero");
        }

        if (content.Length > TextEntity.MaxLength)
        {
            return Unsupported(note, "text longer than 32,768 characters");
        }

        if (Math.Abs(m.LineSpacing - 1) > 1e-6 && m.LineSpacing > 0)
        {
            note.Degrade("line spacing factor ignored");
        }

        if (m.HasColumns)
        {
            note.Degrade("columns merged into one");
        }

        if (m.BackgroundFillFlags != BackgroundFillFlags.None)
        {
            note.Degrade("background mask not drawn");
        }

        Elevation(m.InsertPoint.Z, note);
        var (ha, va) = m.AttachmentPoint switch
        {
            AttachmentPointType.TopCenter => (TextHAlign.Center, TextVAlign.Top),
            AttachmentPointType.TopRight => (TextHAlign.Right, TextVAlign.Top),
            AttachmentPointType.MiddleLeft => (TextHAlign.Left, TextVAlign.Middle),
            AttachmentPointType.MiddleCenter => (TextHAlign.Center, TextVAlign.Middle),
            AttachmentPointType.MiddleRight => (TextHAlign.Right, TextVAlign.Middle),
            AttachmentPointType.BottomLeft => (TextHAlign.Left, TextVAlign.Bottom),
            AttachmentPointType.BottomCenter => (TextHAlign.Center, TextVAlign.Bottom),
            AttachmentPointType.BottomRight => (TextHAlign.Right, TextVAlign.Bottom),
            _ => (TextHAlign.Left, TextVAlign.Top),
        };
        var wrap = m.RectangleWidth > 0 && double.IsFinite(m.RectangleWidth) ? m.RectangleWidth : 0;
        return new TextEntity(EntityId.New(), layer, P(m.InsertPoint), content, m.Height, m.Rotation, StyleOf(m.Style, note))
        {
            HAlign = ha,
            VAlign = va,
            WrapWidth = wrap,
        };
    }

    // ---------------------------------------------------------------- hatch

    private MEntity? FromHatch(Hatch h, LayerId layer, Note note)
    {
        var sign = PlanSign(h.Normal);
        if (sign == 0)
        {
            return Unsupported(note, "not in plan view (tilted extrusion direction)");
        }

        if (h.Paths.Count == 0)
        {
            return Unsupported(note, "hatch without boundaries");
        }

        var loops = new List<HatchLoop>();
        foreach (var path in h.Paths)
        {
            if (ToLoop(path, note) is not { } loop)
            {
                return null;
            }

            loops.Add(loop);
        }

        var pattern = ToPattern(h, note);
        if (pattern is null)
        {
            return null;
        }

        if (h.IsAssociative)
        {
            note.Degrade("associativity not imported");
        }

        Elevation(h.Elevation, note);
        return Orient(new HatchEntity(EntityId.New(), layer, [.. loops], pattern), sign);
    }

    private HatchPattern? ToPattern(Hatch h, Note note)
    {
        if (h.GradientColor is { Enabled: true } g)
        {
            return ToGradient(h, g, note);
        }

        if (h.IsSolid || h.PatternType == HatchPatternType.SolidFill)
        {
            return HatchPattern.Solid;
        }

        var families = new List<(double Angle, double Spacing, Point2 Origin)>();
        var dashed = false;
        foreach (var line in h.Pattern?.Lines ?? [])
        {
            var angle = line.Angle;
            var normal = new Vector2(-Math.Sin(angle), Math.Cos(angle));
            var spacing = Math.Abs((line.Offset.X * normal.X) + (line.Offset.Y * normal.Y));
            if (spacing > _tolerance.Linear && double.IsFinite(spacing) && double.IsFinite(angle))
            {
                families.Add((Angles.Normalize(angle) % Math.PI, spacing, P(line.BasePoint)));
                dashed |= line.DashLengths.Count > 0;
            }
        }

        if (families.Count == 0)
        {
            Unsupported(note, $"pattern '{h.Pattern?.Name}' has no usable lines");
            return null;
        }

        if (dashed)
        {
            note.Degrade("dashed pattern lines drawn continuous");
        }

        var first = families[0];
        if (families.Count == 2)
        {
            var second = families[1];
            var between = Math.Abs(Angles.NormalizeSigned(2 * (second.Angle - first.Angle))) / 2;
            if (Math.Abs(between - (Math.PI / 2)) < 1e-9 && Math.Abs(second.Spacing - first.Spacing) <= 1e-9 * first.Spacing)
            {
                return new HatchPattern(HatchPatternKind.Cross, Math.Min(first.Angle, second.Angle), first.Spacing, 1, first.Origin);
            }
        }

        if (families.Count > 1)
        {
            note.Degrade($"pattern '{h.Pattern?.Name}' approximated by its first family of lines");
        }

        return new HatchPattern(HatchPatternKind.Lines, first.Angle, first.Spacing, 1, first.Origin);
    }

    /// <summary>One boundary path as a closed loop (polyline with bulges, or a full circle/ellipse).</summary>
    private HatchLoop? ToLoop(Hatch.BoundaryPath path, Note note)
    {
        var edges = path.Edges.ToList();
        if (edges.Count == 1)
        {
            switch (edges[0])
            {
                case Hatch.BoundaryPath.Polyline pl:
                    var vertices = pl.Vertices.Select(v => new PolylineVertex(new Point2(v.X, v.Y), pl.HasBulge ? v.Z : 0)).ToList();
                    Normalize(vertices, closed: true, _tolerance.Linear);
                    if (vertices.Count < 2)
                    {
                        Unsupported(note, "degenerate boundary");
                        return null;
                    }

                    return new HatchLoop([.. vertices]);
                case Hatch.BoundaryPath.Arc a when IsFullTurn(a.StartAngle, a.EndAngle):
                    return HatchLoop.FromCurve(Ellipse2.Full(P(a.Center), new Vector2(a.Radius, 0), 1));
                case Hatch.BoundaryPath.Ellipse e when IsFullTurn(e.StartAngle, e.EndAngle):
                    return HatchLoop.FromCurve(Ellipse2.Full(P(e.Center), new Vector2(e.MajorAxisEndPoint.X, e.MajorAxisEndPoint.Y), e.RadiusRatio));
            }
        }

        var pieces = new List<(Point2 Start, Point2 End, double Bulge)>();
        foreach (var edge in edges)
        {
            switch (edge)
            {
                case Hatch.BoundaryPath.Line l:
                    pieces.Add((P(l.Start), P(l.End), 0));
                    break;
                case Hatch.BoundaryPath.Arc a:
                    pieces.Add(ArcPiece(a));
                    break;
                case Hatch.BoundaryPath.Polyline pl:
                    var pts = pl.Vertices.ToList();
                    var count = pl.IsClosed ? pts.Count : pts.Count - 1;
                    for (var i = 0; i < count; i++)
                    {
                        pieces.Add((new Point2(pts[i].X, pts[i].Y), new Point2(pts[(i + 1) % pts.Count].X, pts[(i + 1) % pts.Count].Y), pl.HasBulge ? pts[i].Z : 0));
                    }

                    break;
                case Hatch.BoundaryPath.Ellipse:
                    Unsupported(note, "elliptical arc boundary edges are not supported");
                    return null;
                default:
                    Unsupported(note, "spline boundary edges are not supported");
                    return null;
            }
        }

        return Chain(pieces, note);
    }

    private static bool IsFullTurn(double start, double end) => Math.Abs(Math.Abs(end - start) - Angles.TwoPi) < 1e-9;

    /// <summary>
    /// A boundary arc edge as start, end and bulge. Counterclockwise edges run from the start to the end angle;
    /// clockwise edges store their angles negated (DXF), so they run clockwise from −start to −end.
    /// </summary>
    private static (Point2, Point2, double) ArcPiece(Hatch.BoundaryPath.Arc a)
    {
        var c = P(a.Center);
        double s, sweep;
        if (a.CounterClockWise)
        {
            s = a.StartAngle;
            sweep = Angles.Normalize(a.EndAngle - a.StartAngle);
        }
        else
        {
            s = -a.StartAngle;
            sweep = -Angles.Normalize(a.EndAngle - a.StartAngle);
        }

        var e = s + sweep;
        var start = new Point2(c.X + (a.Radius * Math.Cos(s)), c.Y + (a.Radius * Math.Sin(s)));
        var end = new Point2(c.X + (a.Radius * Math.Cos(e)), c.Y + (a.Radius * Math.Sin(e)));
        return (start, end, Math.Tan(sweep / 4));
    }

    private HatchLoop? Chain(List<(Point2 Start, Point2 End, double Bulge)> pieces, Note note)
    {
        if (pieces.Count == 0)
        {
            Unsupported(note, "empty boundary");
            return null;
        }

        var size = pieces.Max(p => Math.Max(Math.Abs(p.Start.X) + Math.Abs(p.Start.Y), p.Start.DistanceTo(p.End)));
        var gap = Math.Max(1e-6, 1e-9 * size);
        for (var i = 1; i < pieces.Count; i++)
        {
            var previous = pieces[i - 1].End;
            if (pieces[i].Start.DistanceTo(previous) > gap && pieces[i].End.DistanceTo(previous) <= gap)
            {
                pieces[i] = (pieces[i].End, pieces[i].Start, -pieces[i].Bulge);
            }

            if (pieces[i].Start.DistanceTo(previous) > gap)
            {
                Unsupported(note, "boundary edges do not connect");
                return null;
            }
        }

        if (pieces[^1].End.DistanceTo(pieces[0].Start) > gap)
        {
            Unsupported(note, "boundary is not closed");
            return null;
        }

        var vertices = pieces.Select(p => new PolylineVertex(p.Start, p.Bulge)).ToList();
        Normalize(vertices, closed: true, _tolerance.Linear);
        return vertices.Count < 2 ? null : new HatchLoop([.. vertices]);
    }

    // ---------------------------------------------------------------- dimensions

    private MEntity? FromDimension(Dimension d, LayerId layer, Note note)
    {
        if (PlanSign(d.Normal) != 1)
        {
            return Unsupported(note, "dimension not in plan view");
        }

        var style = d.Style?.Name is { } name && _dimStyles.TryGetValue(name.Trim(), out var s) ? s : _dimStyles[StandardName];
        if (d.HasStyleOverride)
        {
            note.Degrade("dimension style overrides ignored");
        }

        string? text = null;
        if (!string.IsNullOrEmpty(d.Text) && d.Text != DimensionEntity.ValuePlaceholder)
        {
            text = TextEntity.NormalizeContent(DxfText.DecodeSpecial(DxfText.DecodeMText(d.Text, out var formatting), out _));
            if (formatting)
            {
                note.Degrade("text formatting removed");
            }

            if (text.Length > DimensionEntity.MaxOverrideLength)
            {
                text = text[..DimensionEntity.MaxOverrideLength];
                note.Degrade("text shortened");
            }
        }

        DimensionEntity? dim;
        switch (d)
        {
            case DimensionLinear l:
                dim = New(DimensionKind.Linear, P(l.FirstPoint), P(l.SecondPoint), P(l.FirstPoint), P(l.DefinitionPoint)) with { Rotation = l.Rotation };
                break;
            case DimensionAligned a:
                dim = New(DimensionKind.Aligned, P(a.FirstPoint), P(a.SecondPoint), P(a.FirstPoint), P(a.DefinitionPoint));
                break;
            case DimensionRadius r:
                dim = New(DimensionKind.Radius, P(r.AngleVertex), P(r.AngleVertex), P(r.DefinitionPoint), TextOr(r, P(r.AngleVertex)));
                break;
            case DimensionDiameter dd:
                dim = New(DimensionKind.Diameter, P(dd.AngleVertex), P(dd.AngleVertex), Point2.Midpoint(P(dd.DefinitionPoint), P(dd.AngleVertex)), TextOr(dd, P(dd.AngleVertex)));
                break;
            case DimensionAngular3Pt a3:
                dim = New(DimensionKind.Angular, P(a3.FirstPoint), P(a3.SecondPoint), P(a3.AngleVertex), P(a3.DefinitionPoint));
                break;
            case DimensionAngular2Line a2:
                dim = FromTwoLines(a2, note);
                break;
            case DimensionArc arc:
                {
                    var c = P(arc.Center);
                    var r = c.DistanceTo(P(arc.FirstPoint));
                    var byAngles = arc.StartAngle != arc.EndAngle;
                    var p1 = byAngles ? c + (new Vector2(Math.Cos(arc.StartAngle), Math.Sin(arc.StartAngle)) * r) : P(arc.FirstPoint);
                    var p2 = byAngles ? c + (new Vector2(Math.Cos(arc.EndAngle), Math.Sin(arc.EndAngle)) * r) : P(arc.SecondPoint);
                    dim = New(DimensionKind.ArcLength, p1, p2, c, P(arc.DefinitionPoint));
                    break;
                }

            case DimensionOrdinate o:
                dim = New(DimensionKind.Ordinate, P(o.FeatureLocation), P(o.FeatureLocation), P(o.DefinitionPoint), P(o.LeaderEndpoint))
                    with { Rotation = o.IsOrdinateTypeX ? 0 : Math.PI / 2 };
                break;
            default:
                return Unsupported(note, "this dimension type is not supported");
        }

        if (dim is null)
        {
            return null;
        }

        note.Degrade("imported without associativity; graphics regenerated from the definition points");
        return dim with { Override = text };

        DimensionEntity New(DimensionKind kind, Point2 p1, Point2 p2, Point2 p3, Point2 line) =>
            new(EntityId.New(), layer, kind, p1, p2, p3, line, style, _units);

        DimensionEntity? FromTwoLines(DimensionAngular2Line a, Note n)
        {
            Point2 a1 = P(a.FirstPoint), a2 = P(a.SecondPoint), b1 = P(a.AngleVertex), b2 = P(a.DefinitionPoint);
            var relation = CurveIntersections.LineLine(a1, a2 - a1, b1, b2 - b1, _tolerance.Linear, out var t);
            if (relation != LineRelation.Intersecting)
            {
                n.Skip("angular dimension lines are parallel");
                return null;
            }

            var vertex = a1 + ((a2 - a1) * t);
            var p1 = a1.DistanceTo(vertex) >= a2.DistanceTo(vertex) ? a1 : a2;
            var p2 = b1.DistanceTo(vertex) >= b2.DistanceTo(vertex) ? b1 : b2;
            return New(DimensionKind.Angular, p1, p2, vertex, P(a.DimensionArc));
        }
    }

    private static Point2 TextOr(Dimension d, Point2 fallback) =>
        d.TextMiddlePoint is { } m && (m.X != 0 || m.Y != 0) ? P(m) : fallback;

    // ---------------------------------------------------------------- blocks

    private List<MEntity> FromInsert(Insert insert, LayerId layer, Note note)
    {
        var sign = PlanSign(insert.Normal);
        if (sign == 0)
        {
            return Skip(note, "not in plan view (tilted extrusion direction)");
        }

        if (insert.Block is not { } record)
        {
            return Skip(note, "the block definition is missing");
        }

        if ((record.Flags & (BlockTypeFlags.XRef | BlockTypeFlags.XRefOverlay)) != 0)
        {
            return Skip(note, $"external reference '{record.Name}' (xrefs are not resolved)");
        }

        double sx = insert.XScale, sy = insert.YScale;
        if (!(Math.Abs(sx) > 0) || !double.IsFinite(sx) || !double.IsFinite(sy)
            || Math.Abs(Math.Abs(sx) - Math.Abs(sy)) > 1e-9 * Math.Max(Math.Abs(sx), Math.Abs(sy)))
        {
            return Skip(note, $"non-uniform scale (X {sx:G6}, Y {sy:G6}) is not supported");
        }

        var definition = BlockOf(record, note);
        if (definition is null)
        {
            return [];
        }

        var values = AttributeValues.Empty;
        foreach (var attribute in insert.Attributes)
        {
            if (AttributeTag(attribute.Tag, note) is not { } tag)
            {
                continue;
            }

            values = values.With(tag, AttributeText(attribute.Value));
            if (definition.Attributes.All(d => d.Tag != tag))
            {
                note.Degrade($"attribute {tag} has no definition in block '{definition.Name}' and is not shown");
            }
        }

        Elevation(insert.InsertPoint.Z, note);
        var mirrored = (sx < 0) != (sy < 0);
        var rotation = insert.Rotation + (sy < 0 ? Math.PI : 0);
        int columns = Math.Max((int)insert.ColumnCount, 1), rows = Math.Max((int)insert.RowCount, 1);
        if ((long)columns * rows > 10_000)
        {
            return Skip(note, "insert array with more than 10,000 copies");
        }

        var color = DxfMapping.ToColor(insert.Color);
        var u = new Vector2(Math.Cos(insert.Rotation), Math.Sin(insert.Rotation));
        var result = new List<MEntity>(columns * rows);
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < columns; c++)
            {
                var offset = (u * (c * insert.ColumnSpacing)) + (u.Perpendicular * (r * insert.RowSpacing));
                MEntity m = new InsertEntity(EntityId.New(), layer, definition, P(insert.InsertPoint) + offset)
                {
                    Scale = Math.Abs(sx),
                    Rotation = Angles.Normalize(rotation),
                    Mirrored = mirrored,
                    Color = color,
                    Attributes = values,
                };
                result.Add(ApplyCommon(Orient(m, sign), insert, note));
            }
        }

        return result;
    }

    /// <summary>The converted definition of <paramref name="record"/> (memoised), or null with the reason in <paramref name="note"/>.</summary>
    /// <summary>
    /// A gradient (D-050): linear, cylinder and spherical shapes map directly (inverted ones swap the colours); the
    /// curved and hemispherical shapes become radial. The hatch takes the first colour, the pattern the second.
    /// </summary>
    private HatchPattern ToGradient(Hatch h, HatchGradientPattern g, Note note)
    {
        var name = (g.Name ?? string.Empty).Trim().ToUpperInvariant();
        var inverted = name.StartsWith("INV", StringComparison.Ordinal);
        var core = inverted ? name[3..] : name;
        var shape = core switch
        {
            "LINEAR" => GradientShape.Linear,
            "CYLINDER" => GradientShape.Cylinder,
            "SPHERICAL" => GradientShape.Radial,
            _ => (GradientShape?)null,
        };
        if (shape is null)
        {
            note.Degrade($"gradient '{g.Name}' drawn as a radial gradient");
            shape = GradientShape.Radial;
        }

        if (!g.Shift.Equals(0))
        {
            note.Degrade("an off-centre gradient is drawn centred");
        }

        var colors = g.Colors.OrderBy(c => c.Value).Select(c => c.Color).ToList();
        if (GradientColors.TryGetValue(h.Handle, out var exact) && exact.Count == g.Colors.Count)
        {
            colors = [.. g.Colors.Zip(exact).OrderBy(p => p.First.Value).Select(p => new ACadSharp.Color((byte)(p.Second >> 16), (byte)((p.Second >> 8) & 0xFF), (byte)(p.Second & 0xFF)))];
        }

        var first = colors.Count > 0 ? colors[0] : h.Color;
        var second = colors.Count > 1 ? colors[^1] : new ACadSharp.Color(255, 255, 255);
        var (a, b) = inverted ? (second, first) : (first, second);
        var end = ToRgb(b);
        h.Color = a; // the hatch's own colour starts the gradient
        return new HatchPattern(HatchPatternKind.Gradient, g.Angle, 1, 1, Point2.Origin) { Gradient = shape.Value, GradientColor = end };
    }

    private static CadColor ToRgb(ACadSharp.Color c) => c.IsByLayer || c.IsByBlock ? CadColor.FromRgb(255, 255, 255) : CadColor.FromRgb(c.R, c.G, c.B);

    /// <summary>IMAGE (D-051): the file path from its definition, the pixel size and the per-pixel U and V vectors.</summary>
    private static MEntity? FromImage(RasterImage img, LayerId layer, Note note)
    {
        var path = img.Definition?.FileName;
        var width = (int)Math.Round(img.Size.X);
        var height = (int)Math.Round(img.Size.Y);
        if (string.IsNullOrWhiteSpace(path) || width < 1 || height < 1)
        {
            note.Skip("an image without a file name or size");
            return null;
        }

        if (img.ClipBoundaryVertices.Count > 2 && img.ClipType == ClipType.Polygonal)
        {
            note.Degrade("image clipping not imported; the whole image is shown");
        }

        var u = new Vector2(img.UVector.X * width, img.UVector.Y * width);
        var v = new Vector2(img.VVector.X * height, img.VVector.Y * height);
        return new ImageEntity(EntityId.New(), layer, path, P(img.InsertPoint), u, v, width, height);
    }

    private BlockDefinition? BlockOf(BlockRecord record, Note note)
    {
        if (_blocks.TryGetValue(record, out var done))
        {
            if (done is null)
            {
                note.Skip(_blockFailures[record]);
            }

            return done;
        }

        if (_converting.Contains(record))
        {
            note.Skip($"block '{record.Name}' contains itself (cyclic definition)");
            return null;
        }

        if (_converting.Count >= BlockDefinition.MaxNesting)
        {
            note.Skip($"blocks are nested more than {BlockDefinition.MaxNesting} levels deep");
            return null;
        }

        _converting.Add(record);
        var contents = new List<MEntity>();
        var tags = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var e in record.Entities)
            {
                foreach (var m in ConvertEntity(e))
                {
                    if (m is AttributeDefinitionEntity a && !tags.Add(a.Tag))
                    {
                        note.Degrade($"block '{record.Name}': a second attribute tagged {a.Tag} was left out");
                        continue;
                    }

                    contents.Add(m);
                }
            }
        }
        finally
        {
            _converting.Remove(record);
        }

        string? failure = null;
        BlockDefinition? definition = null;
        if (record.BlockEntity is { } xref && (xref.Flags.HasFlag(BlockTypeFlags.XRef) || xref.Flags.HasFlag(BlockTypeFlags.XRefOverlay)) && !string.IsNullOrWhiteSpace(xref.XRefPath))
        {
            // An external reference (D-052): its contents are read from the file when the drawing is opened.
            definition = new BlockDefinition(BlockId.New(), UniqueBlockName(record.Name), P(xref.BasePoint), [])
            {
                ExternalPath = xref.XRefPath,
                ExternalProblem = "Not loaded yet.",
            };
            failure = definition.Validate(_tolerance);
            if (failure is not null)
            {
                definition = null;
            }
        }
        else if (contents.Count == 0)
        {
            failure = $"block '{record.Name}' has no supported objects";
        }
        else if (contents.Count > BlockDefinition.MaxEntities)
        {
            failure = $"block '{record.Name}' exceeds {BlockDefinition.MaxEntities:N0} objects";
        }
        else
        {
            var basePoint = record.BlockEntity is { } b ? P(b.BasePoint) : Point2.Origin;
            definition = new BlockDefinition(BlockId.New(), UniqueBlockName(record.Name), basePoint, [.. contents]);
            failure = definition.Validate(_tolerance);
            if (failure is not null)
            {
                definition = null;
            }
        }

        _blocks[record] = definition;
        if (definition is null)
        {
            _blockFailures[record] = failure!;
            note.Skip(failure!);
        }
        else
        {
            _blockList.Add(definition);
        }

        return definition;
    }

    private string UniqueBlockName(string raw)
    {
        var name = new string([.. raw.Select(c => char.IsControl(c) ? '_' : c)]).Trim();
        if (name.Length == 0)
        {
            name = "Block";
        }

        if (name.Length > BlockDefinition.MaxNameLength)
        {
            name = name[..BlockDefinition.MaxNameLength];
        }

        var unique = name;
        for (var n = 2; !_blockNames.Add(unique); n++)
        {
            unique = $"{name} ({n})";
        }

        return unique;
    }
}
