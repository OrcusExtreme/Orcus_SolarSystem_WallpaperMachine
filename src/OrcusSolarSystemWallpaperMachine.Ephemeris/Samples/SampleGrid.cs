namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;

/// <summary>J2000에 정렬된 균일 격자: t(i) = J2000 + (KStart + i)·StepDays.</summary>
public readonly record struct SampleGrid(double StepDays, long KStart, int Count)
{
    public double JdStart => JdAt(0);
    public double JdEnd => JdAt(Count - 1);

    public double JdAt(int i) => AstroConstants.J2000 + (KStart + i) * StepDays;

    /// <summary>[jdFrom, jdTo]를 덮고 양끝에 <paramref name="margin"/>칸 여유를 둔 격자.</summary>
    public static SampleGrid Covering(double jdFrom, double jdTo, double stepDays, int margin = 0)
    {
        if (!(stepDays > 0) || !(jdTo >= jdFrom))
            throw new ArgumentException("격자 간격은 양수이고 구간은 정방향이어야 합니다.");
        // JD를 십진수로 받아 생기는 반올림(≤ 1e-6일)으로 격자점이 한 칸 밀리지 않게 한다.
        double slack = 1e-6 / stepDays;
        long k0 = (long)Math.Floor((jdFrom - AstroConstants.J2000) / stepDays + slack) - margin;
        long k1 = (long)Math.Ceiling((jdTo - AstroConstants.J2000) / stepDays - slack) + margin;
        k1 = Math.Max(k1, k0 + 1); // 보간에는 최소 두 점이 필요하다.
        return new SampleGrid(stepDays, k0, checked((int)(k1 - k0 + 1)));
    }
}
