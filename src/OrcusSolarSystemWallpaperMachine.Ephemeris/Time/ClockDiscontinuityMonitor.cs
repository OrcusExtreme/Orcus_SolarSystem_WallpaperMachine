using OrcusSolarSystemWallpaperMachine.Core.Events;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Time;

public enum DiscontinuitySource
{
    /// <summary>벽시계와 단조 시계의 편차로 발견.</summary>
    Monotonic,

    /// <summary>시스템 시각 변경 알림(WM_TIMECHANGE).</summary>
    TimeChange,

    /// <summary>절전에서 복귀(PBT_APMRESUME*).</summary>
    Resume,
}

/// <summary>벽시계가 연속적으로 흐르지 않았다. 받는 쪽은 애니메이션 없이 새 시각으로 맞추고, 시각에 의존하는 예약을 다시 계산한다.</summary>
/// <param name="Delta">단조 시계로 잰 경과 시간보다 벽시계가 더 간 정도. 뒤로 갔으면 음수.</param>
public sealed record ClockDiscontinuity(TimeSpan Delta, DiscontinuitySource Source);

/// <summary>시간대가 바뀌었다. 계산은 모두 UTC이므로 표시만 갱신하면 된다.</summary>
public sealed record TimeZoneChanged(string TimeZoneId);

/// <summary>
/// 시스템 시계 변경 감지(§5.4.4). 창 메시지와 전원 알림은 Host가 받아 <c>Notify*</c>로 전달하고,
/// 놓친 변경은 주기적인 <see cref="Tick"/>이 찾는다.
/// </summary>
public sealed class ClockDiscontinuityMonitor
{
    /// <summary>이보다 작은 편차는 시각 동기화의 미세 조정으로 보고 무시한다.</summary>
    public static readonly TimeSpan Threshold = TimeSpan.FromSeconds(2);

    private readonly TimeProvider _time;
    private readonly IEventBus _bus;
    private readonly Lock _gate = new();
    private DateTimeOffset _lastUtc;
    private long? _lastTimestamp;

    public ClockDiscontinuityMonitor(TimeProvider time, IEventBus bus)
    {
        (_time, _bus) = (time, bus);
        Measure();
    }

    /// <summary>직전 호출 이후 두 시계의 경과를 비교한다. 편차는 호출마다 새로 재므로 느린 보정은 쌓이지 않는다.</summary>
    public void Tick()
    {
        TimeSpan delta = Measure();
        if (delta.Duration() > Threshold)
            _bus.Publish(new ClockDiscontinuity(delta, DiscontinuitySource.Monotonic));
    }

    /// <summary>알림을 받으면 편차가 작아도 다시 맞춘다. 기준을 갱신하므로 다음 Tick이 같은 변경을 또 알리지 않는다.</summary>
    public void NotifyTimeChanged() => _bus.Publish(new ClockDiscontinuity(Measure(), DiscontinuitySource.TimeChange));

    public void NotifyResumed() => _bus.Publish(new ClockDiscontinuity(Measure(), DiscontinuitySource.Resume));

    public void NotifyTimeZoneChanged()
    {
        TimeZoneInfo.ClearCachedData();
        _bus.Publish(new TimeZoneChanged(TimeZoneInfo.Local.Id));
    }

    private TimeSpan Measure()
    {
        lock (_gate)
        {
            long timestamp = _time.GetTimestamp();
            DateTimeOffset utc = _time.GetUtcNow();
            TimeSpan delta = _lastTimestamp is { } last ? utc - _lastUtc - _time.GetElapsedTime(last, timestamp) : TimeSpan.Zero;
            (_lastUtc, _lastTimestamp) = (utc, timestamp);
            return delta;
        }
    }
}
