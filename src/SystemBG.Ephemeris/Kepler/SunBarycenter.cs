namespace SystemBG.Ephemeris.Kepler;

/// <summary>태양의 태양계 질량중심(SSB) 기준 상태. 샘플이 있으면 샘플을, 없으면 거대 행성 근사를 쓴다.</summary>
/// <param name="sampler">캐시·시드의 태양 샘플 조회. 없는 시각이면 null을 반환한다.</param>
public sealed class SunBarycenter(Func<double, StateVector?>? sampler = null)
{
    // 태양 질량 / 행성계 질량
    private static readonly (string Id, double Ratio)[] Giants =
    [
        ("jupiter", 1047.3486),
        ("saturn", 3497.898),
        ("uranus", 22902.98),
        ("neptune", 19412.24),
    ];

    private static readonly double TotalMass = 1 + Giants.Sum(g => 1 / g.Ratio);

    public StateVector StateAt(double jdTdb) => sampler?.Invoke(jdTdb) ?? Approximate(jdTdb);

    public static StateVector Approximate(double jdTdb)
    {
        StateVector sum = default;
        foreach ((string id, double ratio) in Giants)
            sum += StandishPlanets.Orbit(id, jdTdb) * (1 / ratio);
        return sum * (-1 / TotalMass);
    }
}
