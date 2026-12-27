using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Binding;

/// <summary>레이어 창이 있어야 할 상태와 어긋난 점.</summary>
[Flags]
internal enum LayerFault
{
    None = 0,

    /// <summary>창이 없어졌다(Explorer가 끝나면 자식인 레이어도 함께 파괴된다).</summary>
    Missing = 1,

    /// <summary>부모가 바뀌었거나 바탕화면 구조가 달라졌다. 자리만 고쳐서는 낫지 않는다.</summary>
    Parent = 2,
    Order = 4,
    Bounds = 8,
    Layered = 16,
}

/// <summary>결합에 필요한 창 조작. 시험에서는 가짜 바탕화면으로 바꾼다.</summary>
internal interface IDesktopShell
{
    DesktopTopology Detect();

    /// <summary>Progman에 배경 분리를 요청한다(0x052C). Explorer가 응답하지 않아도 1초 안에 돌아온다.</summary>
    void RequestSplit(nint progman, nint wParam, nint lParam);

    void Wait(TimeSpan time);

    bool IsWindow(nint window);

    /// <summary>숨은 최상위 창을 자식 창 스타일로 바꾼다. 부모는 아직 바꾸지 않는다.</summary>
    void MakeChild(nint window);

    bool SetParent(nint window, nint parent);

    /// <summary>WS_EX_LAYERED와 alpha 255. 부모에 들어간 뒤에 불러야 화면에 합성된다.</summary>
    bool ApplyLayered(nint window);

    /// <param name="insertAfter">이 창 바로 아래에 둔다. 0이면 맨 위.</param>
    /// <param name="bounds">화면 좌표.</param>
    bool Place(nint window, nint parent, nint insertAfter, PixelRect bounds);

    /// <summary>직계 자식. Z-order 순서(위에서 아래).</summary>
    IReadOnlyList<WindowNode> Children(nint parent);

    void Hide(nint window);

    /// <summary>배경 지우기까지 포함해 창과 자식을 다시 그린다.</summary>
    void Redraw(nint window);

    /// <summary>등록된 배경 그림을 다시 읽게 한다. 사용자 설정에는 쓰지 않는다.</summary>
    void ReapplyWallpaper();
}

/// <summary>
/// 레이어 창을 아이콘과 배경 사이에 넣고 뺀다(§3.2, §3.3). Explorer의 창은 옮기거나 바꾸지 않는다.
/// </summary>
internal sealed class LayerBinder(IDesktopShell shell)
{
    private static readonly (nint W, nint L)[] SplitVariants = [(0xD, 0x1), (0xD, 0x0), (0x0, 0x0)];
    private static readonly TimeSpan SplitDelay = TimeSpan.FromMilliseconds(100);

    /// <summary>레이어를 넣을 수 있는 구조인가. Unsplit은 배경이 분리되지 않아도 아이콘 아래에 넣을 수 있다.</summary>
    public static bool CanHost(DesktopTopology topology) =>
        topology.Parent != 0 && topology.Kind is DesktopTopologyKind.Raised or DesktopTopologyKind.Legacy or DesktopTopologyKind.Unsplit;

    /// <summary>구조를 읽고, 배경이 아직 분리되지 않았으면 Explorer에 분리를 요청한다.</summary>
    public DesktopTopology Prepare()
    {
        DesktopTopology topology = shell.Detect();
        if (topology.Kind != DesktopTopologyKind.Unsplit)
            return topology;
        foreach ((nint w, nint l) in SplitVariants)
        {
            shell.RequestSplit(topology.Parent, w, l);
            for (int i = 0; i < 3; i++)
            {
                topology = shell.Detect();
                if (topology.Kind != DesktopTopologyKind.Unsplit)
                    return topology;
                shell.Wait(SplitDelay);
            }
        }

        return topology;
    }

    /// <summary>
    /// 순서를 바꾸면 안 된다. WS_EX_LAYERED를 SetParent보다 먼저 적용하면 창 표면에는 그려져도 화면에 합성되지 않는다
    /// (docs/PHASE0_RESULTS.md V-01: 앞 0/16, 뒤 16/16).
    /// </summary>
    /// <returns>실패한 단계. 성공하면 null.</returns>
    public string? Attach(nint window, DesktopTopology topology, PixelRect bounds)
    {
        shell.MakeChild(window);
        if (!shell.SetParent(window, topology.Parent))
            return "SetParent";
        if (NeedsLayered(topology) && !shell.ApplyLayered(window))
            return "SetLayeredWindowAttributes";
        if (!shell.Place(window, topology.Parent, InsertAfter(topology), bounds))
            return "SetWindowPos";
        shell.Redraw(window); // 스타일이 바뀌면 표면이 새로 생긴다. 그리지 않으면 빈 창이 남는다.
        LayerFault fault = Inspect(window, topology, topology, bounds);
        return fault == LayerFault.None ? null : $"verify:{fault}";
    }

    /// <param name="bound">결합할 때의 구조.</param>
    /// <param name="now">지금 다시 읽은 구조. 배경 그림이 바뀌면 WorkerW의 핸들은 달라질 수 있다.</param>
    public LayerFault Inspect(nint window, DesktopTopology bound, DesktopTopology now, PixelRect bounds)
    {
        if (!shell.IsWindow(window))
            return LayerFault.Missing;
        IReadOnlyList<WindowNode> children = shell.Children(bound.Parent);
        if (now.Kind != bound.Kind || now.Parent != bound.Parent || children.FirstOrDefault(c => c.Handle == window) is not { } node)
            return LayerFault.Parent;

        LayerFault fault = LayerFault.None;
        if (!now.IsLayerOrderValid(children, window))
            fault |= LayerFault.Order;
        if (node.Rect != bounds || !node.Visible)
            fault |= LayerFault.Bounds;
        if (NeedsLayered(bound) && (node.ExStyle & DesktopNative.WsExLayered) == 0)
            fault |= LayerFault.Layered;
        return fault;
    }

    /// <summary>부모는 그대로 둔 채 고칠 수 있는 것만 고친다.</summary>
    /// <returns>고쳤으면 true. false면 다시 결합해야 한다.</returns>
    public bool Repair(nint window, DesktopTopology now, PixelRect bounds, LayerFault fault)
    {
        if ((fault & (LayerFault.Missing | LayerFault.Parent)) != 0)
            return false;
        if ((fault & LayerFault.Layered) != 0 && !shell.ApplyLayered(window))
            return false;
        if (!shell.Place(window, now.Parent, InsertAfter(now), bounds))
            return false;
        shell.Redraw(window);
        return Inspect(window, now, now, bounds) == LayerFault.None;
    }

    /// <summary>레이어를 빼고 배경을 다시 그린다. 창을 없애는 일은 창을 만든 쪽이 한다.</summary>
    public void Detach(nint window, DesktopTopology topology)
    {
        if (shell.IsWindow(window))
        {
            shell.Hide(window);
            shell.SetParent(window, 0);
        }

        if (topology.Parent != 0)
            shell.Redraw(topology.Parent);
    }

    private static bool NeedsLayered(DesktopTopology topology) => topology.Kind is DesktopTopologyKind.Raised or DesktopTopologyKind.Unsplit;

    /// <summary>아이콘이 같은 부모 안에 있으면 그 바로 아래, 아니면(Legacy) 배경용 WorkerW 안의 맨 위.</summary>
    private static nint InsertAfter(DesktopTopology topology) => NeedsLayered(topology) ? topology.DefView : 0;
}
