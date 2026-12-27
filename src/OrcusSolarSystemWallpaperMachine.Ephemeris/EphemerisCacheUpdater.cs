using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Time;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris;

/// <summary>천체 하나의 캐시 창을 Horizons에서 받아 저장한다. 주기 실행은 <see cref="RefreshScheduler"/>의 몫이다.</summary>
public sealed class EphemerisCacheUpdater(
    IBodyDirectory bodies, IEphemerisCache cache, HorizonsClient client, TimeScales timeScales, TimeProvider time)
    : IEphemerisRefresher
{
    private const double Year = 365.25;
    private static readonly TimeSpan PermanentBlock = TimeSpan.FromDays(7);
    private static readonly TimeSpan ValidationBlock = TimeSpan.FromDays(1);

    /// <summary>현재 기준 캐시 창 [일]: 뒤쪽, 앞쪽(§5.5.3).</summary>
    public static (double Back, double Forward) Window(BodyDescriptor body) => (body.Id, body.EphemClass) switch
    {
        ("sedna", _) => (5 * Year, 20 * Year),
        (_, "moon") => (15, 75),
        (_, "planet_inner") => (60, 730),
        (_, "small_body") => (Year, 5 * Year),
        (_, "spacecraft") => (30, 365),
        _ => (2 * Year, 10 * Year),
    };

    /// <summary>
    /// 미수신, 만료, 앞쪽 여유 50% 미만, 현재 시각이 수신 구간보다 앞(시계를 뒤로 돌린 경우) 중 하나면 갱신이 필요하다.
    /// 차단 중이면 필요 없다. 차단이 최대 기간보다 많이 남았다면 시계가 바뀐 것이므로 무시한다.
    /// </summary>
    public bool IsRefreshNeeded(BodyDescriptor body)
    {
        if (body.HorizonsCommand is null)
            return false;
        DateTimeOffset now = time.GetUtcNow();
        EphemerisCoverage? coverage = cache.GetCoverage(body.Id, body.CenterId);
        if (coverage is null)
            return true;
        if (coverage.BlockedUntilUtc is { } until && until > now && until - now <= PermanentBlock)
            return false;
        double jdNow = timeScales.UtcToTdb(now);
        return now > coverage.ExpiresUtc || jdNow < coverage.JdStart || coverage.JdEnd - jdNow < Window(body).Forward * 0.5;
    }

    public async Task<Result<SampleSegment>> RefreshAsync(string bodyId, CancellationToken ct = default)
    {
        if (bodies.Find(bodyId) is not { HorizonsCommand: { } command } body)
            return new Error("no_horizons_command", $"Horizons 지정자가 없는 천체입니다: {bodyId}");

        double now = timeScales.UtcToTdb(time.GetUtcNow());
        (double back, double forward) = Window(body);
        SampleGrid grid = SampleGrid.Covering(now - back, now + forward, body.StepDays);

        Result<Fetched<HorizonsTable<VectorRow>>> fetched = await FetchAsync(body, command, grid, ct);
        if (fetched.Error is HorizonsError { Class: HorizonsErrorClass.Permanent } && body.HorizonsAltCommand is { } alt)
            fetched = await FetchAsync(body, alt, grid, ct);

        DateTimeOffset finished = time.GetUtcNow();
        if (!fetched.IsOk)
        {
            TimeSpan? block = (fetched.Error as HorizonsError)?.Class switch
            {
                HorizonsErrorClass.Permanent => PermanentBlock,
                HorizonsErrorClass.Validation => ValidationBlock,
                _ => null,
            };
            if (block is { } duration)
                cache.Block(body.Id, body.CenterId, body.StepDays, 0, finished, finished + duration);
            return fetched.Error;
        }

        HorizonsTable<VectorRow> table = fetched.Value.Table;
        SampleSegment segment = table.ToSegment(body.Id, body.CenterId, grid);
        cache.Store(segment, grid, table.PayloadSha256, fetched.Value.RunId, finished, finished.AddDays(body.TtlDays));
        return segment;
    }

    private Task<Result<Fetched<HorizonsTable<VectorRow>>>> FetchAsync(
        BodyDescriptor body, string command, SampleGrid grid, CancellationToken ct) =>
        client.FetchVectorsAsync(body.Id, HorizonsRequestBuilder.Vectors(command, body.HorizonsCenter, grid), ct);
}
