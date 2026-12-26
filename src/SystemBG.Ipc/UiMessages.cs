using System.Text.Json.Nodes;
using SystemBG.Ephemeris.Time;

namespace SystemBG.Ipc;

/// <summary>검증을 통과한 화면 → Host 메시지.</summary>
public abstract record UiMessage;

public sealed record ViewportSize(double W, double H);

public sealed record UiReady(
    int Protocol, string Role, bool Webgl2, int MaxTextureSize, double Dpr, ViewportSize Viewport, string UiBuild) : UiMessage;

public sealed record UiFirstFrame(double MsSinceNavigation) : UiMessage;

/// <summary>창 클라이언트 기준 물리 픽셀.</summary>
public sealed record HitRegion(string Id, double Cx, double Cy, double R, int Z);

public sealed record TooltipSize(double W, double H);

public sealed record UiHitRegions(string MonitorId, int Epoch, IReadOnlyList<HitRegion> Regions, TooltipSize TooltipSizePx) : UiMessage;

public sealed record UiSettingsPatch(JsonObject Patch) : UiMessage;

public sealed record UiRequestRange(IReadOnlyList<string> Bodies, double JdFrom, double JdTo, string Priority) : UiMessage;

public sealed record UiErrorReport(string Code, string Message, string? StackHash, bool Fatal) : UiMessage;

/// <summary><c>ui.command</c>의 시간 제어 명령.</summary>
public abstract record TimeCommand : UiMessage;

public sealed record TimeSet(DateTimeOffset Utc) : TimeCommand;

public sealed record TimePlay(SimRate Rate, bool Backward) : TimeCommand;

public sealed record TimePause : TimeCommand;

public sealed record TimeReset : TimeCommand;

public sealed record TimeStep(SimStep Unit, int Count) : TimeCommand;
