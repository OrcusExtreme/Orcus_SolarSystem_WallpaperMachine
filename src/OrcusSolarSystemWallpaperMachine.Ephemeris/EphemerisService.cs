using OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris;

public interface IEphemerisProvider
{
    /// <summary>요청 구간을 격자에 맞춰 양끝 1칸 여유를 두고 반환한다. 네트워크를 기다리지 않는다(INV-4).</summary>
    /// <returns>어떤 소스로도 만들 수 없으면 null.</returns>
    SampleSegment? GetSegment(string bodyId, double jdFrom, double jdTo);

    /// <summary>진단·도구용 단일 시각 조회.</summary>
    EphemerisState? GetState(string bodyId, double jdTdb);
}

public sealed record EphemerisState(
    StateVector State, string Center, EphemerisSource Source, AccuracyClass Accuracy, string? SolutionId);

/// <summary>소스 선택: cache(Horizons 수신분) → seed → 케플러. 한 세그먼트는 한 소스로만 만든다.</summary>
public sealed class EphemerisService(
    IBodyDirectory bodies, IOrbitalPropagator propagator, ISampleStore? cache = null, ISampleStore? seed = null)
    : IEphemerisProvider
{
    public SampleSegment? GetSegment(string bodyId, double jdFrom, double jdTo)
    {
        if (bodies.Find(bodyId) is not { } body)
            return null;
        SampleGrid grid = SampleGrid.Covering(jdFrom, jdTo, body.StepDays, margin: 1);

        SampleSegment Segment(double[] data, EphemerisSource source, AccuracyClass accuracy, string? solution) =>
            new(bodyId, body.CenterId, grid.JdStart, grid.StepDays, grid.Count, data, source, accuracy, solution);

        if (cache?.TryRead(bodyId, body.CenterId, grid) is { } cached)
            return Segment(cached.Data, EphemerisSource.Horizons, AccuracyClass.Precise, cached.SolutionId);
        if (seed?.TryRead(bodyId, body.CenterId, grid) is { } seeded)
            return Segment(seeded.Data, EphemerisSource.Seed, AccuracyClass.Precise, seeded.SolutionId);
        if (!propagator.CanPropagate(bodyId))
            return null;

        var states = new StateVector[grid.Count];
        propagator.FillGrid(bodyId, grid.JdStart, grid.StepDays, states);
        var data = new double[grid.Count * 6];
        for (int i = 0; i < states.Length; i++)
            states[i].CopyTo(data.AsSpan(i * 6));
        return Segment(data, EphemerisSource.Kepler, propagator.EstimateAccuracy(bodyId, grid.JdStart, grid.JdEnd), null);
    }

    public EphemerisState? GetState(string bodyId, double jdTdb) =>
        GetSegment(bodyId, jdTdb, jdTdb) is { } segment && HermiteInterpolator.TryInterpolate(segment, jdTdb, out StateVector state)
            ? new EphemerisState(state, segment.Center, segment.Source, segment.Accuracy, segment.SolutionId)
            : null;

    /// <summary>캐시·시드에서 태양의 SSB 상태를 읽는다. <see cref="SunBarycenter"/>의 샘플러로 쓴다.</summary>
    public static StateVector? SampleSun(ISampleStore? cache, ISampleStore? seed, double stepDays, double jdTdb)
    {
        SampleGrid grid = SampleGrid.Covering(jdTdb, jdTdb, stepDays);
        StoredSamples? stored = cache?.TryRead("sun", "ssb", grid) ?? seed?.TryRead("sun", "ssb", grid);
        if (stored is null)
            return null;
        double s = (jdTdb - grid.JdStart) / stepDays;
        int i = Math.Clamp((int)s, 0, grid.Count - 2);
        return HermiteInterpolator.Interpolate(
            StateVector.FromSpan(stored.Data.AsSpan(i * 6, 6)),
            StateVector.FromSpan(stored.Data.AsSpan((i + 1) * 6, 6)),
            stepDays,
            s - i);
    }
}
