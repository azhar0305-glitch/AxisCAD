using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using AxisCAD.Geometry;
using AxisCAD.IO.Dxf;
using AxisCAD.Model;
using IxMilia.Dxf;
using IxMilia.Dxf.Blocks;
using IxMilia.Dxf.Entities;
using DxfVersion = AxisCAD.IO.Dxf.DxfVersion;

namespace AxisCAD.IO.Tests;

/// <summary>
/// IO-02 DXF import/export. Round trips go AxisCAD → DXF → AxisCAD; independence comes from IxMilia.Dxf, a separate
/// MIT implementation, which reads what we write and writes fixtures we read (D-028).
/// </summary>
public class DxfTests
{
    private static DxfImportResult Import(byte[] bytes, DxfImportOptions? options = null) =>
        DxfImporter.Import(new MemoryStream(bytes), "test.dxf", options);

    private static byte[] Save(DxfFile file)
    {
        using var ms = new MemoryStream();
        file.Save(ms);
        return ms.ToArray();
    }

    private static DxfFile NewFile(DxfAcadVersion version = DxfAcadVersion.R2000, DxfUnits units = DxfUnits.Millimeters)
    {
        var file = new DxfFile();
        file.Header.Version = version;
        file.Header.DefaultDrawingUnits = units;
        return file;
    }

    // ---------------------------------------------------------------- round trips

