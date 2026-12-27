using static OrcusSolarSystemWallpaperMachine.Ephemeris.AstroConstants;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;

/// <summary>
/// 저정밀 달 이론(최종 폴백). Meeus "Astronomical Algorithms" 47장 주요 항 절단식.
/// 결과는 지구 중심, ECLIPJ2000.
/// </summary>
public static class LowPrecisionMoon
{
    // D, M, M', F의 배수와 진폭: 경도 [1e-6°](sin), 거리 [m](cos)
    private static readonly (int D, int M, int Mp, int F, double Lon, double Dist)[] LonDistTerms =
    [
        (0, 0, 1, 0, 6288774, -20905355), (2, 0, -1, 0, 1274027, -3699111), (2, 0, 0, 0, 658314, -2955968),
        (0, 0, 2, 0, 213618, -569925), (0, 1, 0, 0, -185116, 48888), (0, 0, 0, 2, -114332, -3149),
        (2, 0, -2, 0, 58793, 246158), (2, -1, -1, 0, 57066, -152138), (2, 0, 1, 0, 53322, -170733),
        (2, -1, 0, 0, 45758, -204586), (0, 1, -1, 0, -40923, -129620), (1, 0, 0, 0, -34720, 108743),
        (0, 1, 1, 0, -30383, 104755), (2, 0, 0, -2, 15327, 10321), (0, 0, 1, 2, -12528, 0),
        (0, 0, 1, -2, 10980, 79661), (4, 0, -1, 0, 10675, -34782), (0, 0, 3, 0, 10034, -23210),
        (4, 0, -2, 0, 8548, -21636), (2, 1, -1, 0, -7888, 24208), (2, 1, 0, 0, -6766, 30824),
    ];

    private static readonly (int D, int M, int Mp, int F, double Lat)[] LatTerms =
    [
        (0, 0, 0, 1, 5128122), (0, 0, 1, 1, 280602), (0, 0, 1, -1, 277693), (2, 0, 0, -1, 173237),
        (2, 0, -1, 1, 55413), (2, 0, -1, -1, 46271), (2, 0, 0, 1, 32573), (0, 0, 2, 1, 17198),
        (2, 0, 1, -1, 9266), (0, 0, 2, -1, 8822), (2, -1, 0, -1, 8216),
    ];

    public static StateVector GeocentricState(double jdTdb)
    {
        const double h = 0.01; // 속도는 중앙 차분(일)
        (double x, double y, double z) = Position(jdTdb);
        (double x0, double y0, double z0) = Position(jdTdb - h);
        (double x1, double y1, double z1) = Position(jdTdb + h);
        return new StateVector(x, y, z, (x1 - x0) / (2 * h), (y1 - y0) / (2 * h), (z1 - z0) / (2 * h));
    }

    private static (double X, double Y, double Z) Position(double jdTdb)
    {
        double t = (jdTdb - J2000) / DaysPerCentury;
        double meanLon = 218.3164477 + t * (481267.88123421 - t * 0.0015786);
        double d = (297.8501921 + t * (445267.1114034 - t * 0.0018819)) * DegToRad;
        double m = (357.5291092 + t * (35999.0502909 - t * 0.0001536)) * DegToRad;
        double mp = (134.9633964 + t * (477198.8675055 + t * 0.0087414)) * DegToRad;
        double f = (93.2720950 + t * (483202.0175233 - t * 0.0036539)) * DegToRad;
        double ecc = 1 - t * (0.002516 + t * 0.0000074); // 태양 근점 이각 항의 지구 이심률 보정

        double lonSum = 0, distSum = 0, latSum = 0;
        foreach (var term in LonDistTerms)
        {
            (double sin, double cos) = Math.SinCos(term.D * d + term.M * m + term.Mp * mp + term.F * f);
            double k = term.M == 0 ? 1 : ecc;
            lonSum += k * term.Lon * sin;
            distSum += k * term.Dist * cos;
        }

        foreach (var term in LatTerms)
            latSum += (term.M == 0 ? 1 : ecc) * term.Lat * Math.Sin(term.D * d + term.M * m + term.Mp * mp + term.F * f);

        // 당일 황도 기준 경도를 일반 세차로 J2000에 맞춘다.
        double lon = (meanLon + lonSum * 1e-6 - t * (1.396971 + t * 0.0003086)) * DegToRad;
        double lat = latSum * 1e-6 * DegToRad;
        double r = (385000.56 + distSum * 1e-3) / AuKm;
        (double sinLon, double cosLon) = Math.SinCos(lon);
        (double sinLat, double cosLat) = Math.SinCos(lat);
        return (r * cosLat * cosLon, r * cosLat * sinLon, r * sinLat);
    }
}
