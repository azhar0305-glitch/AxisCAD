using System.Collections.Frozen;
using System.Globalization;
using AxisCAD.Geometry;

namespace AxisCAD.Model;

/// <summary>One glyph: polylines in font units (cap height 6, baseline 0) and its ink width.</summary>
public sealed record Glyph(double Width, IReadOnlyList<Point2[]> Strokes);

/// <summary>
/// "AxisCAD Simplex": an original single-stroke font designed for this project (docs/DECISIONS.md D-022).
/// Glyphs are written as polylines on a grid with cap height 6, x-height 4 and descender −2. Inside a stroke,
/// <c>(cx,cy,rx,ry,a0,a1)</c> or <c>(cx,cy,r,a0,a1)</c> appends an elliptical arc from angle a0 to a1 in degrees
/// (a1 &lt; a0 runs clockwise). Characters without a glyph are drawn as <see cref="Missing"/>.
/// </summary>
public static class StrokeFont
{
    public const string Name = "AxisCAD Simplex";

    /// <summary>Cap height in font units; text height maps to this.</summary>
    public const double CapHeight = 6;

    public const double Descender = -2;

    /// <summary>Gap between glyphs, font units.</summary>
    public const double Spacing = 1.4;

    public const double SpaceAdvance = 3.4;

    /// <summary>Baseline-to-baseline distance for multi-line text, font units (5/3 of the cap height).</summary>
    public const double LineSpacing = 10;

    private const double ArcStepDegrees = 10;

    private static readonly FrozenDictionary<char, Glyph> Glyphs = Build();

    /// <summary>Substitute for characters the font does not contain: a box with a diagonal.</summary>
    public static Glyph Missing { get; } = Parse(3.5, "0,0 3.5,0 3.5,6 0,6 0,0 3.5,6");

    public static bool Contains(char c) => c == ' ' || Glyphs.ContainsKey(c);

    public static Glyph? Find(char c) => Glyphs.GetValueOrDefault(c);

