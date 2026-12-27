namespace OrcusSolarSystemWallpaperMachine.Ephemeris;

public static class AstroConstants
{
    public const double J2000 = 2451545.0;
    public const double DaysPerCentury = 36525.0;
    public const double SecondsPerDay = 86400.0;
    public const double AuKm = 149_597_870.7;

    /// <summary>k² [AU³/day²].</summary>
    public const double SunGm = 2.959_122_082_855_9e-4;

    /// <summary>1 + (지구 질량 / 달 질량). 지구-달 질량중심에서 지구 중심까지의 거리 비율의 역수.</summary>
    public const double EarthMoonBarycenterDivisor = 82.30057;

    public const double DegToRad = Math.PI / 180.0;

    /// <summary>IAU76 황도 경사 84381.448″. Horizons의 "Ecliptic of J2000.0"과 같은 정의.</summary>
    public const double ObliquityRad = 84381.448 / 3600.0 * DegToRad;
}
