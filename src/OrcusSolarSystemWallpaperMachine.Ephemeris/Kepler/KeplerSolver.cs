namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;

/// <summary>케플러 방정식 해법: 타원, 쌍곡선, 보편 변수(준포물선).</summary>
public static class KeplerSolver
{
    private const int MaxIterations = 12;
    private const double Tolerance = 1e-13;

    /// <summary>E − e·sin E = M. 반환값은 [−π, π].</summary>
    public static double SolveElliptic(double meanAnomaly, double e, out int iterations)
    {
        if (!(e >= 0 && e < 1))
            throw new ArgumentOutOfRangeException(nameof(e), e, "타원 이심률은 0 이상 1 미만이어야 합니다.");

        double m = Math.IEEERemainder(meanAnomaly, 2 * Math.PI);
        // 고이심률은 π에서 시작해야 근점 부근에서 발산하지 않는다.
        double ea = e < 0.8 ? m + e * Math.Sin(m) : Math.PI * Math.Sign(m);
        for (iterations = 1; iterations <= MaxIterations; iterations++)
        {
            (double sin, double cos) = Math.SinCos(ea);
            double step = HalleyStep(ea - e * sin - m, 1 - e * cos, e * sin);
            ea += step;
            if (Math.Abs(step) < Tolerance)
                return ea;
        }

        iterations = MaxIterations;
        return Bisect(x => x - e * Math.Sin(x) - m, -Math.PI, Math.PI);
    }

    /// <summary>e·sinh H − H = M (e &gt; 1).</summary>
    public static double SolveHyperbolic(double meanAnomaly, double e, out int iterations)
    {
        if (!(e > 1))
            throw new ArgumentOutOfRangeException(nameof(e), e, "쌍곡선 이심률은 1보다 커야 합니다.");

        // asinh(M/e)는 해의 하한(절댓값 기준)이라 Newton이 반대편에서 단조 수렴한다.
        double h = Math.Asinh(meanAnomaly / e);
        const int limit = 50;
        for (iterations = 1; iterations <= limit; iterations++)
        {
            double sinh = Math.Sinh(h);
            double step = -(e * sinh - h - meanAnomaly) / (e * Math.Cosh(h) - 1);
            h += step;
            if (Math.Abs(step) < Tolerance * Math.Max(1, Math.Abs(h)))
                return h;
        }

        iterations = limit;
        double bound = Math.Abs(h) + 50;
        return Bisect(x => e * Math.Sinh(x) - x - meanAnomaly, -bound, bound);
    }

    /// <summary>
    /// 근점 상태(거리 q, 속도는 근점에 수직)에서 출발하는 보편 케플러 방정식
    /// √μ·Δt = q·χ + (1 − α·q)·χ³·S(αχ²)를 푼다. 타원·포물선·쌍곡선에 모두 유효하다.
    /// </summary>
    /// <param name="alpha">1/a = (1 − e)/q. 포물선은 0.</param>
    public static double SolveUniversalFromPeriapsis(double dt, double q, double alpha, double mu)
    {
        double target = Math.Sqrt(mu) * dt;
        double F(double chi)
        {
            (_, double s) = Stumpff(alpha * chi * chi);
            return q * chi + (1 - alpha * q) * chi * chi * chi * s - target;
        }

        // Barker 방정식(포물선)의 닫힌 해를 시작값으로 쓴다.
        double w = 3 * target / Math.Sqrt(8 * q * q * q);
        double chi = 2 * Math.Sqrt(2 * q) * Math.Sinh(Math.Asinh(w) / 3);
        for (int i = 0; i < 50; i++)
        {
            double z = alpha * chi * chi;
            (double c, _) = Stumpff(z);
            double r = chi * chi * c + q * (1 - z * c); // dF/dχ = r > 0
            double step = -F(chi) / r;
            chi += step;
            if (Math.Abs(step) < Tolerance * Math.Max(1, Math.Abs(chi)))
                return chi;
        }

        double bound = 2 * Math.Abs(chi) + 1;
        while (F(bound) < 0 || F(-bound) > 0)
            bound *= 2;
        return Bisect(F, -bound, bound);
    }

    /// <summary>Stumpff 함수 C(z), S(z).</summary>
    public static (double C, double S) Stumpff(double z)
    {
        if (Math.Abs(z) < 1e-2)
        {
            // 0 부근은 자리 소거를 피하려고 급수로 계산한다.
            double c = 1.0 / 2 - z * (1.0 / 24 - z * (1.0 / 720 - z * (1.0 / 40320 - z / 3628800)));
            double s = 1.0 / 6 - z * (1.0 / 120 - z * (1.0 / 5040 - z * (1.0 / 362880 - z / 39916800)));
            return (c, s);
        }

        if (z > 0)
        {
            double sq = Math.Sqrt(z);
            return ((1 - Math.Cos(sq)) / z, (sq - Math.Sin(sq)) / (sq * z));
        }
        else
        {
            double sq = Math.Sqrt(-z);
            return ((1 - Math.Cosh(sq)) / z, (sq - Math.Sinh(sq)) / (sq * z));
        }
    }

    private static double HalleyStep(double f, double f1, double f2) => -f / (f1 - 0.5 * f * f2 / f1);

    private static double Bisect(Func<double, double> increasing, double lo, double hi)
    {
        for (int i = 0; i < 200 && hi - lo > Tolerance; i++)
        {
            double mid = 0.5 * (lo + hi);
            if (mid <= lo || mid >= hi)
                break;
            if (increasing(mid) < 0)
                lo = mid;
            else
                hi = mid;
        }

        return 0.5 * (lo + hi);
    }
}
