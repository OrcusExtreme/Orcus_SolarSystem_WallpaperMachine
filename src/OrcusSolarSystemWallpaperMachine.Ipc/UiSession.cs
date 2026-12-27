using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Data.Catalog;
using OrcusSolarSystemWallpaperMachine.Data.Repositories;
using OrcusSolarSystemWallpaperMachine.Data.Settings;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Time;

namespace OrcusSolarSystemWallpaperMachine.Ipc;

public sealed record UiSources(
    IBodyDirectory Bodies, BodyDetailRepository Details, MissionRepository Missions, ConstellationCatalog Constellations, ScalePresetCatalog Scale,
    SettingsService Settings, IEphemerisProvider Ephemeris, SimClock Clock, TimeScales TimeScales);

/// <summary>
/// 화면 하나와의 대화. 화면이 (다시) 준비되면 전체 상태를 보내고, 그 뒤에는 바뀐 것만 보낸다.
/// 창을 가진 UI 스레드에서만 부른다. 네트워크 요청은 하지 않는다.
/// </summary>
/// <param name="post">JSON 한 건을 화면으로 보낸다. 쉬는 동안에는 부르지 않는다.</param>
/// <param name="role">이 WebView의 역할. 역할에 없는 메시지는 거부한다.</param>
public sealed class UiSession(UiSources sources, Action<string> post, TimeProvider time, string version, UiRole role = UiRole.Preview)
{
    /// <summary>겹친 천체 목록에 넣는 최대 수.</summary>
    public const int MaxCandidates = 12;

    /// <summary>세그먼트 하나의 최대 표본 수(base64로 약 256KB). 넘으면 현재 시각 주변으로 좁힌다.</summary>
    public const int MaxSamples = 4000;

    private const double PastDays = 40, FutureDays = 400;
    private const int MessagesPerSecond = 60, MessageBurst = 240;
    private static readonly TimeSpan SyncInterval = TimeSpan.FromSeconds(60);

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly HashSet<string> _staleSegments = [];
    private long _seq;
    private bool _ready, _suspended, _needsAll, _panelPending;
    private UiLayout? _layout;
    private string? _selected;
    private (string? Body, IReadOnlyList<string> Candidates)? _panel; // 패널에 마지막으로 띄운 내용
    private bool _pinned;
    private UiCamera? _camera; // 쉬는 동안 바뀐 시점
    private UiPolicy? _policy;
    private UiAppStatus? _status;
    private SimClockState? _sent;
    private long _sentAt, _tokensAt = time.GetTimestamp();
    private double _tokens = MessageBurst;

    /// <summary>거부한 메시지의 사유 코드. 로그용이다.</summary>
    public event Action<string>? Rejected;

    public event Action<UiErrorReport>? ErrorReported;

    public event Action<UiFirstFrame>? FirstFrame;

    /// <summary>천체 위치가 바뀌었다(<see cref="HitRegions"/>).</summary>
    public event Action? RegionsChanged;

    /// <summary>상세 패널의 부탁. 없는 천체를 고른 것은 걸러진다.</summary>
    public event Action<PanelRequest>? PanelRequested;

    /// <summary>사용자가 이 화면에서 시점을 바꿨다.</summary>
    public event Action<UiCamera>? CameraChanged;

    /// <summary>외부 링크를 열어 달라는 부탁. 이름만 온다.</summary>
    public event Action<string>? LinkRequested;

    public event Action<SettingsRequest>? SettingsRequested;

    /// <summary>화면이 마지막으로 알린 천체 위치.</summary>
    public UiHitRegions? HitRegions { get; private set; }

    /// <summary>화면이 메시지를 받을 수 있다.</summary>
    public bool IsReady => _ready && !_suspended;

