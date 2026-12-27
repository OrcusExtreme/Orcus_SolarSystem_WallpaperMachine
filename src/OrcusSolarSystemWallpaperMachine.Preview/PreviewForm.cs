using Microsoft.Web.WebView2.Core;
using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Core.Logging;
using OrcusSolarSystemWallpaperMachine.Host;
using OrcusSolarSystemWallpaperMachine.Ipc;
using Serilog;
using Serilog.Events;
using Timer = System.Windows.Forms.Timer;

namespace OrcusSolarSystemWallpaperMachine.Preview;

/// <summary>미리보기 창. WebView2를 창 전체에 얹고 메시지를 <see cref="UiSession"/>에 넘긴다.</summary>
internal sealed class PreviewForm : Form
{
    private const string Page = "preview.html";

    private readonly AppPaths _paths;
    private readonly ILogger _log;
    private readonly bool _webGl;
    private readonly Timer _tick = new() { Interval = 1000 };
    private CoreWebView2Controller? _controller;

    /// <param name="webGl">false면 WebGL을 꺼서 2D 대체 화면을 확인한다.</param>
    public PreviewForm(AppPaths paths, UiSources sources, string version, bool webGl, ILogger log)
    {
        (_paths, _webGl, _log) = (paths, webGl, log);
        Text = "Orcus SolarSystem WallpaperMachine 미리보기";
        BackColor = Color.FromArgb(5, 6, 10);
        ClientSize = new Size(1280, 860);
        MinimumSize = new Size(720, 540);
        StartPosition = FormStartPosition.CenterScreen;

        Session = new UiSession(sources, json => _controller?.CoreWebView2.PostWebMessageAsJson(json), TimeProvider.System, version);
        Session.Rejected += code => _log.Event(LogEventLevel.Warning, "ipc.reject", ("code", code));
        Session.ErrorReported += e => _log.Event(LogEventLevel.Warning, "ui.error", ("code", e.Code), ("message", e.Message), ("fatal", e.Fatal));
        Session.FirstFrame += f => _log.Event(LogEventLevel.Information, "ui.firstFrame", ("ms", f.MsSinceNavigation));
        _tick.Tick += (_, _) => Session.Tick();
    }

    public UiSession Session { get; }

    /// <summary>화면을 열기 시작한 뒤의 WebView. 그 전에는 null.</summary>
    public CoreWebView2? Web => _controller?.CoreWebView2;

    /// <param name="opened">페이지를 열기 직전에 부른다(자동 점검용).</param>
    public async Task StartAsync(Func<CoreWebView2, Task>? opened = null)
    {
        CoreWebView2Environment environment = await UiWebView.CreateEnvironmentAsync(
            Path.Combine(_paths.Root, "webview2", _webGl ? "preview" : "preview-2d"), _webGl);
        CoreWebView2Controller controller = await UiWebView.CreateControllerAsync(environment, Handle, Path.Combine(_paths.InstallDir, "ui"), Page);
        if (IsDisposed)
        {
            controller.Close();
            return;
        }

        _controller = controller;
        controller.CoreWebView2.WebMessageReceived += (_, e) => Session.Receive(e.Source, e.WebMessageAsJson);
        controller.CoreWebView2.ProcessFailed += OnProcessFailed;
        FitWebView();
        _tick.Start();
        if (opened is not null)
            await opened(controller.CoreWebView2);
        UiWebView.Open(controller, Page);
    }

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        _log.Event(LogEventLevel.Error, "webview.fail", ("kind", e.ProcessFailedKind.ToString()));
        // 화면은 준비되면 전체 상태를 다시 받으므로 새로 고치기만 하면 된다.
        if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
            _controller?.CoreWebView2.Reload();
        else if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
            Close();
    }

    private void FitWebView()
    {
        if (_controller is null)
            return;
        // 최소화하면 숨겨서 그리기와 타이머를 멈춘다.
        _controller.IsVisible = WindowState != FormWindowState.Minimized;
        if (_controller.IsVisible)
            _controller.Bounds = new Rectangle(Point.Empty, ClientSize);
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            await StartAsync();
            _controller?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
        }
        catch (Exception ex)
        {
            _log.Event(LogEventLevel.Error, "webview.start.fail", ex);
            MessageBox.Show(this, $"화면을 열지 못했습니다. ({ex.GetType().Name})", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
        }
    }

    protected override void OnClientSizeChanged(EventArgs e)
    {
        base.OnClientSizeChanged(e);
        FitWebView();
    }

    protected override void OnMove(EventArgs e)
    {
        base.OnMove(e);
        _controller?.NotifyParentWindowPositionChanged();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tick.Dispose();
            _controller?.Close();
            _controller = null;
        }

        base.Dispose(disposing);
    }
}
