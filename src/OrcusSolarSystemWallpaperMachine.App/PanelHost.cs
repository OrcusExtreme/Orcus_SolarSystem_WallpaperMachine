using OrcusSolarSystemWallpaperMachine.Core.Logging;
using OrcusSolarSystemWallpaperMachine.Desktop.Input;
using OrcusSolarSystemWallpaperMachine.Desktop.Layout;
using OrcusSolarSystemWallpaperMachine.Desktop.Policy;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;
using OrcusSolarSystemWallpaperMachine.Ipc;
using Serilog;
using Serilog.Events;
using Timer = System.Windows.Forms.Timer;

namespace OrcusSolarSystemWallpaperMachine.App;

/// <summary>패널에 띄울 내용과 놓을 자리.</summary>
/// <param name="Body">null이면 <paramref name="Candidates"/> 가운데 고르게 한다.</param>
/// <param name="Anchor">천체의 화면 사각형.</param>
/// <param name="SunX">태양의 화면 x. 화면에 없으면 null.</param>
internal sealed record PanelRequested(string? Body, IReadOnlyList<string> Candidates, PixelRect Anchor, int? SunX, LayerTarget Target);

/// <summary>
/// 상세 패널(ADR-005). 화면은 미리 띄워 쉬게 해 두고, 열 때 깨워 내용의 높이를 듣고 나서 창을 보여 준다.
/// 키보드를 받지 못해도 ESC로 닫을 수 있게 열려 있는 동안만 키 상태를 읽는다.
/// </summary>
internal sealed class PanelHost : IDisposable
{
    private const int WidthCss = 380, DefaultHeightCss = 520, VkEscape = 0x1B;

    private readonly IDesktopEnvironment _environment;
    private readonly UiFactory _factory;
    private readonly Func<double> _textScale;
    private readonly ILogger _log;
    private readonly PanelWindow _window = new();
    private readonly RenderGate _gate;
    private readonly Timer _sizeTimeout = new() { Interval = 700 }, _escape = new() { Interval = 40 };
    private Task<UiView>? _creating;
    private UiView? _view;
    private PanelRequested? _content;
    private PanelRequested? _resting; // 쉬는 동안 접어 둔 고정 패널
    private double _heightCss = DefaultHeightCss;
    private bool _shown, _placed, _pinned, _escapeWasDown, _disposed;

    /// <param name="textScale">설정 <c>a11y.textScale</c>의 배율.</param>
    public PanelHost(IDesktopEnvironment environment, UiFactory factory, Func<double> textScale, ILogger log)
    {
        (_environment, _factory, _textScale, _log) = (environment, factory, textScale, log);
        _gate = new RenderGate(() => _view is null ? [] : [_view], ex => log.Event(LogEventLevel.Error, "webview.suspend.fail", ex));
        _window.CloseRequested += Close;
        _window.Activated += () => _view?.Focus();
        _sizeTimeout.Tick += (_, _) => Place(); // 높이를 듣지 못해도 연다
        _escape.Tick += (_, _) => WatchEscape();
    }

    public event Action? Closed;

    /// <summary>패널 안에서 다른 천체를 골랐다.</summary>
    public event Action<string>? Selected;

    /// <summary>외부 링크를 눌렀다.</summary>
    public event Action<string>? LinkRequested;

    public bool IsOpen => _content is not null;

    /// <summary>
    /// 고정하면 바탕화면이나 다른 창을 눌러도 닫히지 않고, 다른 천체를 고르면 제자리에서 내용만 바뀐다. 닫으면 풀리며 저장하지 않는다.
    /// </summary>
    public bool IsPinned => _pinned;

    /// <summary>창이 화면에 나왔다.</summary>
    public bool IsShown => _shown;

    public nint Handle => _window.Handle;

    public PixelRect Bounds => _window.Bounds;

    public UiSession? Session => _view?.Session;

    public UiView? View => _view;

    public bool IsRendering => _gate.Rendering;

