namespace AxisCAD.Geometry;

/// <summary>The outcome of <see cref="NonlinearSolver.Solve"/>.</summary>
/// <param name="Values">The variables at the end (all of them, fixed ones unchanged).</param>
/// <param name="Converged">True when every residual is within the tolerance.</param>
/// <param name="MaxResidual">The largest absolute residual at the end.</param>
/// <param name="Iterations">Newton steps taken.</param>
public sealed record SolverResult(double[] Values, bool Converged, double MaxResidual, int Iterations);

/// <summary>
/// Solves a set of nonlinear equations F(x) = 0 for the free variables while moving them as little as possible
/// (D-054). Each step is the weighted minimum-norm Gauss–Newton step
/// Δx = −W⁻¹Jᵀ(JW⁻¹Jᵀ + μI)⁻¹F, so variables with a larger weight move less and an under-determined system keeps
/// the parts nothing asks to change. Redundant equations are tolerated by the small damping μ. The Jacobian is
/// taken by central differences. Dense: meant for groups of up to a few hundred equations.
/// </summary>
public static class NonlinearSolver
{
    /// <summary>The largest system <see cref="Solve"/> accepts (equations and free variables).</summary>
    public const int MaxSize = 600;

    /// <param name="initial">Starting values of all variables.</param>
    /// <param name="weights">Per variable: 0 or less keeps it fixed; otherwise the larger, the less it moves.</param>
    /// <param name="residuals">Writes F(x) into the second argument; the number of equations is <paramref name="equationCount"/>.</param>
    /// <param name="tolerance">Every |F| at or below this counts as met.</param>
    public static SolverResult Solve(
        IReadOnlyList<double> initial,
        IReadOnlyList<double> weights,
        int equationCount,
        Action<double[], double[]> residuals,
        double tolerance,
        int maxIterations = 100,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(initial);
        ArgumentNullException.ThrowIfNull(weights);
        ArgumentNullException.ThrowIfNull(residuals);
        if (weights.Count != initial.Count)
        {
            throw new ArgumentException("One weight is needed for each variable.", nameof(weights));
        }

        var x = initial.ToArray();
        var m = equationCount;
        var f = new double[m];
        residuals(x, f);
        var err = MaxAbs(f);
        if (m == 0 || err <= tolerance)
        {
            return new SolverResult(x, true, err, 0);
        }

        var free = Enumerable.Range(0, x.Length).Where(i => weights[i] > 0).ToArray();
        if (free.Length == 0)
        {
            return new SolverResult(x, false, err, 0);
        }

        if (free.Length > MaxSize || m > MaxSize)
        {
            throw new InvalidOperationException($"Too many constraints in one connected group ({m} equations, {free.Length} unknowns; the limit is {MaxSize}).");
        }

        var n = free.Length;
        var inverseWeight = free.Select(i => 1 / weights[i]).ToArray();
        var jacobian = new double[m, n];
        var fPlus = new double[m];
        var fMinus = new double[m];
        var trial = new double[x.Length];
        var fTrial = new double[m];
        for (var iteration = 1; iteration <= maxIterations; iteration++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Jacobian(x, free, residuals, jacobian, fPlus, fMinus);

            // A = J W⁻¹ Jᵀ + μI; solve A y = F; Δx = −W⁻¹ Jᵀ y.
            var a = new double[m, m];
            var trace = 0.0;
            for (var r = 0; r < m; r++)
            {
                for (var c = r; c < m; c++)
                {
                    var sum = 0.0;
                    for (var k = 0; k < n; k++)
                    {
                        sum += jacobian[r, k] * inverseWeight[k] * jacobian[c, k];
                    }

                    a[r, c] = sum;
                    a[c, r] = sum;
                }

                trace += a[r, r];
            }

            var mu = Math.Max(trace / m, 1e-300) * 1e-10;
            for (var r = 0; r < m; r++)
            {
                a[r, r] += mu;
            }

            var y = (double[])f.Clone();
            if (!SolveInPlace(a, y))
            {
                return new SolverResult(x, false, err, iteration);
            }

            var step = new double[n];
            for (var k = 0; k < n; k++)
            {
                var sum = 0.0;
                for (var r = 0; r < m; r++)
                {
                    sum += jacobian[r, k] * y[r];
                }

                step[k] = -inverseWeight[k] * sum;
            }

            // Backtracking: accept the largest fraction of the step that reduces the residual.
            var norm = SumSquares(f);
            var accepted = false;
            for (var scale = 1.0; scale > 1e-4; scale /= 2)
            {
                Array.Copy(x, trial, x.Length);
                for (var k = 0; k < n; k++)
                {
                    trial[free[k]] += scale * step[k];
                }

                residuals(trial, fTrial);
                if (SumSquares(fTrial) < norm && fTrial.All(double.IsFinite))
                {
                    Array.Copy(trial, x, x.Length);
                    Array.Copy(fTrial, f, m);
                    accepted = true;
                    break;
                }
            }

            err = MaxAbs(f);
            if (err <= tolerance)
            {
                return new SolverResult(x, true, err, iteration);
            }

            if (!accepted)
            {
                return new SolverResult(x, false, err, iteration);
            }
        }

        return new SolverResult(x, false, err, maxIterations);
    }

