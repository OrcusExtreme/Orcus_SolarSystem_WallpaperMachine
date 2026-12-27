using OrcusSolarSystemWallpaperMachine.Desktop.Icons;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Input;

/// <summary>커서 밑의 창과 키 상태. 시험에서는 가짜로 바꾼다.</summary>
internal interface ICursorProbe
{
    /// <summary>한 점의 맨 위 창. 비활성 창인 레이어는 건너뛰므로 바탕화면의 창이 나온다.</summary>
    nint WindowAt(PixelPoint at);

    nint RootOf(nint window);

    string ClassOf(nint window);

    nint Foreground();

    bool IsKeyDown(int key);

    PointerButtons Held();
}

internal sealed class Win32CursorProbe : ICursorProbe
{
    public nint WindowAt(PixelPoint at) => DesktopNative.WindowFromPoint(new NativeMethods.Point { X = at.X, Y = at.Y });

    public nint RootOf(nint window) => NativeMethods.GetAncestor(window, DesktopNative.GaRoot);

    public string ClassOf(nint window) => DesktopInspector.ClassOf(window);

    public nint Foreground() => DesktopNative.GetForegroundWindow();

    public bool IsKeyDown(int key) => DesktopNative.GetAsyncKeyState(key) < 0;

    // GetAsyncKeyState의 좌우는 물리 단추라, 바꾼 사용자에게는 뜻을 맞춰 준다.
    public PointerButtons Held()
    {
        bool swapped = NativeMethods.GetSystemMetrics(NativeMethods.SmSwapButton) != 0;
        PointerButtons held = PointerButtons.None;
        if (IsKeyDown(1))
            held |= swapped ? PointerButtons.Right : PointerButtons.Left;
        if (IsKeyDown(2))
            held |= swapped ? PointerButtons.Left : PointerButtons.Right;
        if (IsKeyDown(4))
            held |= PointerButtons.Middle;
        if (IsKeyDown(5) || IsKeyDown(6))
            held |= PointerButtons.Extra;
        return held;
    }
}

internal static class DesktopWindows
{
    /// <summary>바탕화면에 속한 창인가. Explorer가 창을 다시 만들어 핸들이 달라졌어도 클래스로 알아본다.</summary>
    public static bool IsDesktop(ICursorProbe cursor, nint window)
    {
        nint root = window == 0 ? 0 : cursor.RootOf(window);
        return root != 0 && cursor.ClassOf(root) is "Progman" or "WorkerW";
    }
}

/// <summary>상호작용을 받아들이는 조건.</summary>
/// <param name="ModifierKey">함께 눌러야 하는 키의 가상 키 코드. 없으면 0.</param>
/// <param name="AskIcons">지도 대신 매번 UI Automation에 묻는다.</param>
/// <param name="ViewGestures">고정된 바탕화면에서도 Shift+휠과 가운데 단추 끌기로 시점을 바꾼다.</param>
internal sealed record PointerRules(int ModifierKey, bool RequiresDesktopForeground, bool AskIcons, bool ViewGestures = false)
{
    public const int Shift = 0x10, Control = 0x11, Alt = 0x12;

    /// <param name="modifier">설정 <c>interaction.modifierKey</c>.</param>
    /// <param name="iconGuard">설정 <c>interaction.iconGuard</c>. lvmHitTest는 Explorer의 메모리를 다뤄야 해서 쓰지 않고 uia로 대신한다.</param>
    public static PointerRules From(string modifier, string iconGuard, bool requiresForeground, bool viewGestures = false) => new(
        modifier switch { "alt" => Alt, "ctrl" => Control, _ => iconGuard == "modifierOnly" ? Alt : 0 },
        requiresForeground, iconGuard is "uia" or "lvmHitTest", viewGestures);
}

/// <summary>실제 바탕화면에서 커서 밑에 있는 것(§4.5). 값싼 조건부터 보고, 하나라도 어긋나면 물러난다.</summary>
internal sealed class DesktopPointerWorld(ICursorProbe cursor, IconTracker icons) : IPointerWorld
{
    private volatile BodyRegions[] _layers = [];
    private volatile DesktopTopology _topology = new(DesktopTopologyKind.NoShell, 0, 0, 0, 0);
    private volatile PointerRules _rules = new(0, false, false);
    private volatile string? _selected;

    public PointerRules Rules
    {
        get => _rules;
        set => _rules = value;
    }

    public DesktopTopology Topology
    {
        set => _topology = value;
    }

    public string? Selected
    {
        get => _selected;
        set => _selected = value;
    }

    public IReadOnlyList<BodyRegions> Layers
    {
        get => _layers;
        set => _layers = [.. value];
    }

    public PointerButtons Held() => cursor.Held();

    public PointerTarget Probe(PixelPoint at, string? hovered)
    {
        BodyRegions? layer = null;
        foreach (BodyRegions candidate in _layers)
        {
            if (candidate.Bounds.Contains(at))
                layer = candidate;
        }

        PointerRules rules = _rules;
        if (layer is null || !IsDesktop(cursor.WindowAt(at)))
            return PointerTarget.Foreign;
        if (rules.RequiresDesktopForeground && !DesktopWindows.IsDesktop(cursor, cursor.Foreground()))
            return PointerTarget.Foreign;
        // 커서 밑에 천체가 없어도 아이콘인지는 알아야 한다. 아이콘을 누른 것과 빈 곳을 누른 것이 다르다.
        if (icons.Blocks(at, rules.AskIcons))
            return new PointerTarget(PointerSurface.Icon, BodyHit.None);
        if (rules.ModifierKey != 0 && !cursor.IsKeyDown(rules.ModifierKey))
            return new PointerTarget(PointerSurface.Open, BodyHit.None);
        return new PointerTarget(PointerSurface.Open, BodyHitTester.Test(layer, at, _selected, hovered));
    }

    /// <summary>
    /// Ctrl+휠은 바탕화면의 아이콘 크기 조절이고, Shift 없는 휠은 다른 조작과 헷갈리기 쉬우므로 둘 다 바탕화면에 남긴다.
    /// 아이콘, 작업 표시줄, 다른 창 위에서도 물러난다.
    /// </summary>
    public bool AllowsView(PixelPoint at, bool wheel) =>
        _rules.ViewGestures && !cursor.IsKeyDown(PointerRules.Control) && !cursor.IsKeyDown(PointerRules.Alt)
        && (!wheel || cursor.IsKeyDown(PointerRules.Shift)) && Probe(at, null).Surface == PointerSurface.Open;

    private bool IsDesktop(nint window)
    {
        DesktopTopology t = _topology;
        return window != 0 && (window == t.ListView || window == t.DefView || window == t.Parent || window == t.Wallpaper || DesktopWindows.IsDesktop(cursor, window));
    }

}
