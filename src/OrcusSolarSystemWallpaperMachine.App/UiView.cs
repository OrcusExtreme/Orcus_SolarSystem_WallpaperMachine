using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Core.Logging;
using OrcusSolarSystemWallpaperMachine.Desktop.Policy;
using OrcusSolarSystemWallpaperMachine.Host;
using OrcusSolarSystemWallpaperMachine.Ipc;
using Serilog;
using Serilog.Events;

namespace OrcusSolarSystemWallpaperMachine.App;

/// <summary>WebView 하나와 그 안의 화면과의 대화. UI 스레드에서만 쓴다.</summary>
internal sealed class UiView : ISuspendableView, IDisposable
{
    private static readonly TimeSpan CaptureTimeout = TimeSpan.FromSeconds(3);

    private readonly CoreWebView2Controller _controller;
    private readonly string _page;
    private readonly ILogger _log;
    private readonly TaskCompletionSource _firstFrame = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _closed;

    public UiView(CoreWebView2Controller controller, string page, UiRole role, UiSources sources, string version, ILogger log)
    {
        (_controller, _page, _log) = (controller, page, log);
        Session = new UiSession(sources, Post, TimeProvider.System, version, role);
        Session.FirstFrame += f =>
        {
            log.Event(LogEventLevel.Information, "ui.firstFrame", ("page", page), ("ms", f.MsSinceNavigation));
            _firstFrame.TrySetResult();
        };
        Session.Rejected += code => log.Event(LogEventLevel.Warning, "ipc.reject", ("page", page), ("code", code));
        Session.ErrorReported += e => log.Event(LogEventLevel.Warning, "ui.error", ("page", page), ("code", e.Code), ("message", e.Message));
        controller.CoreWebView2.WebMessageReceived += (_, e) => Session.Receive(e.Source, e.WebMessageAsJson);
        controller.CoreWebView2.ProcessFailed += (_, e) =>
        {
            log.Event(LogEventLevel.Error, "webview.fail", ("page", page), ("kind", e.ProcessFailedKind.ToString()), ("reason", e.Reason.ToString()), ("exitCode", e.ExitCode));
            // GPU나 보조 프로세스는 브라우저가 스스로 다시 띄운다.
            if (!_closed && e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited
                or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                Failed?.Invoke(e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited);
        };
    }

    public UiSession Session { get; }

    public CoreWebView2 Web => _controller.CoreWebView2;

    /// <summary>처음으로 태양계를 그렸다.</summary>
    public Task FirstFrame => _firstFrame.Task;

    /// <summary>화면 프로세스가 죽었다. true면 브라우저 전체가 끝나 같은 환경의 다른 화면도 쓸 수 없다.</summary>
    public event Action<bool>? Failed;

    /// <summary>쉬기 전에 찍은 마지막 화면(PNG).</summary>
    public Action<byte[]>? ImageKept { get; set; }

    public void Open() => UiWebView.Open(_controller, _page);

    /// <summary>화면은 준비되면 전체 상태를 다시 받으므로 새로 고치기만 하면 된다.</summary>
    public void Reload() => Quietly(Web.Reload);

    /// <summary>
    /// 보이는 상태를 다시 알린다. 숨은 창 안에서 만든 WebView는 숨은 채로 시작하고 나중에 창을 보여도 그대로여서, 그리지도 높이를 알리지도 않는다(실측).
    /// </summary>
    public void Reveal() => Quietly(() =>
    {
        _controller.IsVisible = false;
        _controller.IsVisible = true;
    });

    public void Fit(int width, int height) => Quietly(() => _controller.Bounds = new Rectangle(0, 0, width, height));

    /// <summary>창이 움직였다. 알리지 않으면 선택 상자 같은 떠 있는 요소가 옛 자리에 나온다.</summary>
    public void Moved() => Quietly(_controller.NotifyParentWindowPositionChanged);

    public void Focus() => Quietly(() => _controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic));

