using System.Globalization;
using AxisCAD.Geometry;
using AxisCAD.Model;
using SkiaSharp;

namespace AxisCAD.Rendering;

/// <summary>One constraint marker on screen: its kind at a screen position (DIPs, top-left of its box).</summary>
public readonly record struct ConstraintMarkerPlacement(ConstraintKind Kind, double X, double Y);

/// <summary>A dimensional constraint label on screen and the screen points its leader lines go to.</summary>
public sealed record ConstraintLabelPlacement(string Text, double X, double Y, IReadOnlyList<(double X, double Y)> Targets);

/// <summary>
/// Screen-size constraint markers beside the parts they hold, and "name = value" labels for dimensional constraints
/// (D-054). Only on screen: plotting and export never draw them.
/// </summary>
public static class ConstraintOverlay
{
    /// <summary>Size of a marker box, in DIPs.</summary>
    public const float MarkerSize = 12;

    /// <summary>Label text height, in DIPs.</summary>
    public const double LabelHeight = 9;

    /// <summary>At most this many constraints are drawn in one frame, so a huge drawing stays responsive.</summary>
    public const int MaxDrawn = 2000;

    /// <summary>Where markers and labels go for the constraints visible in the frame's active space.</summary>
    public static (IReadOnlyList<ConstraintMarkerPlacement> Markers, IReadOnlyList<ConstraintLabelPlacement> Labels) Layout(RenderFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var state = frame.State;
        var markers = new List<ConstraintMarkerPlacement>();
        var labels = new List<ConstraintLabelPlacement>();
        var space = state.ActiveLayout?.Id;
        var slots = new Dictionary<(long, long), int>();
        var visible = frame.View.VisibleWorld;
        foreach (var c in state.Constraints.Take(MaxDrawn))
        {
            var entities = c.Refs.Select(r => state.Entities.GetValueOrDefault(r.Entity)).ToArray();
            if (entities.Any(e => e is null || state.FindLayer(e.LayerId) is not { IsDisplayed: true }) || c.Refs.Any(r => state.SpaceOf(r.Entity) != space))
            {
                continue;
            }

            var anchors = c.Refs.Select((r, i) => ConstraintGeometry.AnchorOf(entities[i]!, r)).ToArray();
            if (c.IsDimensional)
            {
                if (!visible.Contains(c.Location) && !anchors.Any(visible.Contains))
                {
                    continue;
                }

                var value = frame.FormatConstraintValue?.Invoke(c.Value, c.Kind == ConstraintKind.Angle)
                    ?? (c.Kind == ConstraintKind.Angle
                        ? Angles.RadiansToDegrees(c.Value).ToString("0.##", CultureInfo.InvariantCulture) + "°"
                        : c.Value.ToString("0.####", CultureInfo.InvariantCulture));
                var prefix = c.Kind switch
                {
                    ConstraintKind.Radius => "R ",
                    ConstraintKind.Diameter => "Ø ",
                    _ => string.Empty,
                };
                var at = frame.View.WorldToScreen(c.Location);
                labels.Add(new ConstraintLabelPlacement($"{prefix}{c.Name} = {value}", at.X, at.Y,
                    [.. anchors.Select(a => frame.View.WorldToScreen(a)).Select(p => (p.X, p.Y))]));
                continue;
            }

            foreach (var anchor in anchors.Distinct())
            {
                if (!visible.Contains(anchor))
                {
                    continue;
                }

                // Markers at one place line up side by side instead of covering each other.
                var s = frame.View.WorldToScreen(anchor);
                var key = ((long)Math.Round(s.X / 4), (long)Math.Round(s.Y / 4));
                var slot = slots.GetValueOrDefault(key);
                slots[key] = slot + 1;
                markers.Add(new ConstraintMarkerPlacement(c.Kind, s.X + 6 + (slot * (MarkerSize + 2)), s.Y + 6));
            }
        }

        return (markers, labels);
    }

