using ACadSharp;
using ACadSharp.Blocks;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using AxisCAD.Geometry;
using AxisCAD.IO.Native;
using AxisCAD.Model;
using CSMath;
using AcadDocument = ACadSharp.CadDocument;
using AEntity = ACadSharp.Entities.Entity;
using ATextEntity = ACadSharp.Entities.TextEntity;
using ATextStyle = ACadSharp.Tables.TextStyle;
using DimensionEntity = AxisCAD.Model.DimensionEntity;
using HatchPattern = AxisCAD.Model.HatchPattern;
using MEntity = AxisCAD.Model.Entity;
using MLayer = AxisCAD.Model.Layer;
using TableEntity = AxisCAD.Model.TableEntity;
using TextEntity = AxisCAD.Model.TextEntity;

namespace AxisCAD.IO.Dxf;

/// <summary>DXF versions AxisCAD writes.</summary>
public enum DxfVersion
{
    /// <summary>AC1015. No true colour: RGB colours without an index equivalent are written as the nearest index colour.</summary>
    R2000,

    /// <summary>AC1032.</summary>
    R2018,
}

/// <summary>A DXF file prepared in memory, with the report of what it cannot carry. Nothing is on disk yet.</summary>
public sealed record DxfExport(byte[] Content, DxfReport Report);

/// <summary>
/// Writes a drawing as ASCII DXF (IO-02). <see cref="Prepare"/> converts in memory and checks the result reads
/// back; the caller shows the report (lossy items need the user's consent) and then calls <see cref="Commit"/>,
/// which replaces the target atomically. Dimensions carry their own graphics block drawn by AxisCAD, so other
/// readers show what AxisCAD shows.
/// </summary>
public static class DxfExporter
{
    public const string FontFile = "txt";

