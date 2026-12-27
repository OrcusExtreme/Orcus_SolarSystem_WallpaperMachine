namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;

public enum ElementCenter
{
    Sun,
    Ssb,
    Parent,
}

public enum ElementModel
{
    Osculating,
    MeanRates,
}

/// <summary>ECLIPJ2000 케플러 요소. 쌍곡선은 <paramref name="A"/>가 음수다.</summary>
/// <param name="NDegPerDay">평균 운동. 중심별 GM 가정이 섞이지 않도록 원 출처의 값을 그대로 쓴다.</param>
public readonly record struct OrbitalElements(
    ElementCenter Center,
    ElementModel Model,
    double EpochJdTdb,
    double A,
    double E,
    double IDeg,
    double NodeDeg,
    double ArgpDeg,
    double M0Deg,
    double NDegPerDay,
    double? Q = null,
    double? TpJdTdb = null);

public interface IElementsSource
{
    /// <summary>에포크 오름차순 요소 목록. 없으면 빈 목록.</summary>
    IReadOnlyList<OrbitalElements> GetElements(string bodyId);
}
