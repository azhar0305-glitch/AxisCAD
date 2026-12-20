using AxisCAD.Geometry;
using AxisCAD.Model;

namespace AxisCAD.Commands.Edit;

/// <summary>
/// The clean-up OVERKILL makes (D-064), worked out without changing anything:
/// <list type="bullet">
/// <item>duplicates: a line, circle, arc, point, polyline, text or block reference lying on another of the same kind
/// with the same properties (layer, colour, linetype, …) is removed; the earlier one in drawing order stays;</item>
/// <item>overlapping lines: lines with the same properties on one straight line that overlap are merged into one
/// line covering them all. Lines that only touch end to end are left alone.</item>
/// </list>
/// Positions match within <c>tolerance</c>; angles within tolerance divided by the object's size.
/// </summary>
public sealed record OverkillPlan(IReadOnlyList<EntityId> Remove, IReadOnlyList<Entity> Replace, int Duplicates, int Merged)
{
    public static OverkillPlan Find(IReadOnlyList<Entity> sources, double tolerance)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var remove = new HashSet<EntityId>();
        var duplicates = 0;

        // Duplicates: sweep in order of the left edge, comparing only objects whose left edges are within tolerance.
        var order = sources.Select((e, i) => (Entity: e, Index: i)).OrderBy(x => x.Entity.Bounds.MinX).ToList();
        for (var i = 0; i < order.Count; i++)
        {
            var a = order[i];
            if (remove.Contains(a.Entity.Id))
            {
                continue;
            }

            for (var j = i + 1; j < order.Count && order[j].Entity.Bounds.MinX - a.Entity.Bounds.MinX <= tolerance; j++)
            {
                var b = order[j];
                if (remove.Contains(b.Entity.Id) || !Same(a.Entity, b.Entity, tolerance))
                {
                    continue;
                }

                // Keep the one drawn first (lower index in the selection, which follows drawing order).
                var drop = a.Index < b.Index ? b.Entity : a.Entity;
                remove.Add(drop.Id);
                duplicates++;
                if (drop == a.Entity)
                {
                    break;
                }
            }
        }

        var replace = new List<Entity>();
        var merged = 0;
        var lines = sources.OfType<LineEntity>().Where(l => !remove.Contains(l.Id) && l.Start.DistanceTo(l.End) > tolerance).ToList();
        foreach (var group in lines.GroupBy(Properties))
        {
            foreach (var cluster in Collinear(group.ToList(), tolerance))
            {
                MergeOverlaps(cluster, tolerance, remove, replace, ref merged);
            }
        }

