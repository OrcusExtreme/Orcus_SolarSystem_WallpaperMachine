using OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;
using static OrcusSolarSystemWallpaperMachine.Ephemeris.AstroConstants;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Moons;

/// <summary>모행성 중심 평균 요소로 위성을 전파하고 기준면을 ECLIPJ2000으로 회전한다.</summary>
public static class MoonPropagator
{
    public static StateVector Propagate(MoonOrbit orbit, double jdTdb)
    {
        if (orbit.Mode == MoonMode.Schematic)
            throw new InvalidOperationException("궤도가 확정되지 않은 위성은 위치를 계산할 수 없습니다.");

        var elements = new OrbitalElements(
            ElementCenter.Parent, ElementModel.Osculating, orbit.EpochJdTdb,
            orbit.AKm / AuKm, orbit.E, orbit.IncDeg, orbit.NodeDeg, orbit.ArgpDeg, orbit.M0Deg,
            360.0 / orbit.PeriodD);
        StateVector local = TwoBody.Propagate(elements, jdTdb);
        if (orbit.RefPlane == MoonReferencePlane.Ecliptic)
            return local;
        if (orbit.PoleRaDeg is not { } ra || orbit.PoleDecDeg is not { } dec)
            throw new InvalidOperationException("기준면의 극 방향이 필요합니다.");
        return PlaneToEcliptic(local, ra, dec);
    }

    /// <summary>극이 (ra, dec)인 기준면 좌표를 ICRF를 거쳐 황도 J2000으로 옮긴다.</summary>
    public static StateVector PlaneToEcliptic(StateVector v, double poleRaDeg, double poleDecDeg)
    {
        (double sa, double ca) = Math.SinCos(poleRaDeg * DegToRad);
        (double sd, double cd) = Math.SinCos(poleDecDeg * DegToRad);
        (double se, double ce) = Math.SinCos(ObliquityRad);

        (double X, double Y, double Z) Map(double x, double y, double z)
        {
            // 기준면 축: 교선 N = (−sin α, cos α, 0), 극 P, 그리고 P × N
            double ix = -sa * x - sd * ca * y + cd * ca * z;
            double iy = ca * x - sd * sa * y + cd * sa * z;
            double iz = cd * y + sd * z;
            return (ix, ce * iy + se * iz, -se * iy + ce * iz);
        }

        (double px, double py, double pz) = Map(v.X, v.Y, v.Z);
        (double vx, double vy, double vz) = Map(v.Vx, v.Vy, v.Vz);
        return new StateVector(px, py, pz, vx, vy, vz);
    }
}