    public async Task<byte[]> CaptureAsync()
    {
        var stream = new MemoryStream(); // 시간이 지나 포기해도 WebView2는 계속 여기에 쓰므로 닫지 않는다
        await Web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream).WaitAsync(CaptureTimeout);
        return stream.ToArray();
    }

    public async Task KeepImageAsync()
    {
        try
        {
            byte[] png = await CaptureAsync();
            if (!_closed)
                ImageKept?.Invoke(png);
        }
        catch (Exception ex) when (IsWebViewFailure(ex))
        {
            _log.Event(LogEventLevel.Warning, "webview.capture.fail", ("page", _page), ("type", ex.GetType().Name)); // 지난 그림이 남아 있다
        }
    }

    public void NotifySuspending(bool releaseGpu) => Session.Suspend(releaseGpu);

    public void Hide() => Quietly(() => _controller.IsVisible = false);

    public async Task<bool> TrySuspendAsync() => !_closed && await Web.TrySuspendAsync();

    public void Wake()
    {
        Quietly(() =>
        {
            if (Web.IsSuspended)
                Web.Resume();
            _controller.IsVisible = true;
        });
        Session.Resume();
    }

    public void Dispose()
    {
        if (_closed)
            return;
        _closed = true;
        Quietly(_controller.Close, evenIfClosed: true);
        _firstFrame.TrySetCanceled();
    }

    /// <summary>브라우저 프로세스가 끝난 직후의 호출은 예외를 낸다. 복구는 ProcessFailed가 시작한다.</summary>
    private void Quietly(Action call, bool evenIfClosed = false)
    {
        if (_closed && !evenIfClosed)
            return;
        try
        {
            call();
        }
        catch (Exception ex) when (IsWebViewFailure(ex))
        {
            _log.Event(LogEventLevel.Warning, "webview.call.fail", ("page", _page), ("type", ex.GetType().Name));
        }
    }

    private void Post(string json) => Quietly(() => Web.PostWebMessageAsJson(json));

    private static bool IsWebViewFailure(Exception ex) => ex is COMException or InvalidOperationException or TimeoutException or InvalidComObjectException;
}

/// <summary>모든 화면이 브라우저 프로세스 하나(<see cref="CoreWebView2Environment"/>)를 함께 쓰게 한다.</summary>
internal sealed class UiFactory(AppPaths paths, UiSources sources, string version, bool webGl, ILogger log)
{
    private Task<CoreWebView2Environment>? _environment;

    /// <summary>화면을 만든다. 페이지는 <see cref="UiView.Open"/>에서 연다.</summary>
    public async Task<UiView> CreateAsync(nint window, UiRole role, int width, int height)
    {
        string page = role switch { UiRole.Panel => "panel.html", UiRole.Settings => "settings.html", _ => "layer.html" };
        bool starting = _environment is null;
        Task<CoreWebView2Environment> environment = _environment ??=
            UiWebView.CreateEnvironmentAsync(Path.Combine(paths.Root, "webview2", webGl ? "desktop" : "desktop-2d"), webGl);
        try
        {
            CoreWebView2Environment browser = await environment;
            if (starting)
                _ = PruneDumpsAsync(browser.FailureReportFolderPath);
            CoreWebView2Controller controller = await UiWebView.CreateControllerAsync(browser, window, Path.Combine(paths.InstallDir, "ui"), page);
            var view = new UiView(controller, page, role, sources, version, log);
            view.Fit(width, height);
            view.Reveal();
            return view;
        }
        catch
        {
            if (_environment == environment)
                _environment = null;
            throw;
        }
    }

    private Task PruneDumpsAsync(string folder) => Task.Run(() =>
    {
        if (DumpRetention.Prune(folder) is > 0 and int count)
            log.Event(LogEventLevel.Information, "webview.dumps.pruned", ("count", count));
    });

    /// <summary>브라우저 프로세스가 끝났거나 끝나게 하려고 화면을 모두 없앴다. 다음 화면은 새 환경에서 만든다.</summary>
    public void Reset() => _environment = null;
}
