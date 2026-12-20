using System.Diagnostics;
using System.Globalization;
using AxisCAD.Commands;
using AxisCAD.Commands.Input;
using AxisCAD.Geometry;
using AxisCAD.IO.Native;
using AxisCAD.Model;
using AxisCAD.Rendering;
using SkiaSharp;

// V-02 / NFR-02 baseline. Deterministic synthetic drawings (fixed seed), CPU raster surface like the
// desktop SKElement. Prints median / p95 / max per scenario. Usage: AxisCAD.Bench [counts...]
var counts = args.Length > 0 ? args.Select(a => int.Parse(a, CultureInfo.InvariantCulture)).ToArray() : [10_000, 100_000];
const int PixelWidth = 1600;
const int PixelHeight = 1000;
const float Dpi = 1.25f;

Out($"AxisCAD bench  {DateTime.Now:yyyy-MM-dd HH:mm}  .NET {Environment.Version}  {Environment.ProcessorCount} logical CPUs  {(Environment.Is64BitProcess ? "x64" : "x86")}");
Out($"Surface {PixelWidth}x{PixelHeight} px at DPI scale {Dpi} (CPU raster)");

foreach (var n in counts)
{
    Console.WriteLine();
    var sw = Stopwatch.StartNew();
    var document = Synthetic.Build(n, seed: 20261217);
    var state = document.State;
    Out($"== {n:N0} entities  (built in {sw.ElapsedMilliseconds} ms; extents {state.Bounds().Width:F0} x {state.Bounds().Height:F0})");

    RunRender(state);

    // Two of the five layers Dashed at a linetype scale that keeps dashes drawn (not the continuous fallback) at extents.
    var dashed = Synthetic.Build(n, seed: 20261217);
    foreach (var layer in dashed.State.Layers.Where(l => l.Name is "L1" or "L2"))
    {
        LayerEdits.SetLinetype(dashed, layer.Id, "Dashed");
    }

    using (var tx = dashed.BeginTransaction("ltscale"))
    {
        tx.Update(s => s with { LinetypeScale = 10 });
        tx.Commit();
    }

    Out($"   -- with layers L1, L2 Dashed (LTSCALE 10)");
    RunRender(dashed.State);

    // Every layer with a lineweight (0.25–1 mm) and LWT on: wide strokes instead of hairlines.
    var weighted = Synthetic.Build(n, seed: 20261217);
    var weights = new[] { 0.25, 0.35, 0.5, 0.7, 1.0 };
    foreach (var (layer, i) in weighted.State.Layers.Select((l, i) => (l, i)).ToList())
    {
        LayerEdits.SetLineweight(weighted, layer.Id, weights[i % weights.Length]);
    }

    Out($"   -- with lineweights 0.25-1 mm on every layer, LWT on");
    RunRender(weighted.State, lineweights: true);
    RunInput(state);
    RunEdit(document);
    RunFile(state);
}

void RunRender(DrawingState state, bool lineweights = false)
{
    using var surface = SKSurface.Create(new SKImageInfo(PixelWidth, PixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul));
    using var renderer = new SceneRenderer();
    var extents = ViewTransform.Default(PixelWidth / Dpi, PixelHeight / Dpi).Fit(state.Bounds());
    var selected = state.OrderedEntities.Take(200).Select(e => e.Id).ToHashSet();

    // Extents: everything visible (worst case for drawing). Zoomed: ~1/16 of the drawing, panning across.
    Measure("render extents (all visible), pan", 60, i => Frame(extents.Pan(i % 2 == 0 ? 3 : -3, 0)));
    var zoomed = extents.ZoomAt(new ScreenPoint(extents.Width / 2, extents.Height / 2), 4);
    Measure("render 4x zoom, pan", 60, i => Frame(zoomed.Pan(-i * 15, i * 5)));
    Measure("render 64x zoom, pan", 60, i => Frame(zoomed.ZoomAt(new ScreenPoint(extents.Width / 2, extents.Height / 2), 16).Pan(-i * 15, i * 5)));
    Measure("render zoom in/out steps", 60, i => Frame(extents.ZoomAt(new ScreenPoint(400, 300), Math.Pow(1.15, i % 30))));

    void Frame(ViewTransform view)
    {
        var frame = new RenderFrame
        {
            View = view,
            DpiScale = Dpi,
            State = state,
            Theme = RenderTheme.Dark,
            Selected = selected,
            Cursor = new ScreenPoint(view.Width / 2, view.Height / 2),
            ShowLineweights = lineweights,
        };
        renderer.Render(surface.Canvas, frame);
        surface.Canvas.Flush();
        surface.Flush();
    }

    Out($"   last frame drew {renderer.LastDrawnEntityCount:N0} entities");
}

