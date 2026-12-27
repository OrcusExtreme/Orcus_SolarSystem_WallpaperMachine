using System.ComponentModel;
using System.Text.Json.Nodes;
using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Core.Logging;
using OrcusSolarSystemWallpaperMachine.Core.Threading;
using OrcusSolarSystemWallpaperMachine.Data.Maintenance;
using OrcusSolarSystemWallpaperMachine.Data.Settings;
using OrcusSolarSystemWallpaperMachine.Desktop;
using OrcusSolarSystemWallpaperMachine.Desktop.Binding;
using OrcusSolarSystemWallpaperMachine.Desktop.Guard;
using OrcusSolarSystemWallpaperMachine.Desktop.Icons;
using OrcusSolarSystemWallpaperMachine.Desktop.Input;
using OrcusSolarSystemWallpaperMachine.Desktop.Layout;
using OrcusSolarSystemWallpaperMachine.Desktop.Policy;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Time;
using OrcusSolarSystemWallpaperMachine.Host;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;
using OrcusSolarSystemWallpaperMachine.Ipc;
using Serilog;
using Serilog.Events;
using Timer = System.Windows.Forms.Timer;

namespace OrcusSolarSystemWallpaperMachine.App;

/// <summary>
/// 상주 프로그램의 조립과 진행. 레이어, 패널, 설정 창, 시점 조절, 입력, 정책, 상주 서비스를 이어 준다.
/// 모든 상태는 UI 스레드에서만 바꾼다. 입력, 아이콘, 갱신은 각자 스레드에서 돌고 결과만 이 스레드로 넘긴다.
/// </summary>
internal sealed class DesktopApp : IDisposable
{
    private const int WmTimeChange = 0x1E, WmDisplayChange = 0x7E, WmSettingChange = 0x1A, WmDpiChanged = 0x2E0, WmEndSession = 0x16;
    private const int InspectEvery = 5, RetentionEvery = 3600, ImageEvery = 1800; // 초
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
    private readonly SettingsHost _settings;
    private readonly CameraKeeper _camera;
    private readonly ExternalLinks _links;
    private readonly Autostart _autostart;
    private readonly SimClock _sim;
    private readonly string _version;
    private readonly List<IDisposable> _subscriptions = [];
    private readonly Timer _tick = new() { Interval = 1000 };
    private readonly Debouncer _displayChanged, _imagesStale; // 알림이 잇따라 오므로 잠잠해진 뒤에 한 번만 한다

    private volatile IconTarget _iconTarget = new(0, 1); // 아이콘 스레드가 읽는다
    private Layer? _hovered, _opened;
    private PixelPoint _openedAt, _lastCursor;
    private long _lastReceived, _handled;
    private (long Presses, long Releases, long Handled) _logged; // 마지막으로 기록에 남긴 집계
    private TimeSpan _inputRetryAt;
    private int _ticks, _silentTicks;
    private ViewAdjust? _adjust;
    private UiPolicy _uiPolicy = new(null, false);
    private string _hotkey = Hotkey.None, _hotkeyState = "off";
    private bool _safeMode, _prewarmed, _closed;
    private bool _resumesAdjust; // 지난번에 켜 둔 시점 조절 모드를 화면이 뜬 뒤에 이어서 켠다

