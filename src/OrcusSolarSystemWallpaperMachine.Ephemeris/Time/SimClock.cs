using OrcusSolarSystemWallpaperMachine.Core.Events;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Time;

/// <summary>재생 속도(§7.3.3). 월과 연은 율리우스년 기준의 고정 길이다.</summary>
public enum SimRate
{
    RealTime,
    MinutePerSecond,
    HourPerSecond,
    DayPerSecond,
    WeekPerSecond,
    MonthPerSecond,
    YearPerSecond,
}

public enum SimStep
{
    Hour,
    Day,
    Month,
    Year,
}

/// <param name="IsLive">실시간이면 true. false면 화면에 SIM 표시를 해야 한다.</param>
/// <param name="Rate">실제 1초 동안 흐르는 표시 시간 [초]. 음수면 거꾸로, 0이면 정지.</param>
public sealed record SimClockState(bool IsLive, DateTimeOffset Utc, double JdTdb, double Rate);

/// <summary>사용자가 표시 시각을 바꿨거나 경계에서 재생이 멈췄다.</summary>
public sealed record SimClockChanged(SimClockState State);

/// <summary>
/// 표시 시각의 원천. 실시간이면 시스템 시계를 그대로 따르고, 시뮬레이션이면 기준점 + 경과 시간 × 배속으로 계산한다.
/// 경과 시간은 단조 시계로 재므로 시스템 시계를 바꿔도 시뮬레이션 시각은 튀지 않는다.
/// </summary>
public sealed class SimClock(TimeScales timeScales, TimeProvider time, IEventBus? bus = null)
{
    public static readonly DateTimeOffset MinUtc = new(1900, 1, 1, 0, 0, 0, TimeSpan.Zero);
    public static readonly DateTimeOffset MaxUtc = new(2100, 12, 31, 23, 59, 59, TimeSpan.Zero);

    private readonly Lock _gate = new();
    private bool _live = true;
    private DateTimeOffset _anchorUtc;
    private long _anchorTimestamp;
    private double _rate;

    public static double SecondsPerSecond(SimRate rate) => rate switch
    {
        SimRate.RealTime => 1,
        SimRate.MinutePerSecond => 60,
        SimRate.HourPerSecond => 3600,
        SimRate.DayPerSecond => 86400,
        SimRate.WeekPerSecond => 7 * 86400,
        SimRate.MonthPerSecond => 365.25 / 12 * 86400,
        SimRate.YearPerSecond => 365.25 * 86400,
        _ => throw new ArgumentOutOfRangeException(nameof(rate)),
    };

    public SimClockState Read()
    {
        SimClockState state;
        bool stopped;
        lock (_gate)
            state = ReadLocked(out stopped);
        if (stopped)
            bus?.Publish(new SimClockChanged(state));
        return state;
    }

    /// <summary>지정 시각에서 멈춘다. 범위를 벗어나면 경계로 맞춘다.</summary>
    public void JumpTo(DateTimeOffset utc) => Change(_ => (utc, 0));

    /// <summary>지금 보이는 시각부터 재생한다.</summary>
    public void Play(SimRate rate, bool backward = false) =>
        Change(now => (now, SecondsPerSecond(rate) * (backward ? -1 : 1)));

    public void Pause() => Change(now => (now, 0));

    /// <summary>달력 단위로 옮긴다. 재생 중이면 속도를 유지한다.</summary>
    public void Step(SimStep unit, int count) => Change(now => (Add(now, unit, count), _live ? 0 : _rate));

    public void ReturnToNow()
    {
        SimClockState state;
        lock (_gate)
        {
            if (_live)
                return;
            _live = true;
            state = ReadLocked(out _);
        }

        bus?.Publish(new SimClockChanged(state));
    }

    private void Change(Func<DateTimeOffset, (DateTimeOffset Utc, double Rate)> next)
    {
        SimClockState state;
        lock (_gate)
        {
            (DateTimeOffset utc, double rate) = next(ReadLocked(out _).Utc);
            Anchor(Clamp(utc), rate);
            _live = false;
            state = ReadLocked(out _);
        }

        bus?.Publish(new SimClockChanged(state));
    }

    private void Anchor(DateTimeOffset utc, double rate)
    {
        _anchorUtc = utc;
        _anchorTimestamp = time.GetTimestamp();
        _rate = rate;
    }

    private SimClockState ReadLocked(out bool stopped)
    {
        stopped = false;
        if (_live)
        {
            DateTimeOffset now = time.GetUtcNow();
            return new SimClockState(true, now, timeScales.UtcToTdb(now), 1);
        }

        // 긴 재생은 DateTimeOffset의 범위를 넘을 수 있으므로 더하기 전에 자른다.
        double seconds = time.GetElapsedTime(_anchorTimestamp).TotalSeconds * _rate;
        double untilBound = ((_rate < 0 ? MinUtc : MaxUtc) - _anchorUtc).TotalSeconds;
        if (_rate != 0 && Math.Abs(seconds) >= Math.Abs(untilBound))
        {
            Anchor(_rate < 0 ? MinUtc : MaxUtc, 0);
            stopped = true;
            seconds = 0;
        }

        DateTimeOffset utc = _anchorUtc.AddSeconds(seconds);
        return new SimClockState(false, utc, timeScales.UtcToTdb(utc), _rate);
    }

    private static DateTimeOffset Add(DateTimeOffset utc, SimStep unit, int count)
    {
        // 어느 단위든 이만큼 옮기면 범위 끝에 닿는다. 더 큰 값은 DateTimeOffset을 넘길 수 있다.
        count = Math.Clamp(count, -MaxSteps(unit), MaxSteps(unit));
        return unit switch
        {
            SimStep.Hour => utc.AddHours(count),
            SimStep.Day => utc.AddDays(count),
            SimStep.Month => utc.AddMonths(count),
            _ => utc.AddYears(count),
        };
    }

    private static int MaxSteps(SimStep unit) => unit switch
    {
        SimStep.Hour => 202 * 366 * 24,
        SimStep.Day => 202 * 366,
        SimStep.Month => 202 * 12,
        _ => 202,
    };

    private static DateTimeOffset Clamp(DateTimeOffset utc) => utc < MinUtc ? MinUtc : utc > MaxUtc ? MaxUtc : utc;
}
