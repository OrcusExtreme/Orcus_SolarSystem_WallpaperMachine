using System.Runtime.InteropServices;
using OrcusSolarSystemWallpaperMachine.Desktop;
using OrcusSolarSystemWallpaperMachine.Desktop.Binding;
using OrcusSolarSystemWallpaperMachine.Desktop.Guard;
using OrcusSolarSystemWallpaperMachine.Desktop.Icons;
using OrcusSolarSystemWallpaperMachine.Desktop.Input;
using OrcusSolarSystemWallpaperMachine.Desktop.Policy;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace OrcusSolarSystemWallpaperMachine.App;

/// <summary>
/// 자동 점검용 바탕화면. 화면에서 멀리 떨어진 곳에 우리가 만든 창으로 Explorer와 같은 계층을 흉내 낸다.
/// 실제 바탕화면을 찾지 않고, 전역 입력과 단축키를 등록하지 않으며, 다른 창의 포커스를 가져오지 않는다. 레지스트리와 브라우저도 쓰지 않는다.
/// </summary>
internal sealed class SelfTestDesktop : IDesktopEnvironment, IDesktopShell, IIconSource, ICursorProbe, IPolicySensor, IRunKey
{
    /// <summary>아이콘 한 칸과, 위치 점에서 실제 경계까지의 차이.</summary>
    public const int CellW = 90, CellH = 104, IconDx = 13, IconDy = 2;

    private sealed class Window : NativeWindow
    {
        public Window(nint parent, PixelRect rect)
        {
            uint style = (parent == 0 ? DesktopNative.WsPopup : DesktopNative.WsChild) | DesktopNative.WsClipChildren;
            CreateHandle(new CreateParams
            {
                Parent = parent, Style = unchecked((int)style), ExStyle = unchecked((int)(DesktopNative.WsExNoActivate | (parent == 0 ? DesktopNative.WsExToolWindow : 0))),
                X = rect.Left, Y = rect.Top, Width = rect.Width, Height = rect.Height,
            });
            const uint keepPlace = DesktopNative.SwpNoMove | DesktopNative.SwpNoSize | DesktopNative.SwpNoZOrder;
            DesktopNative.SetWindowPos(Handle, 0, 0, 0, 0, 0, keepPlace | DesktopNative.SwpNoActivate | DesktopNative.SwpShowWindow);
        }
    }

    private sealed class Mouse(SelfTestDesktop owner, PointerQueue queue) : IMouseSource
    {
        public void Start() => owner._queue = queue;

        public void Dispose() => owner._queue = null;
    }

    private readonly Win32DesktopShell _win32 = new();
    private Window? _progman, _defView, _wallpaper;
    private volatile PointerQueue? _queue;
    private PixelPoint _cursor;
    private PointerButtons _held;
    private volatile int _iconReads, _key;
    private Action _foregroundChanged = () => { };

    public SelfTestDesktop() => StartShell();

    public PixelRect Screen { get; set; } = new(-20000, -20000, -20000 + 1280, -20000 + 800);

    /// <summary>패널 창. 커서가 그 위에 있으면 바탕화면이 아니다.</summary>
    public Func<(nint Handle, PixelRect Bounds)?> Panel { get; set; } = () => null;

    /// <summary>패널이 키보드를 달라고 하면 준다.</summary>
    public bool GrantsFocus { get; set; } = true;

    public nint ForegroundWindow { get; set; }

    /// <summary>바탕화면이 레이어를 받아들인다. false면 SetParent가 실패한다.</summary>
    public bool AcceptsLayers { get; set; } = true;

    /// <summary>눌려 있는 키의 가상 키 코드.</summary>
    public int Key
    {
        set => _key = value;
    }

    public PolicySignals Signals { get; set; } = new();

    /// <summary>등록된 단축키. 없으면 null.</summary>
    public Hotkey? RegisteredHotkey { get; private set; }

    /// <summary>브라우저로 열라고 한 주소.</summary>
    public List<Uri> Opened { get; } = [];

    /// <summary>시작 프로그램으로 등록된 명령. 없으면 null.</summary>
    public string? RunCommand { get; private set; }

