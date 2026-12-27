using System.ComponentModel;
using System.Text.Json.Nodes;
using Serilog;
using Serilog.Events;
using SystemBG.Core;
using SystemBG.Core.Logging;
using SystemBG.Data.Maintenance;
using SystemBG.Data.Settings;
using SystemBG.Desktop.Binding;
using SystemBG.Desktop.Guard;
using SystemBG.Desktop.Icons;
using SystemBG.Desktop.Input;
using SystemBG.Desktop.Layout;
using SystemBG.Desktop.Policy;
using SystemBG.Ephemeris;
using SystemBG.Ephemeris.Time;
using SystemBG.Host;
using SystemBG.Host.Desktop;
using SystemBG.Ipc;
using Timer = System.Windows.Forms.Timer;

namespace SystemBG.App;

/// <summary>
/// 상주 프로그램의 조립과 진행. 레이어, 패널, 입력, 정책, 상주 서비스를 이어 준다.
/// 모든 상태는 UI 스레드에서만 바꾼다. 입력, 아이콘, 갱신은 각자 스레드에서 돌고 결과만 이 스레드로 넘긴다.
/// </summary>
internal sealed class DesktopApp : IDisposable
{
    private const int WmTimeChange = 0x1E, WmDisplayChange = 0x7E, WmSettingChange = 0x1A, WmDpiChanged = 0x2E0, WmEndSession = 0x16;
    private const int InspectEvery = 5, RetentionEvery = 3600; // 초
    private static readonly TimeSpan RetentionIdle = TimeSpan.FromMinutes(5), InputRetry = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan IconSettle = TimeSpan.FromMilliseconds(400);

    private sealed record IconTarget(nint ListView, double Scale);

    private readonly IDesktopEnvironment _environment;
    private readonly EphemerisRuntime _runtime;
    private readonly RunFiles _files;
    private readonly AppOptions _options;
    private readonly ILogger _log;
    private readonly TimeProvider _time = TimeProvider.System;
    private readonly SynchronizationContext _ui = SynchronizationContext.Current ?? throw new InvalidOperationException("UI 스레드에서 만들어야 한다.");
    private readonly NoticeWindow _notices = new();
    private readonly LayerSet _layers;
    private readonly PanelHost _panel;
    private readonly IconTracker _icons;
    private readonly IconWorker _iconWorker;
    private readonly DesktopPointerWorld _world;
    private readonly PointerRouter _router;
    private readonly PolicyEngine _policy = new();
    private readonly IPolicySensor _sensor;
    private readonly ClockDiscontinuityMonitor _clock;
    private readonly UiWatchdog _watchdog;
    private readonly List<IDisposable> _subscriptions = [];
    private readonly Timer _tick = new() { Interval = 1000 }, _displayChanged = new() { Interval = 500 };

    private volatile IconTarget _iconTarget = new(0, 1); // 아이콘 스레드가 읽는다
    private Layer? _hovered, _opened;
    private PixelPoint _openedAt, _lastCursor;
    private long _lastReceived;
    private TimeSpan _inputRetryAt;
    private int _ticks, _silentTicks;
    private bool _safeMode, _prewarmed, _closed;

    public DesktopApp(
        IDesktopEnvironment environment, EphemerisRuntime runtime, UiSources sources, AppPaths paths, RunFiles files, AppOptions options, string version, ILogger log)
    {
        (_environment, _runtime, _files, _options, _log) = (environment, runtime, files, options, log);
        _safeMode = options.SafeMode || files.SafeMode;
        var factory = new UiFactory(paths, sources, version, !options.NoWebGl, log);
        _layers = new LayerSet(environment, files, factory, () => Setting<string>(SettingKeys.Monitors), _ui, _time, log);
        _panel = new PanelHost(environment, factory, () => Setting<int>(SettingKeys.TextScale) / 100.0, log);
        _icons = new IconTracker(environment.Icons);
        _iconWorker = new IconWorker(_icons, () => _iconTarget is var t ? (t.ListView, t.Scale) : default, () => Post(OnIconsChanged));
        _world = new DesktopPointerWorld(environment.Cursor, _icons);
        _router = new PointerRouter(
            new PointerMachine(_world, new PointerTimings(TimeSpan.Zero, environment.DragDistance)),
            queue => environment.CreateMouse(Setting<string>(SettingKeys.InputBackend), queue), environment.CursorAt, a => Post(() => OnPointer(a)), _time);
        _clock = new ClockDiscontinuityMonitor(_time, runtime.Bus);
        _sensor = environment.CreateSensor(_notices.Handle, OnForegroundChanged);
        _watchdog = new UiWatchdog(Post, OnHang);

        _notices.Received += OnNotice;
        _layers.Changed += OnLayersChanged;
        _layers.SceneChanged += UpdateRegions;
        _panel.Closed += () => Select(null);
        _panel.Selected += id => OpenPanel(id, []);
        _tick.Tick += (_, _) => OnTick();
        _displayChanged.Tick += (_, _) =>
        {
            _displayChanged.Stop();
            _panel.Close();
            _layers.Relayout();
            _iconWorker.Request(TimeSpan.FromSeconds(1)); // Explorer가 아이콘을 다시 늘어놓을 시간
        };
        _subscriptions.Add(runtime.Bus.Subscribe<SettingsChanged>(e => Post(() => OnSettings(e.Keys))));
        _subscriptions.Add(runtime.Bus.Subscribe<ClockDiscontinuity>(_ => Post(() => EachSession(s => s.SyncTime()))));
        _subscriptions.Add(runtime.Bus.Subscribe<EphemerisUpdated>(e => Post(() => EachSession(s => s.SyncSegments([e.BodyId])))));
    }