    public void Receive(string source, string json)
    {
        if (!TakeToken())
        {
            Rejected?.Invoke("rate");
            return;
        }

        Result<UiMessage> parsed = UiMessageParser.Parse(source, json, role);
        if (!parsed.IsOk)
        {
            Rejected?.Invoke(parsed.Error.Code);
            return;
        }

        switch (parsed.Value)
        {
            case UiReady:
                _ready = true;
                if (_suspended)
                    _needsAll = true;
                else
                    SendAll();
                break;
            case UiFirstFrame frame:
                FirstFrame?.Invoke(frame);
                break;
            case UiHitRegions regions:
                HitRegions = regions;
                RegionsChanged?.Invoke();
                break;
            case PanelSelectBody select when sources.Bodies.Find(select.BodyId) is null:
                Rejected?.Invoke("range");
                break;
            case PanelRequest request:
                PanelRequested?.Invoke(request);
                break;
            case UiCamera camera:
                CameraChanged?.Invoke(camera);
                break;
            case LinkOpen link:
                LinkRequested?.Invoke(link.LinkId);
                break;
            case SettingsRequest request:
                SettingsRequested?.Invoke(request);
                break;
            case UiErrorReport report:
                ErrorReported?.Invoke(report);
                break;
            case UiSettingsPatch patch:
                ApplySettings(patch.Patch);
                break;
            case UiRequestRange range:
                SendSegments(range.Bodies, range.JdFrom, range.JdTo);
                break;
            case TimeCommand command:
                Apply(command);
                SendTime(discontinuity: true);
                break;
        }
    }

    /// <summary>1초마다 부른다. 재생이 범위 끝에서 멈췄거나 60초가 지났으면 시각을 다시 맞춘다.</summary>
    public void Tick()
    {
        if (!IsReady)
            return;
        SimClockState now = sources.Clock.Read();
        if (_sent is null || now.IsLive != _sent.IsLive || now.Rate != _sent.Rate || time.GetElapsedTime(_sentAt) >= SyncInterval)
            SendTime(discontinuity: false);
    }

    /// <summary>다른 곳에서 설정이 바뀌었다.</summary>
    public void SyncSettings() => WhenReady(SendSettings);

    /// <summary>시스템 시계가 바뀌었거나 절전에서 깨어났다.</summary>
    public void SyncTime() => WhenReady(() => SendTime(discontinuity: true));

    /// <summary>위치 자료가 새로 들어왔다. 쉬는 중이면 깨어날 때 보낸다.</summary>
    public void SyncSegments(IEnumerable<string> bodies)
    {
        if (IsReady)
            SendCurrentSegments(bodies);
        else
            _staleSegments.UnionWith(bodies);
    }

    public void SetLayout(UiLayout layout)
    {
        _layout = layout;
        WhenReady(SendLayout);
    }

    public void SetSelection(string? bodyId)
    {
        _selected = bodyId;
        WhenReady(SendSelection);
    }

    /// <param name="bodyId">떠났을 때는 null.</param>
    /// <param name="clusterCount">커서 밑에 겹친 천체 수.</param>
    public void SendPointer(UiPointerKind kind, string? bodyId, int clusterCount) => WhenReady(() =>
        Send("host.pointer.event", new { kind = kind.ToString().ToLowerInvariant(), bodyId, clusterCount }));

    /// <param name="factor">곱할 배율.</param>
    /// <param name="x">레이어의 왼쪽 위에서 잰 물리 픽셀. 이 지점을 그 자리에 둔 채 확대한다.</param>
    public void ZoomView(double factor, int x, int y) => SendGesture("zoom", x, y, factor);

    /// <summary>시점을 물리 픽셀만큼 옮긴다.</summary>
    public void PanView(int dx, int dy) => SendGesture("pan", dx, dy, 1);

    /// <summary>시점을 처음으로 되돌린다.</summary>
    public void ResetView() => SendGesture("home", 0, 0, 1);

    /// <summary>이 화면 밖에서 바뀐 시점을 알린다. 쉬는 중이면 깨어날 때 보낸다.</summary>
    public void SetCamera(UiCamera camera)
    {
        _camera = camera;
        WhenReady(SendCamera);
    }

    public void SetPolicy(UiPolicy policy)
    {
        if (policy == _policy)
            return;
        _policy = policy;
        WhenReady(SendPolicy);
    }

    public void SetStatus(UiAppStatus status)
    {
        if (status == _status)
            return;
        _status = status;
        WhenReady(SendStatus);
    }

    /// <param name="messageKey">화면의 문구 표에 있는 열쇠.</param>
    public void Toast(string messageKey) => WhenReady(() => Send("host.toast", new { level = "warning", messageKey, args = new { } }));

    /// <summary>패널에 천체 하나를 띄운다.</summary>
    public void OpenDetail(string bodyId) => OpenPanel((bodyId, []));