        return new OverkillPlan([.. remove], replace, duplicates, merged);
    }

    /// <summary>The non-geometric part of a line, so lines are only merged with lines that look the same.</summary>
    private static LineEntity Properties(LineEntity l) => l with { Id = default, Start = default, End = default };

    private static bool Same(Entity a, Entity b, double tol)
    {
        switch (a, b)
        {
            case (LineEntity x, LineEntity y):
                return Properties(x) == Properties(y)
                    && ((Near(x.Start, y.Start, tol) && Near(x.End, y.End, tol)) || (Near(x.Start, y.End, tol) && Near(x.End, y.Start, tol)));
            case (CircleEntity x, CircleEntity y):
                return x with { Id = default, Center = default, Radius = 0 } == y with { Id = default, Center = default, Radius = 0 }
                    && Near(x.Center, y.Center, tol) && Math.Abs(x.Radius - y.Radius) <= tol;
            case (ArcEntity x, ArcEntity y):
                return x with { Id = default, Center = default, Radius = 0, StartAngle = 0, Sweep = 0 } == y with { Id = default, Center = default, Radius = 0, StartAngle = 0, Sweep = 0 }
                    && Near(x.Center, y.Center, tol) && Math.Abs(x.Radius - y.Radius) <= tol
                    && Near(x.StartPoint, y.StartPoint, tol) && Near(x.EndPoint, y.EndPoint, tol);
            case (PointEntity x, PointEntity y):
                return x with { Id = default, Location = default } == y with { Id = default, Location = default } && Near(x.Location, y.Location, tol);
            case (PolylineEntity x, PolylineEntity y):
                return x.IsClosed == y.IsClosed && x.Vertices.Length == y.Vertices.Length
                    && x with { Id = default, Vertices = default } == y with { Id = default, Vertices = default }
                    && x.Vertices.Zip(y.Vertices).All(v => Near(v.First.Position, v.Second.Position, tol) && Math.Abs(v.First.Bulge - v.Second.Bulge) <= 1e-9);
            case (TextEntity x, TextEntity y):
                return x with { Id = default, Position = default } == y with { Id = default, Position = default } && Near(x.Position, y.Position, tol);
            case (InsertEntity x, InsertEntity y):
                return x.Block.Id == y.Block.Id
                    && x with { Id = default, Position = default, Block = y.Block } == y with { Id = default, Position = default }
                    && Near(x.Position, y.Position, tol);
            default:
                return false;
        }
    }

    private static bool Near(Point2 a, Point2 b, double tol) => a.DistanceTo(b) <= tol;

    /// <summary>Lines of one group that lie on the same infinite line.</summary>
    private static IEnumerable<List<LineEntity>> Collinear(List<LineEntity> lines, double tol)
    {
        var left = new List<LineEntity>(lines);
        while (left.Count > 0)
        {
            var first = left[0];
            var u = Direction(first);
            var cluster = left.Where(l => OnLine(l, first.Start, u, tol) && Math.Abs(Direction(l).Cross(u)) <= tol / Math.Max(l.Start.DistanceTo(l.End), tol)).ToList();
            left.RemoveAll(cluster.Contains);
            if (cluster.Count > 1)
            {
                yield return cluster;
            }
        }
    }

    private static Vector2 Direction(LineEntity l)
    {
        var d = (l.End - l.Start) * (1 / l.Start.DistanceTo(l.End));
        return d.X < -1e-12 || (Math.Abs(d.X) <= 1e-12 && d.Y < 0) ? d * -1 : d;
    }

    private static bool OnLine(LineEntity l, Point2 origin, Vector2 u, double tol) =>
        Math.Abs((l.Start - origin).Cross(u)) <= tol && Math.Abs((l.End - origin).Cross(u)) <= tol;

    private static void MergeOverlaps(List<LineEntity> cluster, double tol, HashSet<EntityId> remove, List<Entity> replace, ref int merged)
    {
        var origin = cluster[0].Start;
        var u = Direction(cluster[0]);
        double T(Point2 p) => (p - origin).Dot(u);
        var spans = cluster
            .Select(l => (Line: l, From: Math.Min(T(l.Start), T(l.End)), To: Math.Max(T(l.Start), T(l.End))))
            .OrderBy(s => s.From)
            .ToList();

        var run = new List<(LineEntity Line, double From, double To)> { spans[0] };
        var end = spans[0].To;
        for (var i = 1; i <= spans.Count; i++)
        {
            if (i < spans.Count && spans[i].From < end - tol)
            {
                run.Add(spans[i]);
                end = Math.Max(end, spans[i].To);
                continue;
            }

            if (run.Count > 1)
            {
                // The line drawn first keeps its identity and is stretched over the run.
                var keep = run.MinBy(s => cluster.IndexOf(s.Line)).Line;
                var from = run.Min(s => s.From);
                var a = origin + (u * from);
                var b = origin + (u * end);
                var forward = (keep.End - keep.Start).Dot(u) >= 0;
                replace.Add(forward ? keep with { Start = a, End = b } : keep with { Start = b, End = a });
                foreach (var s in run.Where(s => s.Line.Id != keep.Id))
                {
                    remove.Add(s.Line.Id);
                }

                merged += run.Count - 1;
            }

            if (i < spans.Count)
            {
                run = [spans[i]];
                end = spans[i].To;
            }
        }
    }
}

/// <summary>OVERKILL (D-064): removes duplicate objects and merges overlapping lines among the selection, as one undo step.</summary>
public sealed class OverkillCommand : SelectionEditCommand
{
    public override string Name => "OVERKILL";

    protected override Prompt StepPrompt => Prompt.Idle;

    protected override void OnSelected()
    {
        Finish();
        var ordered = Context.State.OrderedEntities.Where(e => Sources.Any(s => s.Id == e.Id)).ToList();
        var plan = OverkillPlan.Find(ordered, Math.Max(Context.Tolerance.Linear, 1e-6));
        if (plan.Remove.Count == 0 && plan.Replace.Count == 0)
        {
            Context.Info("No duplicates or overlapping lines found.");
            return;
        }

        if (Context.TryCommit("Overkill", tx =>
            {
                foreach (var e in plan.Replace)
                {
                    tx.Replace(e);
                }

                foreach (var id in plan.Remove)
                {
                    tx.Remove(id);
                }
            }))
        {
            Context.Selection.Clear();
            Context.Info($"{plan.Duplicates} duplicate{(plan.Duplicates == 1 ? string.Empty : "s")} removed; {plan.Merged} overlapping line{(plan.Merged == 1 ? string.Empty : "s")} merged.");
        }
    }
}
