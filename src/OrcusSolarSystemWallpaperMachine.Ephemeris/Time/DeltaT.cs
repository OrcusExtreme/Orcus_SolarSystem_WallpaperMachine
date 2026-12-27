namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Time;

/// <summary>1972년 이전의 TT − UT [s]. Espenak–Meeus 다항식.</summary>
public static class DeltaT
{
    public static double Seconds(double jd)
    {
        double y = 2000.0 + (jd - 2451544.5) / 365.2425;
        switch (y)
        {
            case >= 1961:
            {
                double t = y - 1975;
                return 45.45 + t * (1.067 + t * (-1.0 / 260 - t / 718));
            }
            case >= 1941:
            {
                double t = y - 1950;
                return 29.07 + t * (0.407 + t * (-1.0 / 233 + t / 2547));
            }
            case >= 1920:
            {
                double t = y - 1920;
                return 21.20 + t * (0.84493 + t * (-0.076100 + t * 0.0020936));
            }
            case >= 1900:
            {
                double t = y - 1900;
                return -2.79 + t * (1.494119 + t * (-0.0598939 + t * (0.0061966 - t * 0.000197)));
            }
            default:
            {
                // 지원 범위(1900~2100) 밖. 장기 포물선 근사.
                double u = (y - 1820) / 100;
                return -20 + 32 * u * u;
            }
        }
    }
}
