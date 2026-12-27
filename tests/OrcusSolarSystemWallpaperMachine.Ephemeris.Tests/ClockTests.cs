using OrcusSolarSystemWallpaperMachine.Core.Events;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Time;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Tests;

public sealed class SimClockTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);
    private static readonly TimeScales Scales = new(LeapSecondTable.Parse(File.ReadAllText(Repo.PathOf("catalog", "leap_seconds.json"))));

    private readonly ManualTimeProvider _time = new(Start);
    private readonly List<SimClockState> _changes = [];
    private readonly SimClock _clock;

    public SimClockTests()
    {
        var bus = new EventBus();
        bus.Subscribe<SimClockChanged>(e => _changes.Add(e.State));
        _clock = new SimClock(Scales, _time, bus);
    }

    [Fact]
    public void Live_clock_follows_the_system_clock()
    {
        _time.Advance(TimeSpan.FromHours(1));
        _time.ShiftWallClock(TimeSpan.FromDays(3));

        SimClockState state = _clock.Read();

        Assert.True(state.IsLive);
        Assert.Equal(Start.AddDays(3).AddHours(1), state.Utc);
        Assert.Equal(Scales.UtcToTdb(state.Utc), state.JdTdb);
        Assert.Empty(_changes);
    }

    [Fact]
    public void Jump_stops_at_the_chosen_moment()
    {
        DateTimeOffset target = new(2015, 7, 14, 11, 49, 0, TimeSpan.Zero);

        _clock.JumpTo(target);
        _time.Advance(TimeSpan.FromHours(5));

        SimClockState state = _clock.Read();
        Assert.Equal((false, target, 0.0), (state.IsLive, state.Utc, state.Rate));
        Assert.Single(_changes);
    }

    [Theory]
    [InlineData(SimRate.RealTime, 1)]
    [InlineData(SimRate.MinutePerSecond, 60)]
    [InlineData(SimRate.HourPerSecond, 3600)]
    [InlineData(SimRate.DayPerSecond, 86400)]
    [InlineData(SimRate.WeekPerSecond, 604800)]
    [InlineData(SimRate.MonthPerSecond, 2629800)]
    [InlineData(SimRate.YearPerSecond, 31557600)]
    public void Playback_runs_at_the_chosen_rate_in_both_directions(SimRate rate, double secondsPerSecond)
    {
        _clock.Play(rate);
        _time.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(Start.AddSeconds(10 * secondsPerSecond), _clock.Read().Utc);

        _clock.Play(rate, backward: true);
        _time.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(Start.AddSeconds(-5 * secondsPerSecond), _clock.Read().Utc);
    }

    [Fact]
    public void Changing_the_rate_does_not_jump()
    {
        _clock.Play(SimRate.DayPerSecond);
        _time.Advance(TimeSpan.FromSeconds(3));
        DateTimeOffset before = _clock.Read().Utc;

        _clock.Play(SimRate.YearPerSecond);
        Assert.Equal(before, _clock.Read().Utc);
        _clock.Pause();
        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(before, _clock.Read().Utc);
    }

    /// <summary>T-EPH-009: 시스템 시계를 바꿔도 시뮬레이션 시각은 이어진다.</summary>
    [Fact]
    public void Simulation_ignores_system_clock_changes()
    {
        _clock.Play(SimRate.DayPerSecond);
        _time.Advance(TimeSpan.FromSeconds(2));
        _time.ShiftWallClock(TimeSpan.FromDays(-3650));
        _time.Advance(TimeSpan.FromSeconds(2));

        Assert.Equal(Start.AddDays(4), _clock.Read().Utc);
    }

    [Fact]
    public void Steps_follow_the_calendar()
    {
        _clock.JumpTo(new DateTimeOffset(2024, 1, 31, 0, 0, 0, TimeSpan.Zero));
        _clock.Step(SimStep.Month, 1);
        Assert.Equal(new DateTimeOffset(2024, 2, 29, 0, 0, 0, TimeSpan.Zero), _clock.Read().Utc);
        _clock.Step(SimStep.Year, -1);
        Assert.Equal(new DateTimeOffset(2023, 2, 28, 0, 0, 0, TimeSpan.Zero), _clock.Read().Utc);
        _clock.Step(SimStep.Day, 1);
        _clock.Step(SimStep.Hour, -1);
        Assert.Equal(new DateTimeOffset(2023, 2, 28, 23, 0, 0, TimeSpan.Zero), _clock.Read().Utc);

        _clock.Play(SimRate.HourPerSecond);
        _clock.Step(SimStep.Day, 1);
        Assert.Equal(3600, _clock.Read().Rate);
    }

    [Fact]
    public void Stepping_from_live_pauses_there()
    {
        _clock.Step(SimStep.Day, 1);
        _time.Advance(TimeSpan.FromHours(1));

        SimClockState state = _clock.Read();
        Assert.Equal((false, Start.AddDays(1), 0.0), (state.IsLive, state.Utc, state.Rate));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Playback_stops_at_the_supported_range_and_reports_it_once(bool backward)
    {
        _clock.Play(SimRate.YearPerSecond, backward);
        _changes.Clear();
        _time.Advance(TimeSpan.FromDays(1));

        SimClockState state = _clock.Read();
        _clock.Read();

        Assert.Equal((backward ? SimClock.MinUtc : SimClock.MaxUtc, 0.0), (state.Utc, state.Rate));
        Assert.Equal(state, Assert.Single(_changes));
        _clock.Play(SimRate.DayPerSecond, !backward);
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(state.Utc.AddDays(backward ? 1 : -1), _clock.Read().Utc);
    }

    [Fact]
    public void Extreme_input_is_clamped_to_the_range()
    {
        _clock.JumpTo(DateTimeOffset.MaxValue);
        Assert.Equal(SimClock.MaxUtc, _clock.Read().Utc);
        _clock.JumpTo(DateTimeOffset.MinValue);
        Assert.Equal(SimClock.MinUtc, _clock.Read().Utc);
        foreach (SimStep unit in Enum.GetValues<SimStep>())
        {
            _clock.Step(unit, int.MaxValue);
            Assert.Equal(SimClock.MaxUtc, _clock.Read().Utc);
            _clock.Step(unit, int.MinValue);
            Assert.Equal(SimClock.MinUtc, _clock.Read().Utc);
        }
    }

    [Fact]
    public void Returning_to_now_resumes_the_live_clock()
    {
        _clock.JumpTo(SimClock.MinUtc);
        _time.Advance(TimeSpan.FromMinutes(1));

        _clock.ReturnToNow();
        _clock.ReturnToNow();

        Assert.Equal((true, Start.AddMinutes(1)), (_clock.Read().IsLive, _clock.Read().Utc));
        Assert.Equal([false, true], _changes.Select(c => c.IsLive));
    }
}

