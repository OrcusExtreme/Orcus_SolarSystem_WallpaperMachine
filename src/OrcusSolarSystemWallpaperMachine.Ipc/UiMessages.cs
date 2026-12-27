using System.Text.Json.Nodes;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Time;

namespace OrcusSolarSystemWallpaperMachine.Ipc;

/// <summary>WebView마다 Host가 정해 둔 역할. 역할에 없는 메시지는 받지 않는다.</summary>
public enum UiRole
{
    /// <summary>독립 창 미리보기. 조작 막대가 있어 설정과 시각을 바꿀 수 있다.</summary>
    Preview,

    /// <summary>바탕화면 레이어. 입력을 받지 않으므로 상태를 바꾸는 요청도 하지 않는다.</summary>
    Layer,

    /// <summary>상세 패널 창.</summary>
    Panel,

    /// <summary>설정 창. 설정과 시각을 바꿀 수 있다.</summary>
    Settings,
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

public sealed record PanelPin(bool Pinned) : PanelRequest;

/// <summary>외부 링크를 열어 달라. 화면은 주소가 아니라 이름만 안다.</summary>
public sealed record LinkOpen(string LinkId) : UiMessage;

/// <summary>설정 창이 Host에 부탁하는 일.</summary>
public abstract record SettingsRequest : UiMessage;

public sealed record SettingsClose : SettingsRequest;

/// <summary>모든 설정을 기본값으로 되돌린다.</summary>
public sealed record SettingsReset : SettingsRequest;

/// <summary>저장하는 시점. 이동은 표시 반경에 대한 비율이다. 설정 <c>view.camera</c>와 같은 모양이다.</summary>
public sealed record UiCamera(double Zoom, double X, double Y) : UiMessage
{
    public const double MinZoom = 0.5, MaxZoom = 1000, MaxOffset = 2000;

    public static UiCamera Home { get; } = new(1, 0, 0);

    /// <summary>휠 한 칸(120)의 배율. 미리보기의 휠과 같은 빠르기다.</summary>
    public static double WheelFactor(int delta) => Math.Exp(delta / 120.0 * 0.22);

    /// <summary>확대율과 슬라이더(0~1). 범위가 넓어 로그로 나눈다. 화면의 camera.js와 같은 식이다.</summary>
    public static double ZoomAt(double slider) => MinZoom * Math.Pow(MaxZoom / MinZoom, Math.Clamp(slider, 0, 1));

    // 속성으로 두면 화면에 보내는 JSON에 섞인다.
    public double ToSlider() => Math.Log(Zoom / MinZoom) / Math.Log(MaxZoom / MinZoom);

    /// <summary>화면 가운데가 보는 곳을 그대로 두고 확대율만 바꾼다.</summary>
    public UiCamera WithZoom(double zoom)
    {
        double next = Math.Clamp(zoom, MinZoom, MaxZoom), k = next / Zoom;
        return new UiCamera(next, Math.Clamp(X * k, -MaxOffset, MaxOffset), Math.Clamp(Y * k, -MaxOffset, MaxOffset));
    }

    public bool InRange() => Zoom is >= MinZoom and <= MaxZoom && Math.Abs(X) <= MaxOffset && Math.Abs(Y) <= MaxOffset;
}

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

/// <param name="FpsCap">설정보다 낮춰야 하면 그 값. 제한이 없으면 null.</param>
/// <param name="ReducedMotion">전환 효과를 끈다.</param>
public sealed record UiPolicy(int? FpsCap, bool ReducedMotion);

/// <summary>설정 창에 보일 상태. 값은 <c>host.app.status</c> 계약을 따른다.</summary>
public sealed record UiAppStatus(string Version, string Status, string Hotkey, string Autostart);

public enum UiPointerKind
{
    /// <summary>고리만 보여 준다.</summary>
    Hover,
    Tooltip,
    Press,
    Leave,
}
