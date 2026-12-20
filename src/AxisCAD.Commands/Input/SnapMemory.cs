using AxisCAD.Geometry;

namespace AxisCAD.Commands.Input;

/// <summary>
/// Lines, arcs and circles picked up by hovering, for the Extension, Parallel and Apparent intersection snaps (D-043).
/// A curve is picked up when the pointer stays on it for <see cref="Dwell"/>, so sweeping across a drawing picks up
/// nothing. At most <see cref="MaxAcquired"/> are kept (the oldest goes first), and the memory is cleared whenever the
/// prompt's previous point changes, so guides always relate to the point being drawn from. Per view; never saved.
/// </summary>
public sealed class SnapMemory
{
    public const int MaxAcquired = 6;

    public static readonly TimeSpan Dwell = TimeSpan.FromMilliseconds(250);

    private readonly List<Curve2> _acquired = [];
    private Curve2? _hovered;
    private long _hoverSince;
    private Point2? _anchor;
    private bool _anchorSeen;

    /// <summary>Most snap points kept for object snap tracking (the oldest goes first).</summary>
    public const int MaxTracked = 7;

    private readonly List<Point2> _tracked = [];
    private Point2? _hoveredPoint;
    private long _pointSince;
    private bool _pointHandled;

    public IReadOnlyList<Curve2> Acquired => _acquired;

    /// <summary>Snap points picked up for object snap tracking (D-048).</summary>
    public IReadOnlyList<Point2> Tracked => _tracked;

    public void Clear()
    {
        _acquired.Clear();
        _tracked.Clear();
        _hovered = null;
        _hoveredPoint = null;
        _anchorSeen = false;
    }

    /// <summary>Records what the pointer is over at <paramref name="nowMs"/> (a monotonic millisecond clock).</summary>
    public void Observe(Curve2? hovered, Point2? anchor, long nowMs)
    {
        SyncAnchor(anchor);

        if (hovered is not { } curve)
        {
            _hovered = null;
            return;
        }

        if (_hovered is not { } current || !current.Equals(curve))
        {
            _hovered = curve;
            _hoverSince = nowMs;
            return;
        }

        if (nowMs - _hoverSince >= (long)Dwell.TotalMilliseconds && !_acquired.Contains(curve))
        {
            _acquired.Add(curve);
            if (_acquired.Count > MaxAcquired)
            {
                _acquired.RemoveAt(0);
            }
        }
    }

    /// <summary>
    /// Records the snap point under the pointer for object snap tracking (null: none). Staying on a point for
    /// <see cref="Dwell"/> picks it up; staying on a point already picked up drops it again. Each stay counts once.
    /// </summary>
    public void ObservePoint(Point2? point, Point2? anchor, long nowMs)
    {
        SyncAnchor(anchor);
        if (point is not { } p)
        {
            _hoveredPoint = null;
            return;
        }

        if (_hoveredPoint != p)
        {
            _hoveredPoint = p;
            _pointSince = nowMs;
            _pointHandled = false;
            return;
        }

        if (_pointHandled || nowMs - _pointSince < (long)Dwell.TotalMilliseconds)
        {
            return;
        }

        _pointHandled = true;
        if (!_tracked.Remove(p))
        {
            _tracked.Add(p);
            if (_tracked.Count > MaxTracked)
            {
                _tracked.RemoveAt(0);
            }
        }
    }

    private void SyncAnchor(Point2? anchor)
    {
        if (!_anchorSeen || _anchor != anchor)
        {
            _acquired.Clear();
            _tracked.Clear();
            _anchor = anchor;
            _anchorSeen = true;
        }
    }
}
