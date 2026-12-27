using static OrcusSolarSystemWallpaperMachine.Ephemeris.AstroConstants;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;

/// <summary>요소 → 상태 벡터 2체 전파. 결과의 원점은 요소의 중심과 같다.</summary>
public static class TwoBody
{
    // 이 구간에서는 1−e가 작아 타원·쌍곡선 식의 자리 소거가 커지므로 보편 변수로 푼다.
    private const double NearParabolicLow = 0.999;
    private const double NearParabolicHigh = 1.001;

    public static StateVector Propagate(in OrbitalElements el, double jdTdb) => el.E switch
    {
        < NearParabolicLow => Elliptic(el, jdTdb),
        > NearParabolicHigh => Hyperbolic(el, jdTdb),
        _ => NearParabolic(el, jdTdb),
    };

    private static StateVector Elliptic(in OrbitalElements el, double jdTdb)
    {
        double m = Math.IEEERemainder(el.M0Deg + el.NDegPerDay * (jdTdb - el.EpochJdTdb), 360.0) * DegToRad;
        double ea = KeplerSolver.SolveElliptic(m, el.E, out _);
        (double sin, double cos) = Math.SinCos(ea);
        double b = Math.Sqrt(1 - el.E * el.E);
        double k = el.NDegPerDay * DegToRad * el.A / (1 - el.E * cos);
        return Rotate(el, el.A * (cos - el.E), el.A * b * sin, -k * sin, k * b * cos);
    }

    private static StateVector Hyperbolic(in OrbitalElements el, double jdTdb)
    {
        double n = el.NDegPerDay * DegToRad;
        double h = KeplerSolver.SolveHyperbolic(n * (jdTdb - PeriapsisTime(el)), el.E, out _);
        double sinh = Math.Sinh(h), cosh = Math.Cosh(h);
        double b = Math.Sqrt(el.E * el.E - 1);
        double hDot = n / (el.E * cosh - 1);
        return Rotate(el, el.A * (cosh - el.E), -el.A * b * sinh, el.A * sinh * hDot, -el.A * b * cosh * hDot);
    }

    private static StateVector NearParabolic(in OrbitalElements el, double jdTdb)
    {
        double q = el.Q ?? el.A * (1 - el.E);
        if (!(q > 0))
            throw new ArgumentException("준포물선 궤도에는 양의 근일점 거리(Q)가 필요합니다.", nameof(el));
        // 포물선(e = 1)은 a·n이 정의되지 않으므로 태양 GM을 쓴다.
        double n = el.NDegPerDay * DegToRad;
        double mu = el.E != 1 && double.IsFinite(el.A) && n != 0 ? n * n * Math.Abs(el.A * el.A * el.A) : SunGm;
        double alpha = (1 - el.E) / q;
        double dt = jdTdb - PeriapsisTime(el);
        double chi = KeplerSolver.SolveUniversalFromPeriapsis(dt, q, alpha, mu);

        double z = alpha * chi * chi;
        (double c, double s) = KeplerSolver.Stumpff(z);
        double sqrtMu = Math.Sqrt(mu);
        double r = chi * chi * c + q * (1 - z * c);
        double vq = Math.Sqrt(mu * (1 + el.E) / q);
        double f = 1 - chi * chi / q * c;
        double g = dt - chi * chi * chi * s / sqrtMu;
        double fDot = sqrtMu / (r * q) * chi * (z * s - 1);
        double gDot = 1 - chi * chi / r * c;
        return Rotate(el, f * q, g * vq, fDot * q, gDot * vq);
    }

    private static double PeriapsisTime(in OrbitalElements el)
    {
        if (el.TpJdTdb is { } tp)
            return tp;
        if (el.NDegPerDay == 0)
            throw new ArgumentException("근점 통과 시각(Tp)이나 평균 운동이 필요합니다.", nameof(el));
        return el.EpochJdTdb - el.M0Deg / el.NDegPerDay;
    }

    /// <summary>궤도면 좌표를 Rz(Ω)·Rx(i)·Rz(ω)로 회전한다.</summary>
    private static StateVector Rotate(in OrbitalElements el, double x, double y, double vx, double vy)
    {
        (double sO, double cO) = Math.SinCos(el.NodeDeg * DegToRad);
        (double sw, double cw) = Math.SinCos(el.ArgpDeg * DegToRad);
        (double si, double ci) = Math.SinCos(el.IDeg * DegToRad);
        double px = cO * cw - sO * sw * ci, py = sO * cw + cO * sw * ci, pz = sw * si;
        double qx = -cO * sw - sO * cw * ci, qy = -sO * sw + cO * cw * ci, qz = cw * si;
        return new StateVector(
            px * x + qx * y, py * x + qy * y, pz * x + qz * y,
            px * vx + qx * vy, py * vx + qy * vy, pz * vx + qz * vy);
    }
}
