namespace OrcusSolarSystemWallpaperMachine.Ephemeris;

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

    /// <summary>행성의 장기간 근사 요소(JPL 표 2)로 계산한 값. 공표 오차가 <see cref="Approx"/>보다 크다.</summary>
    ApproxLongTerm,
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
