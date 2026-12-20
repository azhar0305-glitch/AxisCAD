namespace AxisCAD.Geometry;

/// <summary>An enclosed area of a <see cref="CurveArrangement"/>: its outer boundary and the boundaries of the islands inside it.</summary>
public sealed record ArrangementFace(Loop2 Outer, IReadOnlyList<Loop2> Holes)
{
    /// <summary>Area of the face: the outer boundary's minus the islands'.</summary>
    public double Area => Outer.Area - Holes.Sum(h => h.Area);

    public IEnumerable<Loop2> Loops => [Outer, .. Holes];
}

/// <summary>How <see cref="CurveArrangement.Combine"/> merges areas.</summary>
public enum AreaOperation
{
    /// <summary>Everything inside any operand.</summary>
    Union,

    /// <summary>What is inside every operand.</summary>
    Intersect,

    /// <summary>What is inside the first operand and inside none of the others.</summary>
    Subtract,
}

/// <summary>
/// The planar arrangement of a set of curves (D-049): the curves are split where they meet, ends closer than the
/// tolerance are merged, loose ends and bridges are dropped, and the remaining edges are walked into the boundaries
/// of the enclosed faces. Used by BOUNDARY and by HATCH's internal point to find the area around a point, and by
/// UNION, SUBTRACT and INTERSECT to combine regions. Exact for segments, arcs and elliptical arcs (no flattening);
/// the cost grows with the square of the number of curves whose extents overlap.
/// </summary>
public sealed class CurveArrangement
{
    /// <summary>Most edges an arrangement may hold; larger inputs are refused rather than stalling the editor.</summary>
    public const int DefaultMaxEdges = 50_000;

    private readonly double _tol;
    private readonly List<Point2> _nodes = [];
    private List<Edge> _edges = [];
    private readonly List<Cycle> _cycles = [];
    private int[] _next = [];
    private int[] _cycleOf = [];
    private List<int>[] _out = [];

    private CurveArrangement(double tolerance) => _tol = tolerance;

    /// <summary>Number of edges after splitting and clean-up.</summary>
    public int EdgeCount => _edges.Count;

    /// <summary>The bounded faces, each with its islands.</summary>
    public IReadOnlyList<ArrangementFace> Faces => [.. _cycles.Where(c => c.IsFace).Select(c => c.Face!)];

    /// <summary>Splits and links <paramref name="curves"/>. Throws <see cref="InvalidOperationException"/> when the input is too large.</summary>
    public static CurveArrangement Build(IReadOnlyList<Curve2> curves, double linearTolerance, int maxEdges = DefaultMaxEdges, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(curves);
        if (!(linearTolerance > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(linearTolerance));
        }

        var a = new CurveArrangement(linearTolerance);
        a.Split(curves, maxEdges, cancellationToken);
        a.Link(cancellationToken);
        return a;
    }

    /// <summary>The face around <paramref name="p"/>, or null when the point is outside every face or on a boundary.</summary>
    public ArrangementFace? FaceAt(Point2 p)
    {
        Cycle? best = null;
        foreach (var c in _cycles)
        {
            if (c.IsFace && c.Loop.Bounds.Contains(p) && (best is null || c.Area < best.Area) && c.Loop.Contains(p))
            {
                best = c;
            }
        }

        if (best is null || best.Face!.Loops.Any(l => l.Pieces.Any(piece => piece.DistanceTo(p) <= _tol)))
        {
            return null;
        }

        return best.Face;
    }

    /// <summary>
    /// Combines areas: each operand is a set of loops read even-odd (inner loops are holes). Returns the loops of the
    /// result (outer boundaries counterclockwise, holes clockwise), or an empty list when nothing is left.
    /// </summary>
    public static IReadOnlyList<Loop2> Combine(IReadOnlyList<IReadOnlyList<Loop2>> operands, AreaOperation operation, double linearTolerance, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operands);
        if (operands.Count == 0)
        {
            return [];
        }

