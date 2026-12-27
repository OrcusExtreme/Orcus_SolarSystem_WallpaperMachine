using OrcusSolarSystemWallpaperMachine.Desktop.Binding;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Tests;

/// <summary>기억 속의 바탕화면. 레이어가 아닌 창을 옮기거나 바꾸려 하면 실패한다.</summary>
internal sealed class FakeShell : IDesktopShell
{
    public const nint Progman = 1, DefView = 2, ListView = 3, Wallpaper = 4, Layer = 7;

    public static readonly PixelRect Area = new(-1920, 0, 1920, 1080);

    private readonly List<nint> _children = [];
    private bool _visible;
    private uint _exStyle;
    private PixelRect _rect;

    public FakeShell(DesktopTopologyKind kind)
    {
        Kind = kind;
        _children.AddRange(kind switch
        {
            DesktopTopologyKind.Raised => [DefView, Wallpaper],
            DesktopTopologyKind.Unsplit => [DefView],
            _ => [],
        });
    }

    public DesktopTopologyKind Kind { get; set; }

    /// <summary>레이어의 부모. 최상위면 0.</summary>
    public nint LayerParent { get; private set; }

    public bool LayerExists { get; set; } = true;

    /// <summary>몇 번째 분리 요청에 응답하는가. 0이면 응답하지 않는다.</summary>
    public int SplitsAt { get; init; }

    /// <summary>이 호출은 실패한다.</summary>
    public string? Fails { get; init; }

    public nint WallpaperHandle { get; set; } = Wallpaper;

    /// <summary>창을 바꾼 호출. 순서대로.</summary>
    public List<string> Calls { get; } = [];

    public List<(nint W, nint L)> Splits { get; } = [];

    public IReadOnlyList<nint> Order => _children;

    public bool Visible => _visible;

    public DesktopTopology Detect() => Kind switch
    {
        DesktopTopologyKind.Raised => new(Kind, Progman, DefView, ListView, WallpaperHandle),
        DesktopTopologyKind.Unsplit => new(Kind, Progman, DefView, ListView, 0),
        DesktopTopologyKind.Legacy => new(Kind, WallpaperHandle, DefView, ListView, WallpaperHandle),
        _ => new(Kind, 0, 0, 0, 0),
    };

    public void RequestSplit(nint progman, nint wParam, nint lParam)
    {
        Assert.Equal(Progman, progman);
        Splits.Add((wParam, lParam));
        if (Splits.Count != SplitsAt)
            return;
        Kind = DesktopTopologyKind.Raised;
        _children.Add(Wallpaper);
    }

    public void Wait(TimeSpan time)
    {
    }

    public bool IsWindow(nint window) => window == Layer && LayerExists;

    public void MakeChild(nint window) => Touch(window, "MakeChild");

    public bool SetParent(nint window, nint parent)
    {
        if (!Touch(window, "SetParent"))
            return false;
        _children.Remove(Layer);
        LayerParent = parent;
        if (parent != 0)
            _children.Insert(0, Layer); // Windows는 새 자식을 맨 위에 둔다
        return true;
    }

    public bool ApplyLayered(nint window)
    {
        if (!Touch(window, "ApplyLayered"))
            return false;
        _exStyle |= DesktopNative.WsExLayered;
        return true;
    }

    public bool Place(nint window, nint parent, nint insertAfter, PixelRect bounds)
    {
        if (!Touch(window, "Place"))
            return false;
        Assert.Equal(LayerParent, parent);
        (_rect, _visible) = (bounds, true);
        if (Fails != "Order")
        {
            _children.Remove(Layer);
            _children.Insert(insertAfter == 0 ? 0 : _children.IndexOf(insertAfter) + 1, Layer);
        }

        return true;
    }

    public IReadOnlyList<WindowNode> Children(nint parent) =>
    [
        .. _children.Select(c => c == Layer
            ? new WindowNode(c, "Layer", 1, 0, _exStyle, _visible, _rect, [])
            : new WindowNode(c, "Shell", 1, 0, 0, true, Area, [])),
    ];

    public void Hide(nint window)
    {
        Touch(window, "Hide");
        _visible = false;
    }

    // 배경은 다시 그려야 하므로 부모도 허용한다.
    public void Redraw(nint window) => Calls.Add(window == Layer ? "Redraw" : $"Redraw:{window}");

    public void ReapplyWallpaper() => Calls.Add("ReapplyWallpaper");

    /// <summary>다른 프로그램이 레이어를 건드린 상황.</summary>
    public void Disturb(LayerFault fault)
    {
        switch (fault)
        {
            case LayerFault.Missing:
                LayerExists = false;
                _children.Remove(Layer);
                break;
            case LayerFault.Parent:
                Kind = DesktopTopologyKind.Unknown;
                break;
            case LayerFault.Order:
                _children.Remove(Layer);
                _children.Insert(0, Layer);
                break;
            case LayerFault.Bounds:
                _rect = _rect.Offset(5, 0);
                break;
            case LayerFault.Layered:
                _exStyle = 0;
                break;
        }
    }

    private bool Touch(nint window, string call)
    {
        Assert.Equal(Layer, window);
        Calls.Add(call);
        return Fails != call;
    }
}