    public DesktopApp(
        IDesktopEnvironment environment, EphemerisRuntime runtime, UiSources sources, AppPaths paths, RunFiles files, AppOptions options, string version, ILogger log)
    {
        (_environment, _runtime, _files, _options, _version, _log) = (environment, runtime, files, options, version, log);
        _safeMode = options.SafeMode || files.SafeMode;
        var factory = new UiFactory(paths, sources, version, !options.NoWebGl, log);
        _layers = new LayerSet(environment, files, factory, () => Setting<string>(SettingKeys.Monitors), _ui, _time, log);
        _panel = new PanelHost(environment, factory, () => Setting<int>(SettingKeys.TextScale) / 100.0, log);
        _settings = new SettingsHost(environment, factory, log);
        _camera = new CameraKeeper(runtime.Settings, Post, _time);
        _links = new ExternalLinks(runtime.Links, runtime.Missions.LinkOf, environment.OpenExternal, _time);
        _autostart = new Autostart(environment.RunKey, Autostart.CommandFor(Environment.ProcessPath ?? "", options.Portable));
        _sim = sources.Clock;
        _icons = new IconTracker(environment.Icons, ex => log.Event(LogEventLevel.Warning, "icons.fail", ex));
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
        _layers.CameraChanged += OnCameraChanged;
        _panel.Closed += () => Select(null);
        _panel.Selected += id => OpenPanel(id, []);
        _panel.LinkRequested += id => OpenLink(id, null);
        _settings.Created += OnSettingsCreated;
        _settings.Closed += OnSettingsClosed;
        _settings.Failed += () => Noticed?.Invoke(
            Text["설정 창을 열지 못했습니다", "The settings window could not be opened"],
            Text["트레이 메뉴로도 주요 설정을 바꿀 수 있습니다.", "The main settings are also in the tray menu."]);
        _tick.Tick += (_, _) => OnTick();
        _displayChanged = new Debouncer(TimeSpan.FromMilliseconds(500), () => Post(OnDisplayChanged), _time);
        _imagesStale = new Debouncer(TimeSpan.FromSeconds(5), () => Post(_layers.RefreshImages), _time, TimeSpan.FromMinutes(1));
        _subscriptions.Add(runtime.Bus.Subscribe<SettingsChanged>(e => Post(() => OnSettings(e.Keys))));
        _subscriptions.Add(runtime.Bus.Subscribe<SimClockChanged>(_ => Post(OnSimClock)));
        _subscriptions.Add(runtime.Bus.Subscribe<ClockDiscontinuity>(_ => Post(() => EachSession(s => s.SyncTime()))));
        _subscriptions.Add(runtime.Bus.Subscribe<EphemerisUpdated>(e => Post(() => EachSession(s => s.SyncSegments([e.BodyId])))));
    }

    /// <summary>트레이에 보일 것이 바뀌었다.</summary>
    public event Action? StatusChanged;

    /// <summary>사용자에게 알릴 일이 생겼다(제목, 내용).</summary>
    public event Action<string, string>? Noticed;

    /// <summary>끝낼 준비가 됐다. 바탕화면은 이미 되돌렸다.</summary>
    public event Action? Finished;

    public LayerSet Layers => _layers;

    public PanelHost Panel => _panel;

    public PointerRouter Router => _router;

    /// <summary>누른 자리를 알아내 처리한 횟수. 받은 누름(<see cref="PointerRouter.Buttons"/>)과 같아야 한다.</summary>
    public long Handled => _handled;

    public IconTracker Icons => _icons;

    public bool InSafeMode => _safeMode;

    public PolicyState Policy => _policy.Current.State;

    public SettingsHost SettingsWindow => _settings;

    /// <summary>시점 조절 모드가 켜져 있지 않으면 null.</summary>
    public ViewAdjust? Adjusting => _adjust;

    /// <summary>표시 시각이 실시간이 아니다.</summary>
    public bool IsSimulating => !_sim.Read().IsLive;

    /// <summary>설정 <c>policy.deepSleepMinutes</c>의 1. 자동 점검은 줄여서 쓴다.</summary>
    internal TimeSpan DeepSleepUnit { get; set; } = TimeSpan.FromMinutes(1);

    public AppText Text => AppText.Of(Setting<string>(SettingKeys.Language));

    public string Status => StatusText.Describe(_safeMode, _policy.Current.State, _layers.State, _layers.IsStarting, _layers.IsStatic, Text);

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
        if (_safeMode)
            _log.Event(LogEventLevel.Warning, "app.safeMode", ("crashes", _files.ReadCrashes().Count)); // 바탕화면에 아무것도 나오지 않는 이유
        bool crashed = _files.HasLock || _options.Recovered;
        if (_files.HasLock)
        {
            // 지난번에 되돌리지 못하고 끝났다. 창은 Windows가 이미 없앴으므로 배경만 다시 그린다.
            bool ok = new DesktopRestorer(_environment.Shell, _files, new AppInstance()).CleanUp();
            _log.Event(LogEventLevel.Warning, "layer.stale", ("redrawn", ok), ("recovered", _options.Recovered));
        }

