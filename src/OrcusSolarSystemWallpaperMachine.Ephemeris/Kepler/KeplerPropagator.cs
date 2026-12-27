using OrcusSolarSystemWallpaperMachine.Ephemeris.Moons;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;

public interface IOrbitalPropagator
{
    bool CanPropagate(string bodyId);

    /// <summary>요소의 중심 좌표계에서의 상태 벡터.</summary>
    StateVector Propagate(in OrbitalElements elements, double jdTdb);

    /// <summary>천체의 카탈로그 원점(<see cref="BodyDescriptor.CenterId"/>) 기준 상태 벡터.</summary>
    StateVector PropagateBody(string bodyId, double jdTdb);

    /// <summary>격자 샘플을 채운다. 구간 안에서 불연속이 생기지 않도록 요소 세트는 하나만 쓴다.</summary>
    void FillGrid(string bodyId, double jdStart, double stepDays, Span<StateVector> destination);

    AccuracyClass EstimateAccuracy(string bodyId, double jdFrom, double jdTo);
}

/// <summary>오프라인 폴백 전파기: 8행성(Standish), 에포크 사다리, 태양, 달, 위성.</summary>
public sealed class KeplerPropagator(IBodyDirectory bodies, IElementsSource elements, SunBarycenter sun) : IOrbitalPropagator
{
    public bool CanPropagate(string bodyId) =>
        bodies.Find(bodyId) is { } body &&
        (bodyId is "sun" or "moon" || StandishPlanets.Contains(bodyId) ||
         body.Moon is { Mode: not MoonMode.Schematic } || elements.GetElements(bodyId).Count > 0);

    public StateVector Propagate(in OrbitalElements el, double jdTdb) => TwoBody.Propagate(el, jdTdb);

    public StateVector PropagateBody(string bodyId, double jdTdb)
    {
        Span<StateVector> one = stackalloc StateVector[1];
        FillGrid(bodyId, jdTdb, 1, one);
        return one[0];
    }

    public void FillGrid(string bodyId, double jdStart, double stepDays, Span<StateVector> destination)
    {
        Func<double, StateVector> at = Resolve(bodyId, jdStart, jdStart + stepDays * (destination.Length - 1));
        for (int i = 0; i < destination.Length; i++)
            destination[i] = at(jdStart + i * stepDays);
    }

    public AccuracyClass EstimateAccuracy(string bodyId, double jdFrom, double jdTo) =>
        StandishPlanets.Contains(bodyId) &&
        StandishPlanets.For(jdFrom, jdTo) == StandishPlanets.Table2
            ? AccuracyClass.ApproxLongTerm
            : AccuracyClass.Approx;

    private Func<double, StateVector> Resolve(string bodyId, double jdFrom, double jdTo)
    {
        BodyDescriptor body = bodies.Find(bodyId)
            ?? throw new ArgumentException($"카탈로그에 없는 천체입니다: {bodyId}", nameof(bodyId));
        if (bodyId == "sun")
            return sun.StateAt;
        if (bodyId == "moon")
            return LowPrecisionMoon.GeocentricState;
        if (StandishPlanets.Contains(bodyId))
        {
            StandishTable table = StandishPlanets.For(jdFrom, jdTo);
            return jd => table.HeliocentricState(bodyId, jd);
        }

        if (body.Moon is { Mode: not MoonMode.Schematic } moon)
            return jd => MoonPropagator.Propagate(moon, jd);

        OrbitalElements el = ElementLadder.Nearest(elements.GetElements(bodyId), 0.5 * (jdFrom + jdTo))
            ?? throw new InvalidOperationException($"궤도요소가 없습니다: {bodyId}");
        return el.Center == ElementCenter.Ssb && body.CenterId == "sun"
            ? jd => TwoBody.Propagate(el, jd) - sun.StateAt(jd)
            : jd => TwoBody.Propagate(el, jd);
    }
}