    public int IconReads => _iconReads;

    public bool InputRegistered => _queue is not null;

    public nint Progman => _progman?.Handle ?? 0;

    public string Order => string.Join('>', _win32.Children(Progman).Select(c =>
        c.Handle == _defView!.Handle ? "아이콘" : c.Handle == _wallpaper!.Handle ? "배경" : (c.ExStyle & DesktopNative.WsExLayered) != 0 ? "레이어" : "레이어(합성 안 됨)"));

    public void StartShell()
    {
        _progman = new Window(0, Screen);
        var inside = new PixelRect(0, 0, Screen.Width, Screen.Height);
        _wallpaper = new Window(_progman.Handle, inside);
        _defView = new Window(_progman.Handle, inside); // 나중에 만든 자식이 위에 온다
        ForegroundWindow = _progman.Handle;
        const uint raise = DesktopNative.SwpNoMove | DesktopNative.SwpNoSize | DesktopNative.SwpNoActivate;
        DesktopNative.SetWindowPos(_defView.Handle, 0, 0, 0, 0, 0, raise);
    }

    /// <summary>Explorer가 끝난 상황. 자식이 된 레이어도 Windows가 함께 없앤다.</summary>
    public void KillShell()
    {
        _progman!.DestroyHandle();
        _progman = _defView = _wallpaper = null;
    }

    // ── 마우스 ──

    public void Move(PixelPoint at) => Send(PointerEventKind.Move, PointerButtons.None, at);

    public void Press(PixelPoint at)
    {
        _held = PointerButtons.Left;
        Send(PointerEventKind.Down, PointerButtons.Left, at);
    }

    public void Release(PixelPoint at)
    {
        _held = PointerButtons.None;
        Send(PointerEventKind.Up, PointerButtons.Left, at);
    }

    public void Wheel(PixelPoint at, int delta) => Send(PointerEventKind.Wheel, PointerButtons.None, at, delta);

    /// <summary>가운데 단추로 끈다.</summary>
    public async Task MiddleDragAsync(PixelPoint from, int dx, int dy)
    {
        _held = PointerButtons.Middle;
        Send(PointerEventKind.Down, PointerButtons.Middle, from);
        for (int i = 1; i <= 4; i++)
        {
            await Task.Delay(20);
            Send(PointerEventKind.Move, PointerButtons.None, new PixelPoint(from.X + (dx * i / 4), from.Y + (dy * i / 4)));
        }

        _held = PointerButtons.None;
        Send(PointerEventKind.Up, PointerButtons.Middle, new PixelPoint(from.X + dx, from.Y + dy));
    }

    private void Send(PointerEventKind kind, PointerButtons button, PixelPoint at, int delta = 0)
    {
        _cursor = at;
        _queue?.Add(new PointerEvent(kind, button, at, TimeProvider.System.Milliseconds(), delta));
    }

    // ── IDesktopEnvironment ──

    public IDesktopShell Shell => this;

    public IIconSource Icons => this;

    public ICursorProbe Cursor => this;

    public int DragDistance => 4;

    public IReadOnlyList<MonitorSnapshot> Monitors() => [new(@"\\.\SELFTEST", true, Screen, Screen with { Bottom = Screen.Bottom - 48 }, 96, 96, 60, null)];

    public TaskbarInfo? Taskbar() => null;

    public PixelPoint CursorAt() => _cursor;

    public TimeSpan Idle() => TimeSpan.Zero;

    public IMouseSource CreateMouse(string backend, PointerQueue queue) => new Mouse(this, queue);

    public IPolicySensor CreateSensor(nint window, Action foregroundChanged)
    {
        _foregroundChanged = foregroundChanged;
        return this;
    }

    /// <summary>사용자가 다른 창을 눌러 옮겨 갔다.</summary>
    public void SwitchTo(nint window)
    {
        ForegroundWindow = window;
        _foregroundChanged();
    }

    public void Activate(nint window)
    {
        if (GrantsFocus)
            ForegroundWindow = window;
    }

    public bool RegisterHotkey(nint window, Hotkey hotkey)
    {
        RegisteredHotkey = hotkey;
        return true;
    }

