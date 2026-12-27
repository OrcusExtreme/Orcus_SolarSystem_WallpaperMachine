namespace OrcusSolarSystemWallpaperMachine.Core.Threading;

/// <summary>
/// 잇따른 신호를 한 번으로 모은다. 마지막 신호 뒤로 <c>quiet</c>만큼 조용해지면 실행하고,
/// 신호가 끊이지 않아도 첫 신호에서 <c>longest</c>가 지나면 실행한다.
/// 신호는 어느 스레드에서 보내도 된다. 동작은 타이머 스레드에서 부르므로 UI를 만지려면 받는 쪽이 넘겨야 한다.
/// </summary>
public sealed class Debouncer : IDisposable
{
    private readonly Lock _gate = new();
    private readonly TimeSpan _quiet, _longest;
    private readonly Action _act;
    private readonly TimeProvider _time;
    private readonly ITimer _timer;
    private long? _first;
    private bool _disposed;

    public Debouncer(TimeSpan quiet, Action act, TimeProvider? time = null, TimeSpan? longest = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(quiet, TimeSpan.Zero);
        (_quiet, _longest, _act, _time) = (quiet, longest ?? TimeSpan.MaxValue, act, time ?? TimeProvider.System);
        _timer = _time.CreateTimer(_ => Flush(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>아직 실행하지 않은 신호가 있다.</summary>
    public bool IsPending
    {
        get
        {
            lock (_gate)
                return _first is not null;
        }
    }

    public void Signal()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _first ??= _time.GetTimestamp();
            TimeSpan left = _longest == TimeSpan.MaxValue ? _quiet : _longest - _time.GetElapsedTime(_first.Value);
            _timer.Change(left <= TimeSpan.Zero ? TimeSpan.Zero : left < _quiet ? left : _quiet, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>밀린 신호가 있으면 기다리지 않고 지금 실행한다. 끝내기 직전에 쓴다.</summary>
    public void Flush()
    {
        lock (_gate)
        {
            if (_first is null || _disposed)
                return;
            _first = null;
            _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        _act();
    }

    /// <summary>밀린 신호를 버린다.</summary>
    public void Cancel()
    {
        lock (_gate)
        {
            _first = null;
            if (!_disposed)
                _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    public void Dispose()
    {
        lock (_gate)
            (_disposed, _first) = (true, null);
        _timer.Dispose();
    }
}