    private static FrozenDictionary<char, Glyph> Build()
    {
        var d = new Dictionary<char, Glyph>
        {
            ['A'] = Parse(4, "0,0 2,6 4,0; 0.67,2 3.33,2"),
            ['B'] = Parse(4.2, "0,3 0,6 2.5,6 (2.5,4.5,1.5,90,-90) 0,3; 0,3 0,0 2.7,0 (2.7,1.5,1.5,-90,90) 0,3"),
            ['C'] = Parse(4.5, "(2.25,3,2.25,3,48,312)"),
            ['D'] = Parse(4, "0,0 0,6 1.5,6 (1.5,3,2.5,3,90,-90) 0,0"),
            ['E'] = Parse(4, "4,6 0,6 0,0 4,0; 0,3 3,3"),
            ['F'] = Parse(4, "4,6 0,6 0,0; 0,3 3,3"),
            ['G'] = Parse(4.5, "(2.25,3,2.25,3,48,360) 2.6,3"),
            ['H'] = Parse(4, "0,0 0,6; 4,0 4,6; 0,3 4,3"),
            ['I'] = Parse(1, "0.5,0 0.5,6"),
            ['J'] = Parse(3, "3,6 3,1.5 (1.5,1.5,1.5,0,-180)"),
            ['K'] = Parse(4, "0,0 0,6; 4,6 0,2; 1.4,3.4 4,0"),
            ['L'] = Parse(3.5, "0,6 0,0 3.5,0"),
            ['M'] = Parse(5, "0,0 0,6 2.5,2 5,6 5,0"),
            ['N'] = Parse(4, "0,0 0,6 4,0 4,6"),
            ['O'] = Parse(4.5, "(2.25,3,2.25,3,0,360)"),
            ['P'] = Parse(4, "0,0 0,6 2.5,6 (2.5,4.5,1.5,90,-90) 0,3"),
            ['Q'] = Parse(4.5, "(2.25,3,2.25,3,0,360); 2.75,1.25 4.5,-0.25"),
            ['R'] = Parse(4, "0,0 0,6 2.5,6 (2.5,4.5,1.5,90,-90) 0,3; 2.2,3 4,0"),
            ['S'] = Parse(4, "(2,4.5,1.9,1.5,20,270) (2,1.5,2,1.5,90,-160)"),
            ['T'] = Parse(4, "0,6 4,6; 2,6 2,0"),
            ['U'] = Parse(4, "0,6 0,2 (2,2,2,180,360) 4,6"),
            ['V'] = Parse(4, "0,6 2,0 4,6"),
            ['W'] = Parse(5, "0,6 1.25,0 2.5,4.5 3.75,0 5,6"),
            ['X'] = Parse(4, "0,0 4,6; 0,6 4,0"),
            ['Y'] = Parse(4, "0,6 2,3 4,6; 2,3 2,0"),
            ['Z'] = Parse(4, "0,6 4,6 0,0 4,0"),

            ['a'] = Parse(3.6, "(1.8,2,1.8,2,0,360); 3.6,4 3.6,0"),
            ['b'] = Parse(3.6, "0,6 0,0; (1.8,2,1.8,2,0,360)"),
            ['c'] = Parse(3.4, "(1.8,2,1.8,2,45,315)"),
            ['d'] = Parse(3.6, "3.6,6 3.6,0; (1.8,2,1.8,2,0,360)"),
            ['e'] = Parse(3.6, "0,2 3.6,2 (1.8,2,1.8,2,0,315)"),
            ['f'] = Parse(3, "3.2,5.6 (2.2,5,1,40,180) 1.2,0; 0,4 2.6,4"),
            ['g'] = Parse(3.6, "(1.8,2,1.8,2,0,360); 3.6,4 3.6,-0.5 (1.8,-0.5,1.8,1.5,0,-180)"),
            ['h'] = Parse(3.6, "0,6 0,0; 0,2.5 (1.8,2.5,1.8,1.5,180,0) 3.6,0"),
            ['i'] = Parse(1, "0.5,0 0.5,4; 0.5,5.4 0.5,5.7"),
            ['j'] = Parse(1.5, "1.5,4 1.5,-0.8 (0.5,-0.8,1,1.2,0,-150); 1.5,5.4 1.5,5.7"),
            ['k'] = Parse(3.4, "0,6 0,0; 3.2,4 0,1.4; 1.2,2.375 3.4,0"),
            ['l'] = Parse(1, "0.5,6 0.5,0"),
            ['m'] = Parse(5.2, "0,0 0,4; 0,2.8 (1.3,2.8,1.3,1.2,180,0) 2.6,0; 2.6,2.8 (3.9,2.8,1.3,1.2,180,0) 5.2,0"),
            ['n'] = Parse(3.6, "0,0 0,4; 0,2.5 (1.8,2.5,1.8,1.5,180,0) 3.6,0"),
            ['o'] = Parse(3.6, "(1.8,2,1.8,2,0,360)"),
            ['p'] = Parse(3.6, "0,4 0,-2; (1.8,2,1.8,2,0,360)"),
            ['q'] = Parse(3.6, "3.6,4 3.6,-2; (1.8,2,1.8,2,0,360)"),
            ['r'] = Parse(3, "0,0 0,4; 0,2.5 (1.8,2.5,1.8,1.5,180,60)"),
            ['s'] = Parse(3.2, "(1.6,3,1.5,1,10,270) (1.6,1,1.6,1,90,-170)"),
            ['t'] = Parse(2.8, "1.2,5.4 1.2,1 (2.2,1,1,180,300); 0,4 2.6,4"),
            ['u'] = Parse(3.6, "0,4 0,1.5 (1.8,1.5,1.8,1.5,180,360); 3.6,4 3.6,0"),
            ['v'] = Parse(3.6, "0,4 1.8,0 3.6,4"),
            ['w'] = Parse(4.6, "0,4 1.1,0 2.3,3.2 3.5,0 4.6,4"),
            ['x'] = Parse(3.4, "0,4 3.4,0; 0,0 3.4,4"),
            ['y'] = Parse(3.6, "0,4 1.8,0; 3.6,4 1,-2"),
            ['z'] = Parse(3.4, "0,4 3.4,4 0,0 3.4,0"),

            ['0'] = Parse(4, "(2,3,2,3,0,360)"),
            ['1'] = Parse(4, "1,4.8 2.2,6 2.2,0; 1,0 3.4,0"),
            ['2'] = Parse(4, "(2,4.2,1.8,155,-35) 0,0 4,0"),
            ['3'] = Parse(4, "(2,4.5,1.7,1.5,150,-90) (2,1.5,1.9,1.5,90,-150)"),
            ['4'] = Parse(4, "3,0 3,6 0,1.8 4,1.8"),
            ['5'] = Parse(4, "3.8,6 0.5,6 0.3,3.1 (2,1.8,1.9,1.8,140,-150)"),
            ['6'] = Parse(4, "(2.2,3,2.2,3,60,180) (2,1.8,2,1.8,180,540)"),
            ['7'] = Parse(4, "0,6 4,6 1.2,0"),
            ['8'] = Parse(4, "(2,4.5,1.6,1.5,-90,270); (2,1.5,2,1.5,90,450)"),
            ['9'] = Parse(4, "(2,4.2,2,1.8,0,360); 4,4.2 (1.8,3,2.2,3,0,-120)"),

            ['.'] = Parse(1, "0.5,0 0.5,0.3"),
            [','] = Parse(1, "0.6,0.3 0.6,0 0,-1"),
            [':'] = Parse(1, "0.5,0 0.5,0.3; 0.5,3.7 0.5,4"),
            [';'] = Parse(1, "0.6,3.7 0.6,4; 0.6,0.3 0.6,0 0,-1"),
            ['!'] = Parse(1, "0.5,6 0.5,1.8; 0.5,0 0.5,0.3"),
            ['?'] = Parse(3.6, "(1.8,4.3,1.8,1.7,160,-60) 1.8,1.8; 1.8,0 1.8,0.3"),
            ['\''] = Parse(1, "0.5,6 0.5,4.5"),
            ['"'] = Parse(1.8, "0.3,6 0.3,4.5; 1.5,6 1.5,4.5"),
            ['`'] = Parse(1, "0,6 0.8,5"),
            ['-'] = Parse(3, "0,2.5 3,2.5"),
            ['+'] = Parse(4, "0,2.5 4,2.5; 2,0.5 2,4.5"),
            ['='] = Parse(4, "0,1.8 4,1.8; 0,3.4 4,3.4"),
            ['_'] = Parse(4, "0,-0.8 4,-0.8"),
            ['/'] = Parse(3, "0,0 3,6"),
            ['\\'] = Parse(3, "0,6 3,0"),
            ['|'] = Parse(1, "0.5,6.5 0.5,-1"),
            ['('] = Parse(1.2, "(2.4,3,2.4,4,135,225)"),
            [')'] = Parse(1.2, "(-1.2,3,2.4,4,45,-45)"),
            ['['] = Parse(1.2, "1.2,6.5 0,6.5 0,-0.5 1.2,-0.5"),
            [']'] = Parse(1.2, "0,6.5 1.2,6.5 1.2,-0.5 0,-0.5"),
            ['{'] = Parse(1.5, "1.5,6.5 0.9,6.2 0.8,3.6 0,3 0.8,2.4 0.9,-0.2 1.5,-0.5"),
            ['}'] = Parse(1.5, "0,6.5 0.6,6.2 0.7,3.6 1.5,3 0.7,2.4 0.6,-0.2 0,-0.5"),
            ['<'] = Parse(4, "4,5 0,2.5 4,0"),
            ['>'] = Parse(4, "0,5 4,2.5 0,0"),
            ['*'] = Parse(4, "2,1.5 2,4.5; 0.7,2.25 3.3,3.75; 0.7,3.75 3.3,2.25"),
            ['#'] = Parse(4.8, "1.2,0 1.8,6; 2.8,0 3.4,6; 0,2 4.5,2; 0.3,4 4.8,4"),
            ['%'] = Parse(4, "0,0 4,6; (0.9,5,0.9,1,0,360); (3.1,1,0.9,1,0,360)"),
            ['&'] = Parse(4.2, "4.2,0 1.2,3.7 1.2,5.3 1.9,6 2.6,5.3 2.6,4.6 0.3,2.2 0.3,0.8 1.1,0 2.3,0 3.6,1.6"),
            ['@'] = Parse(4.8, "(2.4,3,1,1.2,0,360); 3.4,4.2 3.4,2 4.6,2 (2.4,3,2.4,3,10,330)"),
            ['$'] = Parse(4, "(2,4.5,1.9,1.5,20,270) (2,1.5,2,1.5,90,-160); 2,6.6 2,-0.6"),
            ['^'] = Parse(4, "0.5,4.5 2,6 3.5,4.5"),
            ['~'] = Parse(4, "0,2.5 1,3.2 2,2.6 3,2 4,2.7"),

            ['°'] = Parse(1.6, "(0.8,5.2,0.8,0,360)"),                          // degree
            ['±'] = Parse(4, "0,3 4,3; 2,1 2,5; 0,0 4,0"),                        // plus-minus
            ['×'] = Parse(4, "0.5,0.5 3.5,4.5; 0.5,4.5 3.5,0.5"),                 // multiplication
            ['Ø'] = Parse(4.5, "(2.25,3,2.25,3,0,360); 0,-0.3 4.5,6.3"),          // Ø
            ['⌀'] = Parse(4.5, "(2.25,3,2.25,3,0,360); 0,-0.3 4.5,6.3"),          // diameter sign
            ['∅'] = Parse(4.5, "(2.25,3,2.25,3,0,360); 0,-0.3 4.5,6.3"),          // empty set (used as diameter)
            ['⌒'] = Parse(4.5, "(2.25,4,2.25,2,180,0)"),                          // arc (arc length dimensions)
            ['²'] = Parse(2.4, "(1.2,5.3,1.1,0.9,155,-35) 0,3.6 2.4,3.6"),        // superscript two
            ['³'] = Parse(2.4, "(1.2,5.4,1,0.8,150,-90) (1.2,4.2,1.1,0.6,90,-150)"), // superscript three
        };
        return d.ToFrozenDictionary();
    }

