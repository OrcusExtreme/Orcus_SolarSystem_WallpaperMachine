using System.Text.Json;
using System.Text.Json.Nodes;
using SystemBG.Core;
using SystemBG.Data.Catalog;
using SystemBG.Data.Repositories;
using SystemBG.Data.Settings;
using SystemBG.Ephemeris;
using SystemBG.Ephemeris.Samples;
using SystemBG.Ephemeris.Time;

namespace SystemBG.Ipc;

public sealed record UiSources(
    IBodyDirectory Bodies, BodyDetailRepository Details, MissionRepository Missions, ConstellationCatalog Constellations, ScalePresetCatalog Scale,
    SettingsService Settings, IEphemerisProvider Ephemeris, SimClock Clock, TimeScales TimeScales);

/// <summary>
/// 화면 하나와의 대화. 화면이 (다시) 준비되면 전체 상태를 보내고, 그 뒤에는 바뀐 것만 보낸다.
/// 창을 가진 UI 스레드에서만 부른다. 네트워크 요청은 하지 않는다.
/// </summary>
/// <param name="post">JSON 한 건을 화면으로 보낸다.</param>
public sealed class UiSession(UiSources sources, Action<string> post, TimeProvider time, string version)
{
    /// <summary>세그먼트 하나의 최대 표본 수(base64로 약 256KB). 넘으면 현재 시각 주변으로 좁힌다.</summary>
    public const int MaxSamples = 4000;

    private const double PastDays = 40, FutureDays = 400;
    private const int MessagesPerSecond = 60, MessageBurst = 240;
    private static readonly TimeSpan SyncInterval = TimeSpan.FromSeconds(60);

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private long _seq;
    private bool _ready;
    private SimClockState? _sent;
    private long _sentAt, _tokensAt = time.GetTimestamp();
    private double _tokens = MessageBurst;

    /// <summary>거부한 메시지의 사유 코드. 로그용이다.</summary>
    public event Action<string>? Rejected;

    public event Action<UiErrorReport>? ErrorReported;

    public event Action<UiFirstFrame>? FirstFrame;

    /// <summary>화면이 마지막으로 알린 천체 위치.</summary>
    public UiHitRegions? HitRegions { get; private set; }

    public void Receive(string source, string json)
    {
        if (!TakeToken())
        {
            Rejected?.Invoke("rate");
            return;
        }

        Result<UiMessage> parsed = UiMessageParser.Parse(source, json);
        if (!parsed.IsOk)
        {
            Rejected?.Invoke(parsed.Error.Code);
            return;
        }

        switch (parsed.Value)
        {
            case UiReady:
                SendAll();
                break;
            case UiFirstFrame frame:
                FirstFrame?.Invoke(frame);
                break;
            case UiHitRegions regions:
                HitRegions = regions;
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
        if (!_ready)
            return;
        SimClockState now = sources.Clock.Read();
        if (_sent is null || now.IsLive != _sent.IsLive || now.Rate != _sent.Rate || time.GetElapsedTime(_sentAt) >= SyncInterval)
            SendTime(discontinuity: false);
    }

    private void SendAll()
    {
        _ready = true;
        Send("host.hello", new { protocol = UiMessageParser.Protocol, app = new { version }, role = "preview", locale = "ko" });
        SendSettings();
        SendCatalog();
        SendTime(discontinuity: false);
        double jd = sources.Clock.Read().JdTdb;
        SendSegments(sources.Bodies.Bodies.Where(b => b.Kind != "star").Select(b => b.Id), jd - PastDays, jd + FutureDays);
    }

    private void SendSettings() => Send("host.settings.sync", new { settings = sources.Settings.Snapshot() });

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
