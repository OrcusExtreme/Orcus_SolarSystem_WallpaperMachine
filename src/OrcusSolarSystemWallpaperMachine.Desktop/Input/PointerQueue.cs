using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Input;

internal enum PointerEventKind : byte
{
    Move,
    Down,
    Up,
    Wheel,
}

/// <summary>단추. 사용자가 좌우를 바꿨으면 바꾼 뒤의 의미다.</summary>
[Flags]
internal enum PointerButtons : byte
{
    None = 0,
    Left = 1,
    Right = 2,
    Middle = 4,
    Extra = 8,
}

/// <param name="At">화면 좌표.</param>
/// <param name="Time">단조 시계 [ms].</param>
/// <param name="Delta">휠을 돌린 양. 한 칸이 120이고 위로 돌리면 양수다.</param>
internal readonly record struct PointerEvent(PointerEventKind Kind, PointerButtons Button, PixelPoint At, long Time, int Delta = 0);

/// <summary>
/// 입력 스레드에서 처리 스레드로 넘기는 줄. 이동은 마지막 것만 남기고, 휠은 돌린 양을 더하고, 단추는 하나도 버리지 않는다.
/// 넣는 쪽은 기다리지 않고 몇 마이크로초 안에 끝난다.
/// </summary>
internal sealed class PointerQueue : IDisposable
{
    private readonly Lock _gate = new();
    private readonly AutoResetEvent _available = new(false);
    private List<PointerEvent> _pending = new(64), _spare = new(64);
    private long _received, _presses, _releases;

    /// <summary>지금까지 받은 이벤트 수. 입력이 끊겼는지 볼 때 쓴다.</summary>
    public long Received => Interlocked.Read(ref _received);

    /// <summary>지금까지 받은 단추의 누름과 뗌. 둘이 다르면 입력을 놓친 것이다(V-06).</summary>
    public (long Presses, long Releases) Buttons => (Interlocked.Read(ref _presses), Interlocked.Read(ref _releases));

    public void Add(PointerEvent e)
    {
        Interlocked.Increment(ref _received);
        if (e.Kind == PointerEventKind.Down)
            Interlocked.Increment(ref _presses);
        else if (e.Kind == PointerEventKind.Up)
            Interlocked.Increment(ref _releases);
        lock (_gate)
        {
            if (e.Kind == PointerEventKind.Move && _pending.Count > 0 && _pending[^1].Kind == PointerEventKind.Move)
                _pending[^1] = e;
            else if (e.Kind == PointerEventKind.Wheel && _pending.Count > 0 && _pending[^1].Kind == PointerEventKind.Wheel)
                _pending[^1] = e with { Delta = _pending[^1].Delta + e.Delta };
            else
                _pending.Add(e);
        }

        _available.Set();
    }

    /// <summary>이벤트가 없어도 기다리는 쪽을 깨운다(천체가 움직였거나 끝낼 때).</summary>
    public void Wake() => _available.Set();

    public void Wait(int timeoutMs) => _available.WaitOne(timeoutMs);

    /// <summary>쌓인 것을 순서대로 꺼낸다. 돌려준 목록은 다음 호출까지만 유효하다.</summary>
    public IReadOnlyList<PointerEvent> TakeAll()
    {
        lock (_gate)
        {
            (_pending, _spare) = (_spare, _pending);
            _pending.Clear();
            return _spare;
        }
    }

    public void Dispose() => _available.Dispose();
}
