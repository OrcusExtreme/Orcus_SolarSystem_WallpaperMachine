using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Time;

namespace OrcusSolarSystemWallpaperMachine.Ipc;

/// <summary>
/// 화면이 보낸 메시지의 검증(§9.4.1): 오리진 → 크기 → 봉투 → 형식 허용 목록 → 페이로드(모르는 필드 거부) → 범위.
/// 화면은 신뢰하지 않는 입력으로 다룬다. 오류 코드는 로그의 사유 코드로 쓴다.
/// </summary>
public static partial class UiMessageParser
{
    public const int Protocol = 1;
    public const string Host = "app.orcussolarsystemwallpapermachine.example";
    public const int MaxBytes = 256 * 1024;

    private const int MaxBodies = 128, MaxRegions = 256, MaxSteps = 1000, MaxErrorLength = 500, MaxPanelHeight = 100_000;
    private static readonly double MinJd = 2440587.5 + (SimClock.MinUtc - DateTimeOffset.UnixEpoch).TotalDays;
    private static readonly double MaxJd = 2440587.5 + (SimClock.MaxUtc - DateTimeOffset.UnixEpoch).TotalDays;

    /// <summary>요청 구간이 표시 범위 밖으로 나갈 수 있는 여유 [일]. 범위 끝에서 앞쪽 구간을 함께 요청하기 때문이다.</summary>
    private const double RangeMarginDays = 40 * 365.25;

