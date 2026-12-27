namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;

/// <summary>위치·속도 샘플의 3차 Hermite 보간. 렌더용 TS 구현과 공유 픽스처로 동치성을 맞춘다(INV-7).</summary>
public static class HermiteInterpolator
{
    /// <param name="h">구간 길이 [일].</param>
    /// <param name="s">구간 내 위치 [0, 1].</param>
    public static StateVector Interpolate(in StateVector a, in StateVector b, double h, double s)
    {
        double s2 = s * s, s3 = s2 * s;
        double p0 = 2 * s3 - 3 * s2 + 1, m0 = (s3 - 2 * s2 + s) * h, p1 = -2 * s3 + 3 * s2, m1 = (s3 - s2) * h;
        double dp0 = (6 * s2 - 6 * s) / h, dm0 = 3 * s2 - 4 * s + 1, dp1 = -dp0, dm1 = 3 * s2 - 2 * s;
        return new StateVector(
            p0 * a.X + m0 * a.Vx + p1 * b.X + m1 * b.Vx,
            p0 * a.Y + m0 * a.Vy + p1 * b.Y + m1 * b.Vy,
            p0 * a.Z + m0 * a.Vz + p1 * b.Z + m1 * b.Vz,
            dp0 * a.X + dm0 * a.Vx + dp1 * b.X + dm1 * b.Vx,
            dp0 * a.Y + dm0 * a.Vy + dp1 * b.Y + dm1 * b.Vy,
            dp0 * a.Z + dm0 * a.Vz + dp1 * b.Z + dm1 * b.Vz);
    }

    /// <summary>세그먼트에서 <paramref name="jd"/>의 상태를 구한다. 범위 밖이면 외삽하지 않고 false.</summary>
    public static bool TryInterpolate(SampleSegment segment, double jd, out StateVector state)
    {
        double u = (jd - segment.JdStart) / segment.StepDays;
        if (segment.Count < 2 || !(u >= 0 && u <= segment.Count - 1))
        {
            state = default;
            return false;
        }

        int i = Math.Min((int)u, segment.Count - 2);
        ReadOnlySpan<double> data = segment.Data.Span;
        state = Interpolate(
            StateVector.FromSpan(data.Slice(i * 6, 6)),
            StateVector.FromSpan(data.Slice((i + 1) * 6, 6)),
            segment.StepDays,
            u - i);
        return true;
    }
}
