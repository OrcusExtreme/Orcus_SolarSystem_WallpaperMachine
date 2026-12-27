using OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris;

/// <param name="Data">Count × 6.</param>
public sealed record StoredSamples(double[] Data, string? SolutionId);

/// <summary>격자 샘플 저장소(cache.db, seed.db).</summary>
public interface ISampleStore
{
    /// <summary>격자 전체를 덮을 때만 값을 반환한다. 일부만 있으면 null.</summary>
    StoredSamples? TryRead(string bodyId, string center, SampleGrid grid);
}

public sealed record EphemerisCoverage(
    string BodyId,
    string Center,
    double JdStart,
    double JdEnd,
    double StepDays,
    string? SolutionId,
    DateTimeOffset FetchedUtc,
    DateTimeOffset ExpiresUtc,
    DateTimeOffset? BlockedUntilUtc);

/// <summary>쓰기 가능한 Horizons 수신 캐시.</summary>
public interface IEphemerisCache : ISampleStore
{
    EphemerisCoverage? GetCoverage(string bodyId, string center);

    /// <summary>샘플과 커버리지를 한 트랜잭션으로 저장한다. 궤도해가 바뀌었으면 이전 샘플을 먼저 지운다.</summary>
    void Store(SampleSegment segment, SampleGrid grid, string payloadSha256, long runId, DateTimeOffset fetchedUtc, DateTimeOffset expiresUtc);

    /// <summary>지정 시각까지 이 천체의 요청을 막는다. 기존 샘플은 유지한다.</summary>
    void Block(string bodyId, string center, double stepDays, long runId, DateTimeOffset nowUtc, DateTimeOffset untilUtc);
}