    public void UnregisterHotkey(nint window) => RegisteredHotkey = null;

    public IRunKey RunKey => this;

    public bool OpenExternal(Uri address)
    {
        Opened.Add(address);
        return true;
    }

    // ── IRunKey ──

    public string? Read(string name) => RunCommand;

    public void Write(string name, string command) => RunCommand = command;

    public void Delete(string name) => RunCommand = null;

    public byte[]? ReadApproval(string name) => null;

    // ── IDesktopShell: 우리가 만든 창에 실제 Win32 호출을 한다 ──

    public DesktopTopology Detect() => _progman is null
        ? new(DesktopTopologyKind.NoShell, 0, 0, 0, 0)
        : new(DesktopTopologyKind.Raised, _progman.Handle, _defView!.Handle, _defView.Handle, _wallpaper!.Handle);

    public void RequestSplit(nint progman, nint wParam, nint lParam) => throw new InvalidOperationException("이미 분리돼 있다.");

    public void Wait(TimeSpan time) => _win32.Wait(time);

    public bool IsWindow(nint window) => _win32.IsWindow(window);

    public void MakeChild(nint window) => _win32.MakeChild(window);

    public bool SetParent(nint window, nint parent) => AcceptsLayers && _win32.SetParent(window, parent);

    public bool ApplyLayered(nint window) => _win32.ApplyLayered(window);

    public bool Place(nint window, nint parent, nint insertAfter, PixelRect bounds) => _win32.Place(window, parent, insertAfter, bounds);

    public IReadOnlyList<WindowNode> Children(nint parent) => _win32.Children(parent);

    public void Hide(nint window) => _win32.Hide(window);

    public void Redraw(nint window) => _win32.Redraw(window);

    public void ReapplyWallpaper()
    {
    }

    // ── IIconSource: 왼쪽 가장자리의 아이콘 다섯 개 ──

    public IconLayout ReadLayout(nint listView)
    {
        Interlocked.Increment(ref _iconReads);
        return new IconLayout(
            true, [], 5, null, false, false, true, 1, 48, new PixelPoint(CellW, CellH), new PixelPoint(Screen.Left, Screen.Top),
            [.. Enumerable.Range(0, 5).Select(i => new PixelPoint(8, 6 + (i * CellH)))], 0);
    }

    public IReadOnlyList<PixelRect> ReadBounds(nint listView) => [.. Enumerable.Range(0, 5).Select(i =>
    {
        int left = Screen.Left + 8 + IconDx, top = Screen.Top + 6 + (i * CellH) + IconDy;
        return new PixelRect(left, top, left + 70, top + 88);
    })];

    public bool IsIconAt(PixelPoint at) => false;

    // ── ICursorProbe ──

    public nint WindowAt(PixelPoint at) => Panel() is { } panel && panel.Bounds.Contains(at) ? panel.Handle : _defView?.Handle ?? 0;

    public nint RootOf(nint window) => window == _defView?.Handle || window == _wallpaper?.Handle ? Progman : window;

    public string ClassOf(nint window) => window != 0 && window == Progman ? "Progman" : "Other";

    public nint Foreground() => ForegroundWindow;

    public bool IsKeyDown(int key) => _key == key;

    public PointerButtons Held() => _held;

    // ── IPolicySensor ──

    public bool UserPaused { get; set; }

    public bool OnMessage(int message, nint wParam, nint lParam, out bool resumed) => resumed = false;

    public PolicySignals Read(bool fullscreenMatters) => Signals with { UserPaused = UserPaused };

    public void Dispose()
    {
    }

    /// <summary>창에게 스스로 그리게 한 그림. 화면 밖의 창은 합성된 그림이 없어 PW_RENDERFULLCONTENT로는 검게 나온다.</summary>
    public static Bitmap Capture(nint window, int width, int height)
    {
        var bitmap = new Bitmap(width, height);
        using var g = Graphics.FromImage(bitmap);
        nint dc = g.GetHdc();
        PrintWindow(window, dc, 0);
        g.ReleaseHdc(dc);
        return bitmap;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PrintWindow(nint window, nint dc, uint flags);
}
