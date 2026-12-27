using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;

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
    private readonly List<string> _comparison = [];
    private (int Visible, int Exposed, LayerVerdict Verdict) _last;
    private bool _restoring, _compare, _samplingOk;
    private int _ticks, _erased;

    private static uint MarkerColor => (uint)(Marker.R | (Marker.G << 8) | (Marker.B << 16));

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
        {
            DescribeShell("0x052C 전");
            Split(virtualScreen);
        }
        _before = DesktopInspector.ReadShellWindows();
        Console.WriteLine($"구조: {_topology.Kind}, 부모 0x{_topology.Parent:X}");
        DescribeShell("시험 창을 넣기 전");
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

    /// <summary>Explorer 창의 스타일을 읽기만 한다.</summary>
    private void DescribeShell(string when)
    {
        Console.WriteLine($"[Explorer 창: {when}]");
        foreach ((string label, nint window) in new[] { ("부모", _topology.Parent), ("SHELLDLL_DefView", _topology.DefView), ("WorkerW(배경)", _topology.Wallpaper) })
            Console.WriteLine(window != 0 ? WindowReport.Describe(label, window) : $"{label}: 없음");
    }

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
        bool layered = behindIcons && options.Layered, afterParent = layered && options.LayeredFix;
        // 색 화면은 예전 순서로 시작해 Tick에서 바꿔 가며 비교하고, WebView는 처음부터 고친 순서로 넣는다.
        _compare = afterParent && options.Content == LayerContent.Color;
        if (options.LayeredFix && !behindIcons)
            Console.WriteLine($"{_topology.Kind}에서는 WS_EX_LAYERED가 필요 없어 비교하지 않습니다.");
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
        ProbeNative.SetWindowLongPtr(Handle, NativeMethods.GwlExStyle, unchecked((nint)exStyle));
        if (layered && (_compare || !afterParent))
            ApplyLayered();

        if (ProbeNative.SetParent(Handle, _topology.Parent) == 0)
            Check(NativeMethods.GetAncestor(Handle, NativeMethods.GaParent) == _topology.Parent, "SetParent");
        if (afterParent && !_compare)
            ApplyLayered();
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
        if (options.Content == LayerContent.WebView)
            Console.WriteLine(WindowReport.Describe("시험 창", Handle));
    }

    /// <summary>
    /// 자식 창에는 매니페스트의 supportedOS가 있어야 적용된다(없으면 오류 87). 부모에 넣기 전에 적용하면 스타일은 남지만 화면에 합성되지 않는다.
    /// </summary>
    private void ApplyLayered()
    {
        nint exStyle = NativeMethods.GetWindowLongPtr(Handle, NativeMethods.GwlExStyle);
        ProbeNative.SetWindowLongPtr(Handle, NativeMethods.GwlExStyle, exStyle | (nint)ProbeNative.WsExLayered);
        Check(ProbeNative.SetLayeredWindowAttributes(Handle, 0, 255, 0x2 /* LWA_ALPHA */), "SetLayeredWindowAttributes");
    }

    private void RemoveLayered()
    {
        nint exStyle = NativeMethods.GetWindowLongPtr(Handle, NativeMethods.GwlExStyle);
        ProbeNative.SetWindowLongPtr(Handle, NativeMethods.GwlExStyle, exStyle & ~(nint)ProbeNative.WsExLayered);
        DesktopRestore.Redraw(Handle);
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
        if (options.Content != LayerContent.Color)
            return;
        // 0.5초 간격으로 확인하고 다음 방식으로 바꾼다. 비교가 끝나면 고친 순서로 남아 눈으로 볼 수 있다.
        switch (_ticks)
        {
            case 10 when !_compare:
                Verify(options.Layered ? "WS_EX_LAYERED를 부모에 넣기 전에 적용(기본)" : "WS_EX_LAYERED 없음(--no-layered)");
                break;
            case 10:
                Verify("1/3 WS_EX_LAYERED를 부모에 넣기 전에 적용(기본)");
                RemoveLayered();
                break;
            case 20 when _compare:
                Verify("2/3 WS_EX_LAYERED 제거");
                ApplyLayered();
                break;
            case 30 when _compare:
                Verify("3/3 WS_EX_LAYERED를 부모에 넣은 뒤 적용(--layered-fix)");
                Console.WriteLine($"[비교 결과]{Environment.NewLine}{string.Join(Environment.NewLine, _comparison)}");
                break;
            case > 30 when _ticks % 100 == 0:
                Recheck();
                break;
        }
    }

    /// <summary>화면에서 표식 색을 다시 읽고, 보이지 않으면 가림, 합성 누락, 샘플링 오류 가운데 무엇인지 가른다.</summary>
    private void Verify(string stage)
    {
        PixelSample[] samples = ReadSamples();
        uint control = ReadControlDot();
        _samplingOk = control == MarkerColor;
        _last = Summarize(samples);

        Console.WriteLine($"[픽셀 확인: {stage}]");
        Console.WriteLine(WindowReport.Describe("시험 창", Handle));
        Console.WriteLine($"  배경을 그린 횟수: {_erased}");
        foreach (PixelSample s in samples.Take(8))
            Console.WriteLine(
                $"  ({s.At.X}, {s.At.Y}) 기대 {LayerDiagnosis.Hex(MarkerColor)}, 화면 {LayerDiagnosis.Hex(s.Screen)}, 창 표면 {LayerDiagnosis.Hex(s.Surface)}, "
                + $"위의 창 {s.Above}({(s.Exposed ? "바탕화면" : "가림")})");
        Console.WriteLine($"  대조 점: 기대 {LayerDiagnosis.Hex(MarkerColor)}, 화면 {LayerDiagnosis.Hex(control)}");
        Console.WriteLine($"  요약: 기대 {LayerDiagnosis.Hex(MarkerColor)}, 화면 {LayerDiagnosis.Colors(samples.Select(s => s.Screen))}");
        string result = $"{samples.Length}곳 중 {samples.Count(s => s.Screen == MarkerColor)}곳 일치, 가려지지 않은 {_last.Exposed}곳 중 {_last.Visible}곳 일치 → {LayerDiagnosis.Explain(_last.Verdict)}";
        Console.WriteLine($"  판정: {result}");
        _comparison.Add($"  {stage}: {result}");
    }

    /// <summary>창을 최소화하는 등 상황이 바뀌면 한 줄로 알린다. 대조 점은 다시 띄우지 않는다.</summary>
    private void Recheck()
    {
        (int Visible, int Exposed, LayerVerdict Verdict) now = Summarize(ReadSamples());
        if (now == _last)
            return;
        _last = now;
        Console.WriteLine($"약 {_ticks / 20}초 뒤: 가려지지 않은 {now.Exposed}곳 중 {now.Visible}곳 일치 → {LayerDiagnosis.Explain(now.Verdict)}");
    }

    private (int Visible, int Exposed, LayerVerdict Verdict) Summarize(PixelSample[] samples) =>
        (samples.Count(s => s.Exposed && s.Screen == MarkerColor), samples.Count(s => s.Exposed), LayerDiagnosis.Judge(samples, MarkerColor, _samplingOk));

    private PixelSample[] ReadSamples()
    {
        PixelRect r = _monitor!.Bounds;
        _ = ProbeNative.DwmFlush();
        return
        [
            .. LayerDiagnosis.Grid(r).Select(p =>
            {
                nint above = ProbeNative.WindowFromPoint(new NativeMethods.Point { X = p.X, Y = p.Y });
                nint root = NativeMethods.GetAncestor(above, 2 /* GA_ROOT */);
                bool exposed = root != 0 && (root == _topology.Parent || root == NativeMethods.GetAncestor(_topology.DefView, 2));
                return new PixelSample(p, ReadPixel(0, p.X, p.Y), ReadPixel(Handle, p.X - r.Left, p.Y - r.Top), DesktopInspector.ClassOf(above), exposed);
            }),
        ];
    }

    /// <summary>맨 위에 16px 점을 잠깐 띄워 화면 읽기가 맞는지 확인한다. 화면 한가운데라 확인 지점과 겹치지 않는다.</summary>
    private uint ReadControlDot()
    {
        const int size = 16;
        PixelRect r = _monitor!.Bounds;
        int x = r.Left + ((r.Width - size) / 2), y = r.Top + ((r.Height - size) / 2);
        var dot = new ControlDot();
        dot.CreateHandle(new CreateParams
        {
            Style = unchecked((int)(ProbeNative.WsPopup | ProbeNative.WsDisabled)),
            ExStyle = unchecked((int)(ProbeNative.WsExNoActivate | ProbeNative.WsExToolWindow)),
        });
        try
        {
            ProbeNative.SetWindowPos(dot.Handle, -1 /* HWND_TOPMOST */, x, y, size, size, ProbeNative.SwpNoActivate | ProbeNative.SwpShowWindow);
            DesktopRestore.Redraw(dot.Handle);
            _ = ProbeNative.DwmFlush();
            _ = ProbeNative.DwmFlush();
            return ReadPixel(0, x + (size / 2), y + (size / 2));
        }
        finally
        {
            dot.DestroyHandle();
        }
    }

    private static uint ReadPixel(nint window, int x, int y)
    {
        nint dc = ProbeNative.GetDC(window);
        uint pixel = ProbeNative.GetPixel(dc, x, y);
        _ = ProbeNative.ReleaseDC(window, dc);
        return pixel;
    }

    private async Task StartWebViewAsync(ProbeSession session)
    {
        try
        {
            string data = Path.Combine(Path.GetTempPath(), "OrcusSolarSystemWallpaperMachine.DesktopProbe");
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
        catch (Exception ex)
        {
            // 기다리는 곳이 없는 작업이라 여기서 알리지 않으면 실패가 묻힌다.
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
            _erased++;
            PaintMarker(ref m);
            return;
        }
        base.WndProc(ref m);
    }

    private static void PaintMarker(ref Message m)
    {
        using Graphics g = Graphics.FromHdc(m.WParam);
        g.Clear(Marker);
        m.Result = 1;
    }

    private sealed class ControlDot : NativeWindow
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmEraseBackground)
                PaintMarker(ref m);
            else
                base.WndProc(ref m);
        }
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
