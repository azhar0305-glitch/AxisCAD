using AxisCAD.Geometry;

namespace AxisCAD.Model;

public enum TextHAlign
{
    Left,
    Center,
    Right,
}

public enum TextVAlign
{
    /// <summary>The first line's baseline passes through the insertion point.</summary>
    Baseline,

    /// <summary>The descender line of the last line passes through the insertion point.</summary>
    Bottom,

    /// <summary>Halfway between the first line's cap height and the last line's baseline.</summary>
    Middle,

    /// <summary>The first line's cap height passes through the insertion point.</summary>
    Top,
}

/// <summary>
/// Text laid out with <see cref="StrokeFont"/> in local coordinates: insertion point at the origin, reading
/// direction +X, before rotation. <see cref="Box"/> is the alignment frame (cap height to descender); the
/// strokes may extend slightly beyond it (accents, brackets).
/// </summary>
public sealed class TextLayout
{
    private TextLayout(IReadOnlyList<Point2[]> strokes, Bounds2 box, IReadOnlyList<string> lines, int missing)
    {
        Strokes = strokes;
        Box = box;
        Lines = lines;
        MissingGlyphs = missing;
    }

    public IReadOnlyList<Point2[]> Strokes { get; }

    public Bounds2 Box { get; }

    /// <summary>The displayed lines after explicit breaks and wrapping.</summary>
    public IReadOnlyList<string> Lines { get; }

    /// <summary>Characters drawn with the substitute glyph.</summary>
    public int MissingGlyphs { get; }

    public static TextLayout Create(string content, double height, double widthFactor, double obliqueAngle,
        double wrapWidth, TextHAlign hAlign, TextVAlign vAlign)
    {
        ArgumentNullException.ThrowIfNull(content);
        var s = height / StrokeFont.CapHeight;
        var sx = s * widthFactor;
        var shear = Math.Tan(obliqueAngle);
        var lines = Wrap(content, sx, wrapWidth);
        var lineStep = StrokeFont.LineSpacing * s;

        var top = StrokeFont.CapHeight * s;
        var lastBaseline = -(lines.Count - 1) * lineStep;
        var dy = vAlign switch
        {
            TextVAlign.Top => -top,
            TextVAlign.Middle => -(top + lastBaseline) / 2,
            TextVAlign.Bottom => -(lastBaseline + (StrokeFont.Descender * s)),
            _ => 0,
        };

        var strokes = new List<Point2[]>();
        var minX = double.PositiveInfinity;
        var maxX = double.NegativeInfinity;
        var missing = 0;
        for (var li = 0; li < lines.Count; li++)
        {
            var line = lines[li];
            var width = MeasureFontUnits(line) * sx;
            var x0 = hAlign switch
            {
                TextHAlign.Center => -width / 2,
                TextHAlign.Right => -width,
                _ => 0,
            };
            minX = Math.Min(minX, x0);
            maxX = Math.Max(maxX, x0 + width);
            var baseline = (-li * lineStep) + dy;
            var pen = 0.0;
            foreach (var c in line)
            {
                if (c == ' ')
                {
                    pen += StrokeFont.SpaceAdvance + StrokeFont.Spacing;
                    continue;
                }

                var glyph = StrokeFont.Find(c);
                if (glyph is null)
                {
                    glyph = StrokeFont.Missing;
                    missing++;
                }

                foreach (var stroke in glyph.Strokes)
                {
                    var pts = new Point2[stroke.Length];
                    for (var k = 0; k < stroke.Length; k++)
                    {
                        var gx = (pen + stroke[k].X) * sx;
                        var gy = stroke[k].Y * s;
                        pts[k] = new Point2(x0 + gx + (gy * shear), baseline + gy);
                    }

                    strokes.Add(pts);
                }

                pen += glyph.Width + StrokeFont.Spacing;
            }
        }

        var box = new Bounds2(minX, lastBaseline + (StrokeFont.Descender * s) + dy, maxX, top + dy);
        return new TextLayout(strokes, box, lines, missing);
    }

    /// <summary>Width of one line in font units (no trailing gap).</summary>
    public static double MeasureFontUnits(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var w = 0.0;
        foreach (var c in line)
        {
            w += (c == ' ' ? StrokeFont.SpaceAdvance : (StrokeFont.Find(c) ?? StrokeFont.Missing).Width) + StrokeFont.Spacing;
        }

        return line.Length == 0 ? 0 : w - StrokeFont.Spacing;
    }

    /// <summary>Number of characters in <paramref name="content"/> the font does not contain (line breaks excluded).</summary>
    public static int CountMissing(string content) => content.Count(c => c != '\n' && !StrokeFont.Contains(c));

    private static List<string> Wrap(string content, double sx, double wrapWidth)
    {
        var result = new List<string>();
        foreach (var paragraph in content.Split('\n'))
        {
            if (!(wrapWidth > 0) || MeasureFontUnits(paragraph) * sx <= wrapWidth)
            {
                result.Add(paragraph);
                continue;
            }

            // Greedy fill by words; a word longer than the width stays whole on its own line.
            var current = string.Empty;
            foreach (var word in paragraph.Split(' '))
            {
                var candidate = current.Length == 0 ? word : current + " " + word;
                if (current.Length > 0 && MeasureFontUnits(candidate) * sx > wrapWidth)
                {
                    result.Add(current);
                    current = word;
                }
                else
                {
                    current = candidate;
                }
            }

            result.Add(current);
        }

        return result;
    }
}
