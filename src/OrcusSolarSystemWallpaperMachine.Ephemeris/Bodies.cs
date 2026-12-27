namespace OrcusSolarSystemWallpaperMachine.Ephemeris;

public enum MoonMode
{
    Horizons,
    Kepler,

    /// <summary>궤도 미확정. 위치를 계산하지 않고 존재만 표시한다.</summary>
    Schematic,
}

public enum MoonReferencePlane
{
    Ecliptic,
    ParentEquator,
    Laplace,
}

/// <summary>
/// 모행성 중심 위성 궤도. 기준면이 황도가 아니면 <see cref="PoleRaDeg"/>/<see cref="PoleDecDeg"/>(ICRF)가
/// 기준면의 극이고, 승교점 경도는 기준면과 ICRF 적도의 교선(적경 = 극 적경 + 90°)에서 잰다.
/// </summary>
/// <param name="PeriodD">음수면 평균 운동이 역방향. 경사각이 90°를 넘는 역행 궤도는 양수를 쓴다.</param>
public sealed record MoonOrbit(
    MoonMode Mode,
    double AKm,
    double E,
    double PeriodD,
    double IncDeg,
    double NodeDeg,
    double ArgpDeg,
    double M0Deg,
    double EpochJdTdb,
    MoonReferencePlane RefPlane,
    double? PoleRaDeg,
    double? PoleDecDeg);

/// <summary>천체력 계산에 필요한 카탈로그 정보.</summary>
/// <param name="CenterId">상태 벡터의 원점: "sun", "ssb", "earth" 또는 모행성 id.</param>
/// <param name="IsUserDefined">사용자 플러그인이 추가한 천체. 시드가 없다.</param>
public sealed record BodyDescriptor(
    string Id,
    string? ParentId,
    string Kind,
    string EphemClass,
    string? HorizonsCommand,
    string? HorizonsAltCommand,
    string HorizonsCenter,
    string CenterId,
    double StepDays,
    double TtlDays,
    MoonOrbit? Moon = null,
    bool IsUserDefined = false);

public interface IBodyDirectory
{
    IReadOnlyList<BodyDescriptor> Bodies { get; }

    BodyDescriptor? Find(string bodyId);
}
