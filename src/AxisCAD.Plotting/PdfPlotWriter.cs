using System.Globalization;
using System.IO.Compression;
using System.Text;
using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Plotting;

/// <summary>
/// Minimal vector PDF 1.4 writer (D-030): one page per plan, page size in points (72 per inch, so
/// pt = mm × 72 / 25.4), content drawn in millimetres under a single scaling matrix, Flate-compressed content
/// streams, no fonts (text is already stroke paths). Gradient fills are PDF shadings and attached images are image
/// objects (D-050, D-051); nothing else is rasterised. Output is deterministic: no dates or random identifiers.
/// </summary>
public sealed class PdfPlotWriter : IPlotTarget
{
    /// <summary>PDF points per millimetre.</summary>
    public const double PointsPerMm = 72 / 25.4;

    private readonly List<(double W, double H, byte[] Content, List<Resource> Resources)> _pages = [];
    private List<Resource> _resources = [];
    private readonly Dictionary<PlotRaster, string> _images = new(ReferenceEqualityComparer.Instance);
    private StringBuilder? _content;
    private double _width;
    private double _height;
    private PlotColor? _stroke;
    private PlotColor? _fill;
    private double _lineWidth = -1;
    private int _clipDepth;

    /// <summary>Writes the plans as a multi-page PDF.</summary>
    public static byte[] Write(IEnumerable<PlotPlan> plans, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plans);
        var writer = new PdfPlotWriter();
        foreach (var plan in plans)
        {
            PlotRenderer.Render(plan, writer, cancellationToken);
        }