    /// <summary>패널에 겹친 천체의 목록을 띄운다.</summary>
    public void OpenPicker(IEnumerable<string> candidates) => OpenPanel((null, [.. candidates.Take(MaxCandidates)]));

    /// <summary>패널의 고정 표시. 내용이 떠 있으면 바로 다시 보낸다.</summary>
    public void SetPinned(bool pinned, bool show)
    {
        _pinned = pinned;
        if (show && _panel is not null)
            WhenReady(SendPanel);
    }

    /// <summary>화면을 쉬게 한다. 이 뒤로는 <see cref="Resume"/>할 때까지 아무것도 보내지 않는다.</summary>
    /// <param name="releaseGpu">그래픽 메모리도 돌려준다.</param>
    public void Suspend(bool releaseGpu)
    {
        WhenReady(() => Send("host.lifecycle", new { phase = "suspend", releaseGpu }));
        _suspended = true;
    }

    /// <summary>화면이 다시 돌기 시작한 뒤에 부른다. 쉬는 동안 바뀐 것을 한꺼번에 맞춘다.</summary>
    public void Resume()
    {
        if (!_suspended)
            return;
        _suspended = false;
        if (!_ready)
            return;
        Send("host.lifecycle", new { phase = "resume", releaseGpu = false });
        if (_needsAll)
        {
            SendAll();
            return;
        }

        SendSettings();
        if (_layout is not null)
            SendLayout();
        if (role == UiRole.Layer)
            SendSelection();
        if (_camera is not null)
            SendCamera();
        SendState();
        SendTime(discontinuity: true);
        SendCurrentSegments(_staleSegments);
        _staleSegments.Clear();
        if (_panelPending)
            SendPanel();
    }

    private void SendAll()
    {
        _needsAll = false;
        _staleSegments.Clear();
        Send("host.hello", new { protocol = UiMessageParser.Protocol, app = new { version }, role = UiMessageParser.NameOf(role), locale = Locale });
        SendSettings();
        _camera = null; // 설정에 이미 들어 있다
        if (role == UiRole.Settings)
        {
            // 설정 창은 천체를 그리지 않는다. 카탈로그와 위치 자료를 보내지 않아 가볍게 뜬다.
            SendState();
            SendTime(discontinuity: false);
            return;
        }

        SendCatalog();
        if (_layout is not null)
            SendLayout();
        if (role == UiRole.Layer)
            SendSelection();
        SendState();
        SendTime(discontinuity: false);
        SendCurrentSegments(sources.Bodies.Bodies.Select(b => b.Id));
        if (_panel is not null)
            SendPanel();
    }

    private string Locale => UiLocale.Resolve(sources.Settings.Get<string>(SettingKeys.Language), CultureInfo.CurrentUICulture);

    private void SendState()
    {
        if (_policy is not null)
            SendPolicy();
        if (_status is not null)
            SendStatus();
    }

    private void SendGesture(string kind, int x, int y, double factor) => WhenReady(() => Send("host.camera.gesture", new { kind, x, y, factor }));

    private void SendCamera()
    {
        Send("host.camera.sync", _camera!);
        _camera = null;
    }

    private void SendPolicy() => Send("host.policy.sync", _policy!);

    private void SendStatus() => Send("host.app.status", _status!);

    private void OpenPanel((string? Body, IReadOnlyList<string> Candidates) content)
    {
        (_panel, _panelPending) = (content, true);
        WhenReady(SendPanel);
    }

    private void SendPanel()
    {
        _panelPending = false;
        (string? bodyId, IReadOnlyList<string> candidates) = _panel!.Value;
        Send("host.panel.open", new { mode = bodyId is null ? "picker" : "detail", bodyId, candidates, pinned = _pinned });
    }

    private void WhenReady(Action send)
    {
        if (IsReady)
            send();
    }

    private void SendLayout() => Send("host.layout.sync", _layout!);

    private void SendSelection() => Send("host.selection.sync", new { bodyId = _selected });

    private void SendCurrentSegments(IEnumerable<string> bodies)
    {
        if (role == UiRole.Settings)
            return;
        double jd = sources.Clock.Read().JdTdb;
        SendSegments(bodies.Where(b => sources.Bodies.Find(b) is { Kind: not "star" }), jd - PastDays, jd + FutureDays);
    }

    private void SendSettings() => Send("host.settings.sync", new { settings = sources.Settings.Snapshot(), locale = Locale });

