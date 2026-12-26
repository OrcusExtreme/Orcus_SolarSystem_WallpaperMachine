namespace SystemBG.Ephemeris;

public enum EphemerisSource
{
    Horizons,
    Seed,
    Kepler,
}

public enum AccuracyClass
{
    Precise,
    Approx,

    /// <summary>근사 요소의 유효 구간 밖을 외삽한 값.</summary>
    ApproxExtrapolated,
}

/// <summary>단일 소스로 구성된 균일 격자 샘플. <paramref name="Data"/>는 Count × (x, y, z, vx, vy, vz).</summary>
public sealed record SampleSegment(
    string BodyId,
    string Center,
    double JdStart,
    double StepDays,
    int Count,
    ReadOnlyMemory<double> Data,
    EphemerisSource Source,
    AccuracyClass Accuracy,
    string? SolutionId);
