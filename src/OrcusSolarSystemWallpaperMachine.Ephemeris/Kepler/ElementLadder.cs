using static OrcusSolarSystemWallpaperMachine.Ephemeris.AstroConstants;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;

/// <summary>에포크 사다리: 여러 에포크의 접촉 요소 중 가장 가까운 세트를 고른다.</summary>
public static class ElementLadder
{
    public static OrbitalElements? Nearest(IReadOnlyList<OrbitalElements> elements, double jdTdb)
    {
        OrbitalElements? best = null;
        double bestDistance = double.PositiveInfinity;
        foreach (OrbitalElements el in elements)
        {
            double distance = Math.Abs(el.EpochJdTdb - jdTdb);
            if (distance < bestDistance)
                (best, bestDistance) = (el, distance);
        }

        return best;
    }

    /// <summary>천체별 사다리 간격 [일]. 에포크는 J2000에 정렬한다.</summary>
    public static double SpacingDays(string bodyId) => bodyId switch
    {
        "ceres" => 365.25,
        "sedna" => 25 * 365.25,
        _ => 10 * 365.25,
    };

    /// <summary>주어진 시각에 가장 가까운 사다리 에포크.</summary>
    public static double NearestEpoch(string bodyId, double jdTdb)
    {
        double spacing = SpacingDays(bodyId);
        return J2000 + Math.Round((jdTdb - J2000) / spacing) * spacing;
    }
}
