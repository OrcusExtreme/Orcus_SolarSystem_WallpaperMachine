namespace OrcusSolarSystemWallpaperMachine.Desktop.Icons;

/// <summary>
/// 아이콘을 읽는 전용 STA 스레드. Explorer가 응답하지 않아도 여기만 멈추고, 그동안 지난 지도를 쓴다.
/// </summary>
internal sealed class IconWorker : IDisposable
{
    /// <summary>알림을 놓쳤을 때를 위한 재확인 간격.</summary>
    public static readonly TimeSpan SafetyInterval = TimeSpan.FromSeconds(60);

    private readonly AutoResetEvent _wake = new(false);
    private readonly Lock _gate = new();
    private readonly Thread _thread;
    private long _dueAt = long.MaxValue;
    private volatile bool _stop, _paused;

    /// <param name="target">지금의 아이콘 목록 창과 화면 배율. 목록 창이 없으면 0.</param>
    /// <param name="changed">지도가 바뀌었을 때. 이 스레드에서 부른다.</param>
    public IconWorker(IconTracker tracker, Func<(nint ListView, double Scale)> target, Action changed)
    {
        _thread = new Thread(() =>
        {
            while (!_stop)
            {
                long wait;
                lock (_gate)
                    wait = _paused ? Timeout.Infinite : Math.Clamp(_dueAt - Environment.TickCount64, 0, (long)SafetyInterval.TotalMilliseconds);
                if (wait != 0)
                    _wake.WaitOne((int)wait);
                if (_stop)
                    return;
                lock (_gate)
                {
                    long now = Environment.TickCount64;
                    if (_paused || now < _dueAt)
                        continue;
                    _dueAt = now + (long)SafetyInterval.TotalMilliseconds;
                }

                (nint listView, double scale) = target();
                if (listView != 0 && tracker.Refresh(listView, scale))
                    changed();
            }
        })
        { IsBackground = true, Name = "icons" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    /// <summary>잠시 뒤에 다시 읽는다. 잇따른 요청은 가장 늦은 것 하나로 모은다.</summary>
    public void Request(TimeSpan delay)
    {
        lock (_gate)
            _dueAt = Environment.TickCount64 + (long)delay.TotalMilliseconds;
        _wake.Set();
    }

    /// <summary>화면을 쉬는 동안에는 아이콘도 읽지 않는다.</summary>
    public void Pause(bool paused)
    {
        _paused = paused;
        if (!paused)
            Request(TimeSpan.Zero);
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        // Explorer가 응답하지 않으면 끝나지 않을 수 있다. 배경 스레드라 프로세스 종료를 막지는 않는다.
        if (_thread.Join(1000))
            _wake.Dispose();
    }
}