    public Task Settled => _gate.Settled;

    public bool Contains(PixelPoint at) => _shown && _window.Bounds.Contains(at);

    /// <summary>처음 누를 때 기다리지 않도록 화면을 미리 띄우고 쉬게 한다.</summary>
    public async Task PrewarmAsync()
    {
        if (_creating is not null || _disposed)
            return;
        try
        {
            await CreateAsync();
            await Task.Delay(2000); // 자료를 받아 둘 시간
            if (!IsOpen && !_disposed)
                _gate.Request(render: false, keepImage: false, releaseGpu: false);
        }
        catch (Exception ex)
        {
            _log.Event(LogEventLevel.Warning, "panel.prewarm.fail", ex); // 열 때 다시 만든다
        }
    }

    public async void Open(PanelRequested content)
    {
        bool stay = _pinned && _shown;
        if (stay)
            content = content with { Target = _content!.Target, Anchor = _content.Anchor, SunX = _content.SunX };
        else if (_content is { } old && old.Target.Id != content.Target.Id)
            Hide();
        (_content, _placed) = (content, stay);
        try
        {
            UiView view = await CreateAsync();
            if (_content != content)
                return; // 기다리는 동안 닫혔거나 다른 내용으로 바뀌었다
            if (!_shown)
            {
                // 보이기 전에 그 모니터로 옮겨 글자 폭과 배율을 맞춘다. 높이는 화면이 알려 준다.
                PixelRect draft = Rect(content);
                _window.Move(draft, show: false);
                view.Fit(draft.Width, draft.Height);
            }

            _gate.Request(render: true, keepImage: false, releaseGpu: false);
            view.Session.SetPinned(_pinned, show: false);
            if (content.Body is { } body)
                view.Session.OpenDetail(body);
            else
                view.Session.OpenPicker(content.Candidates);
            _sizeTimeout.Stop();
            _sizeTimeout.Start();
        }
        catch (Exception ex)
        {
            _log.Event(LogEventLevel.Error, "panel.open.fail", ex);
            Close();
        }
    }

    public void Close()
    {
        _resting = null;
        bool wasPinned = _pinned;
        _pinned = false;
        if (wasPinned)
            _view?.Session.SetPinned(false, show: false);
        if (!IsOpen)
            return;
        _content = null;
        Hide();
        _gate.Request(render: false, keepImage: false, releaseGpu: false);
        Closed?.Invoke();
    }

    /// <summary>바깥을 눌렀거나 다른 창으로 옮겨 갔다. 고정한 패널은 그대로 둔다.</summary>
    public void Dismiss()
    {
        if (!_pinned)
            Close();
    }

    /// <summary>전체 화면 앱 등으로 바탕화면이 쉰다. 항상 위에 있는 창이므로 고정했더라도 치우고, 끝나면 <see cref="Restore"/>로 되돌린다.</summary>
    public void Rest()
    {
        PanelRequested? content = _pinned ? _content : _resting; // 쉬는 이유가 바뀌면 다시 불린다
        Close();
        _resting = content;
    }

    /// <summary>접어 둔 고정 패널이 있으면 다시 띄운다.</summary>
    /// <returns>다시 띄운 천체.</returns>
    public string? Restore()
    {
        if (_resting is not { } content)
            return null;
        _resting = null;
        SetPinned(true);
        Open(content);
        return content.Body;
    }

    /// <summary>화면을 없앤다. 다음에 열 때 다시 만든다. 접어 둔 고정 패널은 남는다.</summary>
    public void Release()
    {
        PanelRequested? resting = _resting;
        Close();
        _view?.Dispose();
        (_view, _creating, _resting) = (null, null, resting);
    }

    private void SetPinned(bool pinned)
    {
        _pinned = pinned;
        _view?.Session.SetPinned(pinned, show: _shown);
    }

    public void Dispose()
    {
        _disposed = true;
        Close();
        _sizeTimeout.Dispose();
        _escape.Dispose();
        _view?.Dispose();
        _window.Dispose();
    }

