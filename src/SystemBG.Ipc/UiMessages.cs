using System.Text.Json.Nodes;
using SystemBG.Ephemeris.Time;

namespace SystemBG.Ipc;

/// <summary>WebView마다 Host가 정해 둔 역할. 역할에 없는 메시지는 받지 않는다.</summary>
public enum UiRole
{
    /// <summary>독립 창 미리보기. 조작 막대가 있어 설정과 시각을 바꿀 수 있다.</summary>
    Preview,

    /// <summary>바탕화면 레이어. 입력을 받지 않으므로 상태를 바꾸는 요청도 하지 않는다.</summary>
    Layer,

    /// <summary>상세 패널 창.</summary>
    Panel,
}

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

/// <summary>상세 패널이 Host에 부탁하는 일.</summary>
public abstract record PanelRequest : UiMessage;

public sealed record PanelClose : PanelRequest;

public sealed record PanelSelectBody(string BodyId) : PanelRequest;

public sealed record PanelResize(double HeightCssPx) : PanelRequest;

/// <summary><c>ui.command</c>의 시간 제어 명령.</summary>
public abstract record TimeCommand : UiMessage;

public sealed record TimeSet(DateTimeOffset Utc) : TimeCommand;

public sealed record TimePlay(SimRate Rate, bool Backward) : TimeCommand;

public sealed record TimePause : TimeCommand;

public sealed record TimeReset : TimeCommand;

public sealed record TimeStep(SimStep Unit, int Count) : TimeCommand;

/// <summary>레이어의 왼쪽 위에서 잰 물리 픽셀.</summary>
public readonly record struct UiRect(int X, int Y, int W, int H);

/// <summary>바탕화면 배치.</summary>
/// <param name="SafeZonePx">태양계를 맞출 영역.</param>
/// <param name="WorkAreaPx">이름과 툴팁을 둘 수 있는 영역.</param>
/// <param name="IconRectsPx">가리지 않을 아이콘 자리.</param>
public sealed record UiLayout(string MonitorId, UiRect SafeZonePx, UiRect WorkAreaPx, IReadOnlyList<UiRect> IconRectsPx);

public enum UiPointerKind
{
    /// <summary>고리만 보여 준다.</summary>
    Hover,
    Tooltip,
    Press,
    Leave,
}