    private static Glyph Parse(double width, string definition)
    {
        var strokes = new List<Point2[]>();
        foreach (var strokeText in definition.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var points = new List<Point2>();
            var i = 0;
            while (i < strokeText.Length)
            {
                if (char.IsWhiteSpace(strokeText[i]))
                {
                    i++;
                    continue;
                }

                if (strokeText[i] == '(')
                {
                    var close = strokeText.IndexOf(')', i);
                    AppendArc(points, Numbers(strokeText[(i + 1)..close]));
                    i = close + 1;
                    continue;
                }

                var end = strokeText.IndexOf(' ', i);
                end = end < 0 ? strokeText.Length : end;
                var xy = Numbers(strokeText[i..end]);
                points.Add(new Point2(xy[0], xy[1]));
                i = end;
            }

            strokes.Add([.. points]);
        }

        return new Glyph(width, strokes);
    }

    private static double[] Numbers(string text) =>
        [.. text.Split(',').Select(s => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture))];

    private static void AppendArc(List<Point2> points, double[] a)
    {
        var (cx, cy, rx, ry, a0, a1) = a.Length == 5 ? (a[0], a[1], a[2], a[2], a[3], a[4]) : (a[0], a[1], a[2], a[3], a[4], a[5]);
        var n = Math.Max(1, (int)Math.Ceiling(Math.Abs(a1 - a0) / ArcStepDegrees));
        for (var k = 0; k <= n; k++)
        {
            var t = Angles.DegreesToRadians(a0 + ((a1 - a0) * k / n));
            var p = new Point2(cx + (rx * Math.Cos(t)), cy + (ry * Math.Sin(t)));
            if (points.Count == 0 || points[^1].DistanceTo(p) > 1e-9)
            {
                points.Add(p);
            }
        }
    }
}
