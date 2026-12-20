using AxisCAD.Geometry;

namespace AxisCAD.Geometry.Tests;

/// <summary>D-054: the weighted minimum-norm Gauss–Newton solver behind constraints.</summary>
public class NonlinearSolverTests
{
    [Fact]
    public void Solves_a_nonlinear_equation()
    {
        // x² + y² = 25 from (1, 1), both free: the nearest point on the circle in the minimum-norm sense.
        var r = NonlinearSolver.Solve([1.0, 1.0], [1.0, 1.0], 1, (x, f) => f[0] = (x[0] * x[0]) + (x[1] * x[1]) - 25, 1e-12, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(r.Converged);
        Assert.Equal(5, Math.Sqrt((r.Values[0] * r.Values[0]) + (r.Values[1] * r.Values[1])), 9);
        Assert.Equal(r.Values[0], r.Values[1], 6); // moved straight out, not sideways
    }

    [Fact]
    public void A_weight_of_zero_keeps_a_variable_fixed_and_a_heavy_one_moves_less()
    {
        // x + y = 10 from (2, 3).
        void F(double[] x, double[] f) => f[0] = x[0] + x[1] - 10;
        var fixedX = NonlinearSolver.Solve([2.0, 3.0], [0.0, 1.0], 1, F, 1e-12, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(fixedX.Converged);
        Assert.Equal(2, fixedX.Values[0]);
        Assert.Equal(8, fixedX.Values[1], 9);

        var heavyX = NonlinearSolver.Solve([2.0, 3.0], [100.0, 1.0], 1, F, 1e-12, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(heavyX.Converged);
        Assert.True(Math.Abs(heavyX.Values[0] - 2) < Math.Abs(heavyX.Values[1] - 3) / 10);
    }

    [Fact]
    public void Contradictory_equations_do_not_converge()
    {
        var r = NonlinearSolver.Solve([0.0], [1.0], 2, (x, f) => { f[0] = x[0] - 1; f[1] = x[0] - 2; }, 1e-9, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(r.Converged);
        Assert.True(r.MaxResidual > 0.1);
    }

    [Fact]
    public void Rank_counts_independent_equations()
    {
        // The second equation repeats the first (scaled): rank 1 of 2.
        Assert.Equal(1, NonlinearSolver.Rank([1.0, 2.0], [0, 1], 2, (x, f) => { f[0] = x[0] - x[1]; f[1] = (2 * x[0]) - (2 * x[1]); }));
        Assert.Equal(2, NonlinearSolver.Rank([1.0, 2.0], [0, 1], 2, (x, f) => { f[0] = x[0] - x[1]; f[1] = x[0] + x[1]; }));
    }

    [Fact]
    public void Systems_larger_than_the_limit_are_refused()
    {
        var n = NonlinearSolver.MaxSize + 1;
        Assert.Throws<InvalidOperationException>(() => NonlinearSolver.Solve(new double[n], Enumerable.Repeat(1.0, n).ToArray(), 1, (x, f) => f[0] = x[0] - 1, 1e-9, cancellationToken: TestContext.Current.CancellationToken));
    }
}