    /// <summary>트레이에 보일 것이 바뀌었다.</summary>
    public event Action? StatusChanged;

    /// <summary>끝낼 준비가 됐다. 바탕화면은 이미 되돌렸다.</summary>
    public event Action? Finished;

    public LayerSet Layers => _layers;

    public PanelHost Panel => _panel;

    public PointerRouter Router => _router;

    public IconTracker Icons => _icons;

    public bool InSafeMode => _safeMode;

    public PolicyState Policy => _policy.Current.State;

    public string Status => StatusText.Describe(_safeMode, _policy.Current.State, _layers.State, _layers.IsStarting, _layers.IsStatic);

    public bool UserPaused
    {
        get => _sensor.UserPaused;
        set
        {
            _sensor.UserPaused = value;
            UpdatePolicy();
        }
    }

    public void Start()
    {
        if (_files.HasLock)
        {
            // 지난번에 되돌리지 못하고 끝났다. 창은 Windows가 이미 없앴으므로 배경만 다시 그린다.
            bool ok = new DesktopRestorer(_environment.Shell, _files, new AppInstance()).CleanUp();
            _log.Event(LogEventLevel.Warning, "layer.stale", ("redrawn", ok), ("recovered", _options.Recovered));
        }

        ApplyPointerSettings();
        UpdatePolicy();
        if (!_safeMode)
            _layers.Start();
        if (_options.Command == AppCommand.Run)
            _runtime.Scheduler.Start();
        _tick.Start();
        StatusChanged?.Invoke();
    }

    /// <summary>바탕화면을 되돌리고 끝낸다. 두 번 불러도 한 번만 한다.</summary>
    public void Quit()
    {
        if (_closed)
            return;
        _closed = true;
        _tick.Stop();
        _displayChanged.Stop();
        _router.Dispose();
        _panel.Dispose();
        _layers.Stop();
        _iconWorker.Dispose();
        _sensor.Dispose();
        _subscriptions.ForEach(s => s.Dispose());
        _files.DeleteLock();
        _watchdog.Dispose(); // 되돌리는 동안 Explorer가 멈춰도 지켜보도록 마지막에 끝낸다
        _log.Event(LogEventLevel.Information, "app.restored");
        Finished?.Invoke();
    }

    public void Dispose()
    {
        Quit();
        _tick.Dispose();
        _displayChanged.Dispose();
        _notices.Dispose();
    }

    /// <summary>사용자가 다시 결합하라고 했다. 안전 모드였으면 벗어난다.</summary>
    public void Rebind()
    {
        if (_safeMode)
            _files.SetSafeMode(false);
        _safeMode = false;
        _panel.Close();
        if (_layers.State == BindingState.Stopped)
            _layers.Start();
        else
            _layers.Restart();
    }

    public T Setting<T>(string key) => _runtime.Settings.Get<T>(key);

    public void Change(string key, JsonNode value) => _runtime.Settings.Patch(new JsonObject { [key] = value });

