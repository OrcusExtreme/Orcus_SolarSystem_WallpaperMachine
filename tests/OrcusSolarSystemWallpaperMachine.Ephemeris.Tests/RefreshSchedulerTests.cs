using System.Collections.Concurrent;
using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Core.Events;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Time;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Tests;

/// <summary>§5.5.4 갱신 예약. 네트워크 대신 가짜 갱신기를 쓴다.</summary>
public sealed class RefreshSchedulerTests : IAsyncDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

    private readonly ManualTimeProvider _time = new(Start);
    private readonly EventBus _bus = new();
    private readonly InMemoryFetchAuditLog _audit = new();
    private readonly FakeNetwork _network = new();
    private readonly FakeRefresher _refresher = new();
    private readonly FetchCircuitBreaker _breaker;
    private readonly RefreshScheduler _scheduler;
    private readonly ConcurrentQueue<RefreshSummary> _rounds = new();
    private readonly ConcurrentQueue<string> _updated = new();
    private RefreshConditions _conditions = new(FetchEnabled: true, AllowMetered: false, PolicyAllows: true, new HashSet<string>());

    public RefreshSchedulerTests()
    {
        _bus.Subscribe<RefreshSummary>(_rounds.Enqueue);
        _bus.Subscribe<EphemerisUpdated>(e => _updated.Enqueue(e.BodyId));
        _breaker = new FetchCircuitBreaker(_time);
        _scheduler = new RefreshScheduler(new FakeDirectory(), _refresher, _network, _breaker, _audit, () => _conditions, _bus, _time, dailyLimit: 3);
    }

    public ValueTask DisposeAsync() => _scheduler.DisposeAsync();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task WaitForTimer() => Eventually.Until(() => _time.NextTimer is not null, "예약된 타이머가 없습니다.");

    [Fact]
    public void Visible_bodies_go_first_then_moon_inner_planets_others_and_plugins()
    {
        Assert.Equal(["moon", "mercury", "jupiter", "orcus", "probe"], _scheduler.Queue(new HashSet<string>()).Select(b => b.Id));
        Assert.Equal(["probe", "orcus", "moon", "mercury", "jupiter"], _scheduler.Queue(new HashSet<string> { "orcus", "probe" }).Select(b => b.Id));

        _refresher.Fresh.Add("moon");
        Assert.DoesNotContain("moon", _scheduler.Queue(new HashSet<string>()).Select(b => b.Id));
    }

    [Fact]
    public async Task Round_refreshes_every_stale_body_once_and_skips_failures()
    {
        _refresher.Failing.Add("mercury");

        RefreshSummary summary = await _scheduler.RunOnceAsync(Ct);

        Assert.Equal(new RefreshSummary(4, 1, RefreshBlock.None, 0), summary);
        Assert.Equal(["moon", "mercury", "jupiter", "orcus", "probe"], _refresher.Requested);
        Assert.Equal(["moon", "jupiter", "orcus", "probe"], _updated);
        Assert.Equal(new RefreshSummary(0, 1, RefreshBlock.None, 0), await _scheduler.RunOnceAsync(Ct)); // 실패한 천체만 다시
    }

    [Theory]
    [InlineData(RefreshBlock.Disabled, null)]
    [InlineData(RefreshBlock.Offline, "skipped_offline")]
    [InlineData(RefreshBlock.Metered, "skipped_metered")]
    [InlineData(RefreshBlock.Policy, "skipped_policy")]
    [InlineData(RefreshBlock.BreakerOpen, "skipped_breaker")]
    [InlineData(RefreshBlock.DailyLimit, "skipped_policy")]
    public async Task Nothing_is_requested_while_a_condition_fails(RefreshBlock block, string? outcome)
    {
        switch (block)
        {
            case RefreshBlock.Disabled:
                _conditions = _conditions with { FetchEnabled = false };
                break;
            case RefreshBlock.Offline:
                _network.IsOnline = false;
                break;
            case RefreshBlock.Metered:
                _network.IsMetered = true;
                break;
            case RefreshBlock.Policy:
                _conditions = _conditions with { PolicyAllows = false };
                break;
            case RefreshBlock.BreakerOpen:
                _breaker.OnFailure(global: true);
                break;
            case RefreshBlock.DailyLimit:
                for (int i = 0; i < 3; i++)
                    _audit.Append(new FetchAuditEntry(Start, Start, "sun", "horizons.vectors", "{}", 1, "ok"));
                break;
        }

        int before = _audit.Entries.Count;
        Assert.Equal(new RefreshSummary(0, 0, block, 5), await _scheduler.RunOnceAsync(Ct));
        Assert.Equal(new RefreshSummary(0, 0, block, 5), await _scheduler.RunOnceAsync(Ct));

        Assert.Empty(_refresher.Requested);
        // 같은 이유는 한 번만 남기고, 건너뛴 기록은 일일 상한에 들어가지 않는다.
        Assert.Equal(outcome is null ? [] : [outcome], _audit.Entries.Skip(before).Select(e => e.Outcome));
    }

    [Fact]
    public async Task Unknown_connection_cost_counts_as_metered_unless_the_user_allows_it()
    {
        _network.IsMetered = null;
        Assert.Equal(RefreshBlock.Metered, (await _scheduler.RunOnceAsync(Ct)).Block);

        _conditions = _conditions with { AllowMetered = true };
        Assert.Equal(5, (await _scheduler.RunOnceAsync(Ct)).Succeeded);
    }

    [Fact]
    public async Task Conditions_are_checked_again_before_each_body()
    {
        _refresher.OnRequest = id => _network.IsOnline = id != "mercury";

        Assert.Equal(new RefreshSummary(2, 0, RefreshBlock.Offline, 3), await _scheduler.RunOnceAsync(Ct));

        _network.IsOnline = true;
        _refresher.OnRequest = null;
        Assert.Equal(new RefreshSummary(3, 0, RefreshBlock.None, 0), await _scheduler.RunOnceAsync(Ct));
    }

    [Fact]
    public async Task First_check_runs_after_a_minute_then_daily_with_jitter()
    {
        _scheduler.Start();
        _scheduler.Start();
        await WaitForTimer();
        Assert.Equal(RefreshScheduler.StartupDelay, _time.NextTimer);
        _time.Advance(TimeSpan.FromSeconds(59));
        Assert.Empty(_refresher.Requested);

        _time.Advance(TimeSpan.FromSeconds(1));
        await Eventually.Until(() => _rounds.Count == 1 && _time.NextTimer is not null, "첫 점검이 끝나지 않았습니다.");

        Assert.Equal(5, _refresher.Requested.Count);
        Assert.InRange(_time.NextTimer!.Value.TotalHours, 23, 25);
        _time.Advance(_time.NextTimer.Value);
        await Eventually.Until(() => _rounds.Count == 2, "다음 점검이 실행되지 않았습니다.");
        Assert.Equal(5, _refresher.Requested.Count);
    }

    [Fact]
    public async Task Blocked_round_is_retried_sooner()
    {
        _network.IsOnline = false;
        _scheduler.Start();
        await WaitForTimer();
        _time.Advance(RefreshScheduler.StartupDelay);
        await Eventually.Until(() => _rounds.Count == 1 && _time.NextTimer is not null, "첫 점검이 끝나지 않았습니다.");
        Assert.Equal(RefreshScheduler.RecheckInterval, _time.NextTimer);

        _network.IsOnline = true;
        _time.Advance(RefreshScheduler.RecheckInterval);
        await Eventually.Until(() => _rounds.Count == 2, "다시 확인하지 않았습니다.");
        Assert.Equal(5, _refresher.Requested.Count);
    }

    /// <summary>T-EPH-009: 시계가 크게 바뀌면 하루를 기다리지 않고 1분 뒤에 다시 점검한다.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(3652.5)]
    [InlineData(-3652.5)]
    public async Task Clock_discontinuity_reschedules_the_next_check(double days)
    {
        var monitor = new ClockDiscontinuityMonitor(_time, _bus);
        _scheduler.Start();
        await WaitForTimer();
        _time.Advance(RefreshScheduler.StartupDelay);
        await Eventually.Until(() => _rounds.Count == 1 && _time.NextTimer is not null, "첫 점검이 끝나지 않았습니다.");
        _refresher.Fresh.Clear();

        _time.ShiftWallClock(TimeSpan.FromDays(days));
        monitor.Tick();

        await Eventually.Until(() => _time.NextTimer == RefreshScheduler.StartupDelay, "예약이 다시 잡히지 않았습니다.");
        _time.Advance(RefreshScheduler.StartupDelay);
        await Eventually.Until(() => _rounds.Count == 2, "다시 점검하지 않았습니다.");
        Assert.Equal(10, _refresher.Requested.Count);
    }

    [Fact]
    public async Task Reschedule_during_a_round_applies_after_it()
    {
        _refresher.OnRequest = _ => _scheduler.Reschedule();
        _scheduler.Start();
        await WaitForTimer();
        _time.Advance(RefreshScheduler.StartupDelay);

        await Eventually.Until(() => _rounds.Count == 1 && _time.NextTimer == RefreshScheduler.StartupDelay, "점검 뒤 예약이 다시 잡히지 않았습니다.");
        Assert.Equal(5, _refresher.Requested.Count);
    }

    [Fact]
    public async Task Unexpected_error_does_not_stop_the_schedule()
    {
        var failures = new ConcurrentQueue<Exception>();
        _bus.Subscribe<RefreshRoundFailed>(e => failures.Enqueue(e.Exception));
        _refresher.OnRequest = _ => throw new IOException("디스크 오류");
        _scheduler.Start();
        await WaitForTimer();
        _time.Advance(RefreshScheduler.StartupDelay);
        await Eventually.Until(() => failures.Count == 1 && _time.NextTimer is not null, "오류가 알려지지 않았습니다.");

        _refresher.OnRequest = null;
        _time.Advance(RefreshScheduler.RecheckInterval);
        await Eventually.Until(() => _rounds.Count == 1, "오류 뒤에 다시 점검하지 않았습니다.");
        Assert.Equal(5, _rounds.Single().Succeeded);
    }

    private sealed class FakeDirectory : IBodyDirectory
    {
        // 표시 순서와 갱신 순서가 다르도록 섞어 둔다.
        public IReadOnlyList<BodyDescriptor> Bodies { get; } =
        [
            Body("probe", "spacecraft", user: true), Body("jupiter", "planet_outer"), Body("mercury", "planet_inner"), Body("moon", "moon"),
            Body("orcus", "tno"),
        ];

        public BodyDescriptor? Find(string bodyId) => Bodies.FirstOrDefault(b => b.Id == bodyId);

        private static BodyDescriptor Body(string id, string ephemClass, bool user = false) =>
            new(id, "sun", "planet", ephemClass, "1", null, "500@10", "sun", 1, 1, IsUserDefined: user);
    }

    private sealed class FakeRefresher : IEphemerisRefresher
    {
        public HashSet<string> Fresh { get; } = [];

        public HashSet<string> Failing { get; } = [];

        public ConcurrentQueue<string> Requested { get; } = new();

        public Action<string>? OnRequest { get; set; }

        public bool IsRefreshNeeded(BodyDescriptor body) => !Fresh.Contains(body.Id);

        public Task<Result<SampleSegment>> RefreshAsync(string bodyId, CancellationToken ct)
        {
            Requested.Enqueue(bodyId);
            OnRequest?.Invoke(bodyId);
            if (Failing.Contains(bodyId))
                return Task.FromResult<Result<SampleSegment>>(new Error("http_503", "실패"));
            Fresh.Add(bodyId);
            return Task.FromResult<Result<SampleSegment>>(
                new SampleSegment(bodyId, "sun", 0, 1, 0, ReadOnlyMemory<double>.Empty, EphemerisSource.Horizons, AccuracyClass.Precise, "JPL"));
        }
    }
}
