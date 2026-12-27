using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Core.Events;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Time;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris;

public interface INetworkStatus
{
    bool IsOnline { get; }

    /// <summary>종량제 연결 여부. 알 수 없으면 null이며 스케줄러는 종량제로 취급한다.</summary>
    bool? IsMetered { get; }
}

public interface IEphemerisRefresher
{
    bool IsRefreshNeeded(BodyDescriptor body);

    Task<Result<SampleSegment>> RefreshAsync(string bodyId, CancellationToken ct);
}

/// <summary>스케줄러가 요청 직전마다 다시 읽는 외부 조건.</summary>
/// <param name="FetchEnabled">설정 <c>data.fetchEnabled</c>.</param>
/// <param name="AllowMetered">설정 <c>data.meteredFetch</c>.</param>
/// <param name="PolicyAllows">정책 상태가 유휴(<c>DesktopVisible_Idle</c>) 또는 가려짐(<c>Occluded</c>)인지 여부.</param>
/// <param name="VisibleBodies">지금 화면에 보이는 천체.</param>
public sealed record RefreshConditions(bool FetchEnabled, bool AllowMetered, bool PolicyAllows, IReadOnlySet<string> VisibleBodies);

public enum RefreshBlock
{
    None,
    Disabled,
    Offline,
    Metered,
    Policy,
    BreakerOpen,
    DailyLimit,
}

/// <param name="Block">중간에 멈춘 이유. 끝까지 처리했으면 <see cref="RefreshBlock.None"/>.</param>
/// <param name="Pending">멈추면서 남은 천체 수.</param>
public sealed record RefreshSummary(int Succeeded, int Failed, RefreshBlock Block, int Pending);

/// <summary>캐시가 새로 채워졌다. 이 천체를 표시하는 화면은 세그먼트를 다시 받아야 한다.</summary>
public sealed record EphemerisUpdated(string BodyId, string? SolutionId);

/// <summary>예약된 점검이 예외로 끝났다(디스크 오류 등). 스케줄러는 멈추지 않고 다음 점검을 예약한다.</summary>
public sealed record RefreshRoundFailed(Exception Exception);