    /// <summary>창 메시지. 자동 점검은 같은 길로 흉내 낸 알림을 넣는다.</summary>
    internal void OnNotice(int message, nint wParam, nint lParam)
    {
        if (_closed)
            return;
        if (_sensor.OnMessage(message, wParam, lParam, out bool resumed))
        {
            if (resumed)
            {
                _clock.NotifyResumed();
                Restart(_displayChanged); // 절전 중에 모니터를 바꿨을 수 있다
            }

            UpdatePolicy();
        }

        switch (message)
        {
            case WmDisplayChange or WmDpiChanged or WmSettingChange:
                Restart(_displayChanged);
                break;
            case WmTimeChange:
                _clock.NotifyTimeChanged();
                break;
            case WmEndSession when wParam != 0:
                Quit();
                break;
            default:
                if (message == NoticeWindow.TaskbarCreated && !_safeMode)
                {
                    _panel.Close();
                    _layers.TaskbarCreated();
                    Restart(_displayChanged);
                }

                break;
        }
    }

    // ── 1초마다 ──────────────────────────────────────────────────────

    private void OnTick()
    {
        _ticks++;
        UpdatePolicy();
        _clock.Tick();
        _layers.Tick();
        if (_ticks % InspectEvery == 0)
            _layers.Inspect();
        EachSession(s => s.Tick());
        WatchInput();
        if (_ticks % RetentionEvery == 600 && _environment.Idle() >= RetentionIdle)
            _ = Task.Run(TrimCache);
    }

    /// <summary>한 달에 한 번, 사용자가 자리를 비웠을 때 캐시를 정리한다.</summary>
    private void TrimCache()
    {
        try
        {
            if (!_runtime.Retention.IsDue())
                return;
            RetentionReport report = _runtime.Retention.Run();
            _log.Event(
                LogEventLevel.Information, "cache.retention",
                ("samples", report.SamplesDeleted), ("evicted", report.EvictedBodies.Count), ("audit", report.AuditRowsDeleted), ("bytes", report.BytesAfter));
        }
        catch (Exception ex)
        {
            _log.Event(LogEventLevel.Error, "cache.retention.fail", ex);
        }
    }

    // ── 정책 ─────────────────────────────────────────────────────────

    private void UpdatePolicy()
    {
        if (_closed || !_policy.Update(_sensor.Read(Setting<bool>(SettingKeys.FullscreenSuspend)), _time.GetElapsedTime(0)))
            return;
        PolicyDecision now = _policy.Current;
        _log.Event(LogEventLevel.Information, "policy.state", ("state", now.State.ToString()), ("render", now.Render), ("fetch", now.Fetch));
        _runtime.PolicyAllows = now.Fetch;
        ApplyInput(); // 그리기보다 입력을 먼저 푼다
        if (!now.Render)
            _panel.Close();
        _iconWorker.Pause(!now.Render);
        _layers.Apply(now);
        StatusChanged?.Invoke();
    }

    /// <summary>전역 입력은 화면이 돌고 있을 때만 등록한다. 쉬거나 결합하지 못한 동안에는 등록 자체가 없다.</summary>
    private void ApplyInput()
    {
        bool wanted = !_closed && !_safeMode && !_options.NoInput && _policy.Current.Input && _layers.IsLive && Setting<bool>(SettingKeys.Interaction);
        if (wanted == _router.IsActive || (wanted && _time.GetElapsedTime(0) < _inputRetryAt))
            return;
        if (!wanted)
        {
            _router.Deactivate();
            _panel.Close();
            _log.Event(LogEventLevel.Information, "input.off");
            return;
        }

        try
        {
            _router.Activate();
            _silentTicks = 0;
            _log.Event(LogEventLevel.Information, "input.on", ("backend", Setting<string>(SettingKeys.InputBackend)));
        }
        catch (Win32Exception ex)
        {
            _inputRetryAt = _time.GetElapsedTime(0) + InputRetry;
            _log.Event(LogEventLevel.Error, "input.register.fail", ("error", ex.NativeErrorCode));
        }
    }

    /// <summary>커서는 움직이는데 입력이 오지 않으면 다시 등록한다. 1분에 한 번까지만 한다.</summary>
    private void WatchInput()
    {
        ApplyInput();
        PixelPoint at = _environment.CursorAt();
        long received = _router.Received;
        bool silent = _router.IsActive && at != _lastCursor && received == _lastReceived;
        (_lastCursor, _lastReceived) = (at, received);
        _silentTicks = silent ? _silentTicks + 1 : 0;
        TimeSpan now = _time.GetElapsedTime(0);
        if (_silentTicks < 3 || now < _inputRetryAt)
            return;
        _log.Event(LogEventLevel.Warning, "input.lost");
        _router.Deactivate();
        ApplyInput();
        _inputRetryAt = now + InputRetry;
    }