    private static readonly JsonSerializerOptions Strict = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        MaxDepth = 16,
    };

    private sealed record Envelope(int V, string Type, long Seq, long Ts, long? ReplyTo, JsonObject Payload);

    private sealed record Command(string Name, JsonObject Args);

    private sealed record NoArgs;

    private sealed record SetArgs(long UtcMs);

    private sealed record PlayArgs(double Rate);

    private sealed record StepArgs(string Unit, int Count);

    private sealed record BodyArgs(string BodyId);

    private sealed record PinArgs(bool Pinned);

    private sealed record LinkArgs(string LinkId);

    /// <param name="source">메시지를 보낸 문서의 주소(WebMessageReceived의 Source).</param>
    /// <param name="role">이 WebView에 정해 둔 역할.</param>
    public static Result<UiMessage> Parse(string source, string json, UiRole role = UiRole.Preview)
    {
        Result<UiMessage> message = Parse(source, json);
        return message.IsOk && !Allowed(role, message.Value) ? Reject("role") : message;
    }

    /// <summary>화면이 스스로 밝힌 역할은 믿지 않고, Host가 정한 역할과 같은지만 본다.</summary>
    private static bool Allowed(UiRole role, UiMessage message) => message switch
    {
        UiReady ready => ready.Role == NameOf(role),
        UiFirstFrame or UiHitRegions or UiRequestRange => role is UiRole.Preview or UiRole.Layer,
        UiSettingsPatch or TimeCommand => role is UiRole.Preview or UiRole.Settings,
        UiCamera => role == UiRole.Layer,
        PanelRequest => role == UiRole.Panel,
        SettingsRequest => role == UiRole.Settings,
        LinkOpen => role is UiRole.Panel or UiRole.Settings,
        UiErrorReport => true,
        _ => false,
    };

    internal static string NameOf(UiRole role) => role switch
    {
        UiRole.Layer => "layer",
        UiRole.Panel => "panel",
        UiRole.Settings => "settings",
        _ => "preview",
    };

    private static Result<UiMessage> Parse(string source, string json)
    {
        if (!Uri.TryCreate(source, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps || uri.Authority != Host || uri.UserInfo.Length > 0)
            return Reject("origin");
        if (json.Length > MaxBytes || Encoding.UTF8.GetByteCount(json) > MaxBytes)
            return Reject("size");
        try
        {
            if (JsonSerializer.Deserialize<Envelope>(json, Strict) is not { } envelope)
                return Reject("payload"); // 본문이 JSON null
            if (envelope.V != Protocol)
                return Reject("version");
            JsonObject payload = envelope.Payload;
            return envelope.Type switch
            {
                "ui.ready" => Checked<UiReady>(payload, m => m is { Dpr: > 0 and <= 16, Role: "preview" or "layer" or "panel" or "settings", Viewport: { W: >= 0, H: >= 0 } }),
                "ui.firstFrame" => Checked<UiFirstFrame>(payload, m => m.MsSinceNavigation >= 0),
                "ui.hitRegions.sync" => Checked<UiHitRegions>(payload, m => m.Regions.Count <= MaxRegions && m.Regions.All(r => r.R > 0)),
                "ui.settings.patch" => Checked<UiSettingsPatch>(payload, m => m.Patch.Count > 0),
                "ui.ephem.requestRange" => Checked<UiRequestRange>(payload, m =>
                    m.Bodies.Count is > 0 and <= MaxBodies && m.JdFrom <= m.JdTo && m.Priority is "interactive" or "background"
                    && m.JdFrom >= MinJd - RangeMarginDays && m.JdTo <= MaxJd + RangeMarginDays),
                "ui.error.report" => Checked<UiErrorReport>(payload, m => m.Message.Length <= MaxErrorLength && m.Code.Length <= 64),
                "ui.camera.changed" => Checked<UiCamera>(payload, m => m.InRange()),
                "ui.panel.resize" => Checked<PanelResize>(payload, m => m.HeightCssPx is >= 0 and <= MaxPanelHeight),
                "ui.command" => ParseCommand(payload.Deserialize<Command>(Strict)!),
                _ => Reject("type"),
            };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            return Reject("payload");
        }
    }

    private static Result<UiMessage> ParseCommand(Command command)
    {
        switch (command.Name)
        {
            case "time.set":
                long ms = command.Args.Deserialize<SetArgs>(Strict)!.UtcMs;
                return ms >= SimClock.MinUtc.ToUnixTimeMilliseconds() && ms <= SimClock.MaxUtc.ToUnixTimeMilliseconds()
                    ? new TimeSet(DateTimeOffset.FromUnixTimeMilliseconds(ms))
                    : Reject("range");
            case "time.play":
                double rate = command.Args.Deserialize<PlayArgs>(Strict)!.Rate;
                foreach (SimRate candidate in Enum.GetValues<SimRate>())
                {
                    if (SimClock.SecondsPerSecond(candidate) == Math.Abs(rate))
                        return new TimePlay(candidate, rate < 0);
                }

                return Reject("range");
            case "time.pause":
                command.Args.Deserialize<NoArgs>(Strict);
                return new TimePause();
            case "time.reset":
                command.Args.Deserialize<NoArgs>(Strict);
                return new TimeReset();
            case "time.step":
                StepArgs step = command.Args.Deserialize<StepArgs>(Strict)!;
                SimStep? unit = step.Unit switch
                {
                    "hour" => SimStep.Hour,
                    "day" => SimStep.Day,
                    "month" => SimStep.Month,
                    "year" => SimStep.Year,
                    _ => null,
                };
                return unit is { } u && Math.Abs((long)step.Count) <= MaxSteps ? new TimeStep(u, step.Count) : Reject("range");
            case "panel.close":
                command.Args.Deserialize<NoArgs>(Strict);
                return new PanelClose();
            case "panel.selectBody":
                return new PanelSelectBody(command.Args.Deserialize<BodyArgs>(Strict)!.BodyId);
            case "panel.pin":
                return new PanelPin(command.Args.Deserialize<PinArgs>(Strict)!.Pinned);
            case "link.open":
                string link = command.Args.Deserialize<LinkArgs>(Strict)!.LinkId;
                return LinkName().IsMatch(link) ? new LinkOpen(link) : Reject("range");
            case "settings.close":
                command.Args.Deserialize<NoArgs>(Strict);
                return new SettingsClose();
            case "settings.reset":
                command.Args.Deserialize<NoArgs>(Strict);
                return new SettingsReset();
            default:
                return Reject("command");
        }
    }

    private static Result<UiMessage> Checked<T>(JsonObject payload, Func<T, bool> valid) where T : UiMessage
    {
        T message = payload.Deserialize<T>(Strict)!;
        return valid(message) ? message : Reject("range");
    }

    [GeneratedRegex(@"\A[a-zA-Z0-9_.]{1,64}\z")]
    private static partial Regex LinkName();

    private static Error Reject(string code) => new(code, $"화면 메시지를 거부했습니다: {code}");
}
