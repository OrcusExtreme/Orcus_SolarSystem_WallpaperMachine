namespace OrcusSolarSystemWallpaperMachine.Desktop.Binding;

internal enum BindingState
{
    /// <summary>아직 시작하지 않았거나 끝냈다.</summary>
    Stopped,
    Bound,

    /// <summary>Explorer가 다시 뜨기를 기다린다.</summary>
    WaitingShell,

    /// <summary>결합에 실패해 잠시 뒤 다시 시도한다.</summary>
    Backoff,

    /// <summary>여러 번 실패했다. 바탕화면은 건드리지 않고 5분마다 다시 확인한다.</summary>
    Degraded,
}

/// <summary>상태 머신이 부르는 쪽에 시키는 일.</summary>
internal enum BindingAction
{
    None,

    /// <summary>구조를 읽고 레이어를 결합한 뒤 결과를 알린다.</summary>
    Bind,

    /// <summary>자리, 순서, 스타일만 고친다. 고치지 못했을 때만 실패를 알린다.</summary>
    Repair,

    /// <summary>남은 레이어 창과 화면을 버린다. 결합은 나중에 다시 한다.</summary>
    Drop,

    /// <summary>레이어를 버리고 사용자에게 알린다.</summary>
    Degrade,
}

/// <summary>결합과 복구의 순서(§3.4). 창을 직접 다루지 않으며 시각은 단조 시계로 받는다.</summary>
internal sealed class BindingMachine
{
    /// <summary>Explorer의 창이 보인 뒤에도 배치가 끝날 때까지 기다리는 시간.</summary>
    public static readonly TimeSpan ShellSettle = TimeSpan.FromSeconds(1.5);
    public static readonly TimeSpan DegradedInterval = TimeSpan.FromMinutes(5);
    public const int MaxFailures = 6, MaxRepairs = 3;

    private TimeSpan _retryAt;
    private TimeSpan? _shellSince;
    private int _repairs;

    public BindingState State { get; private set; } = BindingState.Stopped;

    /// <summary>연속으로 실패한 횟수.</summary>
    public int Failures { get; private set; }

    public BindingAction Start()
    {
        (State, _repairs, Failures, _shellSince, _retryAt) = (BindingState.Backoff, 0, 0, null, TimeSpan.Zero);
        return BindingAction.Bind;
    }

    public void Stop() => State = BindingState.Stopped;

    public void Succeeded()
    {
        if (State != BindingState.Stopped)
            (State, Failures, _repairs) = (BindingState.Bound, 0, 0);
    }

    /// <param name="shellMissing">바탕화면 창이 아예 없었다. 실패로 세지 않고 Explorer를 기다린다.</param>
    public BindingAction Failed(bool shellMissing, TimeSpan now)
    {
        if (State == BindingState.Stopped)
            return BindingAction.None;
        if (shellMissing)
            return WaitForShell();
        bool degraded = State == BindingState.Degraded;
        Failures++;
        if (Failures >= MaxFailures)
        {
            (State, _retryAt) = (BindingState.Degraded, now + DegradedInterval);
            return degraded ? BindingAction.Drop : BindingAction.Degrade; // 알림은 한 번만
        }

        (State, _retryAt) = (BindingState.Backoff, now + TimeSpan.FromSeconds(0.5 * Math.Pow(2, Failures))); // 1, 2, 4, 8, 16초
        return BindingAction.Drop;
    }

    /// <summary>곧바로 다시 시도해도 소용없는 실패(화면 프로세스가 잇따라 죽음). 5분 뒤에 다시 확인한다.</summary>
    public BindingAction GiveUp(TimeSpan now)
    {
        if (State == BindingState.Stopped)
            return BindingAction.None;
        (State, _retryAt, Failures) = (BindingState.Degraded, now + DegradedInterval, MaxFailures);
        return BindingAction.Degrade;
    }

    /// <summary>레이어 창이 밖에서 파괴됐거나 Explorer가 끝났다.</summary>
    public BindingAction ShellLost() => State is BindingState.Bound or BindingState.Backoff ? WaitForShell() : BindingAction.None;

    /// <summary>
    /// 작업 표시줄이 새로 만들어졌다. Explorer가 다시 시작했을 때뿐 아니라 주 모니터의 배율이 바뀔 때도 오므로, 레이어가 멀쩡하면 그대로 둔다.
    /// </summary>
    public BindingAction TaskbarCreated(bool layersHealthy)
    {
        if (State == BindingState.Stopped || (State == BindingState.Bound && layersHealthy))
            return BindingAction.None;
        Failures = 0; // 새 Explorer에는 처음부터 다시 시도한다
        return WaitForShell();
    }

    public BindingAction Inspected(LayerFault fault)
    {
        if (State != BindingState.Bound)
            return BindingAction.None;
        if (fault == LayerFault.None)
        {
            _repairs = 0;
            return BindingAction.None;
        }

        if ((fault & LayerFault.Missing) != 0)
            return WaitForShell();
        // 다른 프로그램과 자리를 두고 계속 다투지 않도록, 고쳐도 자꾸 어긋나면 처음부터 다시 결합한다.
        if ((fault & LayerFault.Parent) != 0 || ++_repairs > MaxRepairs)
            return WaitForShell();
        return BindingAction.Repair;
    }

    /// <summary>주기적으로 부른다.</summary>
    /// <param name="shellReady">바탕화면 창(Progman과 아이콘 보기)이 지금 있는가.</param>
    public BindingAction Tick(TimeSpan now, bool shellReady)
    {
        switch (State)
        {
            case BindingState.WaitingShell:
                if (!shellReady)
                {
                    _shellSince = null;
                    return BindingAction.None;
                }

                _shellSince ??= now;
                return now - _shellSince >= ShellSettle ? BindingAction.Bind : BindingAction.None;
            case BindingState.Backoff or BindingState.Degraded:
                return now >= _retryAt && shellReady ? BindingAction.Bind : BindingAction.None;
            default:
                return BindingAction.None;
        }
    }

    private BindingAction WaitForShell()
    {
        bool had = State == BindingState.Bound;
        (State, _shellSince, _repairs) = (BindingState.WaitingShell, null, 0);
        return had ? BindingAction.Drop : BindingAction.None;
    }
}
