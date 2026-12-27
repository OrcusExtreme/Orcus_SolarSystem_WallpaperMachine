using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Input;

/// <summary>
/// 입력 등록과 처리 스레드(§2.6 T-InputWorker). 커서 밑을 알아내는 일은 여기서 하고, 결과만 UI 스레드에 넘긴다.
/// </summary>
/// <param name="createSource">등록할 때마다 새 입력 통로를 만든다.</param>
/// <param name="publish">처리 스레드에서 부른다.</param>
internal sealed class PointerRouter(
    PointerMachine machine, Func<PointerQueue, IMouseSource> createSource, Func<PixelPoint> cursorAt, Action<PointerAction> publish, TimeProvider time) : IDisposable
{
    /// <summary>이동을 처리하는 가장 짧은 간격. 마우스가 1000Hz로 알려도 이보다 자주 보지 않는다.</summary>
    private const int MoveIntervalMs = 8;

    private readonly PointerQueue _queue = new();
    private readonly Lock _gate = new(); // 상태 머신은 처리 스레드와 등록·해제하는 스레드가 함께 쓴다.
    private Thread? _worker;
    private IMouseSource? _source;
    private volatile bool _stop, _sceneChanged;

    public bool IsActive => _source is not null;

    /// <summary>지금까지 받은 입력 이벤트 수.</summary>
    public long Received => _queue.Received;

    /// <summary>지금까지 받은 단추의 누름과 뗌.</summary>
    public (long Presses, long Releases) Buttons => _queue.Buttons;

    /// <summary>입력을 등록한다. 이미 등록했으면 아무 일도 하지 않는다.</summary>
    /// <exception cref="System.ComponentModel.Win32Exception">등록하지 못했다. 등록하지 않은 상태로 남는다.</exception>
    public void Activate()
    {
        if (_source is not null)
            return;
        IMouseSource source = createSource(_queue);
        try
        {
            source.Start();
        }
        catch
        {
            source.Dispose();
            throw;
        }

        _source = source;
        lock (_gate)
            machine.Resume(cursorAt(), time.Milliseconds());
        if (_worker is null)
        {
            _worker = new Thread(Work) { IsBackground = true, Name = "input-worker" };
            _worker.Start();
        }

        _queue.Wake();
    }

    /// <summary>입력을 해제한다. 돌아온 뒤에는 어떤 입력도 받지 않는다.</summary>
    public void Deactivate()
    {
        if (_source is null)
            return;
        _source.Dispose();
        _source = null;
        lock (_gate)
        {
            _queue.TakeAll();
            Publish(machine.Suspend());
        }
    }

    /// <summary>천체나 아이콘의 위치가 바뀌었다.</summary>
    public void SceneChanged()
    {
        _sceneChanged = true;
        _queue.Wake();
    }

    public void SetTimings(PointerTimings timings)
    {
        lock (_gate)
            machine.Timings = timings;
    }

    public void Dispose()
    {
        Deactivate();
        _stop = true;
        _queue.Wake();
        _worker?.Join(2000);
        _queue.Dispose();
    }

    private void Work()
    {
        while (!_stop)
        {
            long? deadline;
            lock (_gate)
                deadline = machine.Deadline;
            _queue.Wait(deadline is { } at ? (int)Math.Clamp(at - time.Milliseconds(), 0, 60000) : Timeout.Infinite);
            if (_stop)
                return;

            bool moved = false;
            lock (_gate)
            {
                foreach (PointerEvent e in _queue.TakeAll())
                {
                    Publish(machine.Handle(e));
                    moved |= e.Kind == PointerEventKind.Move;
                }

                if (_sceneChanged)
                {
                    _sceneChanged = false;
                    Publish(machine.SceneChanged(time.Milliseconds()));
                }

                Publish(machine.Tick(time.Milliseconds()));
            }

            if (moved)
                Thread.Sleep(MoveIntervalMs);
        }
    }

    private void Publish(IReadOnlyList<PointerAction> actions)
    {
        foreach (PointerAction action in actions)
            publish(action);
    }
}