    /// <summary>
    /// The numerical rank of the Jacobian of F at <paramref name="values"/> with respect to the variables in
    /// <paramref name="free"/>: the number of independent equations. Each row is scaled to unit length first.
    /// </summary>
    public static int Rank(IReadOnlyList<double> values, IReadOnlyList<int> free, int equationCount, Action<double[], double[]> residuals, double relativeTolerance = 1e-7)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(free);
        ArgumentNullException.ThrowIfNull(residuals);
        var m = equationCount;
        var n = free.Count;
        if (m == 0 || n == 0)
        {
            return 0;
        }

        if (free.Count > MaxSize || m > MaxSize)
        {
            throw new InvalidOperationException($"Too many constraints in one connected group ({m} equations; the limit is {MaxSize}).");
        }

        var j = new double[m, n];
        Jacobian(values.ToArray(), [.. free], residuals, j, new double[m], new double[m]);
        for (var r = 0; r < m; r++)
        {
            var len = 0.0;
            for (var c = 0; c < n; c++)
            {
                len += j[r, c] * j[r, c];
            }

            len = Math.Sqrt(len);
            for (var c = 0; c < n && len > 0; c++)
            {
                j[r, c] /= len;
            }
        }

        // Gaussian elimination with full pivoting on the scaled rows.
        var rank = 0;
        var rowUsed = new bool[m];
        var colUsed = new bool[n];
        while (rank < Math.Min(m, n))
        {
            var (pr, pc, best) = (-1, -1, 0.0);
            for (var r = 0; r < m; r++)
            {
                if (rowUsed[r])
                {
                    continue;
                }

                for (var c = 0; c < n; c++)
                {
                    if (!colUsed[c] && Math.Abs(j[r, c]) > best)
                    {
                        (pr, pc, best) = (r, c, Math.Abs(j[r, c]));
                    }
                }
            }

            if (best <= relativeTolerance)
            {
                break;
            }

            rowUsed[pr] = true;
            colUsed[pc] = true;
            rank++;
            for (var r = 0; r < m; r++)
            {
                if (rowUsed[r] || j[r, pc] == 0)
                {
                    continue;
                }

                var factor = j[r, pc] / j[pr, pc];
                for (var c = 0; c < n; c++)
                {
                    j[r, c] -= factor * j[pr, c];
                }
            }
        }

        return rank;
    }

    private static void Jacobian(double[] x, int[] free, Action<double[], double[]> residuals, double[,] jacobian, double[] fPlus, double[] fMinus)
    {
        var m = fPlus.Length;
        for (var k = 0; k < free.Length; k++)
        {
            var i = free[k];
            var original = x[i];
            var h = 1e-7 * Math.Max(1, Math.Abs(original));
            x[i] = original + h;
            residuals(x, fPlus);
            x[i] = original - h;
            residuals(x, fMinus);
            x[i] = original;
            for (var r = 0; r < m; r++)
            {
                jacobian[r, k] = (fPlus[r] - fMinus[r]) / (2 * h);
            }
        }
    }

    /// <summary>Solves A y = b for a symmetric positive (semi)definite A by Gaussian elimination with partial pivoting.</summary>
    private static bool SolveInPlace(double[,] a, double[] b)
    {
        var n = b.Length;
        for (var col = 0; col < n; col++)
        {
            var pivot = col;
            for (var r = col + 1; r < n; r++)
            {
                if (Math.Abs(a[r, col]) > Math.Abs(a[pivot, col]))
                {
                    pivot = r;
                }
            }

            if (!(Math.Abs(a[pivot, col]) > 0))
            {
                return false;
            }

            if (pivot != col)
            {
                for (var c = 0; c < n; c++)
                {
                    (a[col, c], a[pivot, c]) = (a[pivot, c], a[col, c]);
                }

                (b[col], b[pivot]) = (b[pivot], b[col]);
            }

            for (var r = col + 1; r < n; r++)
            {
                var factor = a[r, col] / a[col, col];
                if (factor == 0)
                {
                    continue;
                }

                for (var c = col; c < n; c++)
                {
                    a[r, c] -= factor * a[col, c];
                }

                b[r] -= factor * b[col];
            }
        }

        for (var r = n - 1; r >= 0; r--)
        {
            var sum = b[r];
            for (var c = r + 1; c < n; c++)
            {
                sum -= a[r, c] * b[c];
            }

            b[r] = sum / a[r, r];
        }

        return b.All(double.IsFinite);
    }

    private static double MaxAbs(double[] v) => v.Length == 0 ? 0 : v.Max(Math.Abs);

    private static double SumSquares(double[] v) => v.Sum(e => e * e);
}
