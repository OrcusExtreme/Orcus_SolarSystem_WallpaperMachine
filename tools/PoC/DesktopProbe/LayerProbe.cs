using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using SystemBG.Host.Desktop;

namespace DesktopProbe;

/// <summary>아이콘 뒤에 시험 창 하나를 넣었다가 원래대로 되돌린다(계획서 §3.2, §3.3, §3.7.1).</summary>
internal sealed class LayerProbe(ProbeOptions options) : NativeWindow
{
    private const uint SplitMessage = 0x052C;
    private const int WmEraseBackground = 0x14;
    private static readonly Color Marker = Color.FromArgb(0x1E, 0x90, 0xF0);

    private IReadOnlyList<WindowNode> _before = [];
    private DesktopTopology _topology = new(DesktopTopologyKind.NoShell, 0, 0, 0, 0);
    private MonitorSnapshot? _monitor;
    private CoreWebView2Controller? _controller;
    private bool _restoring, _verified;
    private int _ticks;

    public int ExitCode { get; private set; }

    public void Run()
    {
        using var session = new ProbeSession(options.Seconds);
        session.Run(() => Start(session), () => Tick(session), Restore);
    }

    private void Start(ProbeSession session)
    {
        IReadOnlyList<MonitorSnapshot> monitors = DesktopInspector.ReadMonitors();
        PixelRect virtualScreen = DesktopInspector.VirtualScreen(monitors);
        _monitor = monitors.First(m => m.Primary);
        _topology = Detect(virtualScreen);
        if (_topology.Kind == DesktopTopologyKind.Unsplit && options.SendSplitMessage)
            Split(virtualScreen);
        _before = DesktopInspector.ReadShellWindows();
        Console.WriteLine($"구조: {_topology.Kind}, 부모 0x{_topology.Parent:X}");
        if (_topology.Parent == 0)
            throw new InvalidOperationException("시험 창을 넣을 부모를 찾지 못했습니다.");
        if (_topology.Kind == DesktopTopologyKind.Unsplit)
            Console.WriteLine("배경이 분리되지 않았습니다. 시험 창이 가려지면 --send-052c를 붙여 다시 실행하십시오.");

        Attach(_monitor.Bounds);
        if (options.Content == LayerContent.WebView)
            _ = StartWebViewAsync(session);
    }

    private static DesktopTopology Detect(PixelRect virtualScreen) =>
        DesktopTopology.Classify(DesktopInspector.ReadShellWindows(), virtualScreen);

    private void Split(PixelRect virtualScreen)
    {
        // Explorer가 만든 WorkerW는 Explorer가 다시 시작할 때까지 남는다. 배경 그림은 바뀌지 않는다.
        nint progman = _topology.Parent;
        foreach ((nint w, nint l) in new (nint, nint)[] { (0xD, 0x1), (0xD, 0x0), (0x0, 0x0) })
        {
            nint sent = ProbeNative.SendMessageTimeout(progman, SplitMessage, w, l, 0x2 /* SMTO_ABORTIFHUNG */, 1000, out _);
            Console.WriteLine($"0x052C(0x{w:X}, 0x{l:X}): {(sent != 0 ? "전달됨" : "응답 없음")}");
            for (int i = 0; i < 3; i++)
            {
                _topology = Detect(virtualScreen);
                if (_topology.Kind is DesktopTopologyKind.Raised or DesktopTopologyKind.Legacy)
                    return;
                Thread.Sleep(100);
            }
        }
    }