    private void OnForegroundChanged()
    {
        if (_closed)
            return;
        UpdatePolicy();
        nint now = _environment.Cursor.Foreground();
        // 다른 프로그램으로 옮겨 가면 닫는다. 바탕화면을 누른 것이면 무엇을 눌렀는지 보고 정한다.
        if (_panel.IsShown && now != 0 && _environment.Cursor.RootOf(now) != _panel.Handle && !DesktopWindows.IsDesktop(_environment.Cursor, now))
            _panel.Close();
    }

    private void OnHang(HangLevel level)
    {
        _log.Event(level == HangLevel.Hung ? LogEventLevel.Fatal : LogEventLevel.Warning, "ui.hang", ("level", level.ToString()));
        // 레이어는 Explorer 창의 자식이라 이 스레드가 멈추면 바탕화면도 멈출 수 있다. 끝내면 창이 사라지고 감시 프로그램이 다시 시작한다.
        if (level == HangLevel.Hung)
            Environment.FailFast("UI 스레드가 응답하지 않아 바탕화면을 풀어 주려고 끝낸다.");
    }

    // ── 배치 ─────────────────────────────────────────────────────────

    private void OnLayersChanged()
    {
        if (_closed)
            return;
        _hovered = null;
        _world.Topology = _layers.Topology;
        double scale = _layers.Layers.Count > 0 ? _layers.Layers[0].Target.Scale : 1;
        var target = new IconTarget(_layers.Topology.ListView, scale);
        if (target != _iconTarget)
        {
            _iconTarget = target;
            _iconWorker.Request(TimeSpan.Zero);
        }

        if (!_layers.IsLive)
            _panel.Close();
        SyncLayout();
        ApplyInput();
        if (_layers.IsLive && !_prewarmed && !_options.NoInput)
        {
            _prewarmed = true;
            _ = _panel.PrewarmAsync();
        }

        StatusChanged?.Invoke();
    }

    private void OnIconsChanged()
    {
        _log.Event(
            LogEventLevel.Information, "icons.map",
            ("icons", _icons.Map?.Rects.Count), ("calibrated", _icons.Calibration is not null), ("dx", _icons.Calibration?.Dx), ("dy", _icons.Calibration?.Dy));
        SyncLayout();
    }

    /// <summary>아이콘과 작업 표시줄을 피한 배치를 화면마다 보낸다.</summary>
    private void SyncLayout()
    {
        bool avoid = Setting<string>(SettingKeys.IconAvoidance) == "bands";
        IReadOnlyList<PixelRect> icons = _icons.Map?.Rects ?? [];
        foreach (Layer layer in _layers.Layers)
        {
            PixelRect bounds = layer.Target.Bounds;
            UiRect Local(PixelRect r) => new(r.Left - bounds.Left, r.Top - bounds.Top, r.Width, r.Height);
            layer.View?.Session.SetLayout(new UiLayout(
                layer.Target.Id, Local(SafeZone.Compute(layer.Target, icons, avoid)), Local(layer.Target.Work.Intersect(bounds)),
                [.. icons.Where(bounds.Intersects).Select(Local)]));
        }

        UpdateRegions();
    }

    /// <summary>화면이 알린 천체 위치를 입력 스레드가 볼 수 있게 넘긴다.</summary>
    private void UpdateRegions()
    {
        _world.Layers = [.. _layers.Layers.Select(RegionsOf).OfType<BodyRegions>()];
        _router.SceneChanged();
    }

    private BodyRegions? RegionsOf(Layer layer) => layer.View?.Session.HitRegions is { } regions
        ? new BodyRegions(layer.Target.Bounds, layer.Target.Scale, regions.Regions, id => _runtime.Bodies.Find(id)?.Kind)
        : null;

    // ── 설정 ─────────────────────────────────────────────────────────

    private void OnSettings(IReadOnlyList<string> keys)
    {
        EachSession(s => s.SyncSettings());
        ApplyPointerSettings();
        if (keys.Contains(SettingKeys.InputBackend))
            _router.Deactivate(); // 바로 아래에서 새 방식으로 다시 등록한다
        ApplyInput();
        if (keys.Contains(SettingKeys.IconAvoidance))
            SyncLayout();
        if (keys.Contains(SettingKeys.Monitors))
            _layers.Relayout();
        UpdatePolicy();
        StatusChanged?.Invoke();
    }

    private void ApplyPointerSettings()
    {
        _router.SetTimings(new PointerTimings(TimeSpan.FromMilliseconds(Setting<int>(SettingKeys.HoverDelay)), _environment.DragDistance));
        _world.Rules = PointerRules.From(
            Setting<string>(SettingKeys.ModifierKey), Setting<string>(SettingKeys.IconGuard), Setting<bool>(SettingKeys.HoverNeedsDesktop));
    }

