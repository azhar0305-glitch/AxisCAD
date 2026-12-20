using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Input;

/// <summary>Where the pointer resolves to, and why (for markers, guides and the info strip).</summary>
public sealed record CursorResolution(Point2 Point, SnapResult? Snap = null, double? TrackingAngle = null, Point2? TrackingOrigin = null)
{
    /// <summary>Object snap tracking guides that lead to the point (D-048); empty otherwise.</summary>
    public IReadOnlyList<(Point2 Origin, Point2 Through)> Guides { get; init; } = [];

    /// <summary>The tracked point a typed distance is measured from, when the pointer is on one tracking guide (D-048).</summary>
    public Point2? DistanceFrom { get; init; }

    /// <summary>Object snap tracking rather than polar tracking.</summary>
    public bool IsObjectTracking => Guides.Count > 0;
}

/// <summary>
/// Pointer precedence for picked points (docs/COMMANDS.md): object snap, then object snap tracking, then ORTHO
/// or polar tracking from the prompt's anchor, then grid snap, then the free pointer. Typed coordinates never pass through
/// here, so they are never snapped. The aperture is in drawing units.
/// </summary>
public static class CursorResolver
{
    public static CursorResolution Resolve(DrawingState state, Point2 raw, Prompt prompt, DraftingSettings settings, double aperture, Tolerance tolerance) =>
        Resolve(state, raw, prompt, settings, aperture, tolerance, null, 0);

    /// <param name="memory">Curves picked up by hovering for Extension, Parallel and Apparent intersection (D-043).</param>
    /// <param name="nowMs">A monotonic clock in milliseconds, for the hover delay.</param>
    public static CursorResolution Resolve(DrawingState state, Point2 raw, Prompt prompt, DraftingSettings settings, double aperture, Tolerance tolerance,
        SnapMemory? memory, long nowMs)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        ArgumentNullException.ThrowIfNull(settings);
        if (!prompt.Has(PromptInput.Point) || prompt.Has(PromptInput.Pick))
        {
            return new CursorResolution(raw);
        }

        var anchor = prompt.Anchor;
        var tracking = settings.ObjectTracking && settings.ObjectSnap ? memory : null;
        if (settings.ObjectSnap && ObjectSnapper.Find(state, raw, aperture, settings.Modes, anchor, tolerance, memory, nowMs) is { } snap)
        {
            tracking?.ObservePoint(CanTrackFrom(snap.Kind) ? snap.Point : null, anchor, nowMs);
            return new CursorResolution(snap.Point, snap, TrackingOrigin: snap.GuideFrom);
        }

        tracking?.ObservePoint(null, anchor, nowMs);
        if (tracking is not null && ObjectTracker.Find(raw, tracking.Tracked, anchor, settings, aperture) is { } hit)
        {
            var guides = new List<(Point2, Point2)> { (hit.From, hit.Point) };
            if (hit.SecondFrom is { } second)
            {
                guides.Add((second, hit.Point));
            }

            return new CursorResolution(hit.Point, null, hit.Angle, hit.From)
            {
                Guides = guides,
                DistanceFrom = hit.IsCrossing ? null : hit.From,
            };
        }

        if (anchor is { } a && settings.Polar && Track(raw, a, settings.PolarIncrementRadians, aperture) is { } tracked)
        {
            var p = tracked.Point;
            if (settings.GridSnap && state.SnapSpacing > 0)
            {
                // Keep the direction exact; snap the distance along it to the grid spacing.
                var distance = PointerAssist.Snap(p.DistanceTo(a), state.SnapSpacing);
                var (s, c) = Transform2.ExactSinCos(tracked.Angle);
                p = a + (new Vector2(c, s) * distance);
            }

            return new CursorResolution(p, null, tracked.Angle, a);
        }

        var assisted = PointerAssist.Apply(raw, anchor, settings.Ortho, settings.GridSnap, state.SnapSpacing, settings.ActiveIsoPlane);
        return new CursorResolution(assisted);
    }

    /// <summary>Feature points can be tracked from; points that depend on the previous point or lie anywhere on a curve cannot.</summary>
    public static bool CanTrackFrom(ObjectSnapModes kind) => kind is not (ObjectSnapModes.Nearest or ObjectSnapModes.Perpendicular
        or ObjectSnapModes.Tangent or ObjectSnapModes.Extension or ObjectSnapModes.Parallel);

    /// <summary>
    /// Polar tracking: if the pointer is within <paramref name="aperture"/> of a ray from the anchor at a
    /// multiple of the increment, returns the projection onto that ray and the ray's angle.
    /// </summary>
    public static (Point2 Point, double Angle)? Track(Point2 raw, Point2 anchor, double increment, double aperture)
    {
        var d = raw - anchor;
        var length = d.Length;
        if (!(increment > 0) || !(length > aperture))
        {
            return null; // too close to the anchor for a stable direction
        }

        var k = Math.Round(d.Angle / increment);
        var angle = Angles.Normalize(k * increment);
        var (s, c) = Transform2.ExactSinCos(angle);
        var dir = new Vector2(c, s);
        var along = d.Dot(dir);
        var off = Math.Abs(d.Cross(dir));
        if (along <= 0 || off > aperture)
        {
            return null;
        }

        return (anchor + (dir * along), angle);
    }
}
