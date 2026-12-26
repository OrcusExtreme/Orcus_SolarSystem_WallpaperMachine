using static SystemBG.Ephemeris.AstroConstants;

namespace SystemBG.Ephemeris.Kepler;

/// <summary>값과 율리우스 세기당 변화율. 각도는 도.</summary>
public readonly record struct StandishRow(
    string BodyId,
    double A, double ADot,
    double E, double EDot,
    double I, double IDot,
    double L, double LDot,
    double Peri, double PeriDot,
    double Node, double NodeDot);

/// <summary>
/// JPL "Approximate Positions of the Planets" 표 1(Standish, 1800~2050 AD, J2000 평균 황도).
/// 값은 <c>CatalogBuilder verify-standish</c>와 단위 테스트가 원문과 대조한다.
/// </summary>
public static class StandishPlanets
{
    /// <summary>표 1의 유효 구간: 1800-01-01 ~ 2051-01-01.</summary>
    public const double ValidFromJd = 2378496.5;
    public const double ValidToJd = 2470172.5;

    /// <summary>지구 행은 지구가 아니라 지구-달 질량중심이다.</summary>
    public const string EarthMoonBarycenter = "emb";

    public static IReadOnlyList<StandishRow> Rows { get; } =
    [
        new("mercury", 0.38709927, 0.00000037, 0.20563593, 0.00001906, 7.00497902, -0.00594749,
            252.25032350, 149472.67411175, 77.45779628, 0.16047689, 48.33076593, -0.12534081),
        new("venus", 0.72333566, 0.00000390, 0.00677672, -0.00004107, 3.39467605, -0.00078890,
            181.97909950, 58517.81538729, 131.60246718, 0.00268329, 76.67984255, -0.27769418),
        new(EarthMoonBarycenter, 1.00000261, 0.00000562, 0.01671123, -0.00004392, -0.00001531, -0.01294668,
            100.46457166, 35999.37244981, 102.93768193, 0.32327364, 0.0, 0.0),
        new("mars", 1.52371034, 0.00001847, 0.09339410, 0.00007882, 1.84969142, -0.00813131,
            -4.55343205, 19140.30268499, -23.94362959, 0.44441088, 49.55953891, -0.29257343),
        new("jupiter", 5.20288700, -0.00011607, 0.04838624, -0.00013253, 1.30439695, -0.00183714,
            34.39644051, 3034.74612775, 14.72847983, 0.21252668, 100.47390909, 0.20469106),
        new("saturn", 9.53667594, -0.00125060, 0.05386179, -0.00050991, 2.48599187, 0.00193609,
            49.95424423, 1222.49362201, 92.59887831, -0.41897216, 113.66242448, -0.28867794),
        new("uranus", 19.18916464, -0.00196176, 0.04725744, -0.00004397, 0.77263783, -0.00242939,
            313.23810451, 428.48202785, 170.95427630, 0.40805281, 74.01692503, 0.04240589),
        new("neptune", 30.06992276, 0.00026291, 0.00859048, 0.00005105, 1.77004347, 0.00035372,
            -55.12002969, 218.45945325, 44.96476227, -0.32241464, 131.78422574, -0.00508664),
    ];

    private static readonly Dictionary<string, StandishRow> ById = Rows.ToDictionary(r => r.BodyId);

    public static bool Contains(string bodyId) => bodyId == "earth" || ById.ContainsKey(bodyId);

    public static bool IsExtrapolated(double jdTdb) => jdTdb is < ValidFromJd or > ValidToJd;

    public static OrbitalElements ElementsAt(string bodyId, double jdTdb)
    {
        StandishRow p = ById[bodyId];
        double t = (jdTdb - J2000) / DaysPerCentury;
        double peri = p.Peri + p.PeriDot * t;
        double node = p.Node + p.NodeDot * t;
        return new OrbitalElements(
            ElementCenter.Sun, ElementModel.MeanRates, jdTdb,
            A: p.A + p.ADot * t,
            E: p.E + p.EDot * t,
            IDeg: p.I + p.IDot * t,
            NodeDeg: node,
            ArgpDeg: peri - node,
            M0Deg: Math.IEEERemainder(p.L + p.LDot * t - peri, 360.0),
            NDegPerDay: (p.LDot - p.PeriDot) / DaysPerCentury);
    }

    /// <summary>태양 중심 상태 벡터. "earth"는 질량중심에서 달의 영향을 빼서 지구 중심으로 옮긴다.</summary>
    /// <remarks>
    /// 해왕성의 평균 요소는 태양계 질량중심(SSB) 기준으로 읽는다. 목성·토성이 태양을 약 0.01 AU까지 흔들어서,
    /// 태양 중심으로 읽으면 1900~2050년 골든 에포크에서 Horizons와 최대 45″, SSB 기준으로 읽으면 최대 7.2″ 어긋난다(JPL 공표 오차 10″).
    /// 나머지 행성은 태양 중심으로 읽어도 공표 오차의 2배 안에 든다.
    /// </remarks>
    public static StateVector HeliocentricState(string bodyId, double jdTdb)
    {
        if (bodyId == "neptune")
            return Orbit(bodyId, jdTdb) - SunBarycenter.Approximate(jdTdb);
        if (bodyId != "earth")
            return Orbit(bodyId, jdTdb);

        return Orbit(EarthMoonBarycenter, jdTdb) - LowPrecisionMoon.GeocentricState(jdTdb) * (1 / EarthMoonBarycenterDivisor);
    }

    /// <summary>요소가 그리는 궤도 위의 상태. 중심 보정은 하지 않는다.</summary>
    internal static StateVector Orbit(string bodyId, double jdTdb) => TwoBody.Propagate(ElementsAt(bodyId, jdTdb), jdTdb);
}
