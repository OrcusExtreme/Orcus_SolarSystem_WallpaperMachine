namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;

public enum BreakerState
{
    Closed,
    Open,
    HalfOpen,
}

/// <summary>
/// 연속 5회 실패 또는 최근 10건 중 과반 실패 시 15분간 차단. 탐침이 실패할 때마다 2배(상한 6시간).
/// "연속 실패" 조건은 Polly의 비율 기반 브레이커로 표현할 수 없어 직접 구현한다. 차단 시간은 단조 시계로 잰다.
/// </summary>
public sealed class FetchCircuitBreaker(TimeProvider time)
{
    private const int ConsecutiveLimit = 5;
    private const int HistorySize = 10;
    private static readonly TimeSpan BaseDuration = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan MaxDuration = TimeSpan.FromHours(6);

    private readonly Lock _gate = new();
    private readonly Queue<bool> _failures = new();
    private int _consecutive;
    private bool _probing;
    private TimeSpan _duration = BaseDuration;
    private long _openedAt;
    private BreakerState _state;

    /// <summary>상태가 바뀔 때 (이전, 이후, 차단 시간)으로 호출한다. 잠금 밖에서 호출된다.</summary>
    public event Action<BreakerState, BreakerState, TimeSpan>? Changed;

    public BreakerState State
    {
        get
        {
            lock (_gate)
                return _state;
        }
    }

    /// <summary>차단 시간이 아직 남았는지 여부. 시간이 지나 탐침을 보낼 수 있으면 false다. 상태를 바꾸지 않는다.</summary>
    public bool IsBlocking
    {
        get
        {
            lock (_gate)
                return _state == BreakerState.Open && time.GetElapsedTime(_openedAt) < _duration;
        }
    }

    /// <summary>
    /// 요청을 보내도 되는지 확인한다. true를 받은 호출자는 반드시
    /// <see cref="OnSuccess"/>, <see cref="OnFailure"/>, <see cref="Abandon"/> 중 하나로 끝내야 한다.
    /// </summary>
    public bool TryEnter()
    {
        bool entered = false;
        Update(() =>
        {
            if (_state == BreakerState.Open && time.GetElapsedTime(_openedAt) >= _duration)
                _state = BreakerState.HalfOpen;
            entered = _state == BreakerState.Closed || (_state == BreakerState.HalfOpen && !_probing);
            _probing |= entered && _state == BreakerState.HalfOpen;
        });
        return entered;
    }

    public void OnSuccess()
    {
        Update(() =>
        {
            if (_state == BreakerState.HalfOpen)
            {
                _failures.Clear();
                _duration = BaseDuration;
                _state = BreakerState.Closed;
            }

            _probing = false;
            _consecutive = 0;
            Push(false);
        });
    }

    /// <param name="global">환경 문제(TLS·프록시)면 즉시 최대 시간 동안 차단한다.</param>
    public void OnFailure(bool global = false)
    {
        Update(() =>
        {
            _consecutive++;
            Push(true);
            if (global)
                Open(MaxDuration);
            else if (_state == BreakerState.HalfOpen)
                Open(_duration * 2 < MaxDuration ? _duration * 2 : MaxDuration);
            else if (_consecutive >= ConsecutiveLimit ||
                     (_failures.Count == HistorySize && _failures.Count(f => f) > HistorySize / 2))
                Open(BaseDuration);
        });
    }

    /// <summary>요청을 보내지 못하고 끝난 경우. 탐침 자리를 돌려준다.</summary>
    public void Abandon()
    {
        lock (_gate)
            _probing = false;
    }

    private void Update(Action change)
    {
        BreakerState before, after;
        TimeSpan duration;
        lock (_gate)
        {
            before = _state;
            change();
            (after, duration) = (_state, _duration);
        }

        if (before != after)
            Changed?.Invoke(before, after, after == BreakerState.Open ? duration : TimeSpan.Zero);
    }

    private void Open(TimeSpan duration)
    {
        _duration = duration;
        _openedAt = time.GetTimestamp();
        _state = BreakerState.Open;
        _probing = false;
    }

    private void Push(bool failed)
    {
        _failures.Enqueue(failed);
        if (_failures.Count > HistorySize)
            _failures.Dequeue();
    }
}
