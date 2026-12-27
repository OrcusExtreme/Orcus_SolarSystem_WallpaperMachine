using static OrcusSolarSystemWallpaperMachine.Ephemeris.AstroConstants;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;

/// <summary>값과 율리우스 세기당 변화율. 각도는 도.</summary>
public readonly record struct StandishRow(
    string BodyId,
    double A, double ADot,
    double E, double EDot,
    double I, double IDot,
    double L, double LDot,
    double Peri, double PeriDot,
    double Node, double NodeDot);

/// <summary>표 2b의 평균 근점이각 보정항: <c>bT² + c·cos(fT) + s·sin(fT)</c>. 모두 도 단위.</summary>
public readonly record struct StandishTerm(string BodyId, double B, double C, double S, double F);

/// <summary>
/// JPL "Approximate Positions of the Planets"(Standish·Williams 1992, J2000 평균 황도)의 두 요소표.
/// 값은 <c>CatalogBuilder verify-standish</c>와 단위 테스트가 원문과 대조한다.
/// </summary>
public static class StandishPlanets
{
    /// <summary>표 1의 유효 구간: 1800-01-01 ~ 2051-01-01.</summary>
    public const double Table1FromJd = 2378496.5;
    public const double Table1ToJd = 2470172.5;

    /// <summary>지구 행은 지구가 아니라 지구-달 질량중심이다.</summary>
    public const string EarthMoonBarycenter = "emb";

    /// <summary>표 1. 1800~2050년 전용.</summary>
    public static StandishTable Table1 { get; } = new(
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
    ],
    []);

    /// <summary>표 2a + 2b. 기원전 3000년 ~ 서기 3000년. 표 1의 구간 밖(타임 머신 2051~2100년)에서만 쓴다.</summary>
    public static StandishTable Table2 { get; } = new(
    [
        new("mercury", 0.38709843, 0.00000000, 0.20563661, 0.00002123, 7.00559432, -0.00590158,
            252.25166724, 149472.67486623, 77.45771895, 0.15940013, 48.33961819, -0.12214182),
        new("venus", 0.72332102, -0.00000026, 0.00676399, -0.00005107, 3.39777545, 0.00043494,
            181.97970850, 58517.81560260, 131.76755713, 0.05679648, 76.67261496, -0.27274174),
        new(EarthMoonBarycenter, 1.00000018, -0.00000003, 0.01673163, -0.00003661, -0.00054346, -0.01337178,
            100.46691572, 35999.37306329, 102.93005885, 0.31795260, -5.11260389, -0.24123856),
        new("mars", 1.52371243, 0.00000097, 0.09336511, 0.00009149, 1.85181869, -0.00724757,
            -4.56813164, 19140.29934243, -23.91744784, 0.45223625, 49.71320984, -0.26852431),
        new("jupiter", 5.20248019, -0.00002864, 0.04853590, 0.00018026, 1.29861416, -0.00322699,
            34.33479152, 3034.90371757, 14.27495244, 0.18199196, 100.29282654, 0.13024619),
        new("saturn", 9.54149883, -0.00003065, 0.05550825, -0.00032044, 2.49424102, 0.00451969,
            50.07571329, 1222.11494724, 92.86136063, 0.54179478, 113.63998702, -0.25015002),
        new("uranus", 19.18797948, -0.00020455, 0.04685740, -0.00001550, 0.77298127, -0.00180155,
            314.20276625, 428.49512595, 172.43404441, 0.09266985, 73.96250215, 0.05739699),
        new("neptune", 30.06952752, 0.00006447, 0.00895439, 0.00000818, 1.77005520, 0.00022400,
            304.22289287, 218.46515314, 46.68158724, 0.01009938, 131.78635853, -0.00606302),
    ],
    [
        new("jupiter", -0.00012452, 0.06064060, -0.35635438, 38.35125000),
        new("saturn", 0.00025899, -0.13434469, 0.87320147, 38.35125000),
        new("uranus", 0.00058331, -0.97731848, 0.17689245, 7.67025000),
        new("neptune", -0.00041348, 0.68346318, -0.10162547, 7.67025000),
    ]);

    public static bool Contains(string bodyId) => Table1.Contains(bodyId);

    /// <summary>구간 전체가 표 1의 유효 구간 안이면 표 1, 조금이라도 벗어나면 표 2. 한 구간에서 두 표를 섞지 않는다.</summary>
    public static StandishTable For(double jdFrom, double jdTo) =>
        jdFrom >= Table1FromJd && jdTo <= Table1ToJd ? Table1 : Table2;
}

