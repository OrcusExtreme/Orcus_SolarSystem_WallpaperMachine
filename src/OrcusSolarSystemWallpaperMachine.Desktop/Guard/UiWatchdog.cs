namespace OrcusSolarSystemWallpaperMachine.Desktop.Guard;

internal enum HangLevel
{
    None,

    /// <summary>응답이 늦다. 기록만 한다.</summary>
    Slow,

    /// <summary>멈췄다. 레이어 창은 Explorer 창의 자식이라 우리 스레드가 멈추면 바탕화면도 함께 멈출 수 있다.</summary>
    Hung,
}

/// <summary>
/// 응답하지 않은 횟수를 센다. 경과 시간이 아니라 횟수로 세므로 절전에서 깨어난 직후를 멈춤으로 잘못 보지 않는다.
/// </summary>
internal sealed class HangDetector
{
    public const int SlowAfter = 4, HungAfter = 10;

    private int _misses;
    private volatile bool _pending;

    public void Answered() => _pending = false;

    /// <returns>확인 신호를 새로 보내야 하면 <paramref name="send"/>가 true.</returns>
    public HangLevel Check(out bool send)
    {
        send = !_pending;
        _misses = _pending ? _misses + 1 : 0;
        if (send)
            _pending = true;
        return _misses switch
        {
            >= HungAfter => HangLevel.Hung,
            SlowAfter => HangLevel.Slow, // 한 번만 알린다
            _ => HangLevel.None,
        };
    }
}

/// <summary>UI 스레드가 0.5초마다 응답하는지 본다(§2.6). 5초 동안 응답이 없으면 프로세스를 끝내 바탕화면을 풀어 준다.</summary>
internal sealed class UiWatchdog : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(500);

    private readonly HangDetector _detector = new();
    private readonly ManualResetEventSlim _stop = new();
    private readonly Thread _thread;

    /// <param name="post">UI 스레드에서 실행할 일을 넣는다.</param>
    /// <param name="report">감시 스레드에서 부른다. 멈춤이면 돌아오지 않아야 한다.</param>
    public UiWatchdog(Action<Action> post, Action<HangLevel> report)
    {
        _thread = new Thread(() =>
        {
            while (!_stop.Wait(Interval))
            {
                HangLevel level = _detector.Check(out bool send);
                if (send)
                    post(_detector.Answered);
                if (level != HangLevel.None)
                    report(level);
            }
        })
        { IsBackground = true, Name = "watchdog" };
        _thread.Start();
    }

    public void Dispose()
    {
        _stop.Set();
        _thread.Join();
        _stop.Dispose();
    }
}
