using OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Tests;

/// <summary>T-EPH-002와 2체 전파 불변식.</summary>
public class KeplerTests
{
    private static OrbitalElements Elements(double a, double e, double n, double? q = null, double? tp = null) =>
        new(ElementCenter.Sun, ElementModel.Osculating, AstroConstants.J2000, a, e, 20.6, 268.7, 72.3, 30, n, q, tp);

    private static double MeanMotion(double a) => Math.Sqrt(AstroConstants.SunGm / Math.Abs(a * a * a)) / AstroConstants.DegToRad;

    [Theory]
    [InlineData(0)]
    [InlineData(0.0086)]
    [InlineData(0.2056)]
    [InlineData(0.44)]
    [InlineData(0.85)]
    [InlineData(0.97)]
    public void Elliptic_solver_converges_within_eight_iterations(double e)
    {
        int worst = 0;
        for (int i = 0; i <= 10_000; i++)
        {
            double m = -Math.PI + 2 * Math.PI * i / 10_000;
            double ea = KeplerSolver.SolveElliptic(m, e, out int iterations);
            Assert.InRange(Math.Abs(ea - e * Math.Sin(ea) - m), 0, 1e-12);
            worst = Math.Max(worst, iterations);
        }

        Assert.InRange(worst, 1, 8);
    }

    [Theory]
    [InlineData(1.0011)]
    [InlineData(1.2)]
    [InlineData(3.7)]
    [InlineData(9.9)]
    public void Hyperbolic_solver_converges(double e)
    {
        foreach (double m in new[] { -500, -3, -0.01, 0, 1e-6, 0.5, 20, 1e4 })
        {
            double h = KeplerSolver.SolveHyperbolic(m, e, out int iterations);
            Assert.InRange(Math.Abs(e * Math.Sinh(h) - h - m), 0, 1e-11 * Math.Max(1, Math.Abs(m)));
            Assert.InRange(iterations, 1, 20);
        }
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.0)]
    [InlineData(double.NaN)]
    public void Elliptic_solver_rejects_invalid_eccentricity(double e) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => KeplerSolver.SolveElliptic(1, e, out _));

    [Fact]
    public void Elliptic_orbit_keeps_its_invariants()
    {
        var random = new Random(1);
        for (int i = 0; i < 10_000; i++)
        {
            double a = 0.3 + 90 * random.NextDouble(), e = 0.95 * random.NextDouble();
            StateVector s = TwoBody.Propagate(Elements(a, e, MeanMotion(a)), AstroConstants.J2000 + (random.NextDouble() - 0.5) * 73_000);

            Assert.InRange(s.Radius, a * (1 - e) * (1 - 1e-12), a * (1 + e) * (1 + 1e-12));
            double energy = s.Speed * s.Speed / 2 - AstroConstants.SunGm / s.Radius;
            Assert.Equal(1, energy / (-AstroConstants.SunGm / (2 * a)), 9);
            double hx = s.Y * s.Vz - s.Z * s.Vy, hy = s.Z * s.Vx - s.X * s.Vz, hz = s.X * s.Vy - s.Y * s.Vx;
            double h = Math.Sqrt(hx * hx + hy * hy + hz * hz);
            Assert.Equal(1, h / Math.Sqrt(AstroConstants.SunGm * a * (1 - e * e)), 9);
            Assert.Equal(20.6, Math.Acos(hz / h) / AstroConstants.DegToRad, 6);
        }
    }

    /// <summary>등간격 이심률 세 개 사이에 분기 경계를 두고 2차 차분을 본다. 식이 바뀌며 튀면 2차 차분이 커진다.</summary>
    [Theory]
    [InlineData(0.99897)]
    [InlineData(1.00099)]
    public void Branches_agree_across_the_near_parabolic_boundary(double e0)
    {
        const double q = 0.8, step = 2e-5;
        foreach (double dt in new[] { -900.0, -20, 0, 5, 300 })
        {
            StateVector At(double e)
            {
                double a = q / (1 - e);
                return TwoBody.Propagate(
                    Elements(a, e, MeanMotion(a), q, AstroConstants.J2000) with { M0Deg = 0 }, AstroConstants.J2000 + dt);
            }

            StateVector jump = At(e0) - At(e0 + step) * 2 + At(e0 + 2 * step);
            Assert.InRange(jump.Radius, 0, 1e-6);
            Assert.InRange(jump.Speed, 0, 1e-8);
        }
    }

    [Fact]
    public void Parabolic_orbit_has_zero_energy()
    {
        OrbitalElements parabola = Elements(double.PositiveInfinity, 1, 0, q: 1.2, tp: AstroConstants.J2000);
        foreach (double dt in new[] { -2000.0, -1, 0, 40, 5000 })
        {
            StateVector s = TwoBody.Propagate(parabola, AstroConstants.J2000 + dt);
            Assert.Equal(1, s.Speed * s.Speed / 2 * s.Radius / AstroConstants.SunGm, 9);
        }

        Assert.Equal(1.2, TwoBody.Propagate(parabola, AstroConstants.J2000).Radius, 12);
    }

    [Fact]
    public void Hyperbolic_velocity_matches_the_numerical_derivative()
    {
        // h는 2의 거듭제곱이어야 율리우스일에 더해도 반올림되지 않는다(JD의 분해능은 약 5e-10일).
        const double a = -3.2, e = 3.7, h = 1 / 64.0, jd = AstroConstants.J2000 + 250;
        OrbitalElements el = Elements(a, e, MeanMotion(a), tp: AstroConstants.J2000);

        StateVector s = TwoBody.Propagate(el, jd), before = TwoBody.Propagate(el, jd - h), after = TwoBody.Propagate(el, jd + h);

        Assert.Equal((after.X - before.X) / (2 * h), s.Vx, 9);
        Assert.Equal((after.Y - before.Y) / (2 * h), s.Vy, 9);
        Assert.Equal((after.Z - before.Z) / (2 * h), s.Vz, 9);
        Assert.Equal(a * (1 - e), TwoBody.Propagate(el, AstroConstants.J2000).Radius, 12);
    }
}
