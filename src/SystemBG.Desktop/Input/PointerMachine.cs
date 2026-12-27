using SystemBG.Host.Desktop;

namespace SystemBG.Desktop.Input;

/// <summary>커서 밑에 있는 것.</summary>
internal enum PointerSurface
{
    /// <summary>바탕화면이 아니다(다른 창, 작업 표시줄, 메뉴).</summary>
    Foreign,

    /// <summary>바탕화면 아이콘. 우리는 물러난다.</summary>
    Icon,

    /// <summary>비어 있는 바탕화면.</summary>
    Open,
}

internal readonly record struct PointerTarget(PointerSurface Surface, BodyHit Hit)
{
    public static PointerTarget Foreign { get; } = new(PointerSurface.Foreign, BodyHit.None);
}

/// <summary>커서 밑을 알아내는 방법. 시험에서는 가짜로 바꾼다.</summary>
internal interface IPointerWorld
{
    /// <param name="hovered">지금 가리키고 있는 천체.</param>
    PointerTarget Probe(PixelPoint at, string? hovered);

    /// <summary>지금 실제로 눌려 있는 단추.</summary>
    PointerButtons Held();
}

/// <summary>상태 머신이 알리는 일.</summary>
internal abstract record PointerAction;

/// <param name="Tooltip">false면 고리만, true면 툴팁까지.</param>
internal sealed record HoverBody(string Id, int ClusterCount, bool Tooltip) : PointerAction;

internal sealed record HoverEnded : PointerAction;

/// <summary>누르는 동안 툴팁을 숨긴다.</summary>
internal sealed record PressedBody(string Id) : PointerAction;

internal sealed record ClickedBody(string Id) : PointerAction;

/// <summary>겹친 천체를 눌렀다. 목록에서 고르게 한다.</summary>
internal sealed record ClickedCluster(IReadOnlyList<string> Candidates) : PointerAction;

/// <summary>빈 바탕화면을 눌렀다. 고정하지 않은 패널을 닫는다.</summary>
internal sealed record ClickedEmpty : PointerAction;

/// <summary>아이콘이 움직였을 수 있다. 위치 지도를 다시 읽는다.</summary>
internal sealed record IconsMayHaveMoved : PointerAction;

/// <param name="HoverDelay">가리킨 뒤 툴팁이 뜨기까지.</param>
/// <param name="DragDistance">이보다 움직이면 클릭이 아니라 끌기다 [물리 px].</param>
internal sealed record PointerTimings(TimeSpan HoverDelay, int DragDistance)
{
    public static readonly long LeaveGraceMs = 60, MaxClickMs = 1000, RehoverMs = 100, ResumeMs = 150;
}

/// <summary>
/// 호버, 클릭, 끌기를 가른다(§4.7). 입력을 보기만 하고 바탕화면에 돌려주거나 막지 않으므로, 여기서 틀려도 아이콘 조작에는 영향이 없다.
/// 아이콘 위에서 누른 것과 끈 것은 모두 바탕화면의 몫이다.
/// </summary>
internal sealed class PointerMachine(IPointerWorld world, PointerTimings timings)
{
    private enum State
    {
        Suspended,
        Idle,
        Pending,
        Hovering,
        Pressed,

        /// <summary>끌기, 다른 단추, 다른 프로그램의 조작. 모든 단추를 놓을 때까지 물러난다.</summary>
        PassThrough,
    }

    private readonly List<PointerAction> _actions = [];
    private State _state = State.Suspended;
    private PointerButtons _held;
    private PixelPoint _last, _pressedAt;
    private BodyHit _hit = BodyHit.None;
    private long _pressedTime;
    private long? _tooltipAt, _leaveAt, _rehoverAt;
    private bool _emptyPress, _iconPress, _moved;

    public PointerTimings Timings { get; set; } = timings;

    /// <summary>다음에 <see cref="Tick"/>을 불러야 할 시각. 없으면 null.</summary>
    public long? Deadline => new[] { _tooltipAt, _leaveAt, _rehoverAt }.Min();

    public IReadOnlyList<PointerAction> Handle(PointerEvent e)
    {
        _actions.Clear();
        if (_state == State.Suspended)
            return _actions;
        PixelPoint before = _last;
        _last = e.At;
        switch (e.Kind)
        {
            case PointerEventKind.Move when before != e.At:
                OnMove(e);
                break;
            case PointerEventKind.Down:
                OnDown(e);
                break;
            case PointerEventKind.Up:
                OnUp(e);
                break;
        }

        return _actions;
    }

    /// <summary>예약한 시각이 지났는지 본다.</summary>
    public IReadOnlyList<PointerAction> Tick(long now)
    {
        _actions.Clear();
        if (_rehoverAt <= now)
        {
            _rehoverAt = null;
            if (_state is State.Idle)
                Evaluate(now);
        }

        if (_leaveAt <= now)
            Leave();
        if (_tooltipAt <= now)
        {
            _tooltipAt = null;
            _state = State.Hovering;
            _actions.Add(new HoverBody(_hit.Body!, Cluster(_hit), Tooltip: true));
        }

        return _actions;
    }

    /// <summary>천체가 움직였다. 커서가 가만히 있어도 밑에 있는 것이 달라졌을 수 있다.</summary>
    public IReadOnlyList<PointerAction> SceneChanged(long now)
    {
        _actions.Clear();
        if (_state is State.Idle or State.Pending or State.Hovering && _rehoverAt is null)
            Evaluate(now);
        return _actions;
    }