    private void Attach(PixelRect monitor)
    {
        bool behindIcons = _topology.Kind is DesktopTopologyKind.Raised or DesktopTopologyKind.Unsplit;
        uint style = ProbeNative.WsDisabled | ProbeNative.WsClipChildren;
        uint exStyle = ProbeNative.WsExNoActivate;
        CreateHandle(new CreateParams
        {
            Caption = "",
            Style = unchecked((int)(ProbeNative.WsPopup | style)),
            ExStyle = unchecked((int)(exStyle | ProbeNative.WsExToolWindow)),
            Width = monitor.Width,
            Height = monitor.Height,
        });

        ProbeNative.SetWindowLongPtr(Handle, NativeMethods.GwlStyle, unchecked((nint)(ProbeNative.WsChild | style)));
        if (behindIcons && options.Layered)
            exStyle |= ProbeNative.WsExLayered;
        ProbeNative.SetWindowLongPtr(Handle, NativeMethods.GwlExStyle, unchecked((nint)exStyle));
        if ((exStyle & ProbeNative.WsExLayered) != 0)
            Check(ProbeNative.SetLayeredWindowAttributes(Handle, 0, 255, 0x2 /* LWA_ALPHA */), "SetLayeredWindowAttributes");

        if (ProbeNative.SetParent(Handle, _topology.Parent) == 0)
            Check(NativeMethods.GetAncestor(Handle, NativeMethods.GaParent) == _topology.Parent, "SetParent");
        var rect = new NativeMethods.Rect { Left = monitor.Left, Top = monitor.Top, Right = monitor.Right, Bottom = monitor.Bottom };
        _ = ProbeNative.MapWindowPoints(0, _topology.Parent, ref rect, 2);
        Check(
            ProbeNative.SetWindowPos(
                Handle, behindIcons ? _topology.DefView : 0, rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top,
                ProbeNative.SwpNoActivate | ProbeNative.SwpShowWindow),
            "SetWindowPos");

        // 순서가 틀리면 Explorer의 창을 옮기지 않고 그대로 끝낸다.
        WindowNode parent = Find(DesktopInspector.ReadShellWindows(), _topology.Parent)
            ?? throw new InvalidOperationException("부모 창이 사라졌습니다.");
        bool valid = _topology.IsLayerOrderValid(parent.Children, Handle);
        Console.WriteLine($"자식 순서: {string.Join(" > ", parent.Children.Select(c => c.Handle == Handle ? "[시험 창]" : c.Class))}");
        if (!valid)
            throw new InvalidOperationException("시험 창이 아이콘과 배경 사이에 놓이지 않았습니다.");
        NativeMethods.GetWindowRect(Handle, out NativeMethods.Rect actual);
        Console.WriteLine($"경계: 요청 {monitor}, 실제 {actual.ToPixelRect()}");
    }

    private void Tick(ProbeSession session)
    {
        if (Handle == 0 || !ProbeNative.IsWindow(Handle))
        {
            Console.WriteLine("시험 창이 외부에서 파괴됐습니다(Explorer가 다시 시작된 경우 정상, V-14).");
            session.RequestStop("부모 창 파괴");
            return;
        }
        _ticks++;
        if (options.Content == LayerContent.Color && !_verified && _ticks == 10)
        {
            _verified = true;
            VerifyPixels();
        }
    }

    /// <summary>화면에서 표식 색을 다시 읽는다. 다른 창이나 아이콘에 가린 지점은 일치하지 않는 것이 정상이다.</summary>
    private void VerifyPixels()
    {
        PixelRect r = _monitor!.Bounds;
        int matched = 0, total = 0;
        nint dc = ProbeNative.GetDC(0);
        for (int y = 1; y <= 4; y++)
        {
            for (int x = 1; x <= 4; x++, total++)
            {
                uint pixel = ProbeNative.GetPixel(dc, r.Left + (r.Width * x / 5), r.Top + (r.Height * y / 5));
                if (pixel == (uint)(Marker.R | (Marker.G << 8) | (Marker.B << 16)))
                    matched++;
            }
        }
        _ = ProbeNative.ReleaseDC(0, dc);
        Console.WriteLine($"픽셀 확인: {total}곳 중 {matched}곳에서 표식 색이 보임(가린 창이 없으면 대부분 보여야 함)");
    }

    private async Task StartWebViewAsync(ProbeSession session)
    {
        try
        {
            string data = Path.Combine(Path.GetTempPath(), "SystemBG.DesktopProbe");
            var environmentOptions = new CoreWebView2EnvironmentOptions(
                options.DefaultOcclusion ? null : "--disable-features=CalculateNativeWinOcclusion");
            CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(null, data, environmentOptions);
            CoreWebView2Controller controller = await environment.CreateCoreWebView2ControllerAsync(Handle);
            if (_restoring)
            {
                controller.Close();
                return;
            }
            _controller = controller;
            controller.DefaultBackgroundColor = Color.FromArgb(255, 5, 6, 10);
            controller.Bounds = new Rectangle(0, 0, _monitor!.Bounds.Width, _monitor.Bounds.Height);
            controller.CoreWebView2.Settings.AreHostObjectsAllowed = false;
            controller.CoreWebView2.WebMessageReceived += (_, e) => Console.WriteLine($"WebView: {e.TryGetWebMessageAsString()}");
            controller.CoreWebView2.ProcessFailed += (_, e) => Console.WriteLine($"WebView 프로세스 실패: {e.ProcessFailedKind}");
            controller.CoreWebView2.NavigateToString(Scene);
        }
        catch (Exception ex) when (ex is COMException or WebView2RuntimeNotFoundException or InvalidOperationException)
        {
            Console.WriteLine($"WebView2 시작 실패: {ex.GetType().Name} {HResults.Describe(ex.HResult)}");
            ExitCode = 1;
            session.RequestStop("WebView2 실패");
        }
    }