        var a = Build([.. operands.SelectMany(o => o.SelectMany(l => l.Pieces))], linearTolerance, DefaultMaxEdges, cancellationToken);
        var keep = new bool[a._cycles.Count];
        for (var i = 0; i < a._cycles.Count; i++)
        {
            var c = a._cycles[i];
            if (!c.IsFace || InteriorPoint(c.Face!) is not { } probe)
            {
                continue;
            }

            var inside = operands.Select(o => InsideEvenOdd(o, probe)).ToArray();
            keep[i] = operation switch
            {
                AreaOperation.Union => inside.Any(x => x),
                AreaOperation.Intersect => inside.All(x => x),
                _ => inside[0] && !inside.Skip(1).Any(x => x),
            };
        }

        return a.Boundary(keep);
    }

    /// <summary>Even-odd membership of <paramref name="p"/> in a set of loops.</summary>
    public static bool InsideEvenOdd(IReadOnlyList<Loop2> loops, Point2 p)
    {
        ArgumentNullException.ThrowIfNull(loops);
        var inside = false;
        foreach (var l in loops)
        {
            if (l.Bounds.Contains(p) && l.Contains(p))
            {
                inside = !inside;
            }
        }

        return inside;
    }

    /// <summary>A point strictly inside the face (not in an island), found along horizontal scan lines; null if none is found.</summary>
    public static Point2? InteriorPoint(ArrangementFace face)
    {
        ArgumentNullException.ThrowIfNull(face);
        var b = face.Outer.Bounds;
        var loops = face.Loops.ToList();
        foreach (var k in new[] { 0.5, 0.3819, 0.6180, 0.2361, 0.7639, 0.1459, 0.8541, 0.0902, 0.9098, 0.0557, 0.9443 })
        {
            var y = b.MinY + (b.Height * k);
            var reach = b.Width + 1;
            var scan = Curve2.Segment(new Point2(b.MinX - reach, y), new Point2(b.MaxX + reach, y));
            var tol = 1e-12 * (Math.Abs(b.MaxX) + Math.Abs(b.MaxY) + b.Width + 1);
            var xs = new List<double>();
            foreach (var piece in loops.SelectMany(l => l.Pieces))
            {
                foreach (var x in CurveIntersections.Intersect(piece, scan, tol))
                {
                    if (!xs.Any(v => Math.Abs(v - x.X) <= tol * 8))
                    {
                        xs.Add(x.X);
                    }
                }
            }

            if (xs.Count < 2 || xs.Count % 2 == 1)
            {
                continue;
            }

            xs.Sort();
            var bestWidth = 0.0;
            Point2? best = null;
            for (var i = 0; i + 1 < xs.Count; i += 2)
            {
                var w = xs[i + 1] - xs[i];
                var mid = new Point2((xs[i] + xs[i + 1]) / 2, y);
                if (w > bestWidth && InsideEvenOdd(loops, mid))
                {
                    bestWidth = w;
                    best = mid;
                }
            }

            if (best is not null)
            {
                return best;
            }
        }

        return null;
    }

    private void Split(IReadOnlyList<Curve2> input, int maxEdges, CancellationToken ct)
    {
        // Closed curves become two halves so every edge has two ends.
        var curves = new List<Curve2>(input.Count);
        foreach (var c in input)
        {
            if (!(c.Length > _tol))
            {
                continue;
            }

            if (c.IsClosed)
            {
                curves.Add(c.Between(0, 0.5));
                curves.Add(c.Between(0.5, 1));
            }
            else
            {
                curves.Add(c);
            }
        }

        if (curves.Count > maxEdges)
        {
            throw new InvalidOperationException($"Too many objects to search (over {maxEdges:N0} pieces); select fewer objects or zoom in.");
        }

        var cuts = curves.Select(_ => new List<double>()).ToArray();
        var boxes = curves.Select(c => c.Bounds.Inflate(_tol)).ToArray();
        var order = Enumerable.Range(0, curves.Count).OrderBy(i => boxes[i].MinX).ToArray();
        var checks = 0;
        for (var oi = 0; oi < order.Length; oi++)
        {
            var i = order[oi];
            for (var oj = oi + 1; oj < order.Length && boxes[order[oj]].MinX <= boxes[i].MaxX; oj++)
            {
                var j = order[oj];
                if (!boxes[i].Intersects(boxes[j]))
                {
                    continue;
                }

                if (++checks % 4096 == 0)
                {
                    ct.ThrowIfCancellationRequested();
                }

                foreach (var x in CurveIntersections.Intersect(curves[i], curves[j], _tol))
                {
                    cuts[i].Add(curves[i].ParameterOf(x));
                    cuts[j].Add(curves[j].ParameterOf(x));
                }

                // Overlapping pieces (shared edges) meet in no isolated point: cut each at the other's ends.
                foreach (var (from, to, cut) in new[] { (curves[i], curves[j], cuts[j]), (curves[j], curves[i], cuts[i]) })
                {
                    foreach (var end in new[] { from.Start, from.End })
                    {
                        if (to.DistanceTo(end) <= _tol)
                        {
                            cut.Add(to.ParameterOf(end));
                        }
                    }
                }
            }
        }

        var edges = new List<Edge>();
        for (var i = 0; i < curves.Count; i++)
        {
            var c = curves[i];
            var slack = _tol / c.Length;
            var ts = cuts[i].Where(t => t > slack && t < 1 - slack).Order().ToList();
            var prev = 0.0;
            foreach (var t in ts.Append(1.0))
            {
                if ((t - prev) * c.Length <= _tol)
                {
                    continue;
                }

                AddEdge(edges, prev == 0 && t == 1 ? c : c.Between(prev, t));
                prev = t;
                if (edges.Count > maxEdges)
                {
                    throw new InvalidOperationException($"Too many objects to search (over {maxEdges:N0} pieces); select fewer objects or zoom in.");
                }
            }
        }

        _edges = edges;
    }

    private void AddEdge(List<Edge> edges, Curve2 c)
    {
        var a = Node(c.Start);
        var b = Node(c.End);
        if (a == b)
        {
            return;
        }

        // Pin the ends to the shared node positions where the curve kind allows it.
        var curve = c.Kind switch
        {
            CurveKind.Segment => Curve2.Segment(_nodes[a], _nodes[b]),
            CurveKind.Arc => Curve2.FromArc(c.Arc, _nodes[a], _nodes[b]),
            _ => c,
        };
        var mid = curve.MidPoint;
        foreach (var e in edges)
        {
            if (((e.A == a && e.B == b) || (e.A == b && e.B == a)) && e.Curve.MidPoint.DistanceTo(mid) <= _tol * 16)
            {
                return; // the same piece twice (overlapping input)
            }
        }

        edges.Add(new Edge(a, b, curve));
    }

    private readonly Dictionary<(long, long), List<int>> _grid = [];

    private int Node(Point2 p)
    {
        var cell = 2 * _tol;
        var cx = (long)Math.Floor(p.X / cell);
        var cy = (long)Math.Floor(p.Y / cell);
        for (var dx = -1; dx <= 1; dx++)
        {
            for (var dy = -1; dy <= 1; dy++)
            {
                if (_grid.TryGetValue((cx + dx, cy + dy), out var list))
                {
                    foreach (var n in list)
                    {
                        if (_nodes[n].DistanceTo(p) <= _tol)
                        {
                            return n;
                        }
                    }
                }
            }
        }

        _nodes.Add(p);
        if (!_grid.TryGetValue((cx, cy), out var bucket))
        {
            _grid[(cx, cy)] = bucket = [];
        }

        bucket.Add(_nodes.Count - 1);
        return _nodes.Count - 1;
    }

    /// <summary>Drops loose ends and bridges, then walks the remaining edges into cycles and assigns islands to faces.</summary>
    private void Link(CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            PruneLooseEnds();
            Walk();
            var bridges = Enumerable.Range(0, _edges.Count).Where(e => _cycleOf[2 * e] == _cycleOf[(2 * e) + 1]).ToHashSet();
            if (bridges.Count == 0)
            {
                break;
            }

            _edges = [.. _edges.Where((_, i) => !bridges.Contains(i))];
        }

        AssignIslands();
    }

    private void PruneLooseEnds()
    {
        while (true)
        {
            var degree = new int[_nodes.Count];
            foreach (var e in _edges)
            {
                degree[e.A]++;
                degree[e.B]++;
            }

            var kept = _edges.Where(e => degree[e.A] > 1 && degree[e.B] > 1).ToList();
            if (kept.Count == _edges.Count)
            {
                return;
            }

            _edges = kept;
        }
    }

    /// <summary>Half-edge 2e runs along edge e from A to B, 2e+1 back. Faces lie to the left of their half-edges.</summary>
    private void Walk()
    {
        var halves = _edges.Count * 2;
        _out = new List<int>[_nodes.Count];
        for (var n = 0; n < _nodes.Count; n++)
        {
            _out[n] = [];
        }

        var key = new (double Angle, double Curvature)[halves];
        for (var h = 0; h < halves; h++)
        {
            _out[From(h)].Add(h);
            key[h] = Direction(h);
        }

        foreach (var list in _out)
        {
            list.Sort((x, y) => Math.Abs(key[x].Angle - key[y].Angle) <= 1e-9
                ? key[x].Curvature.CompareTo(key[y].Curvature)
                : key[x].Angle.CompareTo(key[y].Angle));
        }

        _next = new int[halves];
        for (var h = 0; h < halves; h++)
        {
            var around = _out[To(h)];
            var i = around.IndexOf(h ^ 1);
            _next[h] = around[(i - 1 + around.Count) % around.Count];
        }

        _cycles.Clear();
        _cycleOf = Enumerable.Repeat(-1, halves).ToArray();
        for (var h = 0; h < halves; h++)
        {
            if (_cycleOf[h] >= 0)
            {
                continue;
            }

            var members = new List<int>();
            var cur = h;
            while (_cycleOf[cur] < 0)
            {
                _cycleOf[cur] = _cycles.Count;
                members.Add(cur);
                cur = _next[cur];
            }

            _cycles.Add(new Cycle(members, LoopOf(members)) { Index = _cycles.Count });
        }
    }

    private int From(int h) => (h & 1) == 0 ? _edges[h >> 1].A : _edges[h >> 1].B;

    private int To(int h) => (h & 1) == 0 ? _edges[h >> 1].B : _edges[h >> 1].A;

    private Curve2 CurveOf(int h) => (h & 1) == 0 ? _edges[h >> 1].Curve : _edges[h >> 1].Curve.Reversed();

    private Loop2 LoopOf(IReadOnlyList<int> halves) =>
        Loop2.TryCreate([.. halves.Select(CurveOf)], _tol * 4, out _) ?? throw new InvalidOperationException("An arrangement cycle did not close.");

    /// <summary>Outgoing direction of a half-edge, and its curvature (positive turning left) to order equal directions.</summary>
    private (double Angle, double Curvature) Direction(int h)
    {
        var c = CurveOf(h);
        var angle = Angles.Normalize(c.TangentAt(0).Angle);
        if (Angles.TwoPi - angle <= 1e-9)
        {
            angle = 0;
        }

        double k;
        switch (c.Kind)
        {
            case CurveKind.Segment:
                k = 0;
                break;
            case CurveKind.Ellipse:
                {
                    var e = c.Ellipse;
                    var d1 = e.DerivativeAt(e.StartParam);
                    var d2 = e.Center - e.PointAtParam(e.StartParam);
                    var len = d1.Length;
                    k = Math.Sign(e.Sweep) * d1.Cross(d2) / (len * len * len);
                    break;
                }

            default:
                k = Math.Sign(c.Arc.Sweep) / c.Arc.Radius;
                break;
        }

        return (angle, k);
    }

    /// <summary>Each clockwise cycle is the outside of a connected group of edges: it is an island of the smallest face around it.</summary>
    private void AssignIslands()
    {
        var group = Groups();
        foreach (var c in _cycles)
        {
            c.Area = c.Loop.SignedArea;
            c.Group = group[From(c.Halves[0])];
        }

        var faces = _cycles.Where(c => c.Area > _tol * _tol).ToList();
        var holes = new Dictionary<Cycle, List<Loop2>>();
        foreach (var c in _cycles.Where(c => c.Area < 0))
        {
            var probe = c.Loop.Pieces[0].MidPoint;
            Cycle? owner = null;
            foreach (var f in faces)
            {
                if (f.Group != c.Group && f.Loop.Bounds.Contains(probe) && (owner is null || f.Area < owner.Area) && f.Loop.Contains(probe))
                {
                    owner = f;
                }
            }

            if (owner is not null)
            {
                if (!holes.TryGetValue(owner, out var list))
                {
                    holes[owner] = list = [];
                }

                list.Add(c.Loop);
                c.Owner = owner;
            }
        }

        foreach (var f in faces)
        {
            f.Face = new ArrangementFace(f.Loop, holes.TryGetValue(f, out var h) ? h : []);
        }
    }

    private int[] Groups()
    {
        var parent = Enumerable.Range(0, _nodes.Count).ToArray();
        int Find(int x)
        {
            while (parent[x] != x)
            {
                x = parent[x] = parent[parent[x]];
            }

            return x;
        }

        foreach (var e in _edges)
        {
            parent[Find(e.A)] = Find(e.B);
        }

        return [.. Enumerable.Range(0, _nodes.Count).Select(Find)];
    }

    /// <summary>The cycles that separate kept faces from the rest, walked with the kept area on the left.</summary>
    private List<Loop2> Boundary(bool[] keepCycle)
    {
        bool Kept(int h)
        {
            var c = _cycles[_cycleOf[h]];
            var face = c.IsFace ? c : c.Owner;
            return face is not null && keepCycle[face.Index];
        }

        var halves = _edges.Count * 2;
        var on = new bool[halves];
        for (var h = 0; h < halves; h++)
        {
            on[h] = Kept(h) && !Kept(h ^ 1);
        }

        var used = new bool[halves];
        var loops = new List<Loop2>();
        for (var h = 0; h < halves; h++)
        {
            if (!on[h] || used[h])
            {
                continue;
            }

            var members = new List<int>();
            var cur = h;
            while (!used[cur])
            {
                used[cur] = true;
                members.Add(cur);

                // Turn clockwise from the way back until a boundary half-edge leaves the node.
                var around = _out[To(cur)];
                var i = around.IndexOf(cur ^ 1);
                var next = -1;
                for (var step = 1; step <= around.Count; step++)
                {
                    var cand = around[(i - step + (around.Count * 2)) % around.Count];
                    if (on[cand])
                    {
                        next = cand;
                        break;
                    }
                }

                if (next < 0)
                {
                    break;
                }

                cur = next;
            }

            if (cur == h && Loop2.TryCreate([.. members.Select(CurveOf)], _tol * 4, out _) is { } loop)
            {
                loops.Add(loop);
            }
        }

        return loops;
    }

    private sealed record Edge(int A, int B, Curve2 Curve);

    private sealed class Cycle(List<int> halves, Loop2 loop)
    {
        public List<int> Halves { get; } = halves;

        public Loop2 Loop { get; } = loop;

        public int Index { get; init; }

        public double Area { get; set; }

        public int Group { get; set; }

        public bool IsFace => Face is not null;

        public ArrangementFace? Face { get; set; }

        /// <summary>For a clockwise cycle: the face it is an island of.</summary>
        public Cycle? Owner { get; set; }
    }
}