    internal static void Draw(SKCanvas canvas, RenderFrame frame, SKPaint stroke, SKPathEffect dash)
    {
        if (frame.State.Constraints.IsEmpty)
        {
            return;
        }

        var (markers, labels) = Layout(frame);
        var color = frame.Theme.Constraint;
        stroke.StrokeWidth = 1;
        using var box = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true, Color = frame.Theme.Background.WithAlpha(0xD0) };
        foreach (var m in markers)
        {
            var rect = SKRect.Create(Crisp(m.X), Crisp(m.Y), MarkerSize, MarkerSize);
            canvas.DrawRect(rect, box);
            stroke.Color = color.WithAlpha(0x90);
            canvas.DrawRect(rect, stroke);
            stroke.Color = color;
            DrawGlyph(canvas, m.Kind, rect, stroke);
        }

        foreach (var label in labels)
        {
            stroke.Color = color.WithAlpha(0x90);
            stroke.PathEffect = dash;
            foreach (var (x, y) in label.Targets)
            {
                canvas.DrawLine((float)label.X, (float)label.Y, (float)x, (float)y, stroke);
            }

            stroke.PathEffect = null;
            var text = TextLayout.Create(label.Text, LabelHeight, 1, 0, 0, TextHAlign.Center, TextVAlign.Middle);
            var w = (float)(text.Box.Width + 6);
            var h = (float)(text.Box.Height + 4);
            var frameRect = SKRect.Create(Crisp(label.X - (w / 2)), Crisp(label.Y - (h / 2)), MathF.Round(w), MathF.Round(h));
            canvas.DrawRect(frameRect, box);
            stroke.Color = color;
            canvas.DrawRect(frameRect, stroke);
            foreach (var s in text.Strokes)
            {
                for (var i = 1; i < s.Length; i++)
                {
                    // Local text Y is up; screen Y is down.
                    canvas.DrawLine((float)(label.X + s[i - 1].X), (float)(label.Y - s[i - 1].Y), (float)(label.X + s[i].X), (float)(label.Y - s[i].Y), stroke);
                }
            }
        }
    }

    /// <summary>A 1-DIP line on a pixel centre stays one pixel wide instead of blurring over two.</summary>
    private static float Crisp(double v) => MathF.Floor((float)v) + 0.5f;

    /// <summary>A small drawing of the constraint inside its box (original simple glyphs).</summary>
    private static void DrawGlyph(SKCanvas canvas, ConstraintKind kind, SKRect r, SKPaint p)
    {
        float X(double f) => r.Left + (float)(f * r.Width);
        float Y(double f) => r.Top + (float)(f * r.Height);
        void L(double x0, double y0, double x1, double y1) => canvas.DrawLine(X(x0), Y(y0), X(x1), Y(y1), p);
        void O(double x, double y, double radius) => canvas.DrawCircle(X(x), Y(y), (float)(radius * r.Width), p);
        switch (kind)
        {
            case ConstraintKind.Horizontal:
                L(0.2, 0.5, 0.8, 0.5);
                break;
            case ConstraintKind.Vertical:
                L(0.5, 0.2, 0.5, 0.8);
                break;
            case ConstraintKind.Parallel:
                L(0.3, 0.8, 0.45, 0.2);
                L(0.55, 0.8, 0.7, 0.2);
                break;
            case ConstraintKind.Perpendicular:
                L(0.5, 0.2, 0.5, 0.8);
                L(0.2, 0.8, 0.8, 0.8);
                break;
            case ConstraintKind.Collinear:
                L(0.15, 0.5, 0.85, 0.5);
                L(0.35, 0.35, 0.35, 0.65);
                L(0.65, 0.35, 0.65, 0.65);
                break;
            case ConstraintKind.Tangent:
                O(0.5, 0.4, 0.22);
                L(0.15, 0.62, 0.85, 0.62);
                break;
            case ConstraintKind.Concentric:
                O(0.5, 0.5, 0.15);
                O(0.5, 0.5, 0.32);
                break;
            case ConstraintKind.Equal:
                L(0.25, 0.4, 0.75, 0.4);
                L(0.25, 0.6, 0.75, 0.6);
                break;
            case ConstraintKind.Fix:
                L(0.5, 0.2, 0.5, 0.6);
                L(0.2, 0.6, 0.8, 0.6);
                L(0.3, 0.75, 0.7, 0.75);
                break;
            case ConstraintKind.PointOnObject:
                L(0.15, 0.65, 0.85, 0.65);
                O(0.5, 0.45, 0.12);
                break;
            default: // coincident
                O(0.5, 0.5, 0.18);
                break;
        }
    }
}