        return writer.ToBytes();
    }

    public int PageCount => _pages.Count;

    public void BeginPage(double widthMm, double heightMm)
    {
        if (_content is not null)
        {
            throw new InvalidOperationException("The previous page was not ended.");
        }

        _width = widthMm;
        _height = heightMm;
        _content = new StringBuilder();
        _resources = [];
        _images.Clear();
        _stroke = null;
        _fill = null;
        _lineWidth = -1;
        _clipDepth = 0;

        // Millimetres → points once for the whole page; round caps and joins so zero-length strokes print as dots.
        _content.Append(Num(PointsPerMm, 12)).Append(" 0 0 ").Append(Num(PointsPerMm, 12)).Append(" 0 0 cm\n1 J 1 j\n");
    }

    public void PushClip(Bounds2 clipMm)
    {
        var c = Content;
        c.Append("q\n");
        _clipDepth++;
        c.Append(Num(clipMm.MinX)).Append(' ').Append(Num(clipMm.MinY)).Append(' ')
            .Append(Num(clipMm.Width)).Append(' ').Append(Num(clipMm.Height)).Append(" re W n\n");
    }

    public void PopClip()
    {
        if (_clipDepth == 0)
        {
            throw new InvalidOperationException("No clip to restore.");
        }

        Content.Append("Q\n");
        _clipDepth--;

        // Q restores the graphics state, so colour and width must be set again.
        _stroke = null;
        _fill = null;
        _lineWidth = -1;
    }

    public void Stroke(IReadOnlyList<PlotFigure> figures, PlotColor color, double widthMm)
    {
        ArgumentNullException.ThrowIfNull(figures);
        var c = Content;
        if (_stroke != color)
        {
            c.Append(Num(color.R / 255.0)).Append(' ').Append(Num(color.G / 255.0)).Append(' ').Append(Num(color.B / 255.0)).Append(" RG\n");
            _stroke = color;
        }

        if (!widthMm.Equals(_lineWidth))
        {
            c.Append(Num(widthMm)).Append(" w\n");
            _lineWidth = widthMm;
        }

        AppendFigures(c, figures);
        c.Append("S\n");
    }

    public void Fill(IReadOnlyList<PlotFigure> figures, PlotColor color)
    {
        ArgumentNullException.ThrowIfNull(figures);
        if (figures.Count == 0)
        {
            return;
        }

        var c = Content;
        if (_fill != color)
        {
            c.Append(Num(color.R / 255.0)).Append(' ').Append(Num(color.G / 255.0)).Append(' ').Append(Num(color.B / 255.0)).Append(" rg\n");
            _fill = color;
        }

        AppendFigures(c, figures);
        c.Append("f*\n");
    }

    public void FillGradient(IReadOnlyList<PlotFigure> figures, PlotGradient gradient)
    {
        ArgumentNullException.ThrowIfNull(figures);
        ArgumentNullException.ThrowIfNull(gradient);
        if (figures.Count == 0)
        {
            return;
        }

        var name = string.Create(CultureInfo.InvariantCulture, $"Sh{_resources.Count}");
        _resources.Add(new Resource(name, "Shading", [new PdfObject(Shading(gradient), null)]));
        var c = Content;
        c.Append("q\n");
        AppendFigures(c, figures);
        c.Append("W* n\n/").Append(name).Append(" sh\nQ\n");
    }

    /// <summary>An axial (linear, cylinder) or radial shading between the two inks; a cylinder blends out and back.</summary>
    private static string Shading(PlotGradient g)
    {
        static string Rgb(PlotColor c) => $"{Num(c.R / 255.0)} {Num(c.G / 255.0)} {Num(c.B / 255.0)}";
        static string Blend(PlotColor a, PlotColor b) => $"<< /FunctionType 2 /Domain [0 1] /C0 [{Rgb(a)}] /C1 [{Rgb(b)}] /N 1 >>";
        switch (g.Shape)
        {
            case GradientShape.Radial:
                {
                    var r = g.From.DistanceTo(g.To);
                    return $"/ShadingType 3 /ColorSpace /DeviceRGB /Coords [{Num(g.From.X)} {Num(g.From.Y)} 0 {Num(g.From.X)} {Num(g.From.Y)} {Num(r)}] /Function {Blend(g.End, g.Start)} /Extend [true true]";
                }

            case GradientShape.Cylinder:
                return $"/ShadingType 2 /ColorSpace /DeviceRGB /Coords [{Num(g.From.X)} {Num(g.From.Y)} {Num(g.To.X)} {Num(g.To.Y)}] "
                    + $"/Function << /FunctionType 3 /Domain [0 1] /Functions [{Blend(g.Start, g.End)} {Blend(g.End, g.Start)}] /Bounds [0.5] /Encode [0 1 0 1] >> /Extend [true true]";
            default:
                return $"/ShadingType 2 /ColorSpace /DeviceRGB /Coords [{Num(g.From.X)} {Num(g.From.Y)} {Num(g.To.X)} {Num(g.To.Y)}] /Function {Blend(g.Start, g.End)} /Extend [true true]";
        }
    }

    public void DrawImage(PlotRaster image, Point2 origin, Vector2 u, Vector2 v)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (!_images.TryGetValue(image, out var name))
        {
            name = string.Create(CultureInfo.InvariantCulture, $"Im{_resources.Count}");
            _images[image] = name;
            var pixels = image.Rgba.Span;
            var rgb = new byte[image.Width * image.Height * 3];
            var alpha = image.HasAlpha ? new byte[image.Width * image.Height] : null;
            for (int i = 0, j = 0, k = 0; i < pixels.Length; i += 4, j += 3, k++)
            {
                rgb[j] = pixels[i];
                rgb[j + 1] = pixels[i + 1];
                rgb[j + 2] = pixels[i + 2];
                if (alpha is not null)
                {
                    alpha[k] = pixels[i + 3];
                }
            }

            var size = string.Create(CultureInfo.InvariantCulture, $"/Type /XObject /Subtype /Image /Width {image.Width} /Height {image.Height} /BitsPerComponent 8 /Filter /FlateDecode");
            var objects = new List<PdfObject> { new(size + " /ColorSpace /DeviceRGB" + (alpha is null ? string.Empty : " /SMask {NEXT} 0 R"), Deflate(rgb)) };
            if (alpha is not null)
            {
                objects.Add(new PdfObject(size + " /ColorSpace /DeviceGray", Deflate(alpha)));
            }

            _resources.Add(new Resource(name, "XObject", objects));
        }

        // The image's unit square maps to the parallelogram: (1,0) along u, (0,1) along v.
        Content.Append("q\n").Append(Num(u.X)).Append(' ').Append(Num(u.Y)).Append(' ').Append(Num(v.X)).Append(' ').Append(Num(v.Y)).Append(' ')
            .Append(Num(origin.X)).Append(' ').Append(Num(origin.Y)).Append(" cm\n/").Append(name).Append(" Do\nQ\n");
    }

    public void EndPage()
    {
        var c = Content;
        while (_clipDepth > 0)
        {
            c.Append("Q\n");
            _clipDepth--;
        }

        _pages.Add((_width, _height, Encoding.ASCII.GetBytes(c.ToString()), _resources));
        _content = null;
    }

    private sealed record PdfObject(string Dictionary, byte[]? Stream);

    private sealed record Resource(string Name, string Category, List<PdfObject> Objects);

    private StringBuilder Content => _content ?? throw new InvalidOperationException("No page has been started.");

    private static void AppendFigures(StringBuilder c, IReadOnlyList<PlotFigure> figures)
    {
        foreach (var f in figures)
        {
            Pt(c, f.Start).Append(" m\n");
            foreach (var s in f.Segments)
            {
                if (s.IsCurve)
                {
                    Pt(c, s.Control1).Append(' ');
                    Pt(c, s.Control2).Append(' ');
                    Pt(c, s.End).Append(" c\n");
                }
                else
                {
                    Pt(c, s.End).Append(" l\n");
                }
            }

            if (f.Closed)
            {
                c.Append("h\n");
            }
        }
    }

    private static StringBuilder Pt(StringBuilder c, Point2 p) => c.Append(Num(p.X)).Append(' ').Append(Num(p.Y));

    /// <summary>Invariant decimal without exponent; by default at most 6 decimals (1 nm for millimetres).</summary>
    private static string Num(double v, int decimals = 6)
    {
        if (!double.IsFinite(v))
        {
            throw new InvalidOperationException("A plot coordinate is not finite.");
        }

        var s = v.ToString(decimals == 6 ? "0.######" : "0." + new string('#', decimals), CultureInfo.InvariantCulture);
        return s == "-0" ? "0" : s;
    }

    public byte[] ToBytes()
    {
        if (_content is not null)
        {
            throw new InvalidOperationException("The last page was not ended.");
        }

        if (_pages.Count == 0)
        {
            throw new InvalidOperationException("There are no pages to write.");
        }

        using var ms = new MemoryStream();
        var offsets = new List<long>();
        void Raw(string s) => ms.Write(Encoding.ASCII.GetBytes(s));
        void BeginObject(int number)
        {
            while (offsets.Count < number)
            {
                offsets.Add(0);
            }

            offsets[number - 1] = ms.Position;
            Raw(string.Create(CultureInfo.InvariantCulture, $"{number} 0 obj\n"));
        }

        // Header with a binary comment so transfer tools treat the file as binary.
        Raw("%PDF-1.4\n");
        ms.Write([(byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n']);

        // Objects: 1 catalog, 2 page tree, 3 info, then per page: page, content, and the page's shadings and images.
        var pageNumbers = new int[_pages.Count];
        var resourceNumbers = new List<int[]>();
        var nextNumber = 4;
        for (var i = 0; i < _pages.Count; i++)
        {
            pageNumbers[i] = nextNumber;
            nextNumber += 2;
            var numbers = new int[_pages[i].Resources.Count];
            for (var r = 0; r < numbers.Length; r++)
            {
                numbers[r] = nextNumber;
                nextNumber += _pages[i].Resources[r].Objects.Count;
            }

            resourceNumbers.Add(numbers);
        }

        var kids = string.Join(' ', pageNumbers.Select(n => string.Create(CultureInfo.InvariantCulture, $"{n} 0 R")));
        BeginObject(1);
        Raw("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        BeginObject(2);
        Raw(string.Create(CultureInfo.InvariantCulture, $"<< /Type /Pages /Kids [{kids}] /Count {_pages.Count} >>\nendobj\n"));
        BeginObject(3);
        Raw("<< /Producer (AxisCAD) /Creator (AxisCAD plot) >>\nendobj\n");
        for (var i = 0; i < _pages.Count; i++)
        {
            var (w, h, content, resources) = _pages[i];
            var pageNo = pageNumbers[i];
            var dict = new StringBuilder();
            foreach (var category in new[] { "Shading", "XObject" })
            {
                var entries = resources.Select((r, k) => (r, k)).Where(x => x.r.Category == category).ToList();
                if (entries.Count > 0)
                {
                    dict.Append('/').Append(category).Append(" <<");
                    foreach (var (r, k) in entries)
                    {
                        dict.Append(CultureInfo.InvariantCulture, $" /{r.Name} {resourceNumbers[i][k]} 0 R");
                    }

                    dict.Append(" >> ");
                }
            }

            BeginObject(pageNo);
            Raw(string.Create(CultureInfo.InvariantCulture,
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Num(w * PointsPerMm)} {Num(h * PointsPerMm)}] /Resources << {dict}>> /Contents {pageNo + 1} 0 R >>\nendobj\n"));
            var packed = Deflate(content);
            BeginObject(pageNo + 1);
            Raw(string.Create(CultureInfo.InvariantCulture, $"<< /Length {packed.Length} /Filter /FlateDecode >>\nstream\n"));
            ms.Write(packed);
            Raw("\nendstream\nendobj\n");
            for (var r = 0; r < resources.Count; r++)
            {
                var first = resourceNumbers[i][r];
                for (var o = 0; o < resources[r].Objects.Count; o++)
                {
                    var obj = resources[r].Objects[o];
                    var body = obj.Dictionary.Replace("{NEXT}", (first + o + 1).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
                    BeginObject(first + o);
                    if (obj.Stream is null)
                    {
                        Raw("<< " + body + " >>\nendobj\n");
                    }
                    else
                    {
                        Raw(string.Create(CultureInfo.InvariantCulture, $"<< {body} /Length {obj.Stream.Length} >>\nstream\n"));
                        ms.Write(obj.Stream);
                        Raw("\nendstream\nendobj\n");
                    }
                }
            }
        }

        var xref = ms.Position;
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets)
        {
            sb.Append(o.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        }

        sb.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R /Info 3 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        Raw(sb.ToString());
        return ms.ToArray();
    }

    private static byte[] Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var z = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write(data);
        }

        return output.ToArray();
    }
}