    [Theory]
    [InlineData(DxfVersion.R2018, LengthUnit.Millimeter)]
    [InlineData(DxfVersion.R2018, LengthUnit.Foot)]
    [InlineData(DxfVersion.R2000, LengthUnit.Millimeter)]
    [InlineData(DxfVersion.R2000, LengthUnit.Inch)]
    public void Native_to_dxf_to_native_keeps_geometry_layers_and_blocks(DxfVersion version, LengthUnit units)
    {
        var original = DxfSamples.Rich(units);
        var export = DxfExporter.Prepare(original, "rich.dxf", version);
        var result = Import(export.Content);

        Assert.Equal(units, result.Report.Units);
        Assert.False(result.UnitsUncertain);
        DxfSamples.AssertSameDrawing(original, result.State, exactColors: version == DxfVersion.R2018);
        Assert.Equal(2, result.State.Blocks.Count(b => b.Name is "Chair" or "Table"));
        Assert.Equal(0, result.Report.SkippedCount);

        // Only the expected losses are reported.
        Assert.All(result.Report.Issues, i => Assert.Equal(DxfOutcome.Degraded, i.Outcome));
        Assert.All(result.Report.Issues.Where(i => i.Type == "DIMENSION"), i => Assert.Contains("associativity", i.Reason, StringComparison.Ordinal));
        Assert.Equal(5, result.Report.Issues.Count(i => i.Type == "DIMENSION"));
        if (version == DxfVersion.R2000)
        {
            Assert.Contains(export.Report.Issues, i => i.Reason.Contains("nearest index colour", StringComparison.Ordinal));
            Assert.Equal(CadColor.FromRgb(255, 0, 0), result.State.Layers.Single(l => l.Name == "Hidden").Color); // exact index colour stays exact
        }
        else
        {
            Assert.DoesNotContain(export.Report.Issues, i => i.Reason.Contains("nearest index colour", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Export_reports_lost_associativity()
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var circle = new CircleEntity(EntityId.New(), LayerId.Zero, Point2.Origin, 5);
        using (var tx = doc.BeginTransaction("x"))
        {
            tx.Add(circle);
            tx.Add(new HatchEntity(EntityId.New(), LayerId.Zero, [HatchLoop.FromCurve(Ellipse2.Full(Point2.Origin, new Vector2(5, 0), 1))], HatchPattern.Solid)
            {
                Boundaries = [circle.Id],
            });
            tx.Commit();
        }

        var export = DxfExporter.Prepare(doc.State, "a.dxf", DxfVersion.R2018);
        Assert.True(export.Report.IsLossy);
        Assert.Contains(export.Report.Issues, i => i.Type == "Hatch" && i.Reason == "associativity not exported");
    }

    // ---------------------------------------------------------------- independent reader

    [Theory]
    [InlineData(DxfVersion.R2000, DxfAcadVersion.R2000)]
    [InlineData(DxfVersion.R2018, DxfAcadVersion.R2018)]
    public void Independent_reader_reads_exported_file(DxfVersion version, DxfAcadVersion expected)
    {
        var export = DxfExporter.Prepare(DxfSamples.Rich(LengthUnit.Millimeter), "rich.dxf", version);
        var file = DxfFile.Load(new MemoryStream(export.Content));

        Assert.Equal(expected, file.Header.Version);
        Assert.Equal(DxfUnits.Millimeters, file.Header.DefaultDrawingUnits);
        var counts = file.Entities.GroupBy(e => e.EntityTypeString).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(2, counts["LINE"]);
        Assert.Equal(1, counts["POINT"]);
        Assert.Equal(1, counts["CIRCLE"]);
        Assert.Equal(1, counts["ARC"]);
        Assert.Equal(2, counts["ELLIPSE"]);
        Assert.Equal(2, counts["LWPOLYLINE"]);
        Assert.Equal(2, counts["TEXT"]);
        Assert.Equal(2, counts["MTEXT"]);
        Assert.Equal(3, counts["HATCH"]);
        Assert.Equal(5, counts["DIMENSION"]);
        Assert.Equal(2, counts["INSERT"]);

        var line = file.Entities.OfType<DxfLine>().First();
        Assert.Equal("Walls", line.Layer);
        Assert.Equal(1000.125, line.P2.X, 9);
        var arc = file.Entities.OfType<DxfArc>().Single();
        Assert.Equal(30, arc.StartAngle, 9); // degrees in the file
        Assert.Equal(280, arc.EndAngle, 9);
        var polyline = file.Entities.OfType<DxfLwPolyline>().First();
        Assert.True(polyline.IsClosed);
        Assert.Equal(0.5, polyline.Vertices[1].Bulge, 12);

        var walls = file.Layers.Single(l => l.Name == "Walls");
        Assert.Equal(50, walls.LineWeight.Value); // 0.50 mm in hundredths
        Assert.False(file.Layers.Single(l => l.Name == "Hidden").IsLayerOn);

        var table = file.Blocks.Single(b => b.Name == "Table");
        var nested = table.Entities.OfType<DxfInsert>().Single();
        Assert.Equal("Chair", nested.Name);
        Assert.Equal(-1, nested.XScaleFactor, 12); // mirrored
        Assert.Equal(180, nested.Rotation, 9);
        var top = file.Entities.OfType<DxfInsert>().First();
        Assert.Equal("Table", top.Name);
        Assert.Equal(2, top.XScaleFactor, 12);
        Assert.Equal(0.25 * 180 / Math.PI, top.Rotation, 9);
        Assert.Contains(file.Entities.OfType<DxfText>(), t => t.Value.Contains("Room 1", StringComparison.Ordinal));
    }

    [Fact]
    public void Built_in_linetypes_and_scale_are_exported_with_definitions_and_read_back()
    {
        var centre = new Layer(LayerId.New(), "Centre") { Linetype = "Center" };
        var state = DrawingState.CreateEmpty(LengthUnit.Inch) with { Layers = [Layer.CreateZero(), centre], LinetypeScale = 48 };
        var export = DxfExporter.Prepare(state, "lt.dxf", DxfVersion.R2018);

        var file = DxfFile.Load(new MemoryStream(export.Content));
        Assert.Equal(48, file.Header.LineTypeScale, 12);
        Assert.Equal("Center", file.Layers.Single(l => l.Name == "Centre").LineTypeName, ignoreCase: true);
        var definition = file.LineTypes.Single(l => l.Name.Equals("Center", StringComparison.OrdinalIgnoreCase));
        var elements = definition.Elements.Select(e => e.DashDotSpaceLength).ToArray();
        Assert.Equal(4, elements.Length);
        Assert.Equal(32 / 25.4, elements[0], 9); // millimetre pattern in inches; the scale stays in $LTSCALE
        Assert.Equal(-6 / 25.4, elements[1], 9);
        Assert.DoesNotContain(export.Report.Issues, i => i.Reason.Contains("linetype", StringComparison.Ordinal));

        var back = Import(export.Content);
        Assert.Equal(48, back.State.LinetypeScale, 12);
        Assert.Equal("Center", back.State.Layers.Single(l => l.Name == "Centre").Linetype);
        Assert.DoesNotContain(back.Report.Warnings, w => w.Contains("Linetypes", StringComparison.Ordinal));
    }

    [Fact]
    public void Construction_lines_and_rays_round_trip_as_xline_and_ray()
    {
        var xline = new ConstructionLineEntity(EntityId.New(), LayerId.Zero, new Point2(10, 20), Vector2.FromPolar(1, 0.5), IsRay: false);
        var ray = new ConstructionLineEntity(EntityId.New(), LayerId.Zero, new Point2(-5, 0), new Vector2(0, 1), IsRay: true);
        var state = DrawingState.CreateEmpty(LengthUnit.Millimeter) with
        {
            Entities = new Entity[] { xline, ray }.ToImmutableDictionary(e => e.Id),
            DrawOrder = [xline.Id, ray.Id],
        };
        var export = DxfExporter.Prepare(state, "x.dxf", DxfVersion.R2018);

        var file = DxfFile.Load(new MemoryStream(export.Content));
        var x = Assert.Single(file.Entities.OfType<DxfXLine>());
        Assert.Equal(10, x.FirstPoint.X, 12);
        Assert.Equal(Math.Cos(0.5), x.UnitDirectionVector.X, 12);
        var r = Assert.Single(file.Entities.OfType<DxfRay>());
        Assert.Equal(-5, r.StartPoint.X, 12);

        var back = Import(export.Content).State.OrderedEntities.Cast<ConstructionLineEntity>().ToList();
        Assert.Equal(2, back.Count);
        Assert.False(back[0].IsRay);
        Assert.Equal(xline.Base, back[0].Base);
        Assert.Equal(0.5, back[0].Direction.Angle, 12);
        Assert.True(back[1].IsRay);
        Assert.Equal(Math.PI / 2, back[1].Direction.Angle, 12);
    }

    [Fact]
    public void Unknown_linetypes_keep_their_name_and_are_reported_as_drawn_continuous()
    {
        var file = NewFile();
        file.LineTypes.Add(new DxfLineType("FENCE"));
        file.Layers.Add(new DxfLayer("Site") { LineTypeName = "FENCE" });
        file.Layers.Add(new DxfLayer("Hid") { LineTypeName = "HIDDEN" });
        file.LineTypes.Add(new DxfLineType("HIDDEN"));
        var result = Import(Save(file));
        Assert.Equal("FENCE", result.State.Layers.Single(l => l.Name == "Site").Linetype);
        Assert.Equal("Hidden", result.State.Layers.Single(l => l.Name == "Hid").Linetype);
        Assert.Contains(result.Report.Warnings, w => w.Contains("FENCE", StringComparison.Ordinal) && !w.Contains("HIDDEN,", StringComparison.Ordinal));
    }

    // ---------------------------------------------------------------- independently generated fixtures

    [Fact]
    public void Imports_independently_written_entities_in_declared_units()
    {
        var file = NewFile(DxfAcadVersion.R2000, DxfUnits.Inches);
        file.Layers.Add(new DxfLayer("Doors", DxfColor.FromIndex(3)));
        file.Entities.Add(new DxfLine(new DxfPoint(0, 0, 0), new DxfPoint(144, 0, 0)) { Layer = "Doors" });
        file.Entities.Add(new DxfArc(new DxfPoint(10, 10, 0), 5, 90, 0)); // 90° → 0°: sweep 270°
        file.Entities.Add(new DxfCircle(new DxfPoint(1, 2, 0), 3) { Color = DxfColor.FromIndex(1) });
        file.Entities.Add(new DxfLwPolyline([new DxfLwPolylineVertex { X = 0, Y = 0, Bulge = 1 }, new DxfLwPolylineVertex { X = 10, Y = 0 }]) { IsClosed = true });
        file.Entities.Add(new DxfText(new DxfPoint(1, 1, 0), 0.25, "%%c12 %%d") { Rotation = 90 });
        var chair = new DxfBlock { Name = "CHAIR", BasePoint = new DxfPoint(1, 0, 0) };
        chair.Entities.Add(new DxfLine(new DxfPoint(0, 0, 0), new DxfPoint(2, 0, 0)));
        var set = new DxfBlock { Name = "SET" };
        set.Entities.Add(new DxfInsert { Name = "CHAIR", Location = new DxfPoint(5, 0, 0) });
        file.Blocks.Add(chair);
        file.Blocks.Add(set);
        file.Entities.Add(new DxfInsert { Name = "SET", Location = new DxfPoint(100, 100, 0), XScaleFactor = 2, YScaleFactor = 2, Rotation = 90 });

        var result = Import(Save(file));
        var s = result.State;
        Assert.Equal(LengthUnit.Inch, s.Units);
        var entities = s.OrderedEntities.ToList();
        var line = Assert.IsType<LineEntity>(entities[0]);
        Assert.Equal(144, line.End.X, 12);
        Assert.Equal("Doors", s.FindLayer(line.LayerId)!.Name);
        Assert.Equal(CadColor.FromRgb(0, 255, 0), s.FindLayer(line.LayerId)!.Color);
        var arc = Assert.IsType<ArcEntity>(entities[1]);
        Assert.Equal(Math.PI / 2, arc.StartAngle, 12);
        Assert.Equal(1.5 * Math.PI, arc.Sweep, 12);
        Assert.Equal(CadColor.FromRgb(255, 0, 0), entities[2].Color);
        var pl = Assert.IsType<PolylineEntity>(entities[3]);
        Assert.Equal(Math.PI * 25 / 2, Math.Abs(pl.SignedArea!.Value), 9); // semicircle (bulge 1) closed by its chord
        var text = Assert.IsType<TextEntity>(entities[4]);
        Assert.Equal("⌀12 °", text.Content);
        Assert.Equal(Math.PI / 2, text.Rotation, 12);
        var insert = Assert.IsType<InsertEntity>(entities[5]);
        Assert.Equal("SET", insert.Block.Name);
        var nested = Assert.IsType<InsertEntity>(Assert.Single(insert.Block.Entities));
        Assert.Equal("CHAIR", nested.Block.Name);
        // Chair line 0..2 with base 1 → −1..1, at 5 in SET, then ×2, rotated 90°, at (100,100): x = 100, y = 108..112.
        Assert.Equal(100, insert.Bounds.MinX, 9);
        Assert.Equal(108, insert.Bounds.MinY, 9);
        Assert.Equal(112, insert.Bounds.MaxY, 9);
    }

    [Fact]
    public void Independent_hatch_with_clockwise_arc_edge_and_pattern_lines()
    {
        var file = NewFile(DxfAcadVersion.R2018);
        var hatch = new DxfHatch { PatternName = "MYLINES", FillMode = DxfHatchPatternFillMode.PatternFill, PatternType = DxfHatchPatternType.UserDefined };
        var path = new DxfHatch.NonPolylineBoundaryPath(DxfHatch.BoundaryPathType.External);
        path.Edges.Add(new DxfHatch.LineBoundaryPathEdge { StartPoint = new DxfPoint(0, 0, 0), EndPoint = new DxfPoint(10, 0, 0) });
        // Clockwise from 0° to 180° about (5,0): the lower half disc. DXF stores clockwise angles negated (0 and 180).
        path.Edges.Add(new DxfHatch.CircularArcBoundaryPathEdge { Center = new DxfPoint(5, 0, 0), Radius = 5, StartAngle = 0, EndAngle = 180, IsCounterClockwise = false });
        hatch.BoundaryPaths.Add(path);
        hatch.PatternDefinitionLines.Add(new DxfHatch.PatternDefinitionLine { Angle = 45, BasePoint = new DxfPoint(0, 0, 0), Offset = new DxfVector(-0.5, 0.5, 0) });
        file.Entities.Add(hatch);

        var h = Assert.IsType<HatchEntity>(Import(Save(file)).State.OrderedEntities.Single());
        Assert.Equal(Math.PI * 25 / 2, h.Area, 9);
        Assert.True(h.Bounds.MinY < -4.99 && h.Bounds.MaxY < 1e-9, $"bounds {h.Bounds}");
        Assert.Equal(HatchPatternKind.Lines, h.Pattern.Kind);
        Assert.Equal(Math.PI / 4, h.Pattern.Angle, 12);
        Assert.Equal(Math.Sqrt(0.5), h.Pattern.EffectiveSpacing, 12);
    }

    [Fact]
    public void Downward_extrusion_is_mirrored_into_plan_and_tilted_objects_are_skipped()
    {
        var file = NewFile();
        file.Entities.Add(new DxfArc(new DxfPoint(10, 0, 0), 2, 0, 90) { Normal = new DxfVector(0, 0, -1) });
        file.Entities.Add(new DxfCircle(new DxfPoint(0, 0, 0), 1) { Normal = new DxfVector(1, 0, 0) });

        var result = Import(Save(file));
        var arc = Assert.IsType<ArcEntity>(result.State.OrderedEntities.Single());
        // OCS x is −X: centre (−10, 0); the 0°..90° quarter becomes 90°..180° in world coordinates.
        DxfSamples.Near(new Point2(-10, 0), arc.Center);
        Assert.Equal(Math.PI / 2, arc.StartAngle, 12);
        Assert.Equal(Math.PI / 2, arc.Sweep, 12);
        Assert.Contains(result.Report.Issues, i => i.Type == "CIRCLE" && i.Outcome == DxfOutcome.Skipped && i.Reason.Contains("plan view", StringComparison.Ordinal));
    }

    [Fact]
    public void Unsupported_entities_are_reported_with_handles()
    {
        var file = NewFile();
        file.Entities.Add(new DxfLine(new DxfPoint(0, 0, 0), new DxfPoint(1, 0, 0)));
        file.Entities.Add(new Dxf3DFace { FirstCorner = new DxfPoint(0, 0, 0), SecondCorner = new DxfPoint(1, 0, 1), ThirdCorner = new DxfPoint(1, 1, 2), FourthCorner = new DxfPoint(0, 1, 0) });
        var result = Import(Save(file));

        Assert.Single(result.State.Entities);
        Assert.Equal(2, result.Report.Total);
        Assert.Equal(1, result.Report.Converted);
        // IxMilia writes an explicit 0.00 mm lineweight on every entity; that is reported as degraded, not skipped.
        var issue = Assert.Single(result.Report.Issues, i => i.Outcome == DxfOutcome.Skipped);
        Assert.Equal(("3DFACE", DxfOutcome.Skipped), (issue.Type, issue.Outcome));
        Assert.False(string.IsNullOrEmpty(issue.Handle));
        Assert.Contains("3DFACE", result.Report.ToText("Import"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_spline_written_by_another_dxf_library_comes_in_as_a_spline()
    {
        var file = NewFile();
        var spline = new DxfSpline { DegreeOfCurve = 3 };
        foreach (var (x, y) in new[] { (0.0, 0.0), (1.0, 1.0), (2.0, 0.0), (3.0, 1.0) })
        {
            spline.ControlPoints.Add(new DxfControlPoint(new DxfPoint(x, y, 0)));
        }

        foreach (var k in new[] { 0.0, 0, 0, 0, 1, 1, 1, 1 })
        {
            spline.KnotValues.Add(k);
        }

        file.Entities.Add(spline);
        var result = Import(Save(file));

        var s = Assert.IsType<SplineEntity>(Assert.Single(result.State.Entities.Values));
        Assert.Equal(3, s.Degree);
        Assert.Equal([new Point2(0, 0), new Point2(1, 1), new Point2(2, 0), new Point2(3, 1)], s.ControlPoints);
        Assert.Equal(new Point2(3, 1), s.EndPoint);
        Assert.DoesNotContain(result.Report.Issues, i => i.Outcome == DxfOutcome.Skipped);
    }

    [Fact]
    public void Unitless_file_is_flagged_and_can_be_read_in_chosen_units_without_rescaling()
    {
        var file = NewFile(DxfAcadVersion.R2000, DxfUnits.Unitless);
        file.Entities.Add(new DxfLine(new DxfPoint(0, 0, 0), new DxfPoint(250, 0, 0)));
        var bytes = Save(file);

        var plain = Import(bytes);
        Assert.True(plain.UnitsUncertain);
        Assert.Equal(LengthUnit.Unitless, plain.State.Units);
        Assert.Contains(plain.Report.Warnings, w => w.Contains("no units", StringComparison.Ordinal));

        var chosen = Import(bytes, new DxfImportOptions { Units = LengthUnit.Centimeter });
        Assert.Equal(LengthUnit.Centimeter, chosen.State.Units);
        Assert.Equal(250, ((LineEntity)chosen.State.OrderedEntities.Single()).Length, 12);
    }

    [Fact]
    public void Legacy_r12_file_is_read_as_unitless()
    {
        // R12 has no $INSUNITS, so the drawing is unitless until the user chooses units.
        var file = NewFile(DxfAcadVersion.R12);
        file.Entities.Add(new DxfLine(new DxfPoint(0, 0, 0), new DxfPoint(5, 5, 0)));
        var result = Import(Save(file));
        Assert.Equal(new Point2(5, 5), ((LineEntity)result.State.OrderedEntities.Single()).End);
        Assert.StartsWith("AC1009", result.Report.Version, StringComparison.Ordinal);
        Assert.True(result.UnitsUncertain);
    }

    // ---------------------------------------------------------------- blocks: cycles and limits

    [Fact]
    public void Cyclic_block_definitions_are_cut_and_reported()
    {
        var file = NewFile();
        var a = new DxfBlock { Name = "A" };
        a.Entities.Add(new DxfLine(new DxfPoint(0, 0, 0), new DxfPoint(1, 0, 0)));
        a.Entities.Add(new DxfInsert { Name = "B" });
        var b = new DxfBlock { Name = "B" };
        b.Entities.Add(new DxfCircle(new DxfPoint(0, 0, 0), 1));
        b.Entities.Add(new DxfInsert { Name = "A" });
        file.Blocks.Add(a);
        file.Blocks.Add(b);
        file.Entities.Add(new DxfInsert { Name = "A" });

        var result = Import(Save(file));
        var insert = Assert.IsType<InsertEntity>(result.State.OrderedEntities.Single());
        Assert.Equal("A", insert.Block.Name);
        var inner = Assert.Single(insert.Block.Entities.OfType<InsertEntity>());
        Assert.Equal("B", inner.Block.Name);
        Assert.Empty(inner.Block.Entities.OfType<InsertEntity>()); // B's reference back to A was cut
        Assert.Null(result.State.Validate(Tolerance.Default));
        Assert.Contains(result.Report.Issues, i => i.Outcome == DxfOutcome.Skipped && i.Reason.Contains("contains itself", StringComparison.Ordinal));
    }

    [Fact]
    public void Entity_limit_stops_the_import()
    {
        var file = NewFile();
        for (var i = 0; i < 20; i++)
        {
            file.Entities.Add(new DxfLine(new DxfPoint(i, 0, 0), new DxfPoint(i, 1, 0)));
        }

        var ex = Assert.Throws<DxfImportException>(() => Import(Save(file), new DxfImportOptions { MaxEntities = 10 }));
        Assert.Contains("import limit", ex.Message, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- malformed input and safety

    [Theory]
    [InlineData("", "empty")]
    [InlineData("   \r\n  ", "empty")]
    [InlineData("hello, this is not a drawing", "does not start like a DXF")]
    [InlineData("AC1032\0\0\0\0\0binary", "DWG")]
    [InlineData("0\nSECTION\n2\nENTITIES\n0\nLINE\n8\n0\n10\nnot-a-number", "not a readable DXF")]
    public void Malformed_files_are_refused_with_a_message(string content, string expected)
    {
        var ex = Assert.Throws<DxfImportException>(() => Import(Encoding.ASCII.GetBytes(content)));
        Assert.Contains(expected, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Truncated_file_is_refused_or_imports_only_what_is_valid()
    {
        var bytes = DxfExporter.Prepare(DxfSamples.Rich(LengthUnit.Millimeter), "x.dxf", DxfVersion.R2018).Content;
        var half = bytes[..(bytes.Length / 2)];
        try
        {
            var result = Import(half);
            Assert.Null(result.State.Validate(Tolerance.Default)); // whatever was salvaged is a valid drawing
        }
        catch (DxfImportException)
        {
            // refused: acceptable, nothing was created
        }
    }

    [Fact]
    public void Cancellation_before_parsing_throws()
    {
        var bytes = DxfExporter.Prepare(DxfSamples.Rich(LengthUnit.Millimeter), "x.dxf", DxfVersion.R2018).Content;
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => DxfImporter.Import(new MemoryStream(bytes), "x.dxf", null, cts.Token));
    }

    [Fact]
    public void Import_leaves_the_source_file_untouched_and_export_replaces_atomically()
    {
        var dir = Directory.CreateTempSubdirectory("axiscad-dxf-");
        try
        {
            var source = Path.Combine(dir.FullName, "source.dxf");
            var export = DxfExporter.Prepare(DxfSamples.Rich(LengthUnit.Meter), "source.dxf", DxfVersion.R2018);
            DxfExporter.Commit(source, export);
            var before = SHA256.HashData(File.ReadAllBytes(source));
            var stamp = File.GetLastWriteTimeUtc(source);

            var result = DxfImporter.Import(source, null, TestContext.Current.CancellationToken);
            Assert.Equal(LengthUnit.Meter, result.State.Units);
            Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(source)));
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(source));
            Assert.Single(Directory.GetFiles(dir.FullName)); // no temporary files left behind

            Assert.Throws<DxfImportException>(() => DxfImporter.Import(Path.Combine(dir.FullName, "missing.dxf"), null, TestContext.Current.CancellationToken));
            Assert.Throws<DxfImportException>(() => DxfImporter.Import(source, new DxfImportOptions { MaxFileBytes = 100 }, TestContext.Current.CancellationToken));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Text_encoding_survives_both_versions()
    {
        foreach (var version in new[] { DxfVersion.R2000, DxfVersion.R2018 })
        {
            var doc = new CadDocument(LengthUnit.Millimeter);
            using (var tx = doc.BeginTransaction("t"))
            {
                tx.Add(new TextEntity(EntityId.New(), LayerId.Zero, Point2.Origin, "Größe µm – Ø 20 ± 0,1 °C 100%%", 2.5, 0, doc.State.TextStyles[0]));
                tx.Add(new TextEntity(EntityId.New(), LayerId.Zero, Point2.Origin, "Zeile 1 – ä\nZeile {2} \\ ö", 2.5, 0, doc.State.TextStyles[0]) { VAlign = TextVAlign.Top });
                tx.Commit();
            }

            var back = Import(DxfExporter.Prepare(doc.State, "t.dxf", version).Content).State.OrderedEntities.Cast<TextEntity>().ToList();
            Assert.Equal("Größe µm – Ø 20 ± 0,1 °C 100%%", back[0].Content);
            Assert.Equal("Zeile 1 – ä\nZeile {2} \\ ö", back[1].Content);
        }
    }

    [Theory]
    [InlineData("%%d%%p%%c%%%", "°±⌀%")]
    [InlineData("100%", "100%")]
    [InlineData("%%u underlined", " underlined")]
    [InlineData("A\\U+00E9B", "AéB")]
    public void Special_character_codes_are_decoded(string raw, string expected)
    {
        var file = NewFile();
        file.Entities.Add(new DxfText(new DxfPoint(0, 0, 0), 1, raw));
        Assert.Equal(expected, ((TextEntity)Import(Save(file)).State.OrderedEntities.Single()).Content);
    }

    [Fact]
    public void Mtext_formatting_is_removed_and_reported()
    {
        var file = NewFile();
        file.Entities.Add(new DxfMText { Text = "{\\fArial|b1;Bold}\\Pnext \\S1^2; line", InitialTextHeight = 2, InsertionPoint = new DxfPoint(0, 0, 0) });
        var result = Import(Save(file));
        Assert.Equal("Bold\nnext 1/2 line", ((TextEntity)result.State.OrderedEntities.Single()).Content);
        Assert.Contains(result.Report.Issues, i => i.Reason == "inline formatting removed");
    }
}