        // 시점 조절 모드에서는 아이콘을 누를 수 없다. 비정상 종료 뒤나 로그인 직후에는 이어서 켜지 않는다.
        _resumesAdjust = IsAdjustWanted && !crashed && !_options.Autostart && !_safeMode;
        if (IsAdjustWanted && !_resumesAdjust)
            SetAdjusting(false);
        ReadAutostart();
        ApplyPointerSettings();
        UpdatePolicy();
        if (!_safeMode)
            _layers.Start();
        if (_options.Command == AppCommand.Run)
            _runtime.Scheduler.Start();
        _tick.Start();
        StatusChanged?.Invoke();
        if (_options.ShowSettings)
            OpenSettings();
    }

    /// <summary>바탕화면을 되돌리고 끝낸다. 두 번 불러도 한 번만 한다.</summary>
    public void Quit()
    {
        if (_closed)
            return;
        _camera.Save();
        _closed = true;
        _tick.Stop();
        _displayChanged.Dispose();
        _imagesStale.Dispose();
        _camera.Dispose();
        SyncHotkey();
        _adjust?.Dispose();
        _adjust = null;
        if (_router.IsActive)
            LogInputOff();
        _router.Dispose();
        _settings.Dispose();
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

    public void OpenSettings()
    {
        if (!_closed)
            _settings.Open(Text);
    }

    public void SetAdjusting(bool on) => Change(SettingKeys.ViewAdjust, on);

    /// <summary>시점을 처음 위치로 되돌린다.</summary>
    public void ResetView()
    {
        _camera.Report(UiCamera.Home);
        ShowCamera(UiCamera.Home);
        _camera.Save();
    }

    /// <summary>시뮬레이션을 끝내고 실시간으로 돌아간다.</summary>
    public void ReturnToNow() => _sim.ReturnToNow();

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
                _displayChanged.Signal(); // 절전 중에 모니터를 바꿨을 수 있다
            }

            UpdatePolicy();
        }

        switch (message)
        {
            case WmDisplayChange or WmDpiChanged or WmSettingChange:
                _displayChanged.Signal();
                break;
            case DesktopNative.WmHotkey:
                SetAdjusting(!IsAdjustWanted);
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
                    _displayChanged.Signal();
                }

                break;
        }
    }

    private void OnDisplayChanged()
    {
        _panel.Close();
        _layers.Relayout();
        _iconWorker.Request(TimeSpan.FromSeconds(1)); // Explorer가 아이콘을 다시 늘어놓을 시간
        _imagesStale.Signal();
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
        if (_ticks % ImageEvery == 0)
            _layers.RefreshImages();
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
        if (_closed)
            return;
        PolicySignals signals = _sensor.Read(Setting<bool>(SettingKeys.FullscreenSuspend));
        _uiPolicy = new UiPolicy(signals.FpsCap(Setting<int>(SettingKeys.BatteryFpsCap)), signals.EnergySaver);
        SyncUiPolicy();
        // 설정 창을 보고 있는데 화면 프로세스를 끝내면 그 창도 함께 사라진다.
        TimeSpan sleepAfter = _settings.IsOpen ? TimeSpan.Zero : Setting<int>(SettingKeys.DeepSleepMinutes) * DeepSleepUnit;
        if (!_policy.Update(signals, _time.GetElapsedTime(0), sleepAfter))
            return;
        PolicyDecision now = _policy.Current;
        _log.Event(
            LogEventLevel.Information, "policy.state",
            ("state", now.State.ToString()), ("render", now.Render), ("fetch", now.Fetch), ("deepSleep", now.DeepSleep));
        _runtime.PolicyAllows = now.Fetch;
        SyncAdjust(); // 그리기보다 입력을 먼저 푼다
        SyncHotkey();
        if (!now.Render)
            _panel.Rest();
        if (now.DeepSleep)
        {
            _panel.Release();
            _prewarmed = false;
        }

        _iconWorker.Pause(!now.Render);
        _layers.Apply(now);
        RestorePanel();
        NotifyStatus();
    }

    /// <summary>배터리나 절전 모드일 때의 제한을 레이어에 알린다. 같은 값은 다시 보내지 않는다.</summary>
    private void SyncUiPolicy() => EachLayer(s => s.SetPolicy(_uiPolicy));

    /// <summary>쉬는 동안 접어 둔 고정 패널을 되돌린다.</summary>
    private void RestorePanel()
    {
        if (_layers.IsLive && _policy.Current.Render && _panel.Restore() is { } body)
            Select(body);
    }

    /// <summary>
    /// 전역 입력은 화면이 돌고 있을 때만 등록한다. 쉬거나 결합하지 못한 동안에는 등록 자체가 없다.
    /// 시점 조절 모드에서는 바탕화면 위의 창이 직접 받으므로 이때도 푼다.
    /// </summary>
    private void ApplyInput()
    {
        bool wanted = !_closed && !_safeMode && !_options.NoInput && _policy.Current.Input && _layers.IsLive && _adjust is null && Setting<bool>(SettingKeys.Interaction);
        if (wanted == _router.IsActive || (wanted && _time.GetElapsedTime(0) < _inputRetryAt))
            return;
        if (!wanted)
        {
            _router.Deactivate();
            if (_policy.Current.Input) // 쉬는 것이면 고정한 패널을 접어 두는 쪽이 치운다
                _panel.Close();
            LogInputOff();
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

    /// <summary>
    /// 입력을 풀 때마다 그동안의 단추 수를 남긴다. 셋이 같지 않으면 클릭을 놓친 것이다(왼쪽을 누른 채 다른 단추를 더 누르면 handled만 적다).
    /// 어디를 눌렀는지는 남기지 않는다.
    /// </summary>
    private void LogInputOff()
    {
        (long presses, long releases) = _router.Buttons;
        _log.Event(
            LogEventLevel.Information, "input.off",
            ("presses", presses - _logged.Presses), ("releases", releases - _logged.Releases), ("handled", _handled - _logged.Handled));
        _logged = (presses, releases, _handled);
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
        if (now == 0)
            return;
        nint root = _environment.Cursor.RootOf(now);
        // 시점 조절 중에 다른 창(바탕화면과 작업 표시줄 포함)을 누르면 바로 고정된 바탕화면으로 돌아간다. 설정 창은 함께 쓸 수 있다.
        if (_adjust is { Settling: false } adjust && root != _settings.Handle && !adjust.Owns(root))
            SetAdjusting(false);
        // 다른 프로그램으로 옮겨 가면 닫는다. 바탕화면을 누른 것이면 무엇을 눌렀는지 보고 정한다.
        if (_panel.IsShown && root != _panel.Handle && !DesktopWindows.IsDesktop(_environment.Cursor, now))
            _panel.Dismiss();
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

        // 레이어가 사라졌으면 가리키던 천체도 없다. 딥슬립에서 깨어나는 중이면 접어 둔 패널을 남겨 둔다.
        if (!_layers.IsLive && _policy.Current.Render && (_panel.IsOpen || !_layers.IsStarting))
            _panel.Close();
        SyncLayout();
        SyncUiPolicy();
        EachLayer(s => s.SetSelection(_world.Selected));
        SyncAdjust();
        SyncHotkey();
        RestorePanel();
        if (_layers.IsLive && _policy.Current.Render && !_prewarmed && !_options.NoInput)
        {
            _prewarmed = true;
            _ = _panel.PrewarmAsync();
        }

        NotifyStatus();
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
        if (_camera.OnSettings(keys) is { } camera)
            ShowCamera(camera);
        ApplyPointerSettings();
        if (keys.Contains(SettingKeys.InputBackend))
            _router.Deactivate(); // 바로 아래에서 새 방식으로 다시 등록한다
        SyncAdjust();
        SyncHotkey();
        if (keys.Contains(SettingKeys.IconAvoidance))
            SyncLayout();
        if (keys.Contains(SettingKeys.Monitors))
            _layers.Relayout();
        if (keys.Contains(SettingKeys.Autostart))
            WriteAutostart();
        if (keys.Contains(SettingKeys.Language))
            _settings.SetTitle(Text);
        UpdatePolicy();
        _imagesStale.Signal();
        NotifyStatus();
    }

    // ── 설정 창 ──────────────────────────────────────────────────────

    private void OnSettingsCreated(UiSession session)
    {
        session.LinkRequested += id => OpenLink(id, session);
        session.SettingsRequested += request =>
        {
            if (request is SettingsReset)
                _runtime.Settings.Reset();
        };
        NotifyStatus();
    }

    private void OnSettingsClosed()
    {
        if (!_closed && Setting<bool>(SettingKeys.SimAutoReturn))
            _sim.ReturnToNow();
    }

    /// <summary>트레이와 설정 창에 지금 상태를 알린다.</summary>
    private void NotifyStatus()
    {
        StatusChanged?.Invoke();
        if (_settings.IsOpen)
            _settings.SetStatus(new UiAppStatus(_version, Status, _hotkeyState, _autostart.Read().ToString().ToLowerInvariant()));
    }

    private void OnSimClock()
    {
        EachSession(s => s.SyncTime());
        _imagesStale.Signal();
        StatusChanged?.Invoke();
    }

    /// <param name="from">부탁한 화면. 상세 패널에는 알림을 띄울 자리가 없어 null로 하고 트레이로 알린다.</param>
    private void OpenLink(string linkId, UiSession? from)
    {
        LinkResult result = _links.Open(linkId);
        _log.Event(result is LinkResult.Opened or LinkResult.Ignored ? LogEventLevel.Information : LogEventLevel.Warning, "link.open", ("link", linkId), ("result", result.ToString()));
        if (result is LinkResult.Opened or LinkResult.Ignored)
            return;
        if (from is not null)
            from.Toast(result == LinkResult.Rejected ? "link.rejected" : "link.failed");
        else
            Noticed?.Invoke("Orcus SolarSystem WallpaperMachine", result == LinkResult.Rejected
                ? Text["허용 목록에 없는 링크라 열지 않았습니다.", "The link is not on the allowed list, so it was not opened."]
                : Text["브라우저를 열지 못했습니다.", "The browser could not be opened."]);
    }

    /// <summary>시작할 때는 등록 상태를 읽기만 하고, 사용자가 Windows에서 지웠으면 설정을 거기에 맞춘다.</summary>
    private void ReadAutostart()
    {
        bool registered = _autostart.Read() != AutostartState.Off;
        if (registered != Setting<bool>(SettingKeys.Autostart))
            Change(SettingKeys.Autostart, registered);
    }

    /// <summary>사용자가 설정을 바꿨을 때만 온다. 이미 그 상태면 아무것도 쓰지 않는다.</summary>
    private void WriteAutostart()
    {
        bool on = Setting<bool>(SettingKeys.Autostart);
        try
        {
            _autostart.Set(on);
            _log.Event(LogEventLevel.Information, "autostart.set", ("on", on), ("state", _autostart.Read().ToString()));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            _log.Event(LogEventLevel.Error, "autostart.fail", ex);
            ReadAutostart();
        }
    }

    // ── 시점 ─────────────────────────────────────────────────────────

    private bool IsAdjustWanted => Setting<bool>(SettingKeys.ViewAdjust);

    /// <summary>레이어 하나에서 바꾼 시점을 저장하고 다른 모니터에도 맞춘다.</summary>
    private void OnCameraChanged(UiSession from, UiCamera camera)
    {
        _camera.Report(camera);
        _adjust?.Show(camera);
        EachLayer(s =>
        {
            if (s != from)
                s.SetCamera(camera);
        });
    }

    private void ShowCamera(UiCamera camera)
    {
        EachLayer(s => s.SetCamera(camera));
        _adjust?.Show(camera);
    }

    /// <summary>
    /// 설정 <c>interaction.viewAdjust</c>에 맞춰 시점 조절 모드를 켜고 끈다. 화면이 쉬거나 사라지면 끝내고 설정도 끈다.
    /// 그래야 게임을 마치고 돌아왔을 때 바탕화면이 눌리지 않는 일이 없다.
    /// </summary>
    private void SyncAdjust()
    {
        bool wanted = IsAdjustWanted, possible = !_closed && !_safeMode && _policy.Current.Input && _layers.IsLive;
        if (_adjust is not null && !(wanted && possible && _adjust.Covers(_layers.Layers)))
        {
            _adjust.Dispose();
            _adjust = null;
            _log.Event(LogEventLevel.Information, "view.adjust", ("on", false));
        }

        if (wanted && possible && _adjust is null)
        {
            _resumesAdjust = false;
            _panel.Close();
            LeaveHovered();
            _adjust = new ViewAdjust(_environment, _layers.Layers, _camera.Current, Text);
            _adjust.Finished += () => Post(() => SetAdjusting(false)); // 창의 메시지를 처리하는 도중에 그 창을 없애지 않는다
            _adjust.HomeRequested += ResetView;
            _adjust.ZoomSet += zoom =>
            {
                UiCamera next = _camera.Current.WithZoom(zoom);
                _camera.Report(next);
                ShowCamera(next);
            };
            _log.Event(LogEventLevel.Information, "view.adjust", ("on", true));
        }
        else if (wanted && !possible && !_resumesAdjust && !_closed)
        {
            SetAdjusting(false);
        }

        ApplyInput();
    }

    /// <summary>단축키도 화면이 돌고 있을 때만 등록한다.</summary>
    private void SyncHotkey()
    {
        string wanted = !_closed && !_safeMode && !_options.NoInput && _policy.Current.Input && _layers.IsLive ? Setting<string>(SettingKeys.AdjustHotkey) : Hotkey.None;
        if (wanted == _hotkey)
            return;
        if (_hotkeyState == "ok")
            _environment.UnregisterHotkey(_notices.Handle);
        _hotkey = wanted;
        _hotkeyState = Hotkey.Parse(wanted) is not { } hotkey ? "off" : _environment.RegisterHotkey(_notices.Handle, hotkey) ? "ok" : "failed";
        _log.Event(_hotkeyState == "failed" ? LogEventLevel.Warning : LogEventLevel.Information, "hotkey", ("combination", wanted), ("state", _hotkeyState));
    }

    private void ApplyPointerSettings()
    {
        _router.SetTimings(new PointerTimings(TimeSpan.FromMilliseconds(Setting<int>(SettingKeys.HoverDelay)), _environment.DragDistance));
        _world.Rules = PointerRules.From(
            Setting<string>(SettingKeys.ModifierKey), Setting<string>(SettingKeys.IconGuard), Setting<bool>(SettingKeys.HoverNeedsDesktop),
            Setting<bool>(SettingKeys.DesktopZoom));
    }

    // ── 가리키기와 누르기 ────────────────────────────────────────────

    private void OnPointer(PointerAction action)
    {
        if (action is PressedBody or PressedOutside)
            _handled++;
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
                _panel.Dismiss();
                break;
            case ZoomView zoom when _layers.At(zoom.At) is { View: { } view, Target.Bounds: var bounds }:
                view.Session.ZoomView(UiCamera.WheelFactor(zoom.Delta), zoom.At.X - bounds.Left, zoom.At.Y - bounds.Top);
                break;
            case PanView pan:
                _layers.At(pan.From)?.View?.Session.PanView(pan.Dx, pan.Dy);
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
        EachLayer(s => s.SetSelection(body));
    }

    private void EachLayer(Action<UiSession> act)
    {
        foreach (Layer layer in _layers.Layers)
        {
            if (layer.View is { } view)
                act(view.Session);
        }
    }

    private void EachSession(Action<UiSession> act)
    {
        EachLayer(act);
        if (_panel.Session is { } panel)
            act(panel);
        if (_settings.Session is { } settings)
            act(settings);
    }

    /// <summary>다른 스레드에서 UI 스레드로 일을 넘긴다. 끝낸 뒤에 온 일은 버린다.</summary>
    private void Post(Action act) => _ui.Post(
        _ =>
        {
            if (!_closed)
                act();
        },
        null);
}

/// <summary>트레이에 보이는 한 줄 상태.</summary>
internal static class StatusText
{
    public static string Describe(
        bool safeMode, PolicyState policy, BindingState binding, bool starting, bool isStatic, AppText text = default) => (safeMode, policy, binding) switch
    {
        (true, _, _) => text["안전 모드: 바탕화면을 건드리지 않음", "Safe mode: the desktop is left alone"],
        (_, PolicyState.UserPaused, _) => text["쉬는 중: 사용자가 멈춤", "Resting: paused by you"],
        (_, PolicyState.Fullscreen, _) => text["쉬는 중: 전체 화면 앱", "Resting: full-screen app"],
        (_, PolicyState.RemoteSession, _) => text["쉬는 중: 원격 데스크톱", "Resting: remote desktop"],
        (_, PolicyState.SessionLocked, _) => text["쉬는 중: 잠금 화면", "Resting: lock screen"],
        (_, PolicyState.DisplayOff, _) => text["쉬는 중: 화면 꺼짐", "Resting: display off"],
        (_, PolicyState.SystemSuspended, _) => text["쉬는 중: 절전", "Resting: sleep"],
        _ when starting => text["시작하는 중", "Starting"],
        (_, _, BindingState.Bound) => isStatic
            ? text["멈춘 화면: 화면 구성 요소를 시작하지 못함(5분마다 다시 시도)", "Still image: the view could not start (retrying every 5 minutes)"]
            : text["실행 중", "Running"],
        (_, _, BindingState.WaitingShell) => text["Explorer를 기다리는 중", "Waiting for Explorer"],
        (_, _, BindingState.Backoff) => text["바탕화면에 다시 연결하는 중", "Reconnecting to the desktop"],
        (_, _, BindingState.Degraded) => text["바탕화면에 결합하지 못함(5분마다 다시 시도)", "Could not attach to the desktop (retrying every 5 minutes)"],
        _ => text["멈춤", "Stopped"],
    };
}