    private void Restore()
    {
        _restoring = true;
        _controller?.Close();
        _controller = null;
        if (Handle != 0 && ProbeNative.IsWindow(Handle))
        {
            const uint keep = ProbeNative.SwpNoActivate | ProbeNative.SwpNoMove | ProbeNative.SwpNoSize | ProbeNative.SwpNoZOrder;
            ProbeNative.SetWindowPos(Handle, 0, 0, 0, 0, 0, keep | ProbeNative.SwpHideWindow);
            ProbeNative.SetParent(Handle, 0);
            DestroyHandle();
        }
        DesktopRestore.Redraw(_topology.Parent);
        if (_before.Count == 0)
            return;
        // 최상위의 숨은 WorkerW는 Explorer가 수시로 만들고 지우므로 Progman과 부모 창만 비교한다.
        IReadOnlyList<WindowNode> after = DesktopInspector.ReadShellWindows();
        bool same = DesktopTopology.SameHierarchy(Relevant(_before), Relevant(after));
        Console.WriteLine($"복원: 창 계층이 실행 전과 {(same ? "같음" : "다름")}");
        if (!same)
            ExitCode = 1;
    }

    private WindowNode[] Relevant(IReadOnlyList<WindowNode> windows) =>
        [.. windows.Where(w => w.Class == "Progman" || w.Handle == _topology.Parent || w.Child("SHELLDLL_DefView") is not null)];

    private static WindowNode? Find(IReadOnlyList<WindowNode> windows, nint handle)
    {
        foreach (WindowNode window in windows)
            if (window.Handle == handle)
                return window;
        return null;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmEraseBackground && options.Content == LayerContent.Color)
        {
            using Graphics g = Graphics.FromHdc(m.WParam);
            g.Clear(Marker);
            m.Result = 1;
            return;
        }
        base.WndProc(ref m);
    }

    private static void Check(bool ok, string call)
    {
        if (!ok)
            throw new Win32Exception(Marshal.GetLastPInvokeError(), $"{call} 실패");
    }

    // WebGL 화면을 그리면서 1초마다 프레임 수와 가시 상태를 알린다(V-02, V-05).
    private const string Scene = """
        <!doctype html><html><body style="margin:0;background:#05060a;overflow:hidden"><canvas id="c" style="width:100vw;height:100vh;display:block"></canvas>
        <script>
        const gl = document.getElementById('c').getContext('webgl2');
        let frames = 0, last = performance.now();
        function draw(t) {
          frames++;
          if (gl) { gl.clearColor(0.05, 0.15 + 0.1 * Math.sin(t / 500), 0.35 + 0.2 * Math.sin(t / 900), 1); gl.clear(gl.COLOR_BUFFER_BIT); }
          requestAnimationFrame(draw);
        }
        requestAnimationFrame(draw);
        setInterval(() => {
          const now = performance.now();
          chrome.webview.postMessage(`${(frames * 1000 / (now - last)).toFixed(1)} fps, ${document.visibilityState}, WebGL2 ${gl ? 'ok' : 'unavailable'}`);
          frames = 0; last = now;
        }, 1000);
        </script></body></html>
        """;
}

internal static class DesktopRestore
{
    public static void Redraw(nint window)
    {
        if (window != 0)
            ProbeNative.RedrawWindow(
                window, 0, 0, ProbeNative.RdwInvalidate | ProbeNative.RdwErase | ProbeNative.RdwAllChildren | ProbeNative.RdwUpdateNow);
    }

    /// <summary>다른 창을 만들지 않고 바탕화면만 다시 그린다.</summary>
    public static int Run(bool reapplyWallpaper)
    {
        DesktopTopology topology = DesktopTopology.Classify(
            DesktopInspector.ReadShellWindows(), DesktopInspector.VirtualScreen(DesktopInspector.ReadMonitors()));
        Console.WriteLine($"구조: {topology.Kind}");
        Redraw(topology.Parent);
        if (reapplyWallpaper)
        {
            // SPI_SETDESKWALLPAPER에 NULL을 주면 등록된 배경을 다시 읽는다. 플래그가 0이라 사용자 설정에는 쓰지 않는다.
            bool ok = ProbeNative.SystemParametersInfo(0x14, 0, 0, 0);
            Console.WriteLine($"배경 다시 적용: {(ok ? "성공" : $"실패({Marshal.GetLastPInvokeError()})")}");
            return ok ? 0 : 1;
        }
        return topology.Parent != 0 ? 0 : 1;
    }
}