    private void SendCatalog()
    {
        IReadOnlyList<BodyDetail> all = sources.Details.All();
        Send("host.catalog.sync", new
        {
            chunk = new { index = 0, total = 1 },
            bodies = all.Where(b => b.Kind != "moon"),
            moons = all.Where(b => b.Kind == "moon"),
            missions = all.Select(b => (b.Id, Visits: sources.Missions.ForBody(b.Id))).Where(m => m.Visits.Count > 0).ToDictionary(m => m.Id, m => m.Visits),
            scale = sources.Scale,
            constellations = new
            {
                names = sources.Constellations.Names,
                boundaries = sources.Constellations.Boundaries.Select(b => new object[] { b.RaFromH, b.RaToH, b.DecFromDeg, b.Abbreviation }),
            },
        });
    }

    private void SendTime(bool discontinuity)
    {
        SimClockState now = sources.Clock.Read();
        (_sent, _sentAt) = (now, time.GetTimestamp());
        Send("host.time.sync", new
        {
            mode = now.IsLive ? "realtime" : "simulation",
            utcMs = now.Utc.ToUnixTimeMilliseconds(),
            jdTdb = now.JdTdb,
            rate = now.Rate,
            discontinuity,
        });
    }

    private void ApplySettings(JsonObject patch)
    {
        // 거부돼도 확정된 값을 다시 보내 화면의 조작 막대를 되돌린다.
        if (!sources.Settings.Patch(patch).IsOk)
            Send("host.toast", new { level = "warning", messageKey = "settings.rejected", args = new { } });
        SendSettings();
    }

    private void Apply(TimeCommand command)
    {
        switch (command)
        {
            case TimeSet set:
                sources.Clock.JumpTo(set.Utc);
                break;
            case TimePlay play:
                sources.Clock.Play(play.Rate, play.Backward);
                break;
            case TimePause:
                sources.Clock.Pause();
                break;
            case TimeReset:
                sources.Clock.ReturnToNow();
                break;
            case TimeStep step:
                sources.Clock.Step(step.Unit, step.Count);
                break;
        }
    }

    private void SendSegments(IEnumerable<string> bodies, double jdFrom, double jdTo)
    {
        double now = sources.Clock.Read().JdTdb;
        double first = sources.TimeScales.UtcToTdb(SimClock.MinUtc), last = sources.TimeScales.UtcToTdb(SimClock.MaxUtc);
        foreach (string id in bodies.Distinct())
        {
            if (sources.Bodies.Find(id) is not { } body)
                continue;
            // 표시 시각은 항상 포함한다. 위성처럼 간격이 촘촘하면 그 주변만 보낸다.
            double reach = (MaxSamples - 4) * body.StepDays / 2;
            double from = Math.Max(Math.Max(Math.Min(jdFrom, now), first), now - reach);
            double to = Math.Min(Math.Min(Math.Max(jdTo, now), last), now + reach);
            if (sources.Ephemeris.GetSegment(id, from, to) is not { } s)
                continue; // 위치 자료가 없는 천체(궤도 미확정 위성)
            Send("host.ephem.segment", new
            {
                bodyId = s.BodyId,
                center = s.Center,
                jdStart = s.JdStart,
                stepDays = s.StepDays,
                n = s.Count,
                source = s.Source.ToString().ToLowerInvariant(),
                accuracy = s.Accuracy switch
                {
                    AccuracyClass.Precise => "precise",
                    AccuracyClass.Approx => "approx",
                    _ => "approx-longterm",
                },
                solutionId = s.SolutionId,
                dataB64 = SegmentEncoder.ToBase64(s.Data.Span),
            });
        }
    }

    private void Send(string type, object payload) => post(JsonSerializer.Serialize(
        new { v = UiMessageParser.Protocol, type, seq = ++_seq, ts = time.GetUtcNow().ToUnixTimeMilliseconds(), replyTo = (long?)null, payload }, Json));

    private bool TakeToken()
    {
        long now = time.GetTimestamp();
        _tokens = Math.Min(MessageBurst, _tokens + (time.GetElapsedTime(_tokensAt, now).TotalSeconds * MessagesPerSecond));
        _tokensAt = now;
        if (_tokens < 1)
            return false;
        _tokens--;
        return true;
    }
}