    // ── 가리키기와 누르기 ────────────────────────────────────────────

    private void OnPointer(PointerAction action)
    {
        if (_closed || !_router.IsActive)
            return;
        switch (action)
        {
            case HoverBody hover:
                Layer? layer = _layers.At(hover.At);
                if (layer != _hovered)
                    LeaveHovered();
                _hovered = layer;
                layer?.View?.Session.SendPointer(hover.Tooltip ? UiPointerKind.Tooltip : UiPointerKind.Hover, hover.Id, hover.ClusterCount);
                break;
            case HoverEnded:
                LeaveHovered();
                break;
            case PressedBody press:
                _hovered?.View?.Session.SendPointer(UiPointerKind.Press, press.Id, 1);
                break;
            case ClickedBody click:
                (_opened, _openedAt) = (_layers.At(click.At), click.At);
                OpenPanel(click.Id, []);
                break;
            case ClickedCluster cluster:
                (_opened, _openedAt) = (_layers.At(cluster.At), cluster.At);
                OpenPanel(null, cluster.Candidates);
                break;
            case PressedOutside press when !_panel.Contains(press.At):
                _panel.Close();
                break;
            case IconsMayHaveMoved:
                _iconWorker.Request(IconSettle);
                break;
        }
    }

    private void LeaveHovered()
    {
        _hovered?.View?.Session.SendPointer(UiPointerKind.Leave, null, 1);
        _hovered = null;
    }

    /// <param name="body">null이면 겹친 천체의 목록을 띄운다.</param>
    private void OpenPanel(string? body, IReadOnlyList<string> candidates)
    {
        if (_opened is not { } layer || !_layers.Layers.Contains(layer) || RegionsOf(layer) is not { } regions)
            return;
        // 고른 천체가 화면에 없을 수 있다(위성 표시를 끈 경우 등). 그때는 누른 자리를 쓴다.
        PixelRect anchor = regions.Find(body ?? candidates[0]) ?? new PixelRect(_openedAt.X, _openedAt.Y, _openedAt.X, _openedAt.Y).Inflate(8);
        int? sunX = regions.Find("sun") is { } sun ? (sun.Left + sun.Right) / 2 : null;
        _panel.Open(new PanelRequested(body, candidates, anchor, sunX, layer.Target));
        Select(body);
    }

    private void Select(string? body)
    {
        _world.Selected = body;
        foreach (Layer layer in _layers.Layers)
            layer.View?.Session.SetSelection(body);
    }

    private void EachSession(Action<UiSession> act)
    {
        foreach (Layer layer in _layers.Layers)
        {
            if (layer.View is { } view)
                act(view.Session);
        }

        if (_panel.Session is { } panel)
            act(panel);
    }

    /// <summary>다른 스레드에서 UI 스레드로 일을 넘긴다. 끝낸 뒤에 온 일은 버린다.</summary>
    private void Post(Action act) => _ui.Post(
        _ =>
        {
            if (!_closed)
                act();
        },
        null);

    private static void Restart(Timer timer)
    {
        timer.Stop();
        timer.Start();
    }
}

/// <summary>트레이에 보이는 한 줄 상태.</summary>
internal static class StatusText
{
    public static string Describe(bool safeMode, PolicyState policy, BindingState binding, bool starting, bool isStatic) => (safeMode, policy, binding) switch
    {
        (true, _, _) => "안전 모드: 바탕화면을 건드리지 않음",
        (_, PolicyState.UserPaused, _) => "쉬는 중: 사용자가 멈춤",
        (_, PolicyState.Fullscreen, _) => "쉬는 중: 전체 화면 앱",
        (_, PolicyState.RemoteSession, _) => "쉬는 중: 원격 데스크톱",
        (_, PolicyState.SessionLocked, _) => "쉬는 중: 잠금 화면",
        (_, PolicyState.DisplayOff, _) => "쉬는 중: 화면 꺼짐",
        (_, PolicyState.SystemSuspended, _) => "쉬는 중: 절전",
        _ when starting => "시작하는 중",
        (_, _, BindingState.Bound) => isStatic ? "멈춘 화면: 화면 구성 요소를 시작하지 못함(5분마다 다시 시도)" : "실행 중",
        (_, _, BindingState.WaitingShell) => "Explorer를 기다리는 중",
        (_, _, BindingState.Backoff) => "바탕화면에 다시 연결하는 중",
        (_, _, BindingState.Degraded) => "바탕화면에 결합하지 못함(5분마다 다시 시도)",
        _ => "멈춤",
    };
}