void RunInput(DrawingState state)
{
    var view = ViewTransform.Default(PixelWidth / Dpi, PixelHeight / Dpi).Fit(state.Bounds());
    var zoomed = view.ZoomAt(new ScreenPoint(view.Width / 2, view.Height / 2), 16);
    var rng = new Random(7);
    Point2 Cursor(ViewTransform v) => v.ScreenToWorld(new ScreenPoint(rng.NextDouble() * v.Width, rng.NextDouble() * v.Height));

    foreach (var (name, v) in new[] { ("extents", view), ("16x zoom", zoomed) })
    {
        var aperture = v.DipsToWorld(10);
        Measure($"snap all modes ({name})", 200, _ => ObjectSnapper.Find(state, Cursor(v), aperture, ObjectSnapModes.All, Point2.Origin, Tolerance.Default));
        Measure($"pick hit test ({name})", 200, _ => SelectionSet.HitTest(state, Cursor(v), v.DipsToWorld(4)));
    }

    var b = state.Bounds();
    Measure("crossing window select (1/4 of drawing)", 20, _ =>
        SelectionSet.WindowSelect(state, Bounds2.FromPoints(b.Min, new Point2(b.Min.X + (b.Width / 2), b.Min.Y + (b.Height / 2))), true, Tolerance.Default));
}

void RunEdit(CadDocument doc)
{
    // Each edit yields a new immutable state; the first query after it builds that state's index.
    var view = ViewTransform.Default(PixelWidth / Dpi, PixelHeight / Dpi).Fit(doc.State.Bounds());
    var victim = doc.State.OrderedEntities.First();
    Measure("edit one object + index rebuild", 10, i =>
    {
        using (var tx = doc.BeginTransaction("move"))
        {
            tx.Replace(victim.Transform(Transform2.Translation(new Vector2(i + 1, 0))));
            tx.Commit();
        }

        SpatialIndex.For(doc.State).Query(view.VisibleWorld);
    });
}

void RunFile(DrawingState state)
{
    byte[] bytes = [];
    Measure("native serialize", 5, _ => bytes = NativeFormat.Serialize(Guid.NewGuid(), state));
    Measure("native read", 5, _ =>
    {
        using var ms = new MemoryStream(bytes, writable: false);
        NativeFormat.Read(ms);
    });
    Out($"   file size {bytes.Length / 1024.0 / 1024.0:F1} MiB");
}

static void Out(FormattableString s) => Console.WriteLine(s.ToString(CultureInfo.InvariantCulture));

static void Measure(string name, int iterations, Action<int> body)
{
    body(0); // warm-up (JIT, caches)
    var samples = new double[iterations];
    for (var i = 0; i < iterations; i++)
    {
        var t = Stopwatch.GetTimestamp();
        body(i);
        samples[i] = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
    }

    Array.Sort(samples);
    var median = samples[iterations / 2];
    var p95 = samples[Math.Min(iterations - 1, (int)Math.Ceiling(iterations * 0.95) - 1)];
    Out($"   {name,-42} median {median,8:F2} ms   p95 {p95,8:F2} ms   max {samples[^1],8:F2} ms   (n={iterations})");
}

/// <summary>Deterministic "typical" plan content: rooms (closed polylines), walls (lines), doors (arcs), fixtures (circles), nodes.</summary>
internal static class Synthetic
{
    public static CadDocument Build(int count, int seed)
    {
        var doc = new CadDocument(LengthUnit.Millimeter);
        var rng = new Random(seed);
        var layers = new List<LayerId> { LayerId.Zero };
        for (var i = 0; i < 4; i++)
        {
            LayerEdits.Create(doc, "L" + i.ToString(CultureInfo.InvariantCulture), out var id, makeCurrent: false);
            layers.Add(id);
        }

        // ~10 entities per 1000 x 1000 cell keeps density constant across sizes.
        var cells = (int)Math.Ceiling(Math.Sqrt(count / 10.0));
        using var tx = doc.BeginTransaction("bench");
        for (var i = 0; i < count; i++)
        {
            var cx = (i / 10 % cells) * 1000.0;
            var cy = (i / 10 / cells) * 1000.0;
            var o = new Point2(cx + (rng.NextDouble() * 800), cy + (rng.NextDouble() * 800));
            var layer = layers[rng.Next(layers.Count)];
            var id = EntityId.New();
            var kind = rng.Next(100);
            Entity e = kind switch
            {
                < 55 => new LineEntity(id, layer, o, o + new Vector2((rng.NextDouble() * 400) - 200, (rng.NextDouble() * 400) - 200)),
                < 70 => new PolylineEntity(id, layer,
                    [new(o), new(o + new Vector2(150, 0)), new(o + new Vector2(150, 100), 0.4), new(o + new Vector2(0, 100))], true),
                < 80 => ArcEntity.Create(id, layer, new Arc2(o, 20 + (rng.NextDouble() * 80), rng.NextDouble() * Angles.TwoPi, Math.PI / 2)),
                < 95 => new CircleEntity(id, layer, o, 5 + (rng.NextDouble() * 50)),
                _ => new PointEntity(id, layer, o),
            };
            tx.Add(e);
        }

        tx.Commit();
        return doc;
    }

    public static Bounds2 Bounds(this DrawingState state)
    {
        var b = Bounds2.Empty;
        foreach (var e in state.Entities.Values)
        {
            b = b.Union(e.Bounds);
        }

        return b;
    }
}