/// <summary>근사 요소표 하나와 그 계산식.</summary>
public sealed class StandishTable
{
    private readonly Dictionary<string, StandishRow> _rows;
    private readonly Dictionary<string, StandishTerm> _terms;

    internal StandishTable(IReadOnlyList<StandishRow> rows, IReadOnlyList<StandishTerm> terms)
    {
        (Rows, Terms) = (rows, terms);
        _rows = rows.ToDictionary(r => r.BodyId);
        _terms = terms.ToDictionary(t => t.BodyId);
    }

    public IReadOnlyList<StandishRow> Rows { get; }

    public IReadOnlyList<StandishTerm> Terms { get; }

    public bool Contains(string bodyId) => bodyId == "earth" || _rows.ContainsKey(bodyId);

    public OrbitalElements ElementsAt(string bodyId, double jdTdb)
    {
        StandishRow p = _rows[bodyId];
        double t = (jdTdb - J2000) / DaysPerCentury;
        double peri = p.Peri + p.PeriDot * t;
        double node = p.Node + p.NodeDot * t;
        double m = p.L + p.LDot * t - peri;
        double mDot = p.LDot - p.PeriDot;
        if (_terms.TryGetValue(bodyId, out StandishTerm k))
        {
            (double sin, double cos) = Math.SinCos(k.F * t * DegToRad);
            m += k.B * t * t + k.C * cos + k.S * sin;
            mDot += 2 * k.B * t + k.F * DegToRad * (k.S * cos - k.C * sin);
        }

        return new OrbitalElements(
            CenterOf(bodyId), ElementModel.MeanRates, jdTdb,
            A: p.A + p.ADot * t,
            E: p.E + p.EDot * t,
            IDeg: p.I + p.IDot * t,
            NodeDeg: node,
            ArgpDeg: peri - node,
            M0Deg: Math.IEEERemainder(m, 360.0),
            NDegPerDay: mDot / DaysPerCentury);
    }

    /// <summary>태양 중심 상태 벡터. "earth"는 질량중심에서 달의 영향을 빼서 지구 중심으로 옮긴다.</summary>
    public StateVector HeliocentricState(string bodyId, double jdTdb)
    {
        if (bodyId == "earth")
            return Orbit(EarthMoonBarycenter, jdTdb) - LowPrecisionMoon.GeocentricState(jdTdb) * (1 / EarthMoonBarycenterDivisor);

        StateVector orbit = Orbit(bodyId, jdTdb);
        return CenterOf(bodyId) == ElementCenter.Ssb ? orbit - SunBarycenter.Approximate(jdTdb, this) : orbit;
    }

    /// <summary>요소가 그리는 궤도 위의 상태. 중심 보정은 하지 않는다.</summary>
    internal StateVector Orbit(string bodyId, double jdTdb) => TwoBody.Propagate(ElementsAt(bodyId, jdTdb), jdTdb);

    /// <summary>요소를 어느 중심으로 읽는가. JPL 원문은 구분하지 않으므로 Horizons와 대조해 정했다.</summary>
    /// <remarks>
    /// 태양은 목성·토성 때문에 태양계 질량중심(SSB)에서 약 0.01 AU까지 벗어난다. 표 1을 1810~2050년 35개 시각에서 비교하면
    /// 토성·천왕성·해왕성은 SSB 기준의 거리 오차(RMS)가 태양 중심의 약 55%·39%·21%다. 해왕성은 황경 오차도 59″에서 11″로 준다.
    /// 목성은 반대로 SSB로 읽으면 거리 오차가 57만 km에서 160만 km로 커져 공표 오차의 2배(120만 km)를 넘으므로 태양 중심으로 읽는다.
    /// </remarks>
    private static ElementCenter CenterOf(string bodyId) =>
        bodyId is "saturn" or "uranus" or "neptune" ? ElementCenter.Ssb : ElementCenter.Sun;

    private const string EarthMoonBarycenter = StandishPlanets.EarthMoonBarycenter;
}