    private Task<UiView> CreateAsync()
    {
        return _creating is { IsFaulted: false, IsCanceled: false } ? _creating : _creating = Create();

        async Task<UiView> Create()
        {
            PixelRect size = new(0, 0, 400, 600);
            UiView view = await _factory.CreateAsync(_window.Handle, UiRole.Panel, size.Width, size.Height);
            if (_disposed)
            {
                view.Dispose();
                throw new OperationCanceledException();
            }

            _view = view;
            view.Session.PanelRequested += OnRequest;
            view.Session.LinkRequested += id => LinkRequested?.Invoke(id);
            view.Failed += browserGone => SynchronizationContext.Current?.Post(_ => OnFailed(view, browserGone), null);
            view.Open();
            return view;
        }
    }

    /// <summary>레이어와 달리 새로 고치지 않고 버린다. 다음에 열 때 새로 만든다.</summary>
    private void OnFailed(UiView view, bool browserGone)
    {
        if (_view != view)
            return;
        Close();
        view.Dispose();
        (_view, _creating) = (null, null);
        if (browserGone)
            _factory.Reset();
    }

    private void OnRequest(PanelRequest request)
    {
        switch (request)
        {
            case PanelClose:
                Close();
                break;
            case PanelSelectBody select:
                Selected?.Invoke(select.BodyId);
                break;
            case PanelPin pin when IsOpen:
                SetPinned(pin.Pinned);
                break;
            case PanelResize resize:
                _heightCss = Math.Max(resize.HeightCssPx, 80);
                Place();
                break;
        }
    }

    private void Place()
    {
        _sizeTimeout.Stop();
        if (_content is not { } content || _view is null)
            return;
        PixelRect rect = Rect(content);
        if (_placed)
        {
            // 값이 바뀌어 높이만 달라졌다. 읽던 자리가 움직이지 않게 위를 고정하고 아래만 늘리거나 줄인다.
            PixelRect now = _window.Bounds;
            int top = Math.Max(Math.Min(now.Top, content.Target.Work.Bottom - rect.Height), content.Target.Work.Top);
            rect = new PixelRect(now.Left, top, now.Left + rect.Width, top + rect.Height);
        }

        bool first = !_shown;
        (_shown, _placed) = (true, true);
        if (rect != _window.Bounds || first)
        {
            _view.Fit(rect.Width, rect.Height);
            _window.Move(rect, show: true);
            _view.Moved();
        }

        if (first)
        {
            _environment.Activate(_window.Handle);
            _view.Focus();
            _escapeWasDown = true; // 다른 일로 누르고 있던 ESC로 바로 닫히지 않게 한다
            _escape.Start();
        }
    }

    private PixelRect Rect(PanelRequested content)
    {
        double scale = content.Target.Scale;
        int margin = 2 * (int)Math.Round(12 * scale), width = (int)Math.Round(WidthCss * _textScale() * scale);
        int height = Math.Min((int)Math.Ceiling(_heightCss * scale), content.Target.Work.Height - margin);
        return PanelPlacement.Place(content.Anchor, content.SunX, new PixelPoint(width, height), content.Target.Work, scale);
    }

    private void Hide()
    {
        _sizeTimeout.Stop();
        _escape.Stop();
        _shown = false;
        _window.Hide();
    }

    /// <summary>
    /// Windows가 키보드를 주지 않으면 바탕화면이 계속 활성 창이다. 그때도 ESC로 닫히게 하되, 다른 프로그램을 쓰는 중의 ESC에는 반응하지 않는다.
    /// </summary>
    private void WatchEscape()
    {
        bool down = _environment.Cursor.IsKeyDown(VkEscape), pressed = down && !_escapeWasDown;
        _escapeWasDown = down;
        if (pressed && DesktopWindows.IsDesktop(_environment.Cursor, _environment.Cursor.Foreground()))
            Dismiss();
    }
}