    public IReadOnlyList<PointerAction> Suspend()
    {
        _actions.Clear();
        if (_state == State.Suspended)
            return _actions;
        Leave();
        (_state, _held, _rehoverAt) = (State.Suspended, PointerButtons.None, null);
        return _actions;
    }

    /// <param name="at">다시 시작할 때의 커서 위치.</param>
    public void Resume(PixelPoint at, long now)
    {
        if (_state == State.Suspended)
            (_state, _last, _rehoverAt) = (State.Idle, at, now + PointerTimings.ResumeMs);
    }

    private void OnMove(PointerEvent e)
    {
        switch (_state)
        {
            case State.Pressed when Far(e.At):
                // 천체 위에서 시작한 범위 선택이다. 클릭으로 보지 않는다.
                Leave();
                (_state, _emptyPress, _iconPress, _moved) = (State.PassThrough, false, false, true);
                break;
            case State.PassThrough:
                _moved |= Far(e.At);
                break;
            case State.Idle or State.Pending or State.Hovering when _rehoverAt is null:
                Evaluate(e.Time);
                break;
        }
    }

    private void OnDown(PointerEvent e)
    {
        // 잠금 화면처럼 입력을 볼 수 없는 곳에서 뗀 단추가 눌린 채로 남지 않게 한다.
        _held &= world.Held() & ~e.Button;
        bool first = _held == PointerButtons.None;
        _held |= e.Button;
        (_rehoverAt, _leaveAt) = (null, null);
        if (!first)
        {
            // 왼쪽을 누른 채 다른 단추를 더 눌렀다.
            Leave();
            (_state, _emptyPress) = (State.PassThrough, false);
            return;
        }

        PointerTarget target = world.Probe(e.At, _hit.Body);
        (_pressedAt, _pressedTime, _moved, _iconPress, _emptyPress) = (e.At, e.Time, false, target.Surface == PointerSurface.Icon, false);
        if (e.Button == PointerButtons.Left && target is { Surface: PointerSurface.Open, Hit.Body: { } body })
        {
            _tooltipAt = null;
            if (_hit.Body != body)
                _actions.Add(new HoverBody(body, Cluster(target.Hit), Tooltip: false));
            (_state, _hit) = (State.Pressed, target.Hit);
            _actions.Add(new PressedBody(body));
            return;
        }

        Leave();
        _state = State.PassThrough;
        _emptyPress = e.Button == PointerButtons.Left && target.Surface == PointerSurface.Open;
        // 우클릭 메뉴에서 정렬이나 새로 고침을 고르면 아이콘이 움직인다.
        _iconPress |= e.Button == PointerButtons.Right && target.Surface != PointerSurface.Foreign;
    }

    private void OnUp(PointerEvent e)
    {
        _held &= ~e.Button;
        if (_state == State.Pressed)
        {
            BodyHit pressed = _hit;
            bool click = e.Button == PointerButtons.Left && !Far(e.At) && e.Time - _pressedTime <= PointerTimings.MaxClickMs
                && world.Probe(e.At, pressed.Body).Surface == PointerSurface.Open;
            if (click)
            {
                // 뗄 때 바로 확정한다. 두 번 누르면 같은 천체를 다시 고르는 것이라 달라지는 것이 없다.
                _state = State.Hovering;
                _actions.Add(pressed.Ambiguous ? new ClickedCluster(pressed.Candidates) : new ClickedBody(pressed.Body!));
            }
            else
            {
                Leave();
            }

            return;
        }

        if (_state != State.PassThrough || _held != PointerButtons.None)
            return;
        (_state, _rehoverAt) = (State.Idle, e.Time + PointerTimings.RehoverMs);
        if (_emptyPress && !_moved)
            _actions.Add(new ClickedEmpty());
        if (_iconPress || _moved)
            _actions.Add(new IconsMayHaveMoved());
    }

    private void Evaluate(long now)
    {
        PointerTarget target = world.Probe(_last, _hit.Body);
        if (target.Surface != PointerSurface.Open)
        {
            Leave();
            return;
        }

        if (target.Hit.Body is not { } body)
        {
            // 경계를 스치는 동안 깜박이지 않게 잠깐 기다렸다가 거둔다.
            if (_state == State.Hovering)
                _leaveAt ??= now + PointerTimings.LeaveGraceMs;
            else
                Leave();
            return;
        }

        _leaveAt = null;
        if (body == _hit.Body)
        {
            _hit = target.Hit;
            return;
        }

        (_state, _hit, _tooltipAt) = (State.Pending, target.Hit, now + (long)Timings.HoverDelay.TotalMilliseconds);
        _actions.Add(new HoverBody(body, Cluster(target.Hit), Tooltip: false));
    }

    private void Leave()
    {
        if (_hit.Body is not null)
            _actions.Add(new HoverEnded());
        (_hit, _tooltipAt, _leaveAt) = (BodyHit.None, null, null);
        if (_state != State.Suspended)
            _state = State.Idle;
    }

    private bool Far(PixelPoint at)
    {
        long dx = at.X - _pressedAt.X, dy = at.Y - _pressedAt.Y;
        return (dx * dx) + (dy * dy) > (long)Timings.DragDistance * Timings.DragDistance;
    }

    private static int Cluster(BodyHit hit) => hit.Ambiguous ? hit.Candidates.Count : 1;
}