/// <summary>
/// 캐시 갱신 예약(§5.5.4): 시작 60초 뒤 첫 점검, 이후 24시간 ± 60분. 한 번에 한 천체씩 처리하고,
/// 천체마다 조건을 다시 확인한다. 요청 간격은 <see cref="RequestGate"/>가 지킨다. 시계 불연속이 알려지면 예약을 다시 잡는다.
/// </summary>
public sealed class RefreshScheduler(
    IBodyDirectory bodies,
    IEphemerisRefresher refresher,
    INetworkStatus network,
    FetchCircuitBreaker breaker,
    IFetchAuditLog audit,
    Func<RefreshConditions> conditions,
    IEventBus bus,
    TimeProvider time,
    int dailyLimit = 200) : IAsyncDisposable
{
    public static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan Interval = TimeSpan.FromHours(24);
    public static readonly TimeSpan MaxJitter = TimeSpan.FromMinutes(60);

    /// <summary>오프라인이나 전체화면처럼 곧 풀릴 수 있는 이유로 멈췄을 때 다시 확인하는 간격.</summary>
    public static readonly TimeSpan RecheckInterval = TimeSpan.FromMinutes(15);

    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _round = new(1, 1);
    private readonly Lock _gate = new();
    private CancellationTokenSource? _wait;
    private Task? _loop;
    private IDisposable? _clockChanges;
    private bool _restart;
    private RefreshBlock _lastBlock;

    /// <summary>예약을 시작한다. 두 번 불러도 한 번만 돈다.</summary>
    public void Start()
    {
        lock (_gate)
        {
            _clockChanges ??= bus.Subscribe<ClockDiscontinuity>(_ => Reschedule());
            _loop ??= Task.Run(() => LoopAsync(_stop.Token));
        }
    }

    /// <summary>
    /// 다음 점검을 <see cref="StartupDelay"/> 뒤로 다시 잡는다. 네트워크 복구나 데이터 설정 변경 때 부른다.
    /// 한 바퀴 도는 중이면 끝난 뒤에 적용한다.
    /// </summary>
    public void Reschedule()
    {
        lock (_gate)
        {
            _restart = true;
            _wait?.Cancel();
        }
    }

    /// <summary>갱신이 필요한 천체를 처리 순서대로 돌려준다: 보이는 천체, 달, 내행성, 나머지, 플러그인.</summary>
    public IReadOnlyList<BodyDescriptor> Queue(IReadOnlySet<string> visible) =>
        [.. bodies.Bodies.Where(refresher.IsRefreshNeeded).OrderBy(b => Priority(b, visible))];

    /// <summary>한 바퀴 처리한다. 이미 도는 중이면 끝나기를 기다렸다가 다시 점검한다.</summary>
    public async Task<RefreshSummary> RunOnceAsync(CancellationToken ct)
    {
        await _round.WaitAsync(ct);
        try
        {
            IReadOnlyList<BodyDescriptor> queue = Queue(conditions().VisibleBodies);
            int succeeded = 0, failed = 0;
            for (int i = 0; i < queue.Count; i++)
            {
                RefreshBlock block = Check();
                ReportBlock(block);
                if (block != RefreshBlock.None)
                    return new RefreshSummary(succeeded, failed, block, queue.Count - i);

                Result<SampleSegment> result = await refresher.RefreshAsync(queue[i].Id, ct);
                if (result.IsOk)
                {
                    succeeded++;
                    bus.Publish(new EphemerisUpdated(queue[i].Id, result.Value.SolutionId));
                }
                else
                {
                    failed++;
                }
            }

            return new RefreshSummary(succeeded, failed, RefreshBlock.None, 0);
        }
        finally
        {
            _round.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _clockChanges?.Dispose();
        await _stop.CancelAsync();
        if (_loop is not null)
            await _loop;
        _stop.Dispose();
        _round.Dispose();
    }

    private async Task LoopAsync(CancellationToken stop)
    {
        TimeSpan delay = StartupDelay;
        try
        {
            while (true)
            {
                if (!await WaitAsync(delay, stop))
                {
                    delay = StartupDelay;
                    continue;
                }

                delay = RecheckInterval;
                try
                {
                    RefreshSummary summary = await RunOnceAsync(stop);
                    bus.Publish(summary);
                    if (summary.Block == RefreshBlock.None)
                        delay = Interval + MaxJitter * (2 * Random.Shared.NextDouble() - 1);
                }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    bus.Publish(new RefreshRoundFailed(ex));
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
    }

    /// <returns>끝까지 기다렸으면 true, <see cref="Reschedule"/>로 깨어났으면 false.</returns>
    private async Task<bool> WaitAsync(TimeSpan delay, CancellationToken stop)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(stop);
        lock (_gate)
        {
            if (_restart)
            {
                _restart = false;
                return false;
            }

            _wait = wait;
        }

        try
        {
            await Task.Delay(delay, time, wait.Token);
            return true;
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            return false;
        }
        finally
        {
            lock (_gate)
            {
                _wait = null;
                _restart = false;
            }
        }
    }

    private RefreshBlock Check()
    {
        RefreshConditions current = conditions();
        if (!current.FetchEnabled)
            return RefreshBlock.Disabled;
        if (!network.IsOnline)
            return RefreshBlock.Offline;
        if (!current.AllowMetered && network.IsMetered != false)
            return RefreshBlock.Metered;
        if (!current.PolicyAllows)
            return RefreshBlock.Policy;
        if (breaker.IsBlocking)
            return RefreshBlock.BreakerOpen;
        DateTimeOffset now = time.GetUtcNow();
        return audit.CountSentBetween(now - TimeSpan.FromDays(1), now) >= dailyLimit ? RefreshBlock.DailyLimit : RefreshBlock.None;
    }

    // 15분마다 같은 이유가 쌓이지 않도록 이유가 바뀔 때만 감사 로그에 남긴다. 사용자가 끈 경우는 기록하지 않는다.
    private void ReportBlock(RefreshBlock block)
    {
        if (block == _lastBlock)
            return;
        _lastBlock = block;
        string? outcome = block switch
        {
            RefreshBlock.Offline => "skipped_offline",
            RefreshBlock.Metered => "skipped_metered",
            RefreshBlock.Policy or RefreshBlock.DailyLimit => "skipped_policy",
            RefreshBlock.BreakerOpen => "skipped_breaker",
            _ => null,
        };
        if (outcome is not null)
        {
            DateTimeOffset now = time.GetUtcNow();
            audit.Append(new FetchAuditEntry(now, now, null, "scheduler", "{}", 1, outcome, ErrorCode: block.ToString()));
        }
    }

    private static int Priority(BodyDescriptor body, IReadOnlySet<string> visible) => body switch
    {
        _ when visible.Contains(body.Id) => 0,
        { IsUserDefined: true } => 4,
        { EphemClass: "moon" } => 1,
        { EphemClass: "planet_inner" } => 2,
        _ => 3,
    };
}