    public static DxfExport Prepare(DrawingState state, string fileName, DxfVersion version)
    {
        ArgumentNullException.ThrowIfNull(state);
        var report = new DxfReport
        {
            FileName = fileName,
            Version = version == DxfVersion.R2000 ? "AC1015 (R2000)" : "AC1032 (R2018)",
            Units = state.Units,
        };
        var doc = new ModelToDxf(state, version, report).Build();

        var errors = new List<string>();
        using var buffer = new MemoryStream();
        try
        {
            DxfWriter.Write(buffer, doc, false, new DxfWriterConfiguration(), (_, e) =>
            {
                if (e.NotificationType == NotificationType.Error)
                {
                    errors.Add(e.Message);
                }
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InvalidOperationException($"The DXF file could not be written: {ex.Message}", ex);
        }

        if (errors.Count > 0)
        {
            throw new InvalidOperationException($"The DXF file could not be written: {errors[0]}");
        }

        var bytes = buffer.ToArray();
        Verify(bytes, doc.Entities.Count);
        return new DxfExport(bytes, report);
    }

    /// <summary>Writes prepared content to <paramref name="path"/> through a temporary file; an existing file is replaced only on success.</summary>
    public static void Commit(string path, DxfExport export)
    {
        ArgumentNullException.ThrowIfNull(export);
        AtomicFileWriter.WriteAllBytes(path, export.Content);
    }

    /// <summary>The written bytes must parse again and hold every model-space object.</summary>
    private static void Verify(byte[] bytes, int expected)
    {
        AcadDocument back;
        try
        {
            back = DxfReader.Read(new MemoryStream(bytes, writable: false));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InvalidOperationException($"The written DXF did not read back: {ex.Message}", ex);
        }

        if (back.Entities.Count != expected)
        {
            throw new InvalidOperationException($"The written DXF reads back {back.Entities.Count} objects instead of {expected}.");
        }
    }

    private sealed class ModelToDxf
    {
        private readonly DrawingState _state;
        private readonly DxfReport _report;
        private readonly bool _trueColor;
        private readonly AcadDocument _doc;
        private readonly Dictionary<LayerId, ACadSharp.Tables.Layer> _layers = [];
        private readonly Dictionary<BlockId, BlockRecord> _blocks = [];
        private int _dimensionBlocks;

        public ModelToDxf(DrawingState state, DxfVersion version, DxfReport report)
        {
            _state = state;
            _report = report;
            _trueColor = version == DxfVersion.R2018;
            _doc = new AcadDocument(version == DxfVersion.R2000 ? ACadVersion.AC1015 : ACadVersion.AC1032);
        }

        public AcadDocument Build()
        {
            _doc.Header.InsUnits = DxfMapping.FromUnits(_state.Units);
            _doc.Header.LineTypeScale = _state.LinetypeScale;
            _doc.Header.MeasurementUnits = MeasureFormat.IsImperial(_state.Units)
                ? ACadSharp.Header.MeasurementUnits.English
                : ACadSharp.Header.MeasurementUnits.Metric;
            if (_state.Units == LengthUnit.Unitless)
            {
                _report.Warn("The drawing is unitless, so the file declares no units ($INSUNITS 0).");
            }

            WriteLayers();
            WriteStyles();
            foreach (var e in _state.ModelEntities)
            {
                _report.Total++;
                if (ConvertAll(e) is { Count: > 0 } converted)
                {
                    _doc.Entities.AddRange(converted);
                    _report.Converted++;
                }
            }

            // Paper space is not mapped (docs/DXF_AND_PRINTING.md: only when verified); every object on it is listed.
            foreach (var layout in _state.Layouts)
            {
                foreach (var id in layout.PaperOrder)
                {
                    _report.Total++;
                    _report.Skipped(_state.Entities[id].TypeName, $"on layout '{layout.Name}': layouts are not exported to DXF");
                }
            }

            if (_state.Layouts.Count > 0)
            {
                _report.Warn($"{_state.Layouts.Count} layout(s) and their page setups are not exported; the DXF holds model space only.");
            }

            if (_doc.Layers.TryGetValue(_state.CurrentLayer.Name, out var current))
            {
                _doc.Header.CurrentLayerName = current.Name;
            }

            return _doc;
        }

        private ACadSharp.Color ColorOf(CadColor color, string type)
        {
            var c = DxfMapping.FromColor(color, _trueColor, out var approximated);
            if (approximated)
            {
                _report.Degraded(type, "true colour written as the nearest index colour (R2000 has no true colour)");
            }

            return c;
        }

        private void WriteLayers()
        {
            foreach (var layer in _state.Layers)
            {
                ACadSharp.Tables.Layer target;
                if (layer.Id == LayerId.Zero)
                {
                    target = _doc.Layers[MLayer.ZeroName];
                }
                else
                {
                    target = new ACadSharp.Tables.Layer(layer.Name);
                    _doc.Layers.Add(target);
                }

                target.Color = ColorOf(layer.Color, "LAYER");
                target.IsOn = layer.IsVisible;
                target.Flags = (layer.IsFrozen ? LayerFlags.Frozen : LayerFlags.None) | (layer.IsLocked ? LayerFlags.Locked : LayerFlags.None);
                target.PlotFlag = layer.IsPlottable;
                DxfMapping.SetLayerTransparency(target, layer.Transparency);
                target.LineWeight = DxfMapping.FromLineWeight(layer.LineWeightMm, out var rounded);
                if (rounded)
                {
                    _report.Degraded("LAYER", "lineweight rounded to the nearest standard DXF lineweight");
                }

                if (_doc.LineTypes.TryGetValue(layer.Linetype, out var linetype) || TryDefineLinetype(layer.Linetype, out linetype))
                {
                    target.LineType = linetype;
                }
                else
                {
                    _report.Degraded("LAYER", $"linetype {layer.Linetype} has no definition; written as Continuous");
                }

                _layers[layer.Id] = target;
            }
        }

        /// <summary>Adds the definition of a built-in linetype, its lengths in drawing units (the scale goes to $LTSCALE).</summary>
        private bool TryDefineLinetype(string name, out ACadSharp.Tables.LineType linetype)
        {
            linetype = null!;
            if (Linetypes.Find(name) is not { IsContinuous: false } pattern)
            {
                return false;
            }

            linetype = new ACadSharp.Tables.LineType(pattern.Name) { Description = pattern.Description };
            foreach (var length in pattern.Scaled(Linetypes.ModelUnitsPerMm(_state.Units, 1)))
            {
                linetype.AddSegment(new ACadSharp.Tables.LineType.Segment { Length = length });
            }

            _doc.LineTypes.Add(linetype);
            return true;
        }

        private void WriteStyles()
        {
            foreach (var s in _state.TextStyles)
            {
                if (!_doc.TextStyles.TryGetValue(s.Name, out var target))
                {
                    target = new ATextStyle(s.Name);
                    _doc.TextStyles.Add(target);
                }

                target.Filename = FontFile;
                target.Height = s.Height;
                target.Width = s.WidthFactor;
                target.ObliqueAngle = s.ObliqueAngle;
            }

            if (!_state.Entities.IsEmpty && _state.Entities.Values.Any(e => e is TextEntity or DimensionEntity))
            {
                _report.Warn($"Text uses the font name '{FontFile}'; other applications draw it with their own font, so widths can differ from AxisCAD.");
            }

            foreach (var d in _state.DimStyles)
            {
                if (!_doc.DimensionStyles.TryGetValue(d.Name, out var target))
                {
                    target = new DimensionStyle(d.Name);
                    _doc.DimensionStyles.Add(target);
                }

                target.TextHeight = d.TextHeight;
                target.ArrowSize = d.ArrowSize;
                target.TickSize = d.Arrow == ArrowKind.Tick ? d.ArrowSize : 0;
                target.ExtensionLineOffset = d.ExtensionOffset;
                target.ExtensionLineExtension = d.ExtensionExtend;
                target.DimensionLineGap = d.TextGap;
                target.DecimalPlaces = (short)d.Precision;
                target.AngularDecimalPlaces = (short)d.AnglePrecision;
                target.ScaleFactor = d.Scale;
            }

            // Parametric constraints (D-054) are stored in DXF as associative network objects that the library cannot
            // write; the geometry is written as it is now.
            if (!_state.Constraints.IsEmpty)
            {
                _report.Degraded("Constraints", $"{_state.Constraints.Count} parametric constraint{(_state.Constraints.Count == 1 ? " is" : "s are")} not written; the objects are written where they are now");
            }

            // DXF marks annotative styles with extended data AxisCAD cannot check in other programs: the objects are
            // written at the size they are drawn at the current annotation scale (D-048).
            if (_state.TextStyles.Any(t => t.Annotative) || _state.DimStyles.Any(t => t.Annotative) || _state.LeaderStyles.Any(t => t.Annotative))
            {
                _report.Degraded("STYLE", $"annotative styles written as plain styles; annotative objects keep the size they have at {AnnotationScaling.Describe(_state.AnnotationScale)}");
            }
        }

        private ATextStyle TextStyleOf(Model.TextStyle style) =>
            _doc.TextStyles.TryGetValue(style.Name, out var s) ? s : _doc.TextStyles[ATextStyle.Default.Name];

        private static XYZ V(Point2 p) => new(p.X, p.Y, 0);

        /// <summary>SPLINE in control-point form (fit points are not written: other programs refit them their own way).</summary>
        private static Spline FromSpline(SplineEntity s)
        {
            var spline = new Spline { Degree = s.Degree, Normal = XYZ.AxisZ };
            spline.ControlPoints.AddRange(s.ControlPoints.Select(V));
            spline.Knots.AddRange(s.Knots);
            var flags = SplineFlags.Planar;
            if (s.IsRational)
            {
                spline.Weights.AddRange(s.Weights);
                flags |= SplineFlags.Rational;
            }

            if (s.IsClosed)
            {
                flags |= SplineFlags.Closed;
                if (s.Knots[0] != s.Knots[s.Degree])
                {
                    flags |= SplineFlags.Periodic;
                }
            }

            spline.Flags = flags;
            return spline;
        }

        /// <summary>
        /// One AxisCAD object as DXF entities. A leader is written as its pieces (lines, a solid-hatch arrow and its
        /// note), reported as converted: D-044 found no DXF leader form AxisCAD could verify in other programs.
        /// </summary>
        private List<AEntity> ConvertAll(MEntity e)
        {
            if (e is WipeoutEntity wipe)
            {
                // Writing WIPEOUT needs image-space clip coordinates that AxisCAD cannot check in other programs.
                _report.Degraded(wipe.TypeName, "written as its outline; the masking is not written");
                return Convert(new PolylineEntity(wipe.Id, wipe.LayerId, [.. wipe.Vertices.Select(v => new PolylineVertex(v))], isClosed: true) { Color = wipe.Color })
                    is { } outline ? [outline] : [];
            }

            if (e is ImageEntity image)
            {
                // ACadSharp 3.8.67 rejects IMAGE when writing ("Invalid entity"), so the picture cannot be linked (D-051).
                _report.Degraded(image.TypeName, $"written as its frame; the link to {image.FileName} is not written");
                return Convert(new PolylineEntity(image.Id, image.LayerId, [.. image.Corners.Select(v => new PolylineVertex(v))], isClosed: true) { Color = image.Color })
                    is { } frame ? [frame] : [];
            }

            if (e is RegionEntity region)
            {
                // REGION holds ACIS solid-modelling data AxisCAD cannot write: the boundary is written instead (D-049).
                _report.Degraded(region.TypeName, "written as its boundary (closed polylines, circles and ellipses); the area is not kept");
                var outline = new List<AEntity>();
                foreach (var loop in region.Boundaries)
                {
                    IEnumerable<MEntity> boundary = CurveOps.PolylineVertices(loop) is { } vs
                        ? [new PolylineEntity(region.Id, region.LayerId, [.. vs.Select(v => new PolylineVertex(v.Position, v.Bulge))], isClosed: true) { Color = region.Color }]
                        : loop.Pieces.Select(c => c.Kind switch
                        {
                            CurveKind.Segment => (MEntity)new LineEntity(region.Id, region.LayerId, c.Start, c.End),
                            CurveKind.Arc => ArcEntity.Create(region.Id, region.LayerId, c.Arc),
                            CurveKind.Circle => new CircleEntity(region.Id, region.LayerId, c.Arc.Center, c.Arc.Radius),
                            _ => EllipseEntity.Create(region.Id, region.LayerId, c.Ellipse),
                        } with { Color = region.Color });
                    foreach (var piece in boundary)
                    {
                        if (Convert(piece) is { } converted)
                        {
                            converted.Transparency = DxfMapping.FromTransparency(region.Transparency);
                            outline.Add(converted);
                        }
                    }
                }

                return outline;
            }

            IReadOnlyList<MEntity> parts;
            if (e is LeaderEntity leader)
            {
                _report.Degraded(leader.TypeName, "written as lines, a filled arrow and text (not a DXF leader object)");
                parts = leader.Explode();
            }
            else if (e is TableEntity table)
            {
                // ACAD_TABLE needs table styles and cell records AxisCAD cannot check in other programs (D-047).
                _report.Degraded(table.TypeName, "written as lines and text (not a DXF table object)");
                parts = [.. table.Curves().Select(c => (MEntity)new LineEntity(table.Id, table.LayerId, c.Start, c.End) { Color = table.Color }), .. table.CellTexts];
            }
            else
            {
                return Convert(e) is { } single ? [single] : [];
            }

            var pieces = new List<AEntity>();
            foreach (var piece in parts)
            {
                if (Convert(piece) is { } converted)
                {
                    pieces.Add(converted);
                }
            }

            return pieces;
        }

        /// <summary>One AxisCAD object as a DXF entity, or null (reported) when it cannot be written.</summary>
        private AEntity? Convert(MEntity e)
        {
            AEntity? result = e switch
            {
                LineEntity l => new Line(V(l.Start), V(l.End)),
                PointEntity p => new ACadSharp.Entities.Point(V(p.Location)),
                CircleEntity c => new Circle { Center = V(c.Center), Radius = c.Radius },
                ArcEntity a => new Arc { Center = V(a.Center), Radius = a.Radius, StartAngle = a.StartAngle, EndAngle = Angles.Normalize(a.StartAngle + a.Sweep) },
                EllipseEntity el => FromEllipse(el),
                PolylineEntity pl => new LwPolyline(pl.Vertices.Select(v => new LwPolyline.Vertex(new XY(v.Position.X, v.Position.Y)) { Bulge = v.Bulge }))
                {
                    IsClosed = pl.IsClosed,
                },
                TextEntity t => t.IsMultiline ? FromMText(t) : FromText(t),
                HatchEntity h => FromHatch(h),
                DimensionEntity d => FromDimension(d),
                InsertEntity i => FromInsert(i),
                AttributeDefinitionEntity a => Fill(new AttributeDefinition
                {
                    Tag = a.Tag,
                    Prompt = a.PromptText,
                    Flags = a.Invisible ? AttributeFlags.Hidden : AttributeFlags.None,
                }, a.AsText(DxfText.EncodeText(a.DefaultValue))),
                SplineEntity s => FromSpline(s),
                ConstructionLineEntity { IsRay: true } r => new Ray { StartPoint = V(r.Base), Direction = new XYZ(r.Direction.X, r.Direction.Y, 0) },
                ConstructionLineEntity x => new XLine { FirstPoint = V(x.Base), Direction = new XYZ(x.Direction.X, x.Direction.Y, 0) },
                _ => null,
            };

            if (result is null)
            {
                _report.Skipped(e.TypeName, "no DXF equivalent");
                return null;
            }

            result.Layer = _layers.TryGetValue(e.LayerId, out var layer) ? layer : _doc.Layers[MLayer.ZeroName];
            result.Color = ColorOf(e.Color, e.TypeName);
            result.Transparency = DxfMapping.FromTransparency(e.Transparency);
            return result;
        }

        private static Ellipse FromEllipse(EllipseEntity e) => new()
        {
            Center = V(e.Center),
            MajorAxisEndPoint = new XYZ(e.MajorAxis.X, e.MajorAxis.Y, 0),
            RadiusRatio = e.Ratio,
            StartParameter = e.IsFull ? 0 : e.StartParam,
            EndParameter = e.IsFull ? Angles.TwoPi : e.StartParam + e.Sweep,
        };

        private ATextEntity FromText(TextEntity t) => Fill(new ATextEntity(), t with { Content = DxfText.EncodeText(t.Content) });

        /// <summary>Sets the text fields of <paramref name="text"/> (a TEXT, ATTDEF or ATTRIB) from <paramref name="t"/>, whose content is already encoded.</summary>
        private T Fill<T>(T text, TextEntity t)
            where T : ATextEntity
        {
            text.Value = t.Content;
            text.Height = t.Height;
            text.Rotation = t.Rotation;
            text.Style = TextStyleOf(t.Style);
            text.WidthFactor = t.Style.WidthFactor;
            text.ObliqueAngle = t.Style.ObliqueAngle;
            text.InsertPoint = V(t.Position);
            text.AlignmentPoint = V(t.Position);
            if (t.HAlign == TextHAlign.Center && t.VAlign == TextVAlign.Middle)
            {
                text.HorizontalAlignment = TextHorizontalAlignment.Middle;
                return text;
            }

            text.HorizontalAlignment = t.HAlign switch
            {
                TextHAlign.Center => TextHorizontalAlignment.Center,
                TextHAlign.Right => TextHorizontalAlignment.Right,
                _ => TextHorizontalAlignment.Left,
            };
            text.VerticalAlignment = t.VAlign switch
            {
                TextVAlign.Bottom => TextVerticalAlignmentType.Bottom,
                TextVAlign.Middle => TextVerticalAlignmentType.Middle,
                TextVAlign.Top => TextVerticalAlignmentType.Top,
                _ => TextVerticalAlignmentType.Baseline,
            };
            return text;
        }

        private MText FromMText(TextEntity t)
        {
            var row = t.VAlign switch
            {
                TextVAlign.Middle => 1,
                TextVAlign.Bottom => 2,
                _ => 0,
            };
            if (t.VAlign == TextVAlign.Baseline)
            {
                _report.Degraded(t.TypeName, "baseline alignment written as top (multiline text has no baseline attachment)");
            }

            var column = t.HAlign switch { TextHAlign.Center => 1, TextHAlign.Right => 2, _ => 0 };
            return new MText(DxfText.EncodeMText(t.Content))
            {
                Height = t.Height,
                InsertPoint = V(t.Position),
                AlignmentPoint = new XYZ(Math.Cos(t.Rotation), Math.Sin(t.Rotation), 0),
                RectangleWidth = t.WrapWidth,
                AttachmentPoint = (AttachmentPointType)((row * 3) + column + 1),
                Style = TextStyleOf(t.Style),
            };
        }

        private Hatch FromHatch(HatchEntity h)
        {
            if (h.IsAssociative)
            {
                _report.Degraded("Hatch", "associativity not exported");
            }

            var hatch = new Hatch();
            foreach (var loop in h.Loops)
            {
                var path = new Hatch.BoundaryPath();
                if (loop.Ellipse is { } e)
                {
                    path.Edges.Add(e.Ratio == 1
                        ? new Hatch.BoundaryPath.Arc { Center = new XY(e.Center.X, e.Center.Y), Radius = e.MajorAxis.Length, StartAngle = 0, EndAngle = Angles.TwoPi, CounterClockWise = true }
                        : new Hatch.BoundaryPath.Ellipse
                        {
                            Center = new XY(e.Center.X, e.Center.Y),
                            MajorAxisEndPoint = new XY(e.MajorAxis.X, e.MajorAxis.Y),
                            RadiusRatio = e.Ratio,
                            StartAngle = 0,
                            EndAngle = Angles.TwoPi,
                            CounterClockWise = true,
                        });
                    path.Flags = BoundaryPathFlags.External;
                }
                else
                {
                    path.Edges.Add(new Hatch.BoundaryPath.Polyline(loop.Vertices.Select(v => new XYZ(v.Position.X, v.Position.Y, v.Bulge)), true));
                    path.Flags = BoundaryPathFlags.External | BoundaryPathFlags.Polyline;
                }

                hatch.Paths.Add(path);
            }

            if (h.Pattern.Kind == HatchPatternKind.Solid)
            {
                hatch.IsSolid = true;
                return hatch;
            }

            if (h.Pattern.Kind == HatchPatternKind.Gradient)
            {
                // A gradient is a solid-fill hatch with gradient data: two explicit colours, a shape name and an angle (D-050).
                hatch.IsSolid = true;
                var start = GradientStart(h);
                var end = h.Pattern.GradientColor;
                var gradient = new HatchGradientPattern(h.Pattern.Gradient switch
                {
                    GradientShape.Cylinder => "CYLINDER",
                    GradientShape.Radial => "SPHERICAL",
                    _ => "LINEAR",
                })
                {
                    Enabled = true,
                    Angle = h.Pattern.Angle,
                    Shift = 0,
                    IsSingleColorGradient = false,
                };
                gradient.Colors.Add(new GradientColor { Value = 0, Color = new ACadSharp.Color(start.R, start.G, start.B) });
                gradient.Colors.Add(new GradientColor { Value = 1, Color = new ACadSharp.Color(end.R, end.G, end.B) });
                hatch.GradientColor = gradient;
                return hatch;
            }

            var pattern = new ACadSharp.Entities.HatchPattern("_USER");
            pattern.Lines.Add(PatternLine(h.Pattern, h.Pattern.Angle));
            if (h.Pattern.Kind == HatchPatternKind.Cross)
            {
                pattern.Lines.Add(PatternLine(h.Pattern, h.Pattern.Angle + (Math.PI / 2)));
                hatch.IsDouble = true;
            }

            // Angle and scale first: setting them after the pattern rotates and scales its (already final) lines again.
            hatch.IsSolid = false;
            hatch.PatternType = HatchPatternType.PatternFill;
            hatch.PatternAngle = h.Pattern.Angle;
            hatch.PatternScale = h.Pattern.EffectiveSpacing;
            hatch.Pattern = pattern;
            return hatch;
        }

        /// <summary>A gradient's first colour as an explicit colour: its own, else its layer's (black for the contrasting foreground).</summary>
        private CadColor GradientStart(HatchEntity h)
        {
            var c = h.Color.Kind == CadColorKind.Rgb ? h.Color : _state.FindLayer(h.LayerId)?.Color ?? CadColor.Foreground;
            return c.Kind == CadColorKind.Rgb ? c : CadColor.FromRgb(0, 0, 0);
        }

        private static ACadSharp.Entities.HatchPattern.Line PatternLine(HatchPattern p, double angle) => new()
        {
            Angle = angle,
            BasePoint = new XY(p.Origin.X, p.Origin.Y),
            Offset = new XY(-Math.Sin(angle) * p.EffectiveSpacing, Math.Cos(angle) * p.EffectiveSpacing),
        };

        private Dimension FromDimension(DimensionEntity d)
        {
            if (!d.SizeFactor.Equals(1))
            {
                _report.Degraded(d.TypeName, "drawn at the annotation scale; the DXF dimension style's scale does not include it");
            }

            if (d.IsAssociative)
            {
                _report.Degraded(d.TypeName, "associativity not exported");
            }

            Dimension dim;
            switch (d.Kind)
            {
                case DimensionKind.Linear:
                    var u = new Vector2(Math.Cos(d.Rotation), Math.Sin(d.Rotation));
                    dim = new DimensionLinear
                    {
                        FirstPoint = V(d.P1),
                        SecondPoint = V(d.P2),
                        DefinitionPoint = V(d.LinePoint + (u * (d.P2 - d.LinePoint).Dot(u))),
                        Rotation = d.Rotation,
                    };
                    break;
                case DimensionKind.Aligned:
                    var w = (d.P2 - d.P1).TryNormalize(0, out var dir) ? dir : Vector2.UnitX;
                    dim = new DimensionAligned
                    {
                        FirstPoint = V(d.P1),
                        SecondPoint = V(d.P2),
                        DefinitionPoint = V(d.LinePoint + (w * (d.P2 - d.LinePoint).Dot(w))),
                    };
                    break;
                case DimensionKind.Angular:
                    dim = new DimensionAngular3Pt
                    {
                        AngleVertex = V(d.P3),
                        FirstPoint = V(d.P1),
                        SecondPoint = V(d.P2),
                        DefinitionPoint = V(d.LinePoint),
                    };
                    break;
                case DimensionKind.Radius:
                    dim = new DimensionRadius { DefinitionPoint = V(d.P3), AngleVertex = V(d.P1) };
                    break;
                case DimensionKind.ArcLength:
                    var start = (d.P1 - d.P3).Angle;
                    dim = new DimensionArc
                    {
                        Center = V(d.P3),
                        FirstPoint = V(d.P1),
                        SecondPoint = V(d.P2),
                        DefinitionPoint = V(d.LinePoint),
                        StartAngle = Angles.Normalize(start),
                        EndAngle = Angles.Normalize(start + d.ArcSweep),
                    };
                    break;
                case DimensionKind.Ordinate:
                    var x = Math.Abs(d.Direction.X) >= Math.Abs(d.Direction.Y);
                    if (Math.Abs(d.Direction.X * d.Direction.Y) > 1e-9)
                    {
                        _report.Degraded(d.TypeName, "a rotated ordinate dimension is exported as the nearer X or Y ordinate");
                    }

                    dim = new DimensionOrdinate
                    {
                        DefinitionPoint = V(d.P3),
                        FeatureLocation = V(d.P1),
                        LeaderEndpoint = V(d.LinePoint),
                        IsOrdinateTypeX = x,
                    };
                    break;
                default:
                    dim = new DimensionDiameter { DefinitionPoint = V(d.P3 + (d.P3 - d.P1)), AngleVertex = V(d.P1) };
                    break;
            }

            dim.TextMiddlePoint = V(d.LinePoint);
            dim.Text = d.Override is { } o ? DxfText.EncodeMText(o) : string.Empty;
            if (_doc.DimensionStyles.TryGetValue(d.Style.Name, out var style))
            {
                dim.Style = style;
            }

            dim.Block = DimensionBlock(d);
            return dim;
        }

        /// <summary>Anonymous block with the dimension's drawn geometry (layer 0, colour ByBlock: it follows the dimension).</summary>
        private BlockRecord DimensionBlock(DimensionEntity d)
        {
            var record = new BlockRecord($"*D{++_dimensionBlocks}");
            record.Flags |= BlockTypeFlags.Anonymous;
            _doc.BlockRecords.Add(record);
            foreach (var part in d.Display())
            {
                AEntity? e = part switch
                {
                    CurvePart c => FromCurve(c.Curve),
                    StrokePart s when s.Points.Count == 2 => new Line(V(s.Points[0]), V(s.Points[1])),
                    StrokePart s when s.Points.Count > 2 => new LwPolyline(s.Points.Select(p => new LwPolyline.Vertex(new XY(p.X, p.Y)))) { IsClosed = s.Closed },
                    FillPart f => FillHatch(f),
                    _ => null,
                };
                if (e is not null)
                {
                    e.Layer = _doc.Layers[MLayer.ZeroName];
                    e.Color = ACadSharp.Color.ByBlock;
                    record.Entities.Add(e);
                }
            }

            return record;
        }

        private static AEntity FromCurve(Curve2 c) => c.Kind switch
        {
            CurveKind.Segment => new Line(V(c.Start), V(c.End)),
            CurveKind.Arc when c.Arc.Sweep >= Angles.TwoPi || c.Arc.Sweep <= -Angles.TwoPi => new Circle { Center = V(c.Arc.Center), Radius = c.Arc.Radius },
            CurveKind.Arc => FromArc(c.Arc),
            _ => new Ellipse
            {
                Center = V(c.Ellipse.Center),
                MajorAxisEndPoint = new XYZ(c.Ellipse.MajorAxis.X, c.Ellipse.MajorAxis.Y, 0),
                RadiusRatio = c.Ellipse.Ratio,
                StartParameter = c.Ellipse.StartParam,
                EndParameter = c.Ellipse.StartParam + c.Ellipse.Sweep,
            },
        };

        private static Arc FromArc(Arc2 a)
        {
            var start = a.Sweep < 0 ? a.StartAngle + a.Sweep : a.StartAngle;
            return new Arc { Center = V(a.Center), Radius = a.Radius, StartAngle = Angles.Normalize(start), EndAngle = Angles.Normalize(start + Math.Abs(a.Sweep)) };
        }

        private static Hatch FillHatch(FillPart f)
        {
            var hatch = new Hatch { IsSolid = true };
            foreach (var loop in f.Loops)
            {
                var path = new Hatch.BoundaryPath();
                path.Edges.Add(new Hatch.BoundaryPath.Polyline(loop.Pieces.Select(p => new XYZ(p.Start.X, p.Start.Y, 0)), true));
                path.Flags = BoundaryPathFlags.External | BoundaryPathFlags.Polyline;
                hatch.Paths.Add(path);
            }

            return hatch;
        }

        private Insert FromInsert(InsertEntity i)
        {
            var insert = new Insert(BlockOf(i.Block))
            {
                InsertPoint = V(i.Position),
                XScale = i.Mirrored ? -i.Scale : i.Scale,
                YScale = i.Scale,
                ZScale = i.Scale,
                Rotation = i.Rotation,
            };

            // Each attribute is written where this reference shows it, with this reference's value (D-047).
            insert.Attributes.Clear();
            var t = i.BlockTransform;
            foreach (var a in i.Block.Attributes)
            {
                var placed = (AttributeDefinitionEntity)a.Transform(t);
                var attribute = Fill(new AttributeEntity
                {
                    Tag = a.Tag,
                    Flags = a.Invisible ? AttributeFlags.Hidden : AttributeFlags.None,
                }, placed.AsText(DxfText.EncodeText(i.ValueOf(a))));
                attribute.Layer = _layers.TryGetValue(a.LayerId == LayerId.Zero ? i.LayerId : a.LayerId, out var layer) ? layer : _doc.Layers[MLayer.ZeroName];
                attribute.Color = ColorOf(a.Color.Kind == CadColorKind.ByBlock ? i.Color : a.Color, a.TypeName);
                insert.Attributes.Add(attribute);
            }

            return insert;
        }

        private BlockRecord BlockOf(BlockDefinition definition)
        {
            if (_blocks.TryGetValue(definition.Id, out var existing))
            {
                return existing;
            }

            if (definition.IsExternal)
            {
                // Writing a DXF external reference needs a path other programs resolve their own way: the current
                // contents are written as an ordinary block instead (D-052).
                _report.Degraded("XREF", $"'{definition.Name}' written as a block with its current contents, not as a link to {definition.ExternalPath}");
            }

            var record = new BlockRecord(definition.Name);
            _doc.BlockRecords.Add(record);
            _blocks[definition.Id] = record;
            record.BlockEntity.BasePoint = V(definition.BasePoint);
            foreach (var e in definition.Entities)
            {
                _report.Total++;
                if (ConvertAll(e) is { Count: > 0 } converted)
                {
                    record.Entities.AddRange(converted);
                    _report.Converted++;
                }
            }

            return record;
        }
    }
}