/// <summary>T-EPH-009: 시계 불연속, 시간대 변경, 절전 복귀.</summary>
public sealed class ClockDiscontinuityTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

    private readonly ManualTimeProvider _time = new(Start);
    private readonly EventBus _bus = new();
    private readonly List<ClockDiscontinuity> _events = [];
    private readonly ClockDiscontinuityMonitor _monitor;

    public ClockDiscontinuityTests()
    {
        _bus.Subscribe<ClockDiscontinuity>(_events.Add);
        _monitor = new ClockDiscontinuityMonitor(_time, _bus);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(3652.5)]
    [InlineData(-3652.5)]
    public void Clock_change_is_reported_once(double days)
    {
        _time.Advance(TimeSpan.FromSeconds(1));
        _monitor.Tick();
        Assert.Empty(_events);

        _time.ShiftWallClock(TimeSpan.FromDays(days));
        _time.Advance(TimeSpan.FromSeconds(1));
        _monitor.Tick();
        _time.Advance(TimeSpan.FromSeconds(1));
        _monitor.Tick();

        Assert.Equal(new ClockDiscontinuity(TimeSpan.FromDays(days), DiscontinuitySource.Monotonic), Assert.Single(_events));
    }

    [Fact]
    public void Slow_time_synchronisation_is_not_a_discontinuity()
    {
        for (int i = 0; i < 100; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            _time.ShiftWallClock(TimeSpan.FromSeconds(-1.5));
            _monitor.Tick();
        }

        Assert.Empty(_events);
    }

    [Fact]
    public void Notification_and_tick_do_not_report_the_same_change_twice()
    {
        _time.ShiftWallClock(TimeSpan.FromDays(1));
        _monitor.NotifyTimeChanged();
        _monitor.Tick();

        Assert.Equal(new ClockDiscontinuity(TimeSpan.FromDays(1), DiscontinuitySource.TimeChange), Assert.Single(_events));
    }

    [Theory]
    [InlineData(true)] // 단조 시계가 절전 중에도 흐른 경우
    [InlineData(false)] // 절전 동안 멈춘 경우
    public void Resume_is_always_reported(bool monotonicRuns)
    {
        TimeSpan sleep = TimeSpan.FromHours(8);
        if (monotonicRuns)
            _time.Advance(sleep);
        else
            _time.ShiftWallClock(sleep);

        _monitor.NotifyResumed();

        Assert.Equal(new ClockDiscontinuity(monotonicRuns ? TimeSpan.Zero : sleep, DiscontinuitySource.Resume), Assert.Single(_events));
    }

    [Fact]
    public void Time_zone_change_is_a_separate_event()
    {
        var zones = new List<TimeZoneChanged>();
        _bus.Subscribe<TimeZoneChanged>(zones.Add);

        _monitor.NotifyTimeZoneChanged();

        Assert.Equal(TimeZoneInfo.Local.Id, Assert.Single(zones).TimeZoneId);
        Assert.Empty(_events);
    }

    /// <summary>벽시계로 간격을 재면 10년 뒤로 돌렸을 때 다음 요청이 10년을 기다린다.</summary>
    [Theory]
    [InlineData(3652.5)]
    [InlineData(-3652.5)]
    public async Task Request_spacing_survives_clock_changes(double days)
    {
        var audit = new InMemoryFetchAuditLog();
        audit.Append(new FetchAuditEntry(Start, Start, "orcus", "horizons.vectors", "{}", 1, "ok"));
        using var gate = new RequestGate(audit, _time, new RequestLimits { PerDay = 1 });
        _time.ShiftWallClock(TimeSpan.FromDays(days));

        (await gate.AcquireAsync(TestContext.Current.CancellationToken))!.Dispose();
        Task<IDisposable?> second = gate.AcquireAsync(TestContext.Current.CancellationToken);

        Assert.False(second.IsCompleted);
        Assert.InRange(_time.NextTimer!.Value.TotalSeconds, 1.5, 2.0);
        _time.Advance(TimeSpan.FromSeconds(2));
        (await second)!.Dispose();
    }

    [Theory]
    [InlineData(3652.5)]
    [InlineData(-3652.5)]
    public void Breaker_duration_survives_clock_changes(double days)
    {
        var breaker = new FetchCircuitBreaker(_time);
        var changes = new List<(BreakerState, BreakerState, TimeSpan)>();
        breaker.Changed += (from, to, duration) => changes.Add((from, to, duration));
        for (int i = 0; i < 5; i++)
            breaker.OnFailure();

        _time.ShiftWallClock(TimeSpan.FromDays(days));
        Assert.True(breaker.IsBlocking);
        Assert.False(breaker.TryEnter());

        _time.Advance(TimeSpan.FromMinutes(15));
        Assert.False(breaker.IsBlocking);
        Assert.Equal(BreakerState.Open, breaker.State); // 확인만으로는 상태가 바뀌지 않는다
        Assert.True(breaker.TryEnter());
        breaker.OnSuccess();
        Assert.Equal(
            [
                (BreakerState.Closed, BreakerState.Open, TimeSpan.FromMinutes(15)),
                (BreakerState.Open, BreakerState.HalfOpen, TimeSpan.Zero),
                (BreakerState.HalfOpen, BreakerState.Closed, TimeSpan.Zero),
            ],
            changes);
    }
}
