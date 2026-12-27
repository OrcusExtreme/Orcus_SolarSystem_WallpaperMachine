using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Policy;

/// <summary>쉬어야 하는 이유. 위에 있을수록 먼저다(§8.2).</summary>
internal enum PolicyState
{
    SystemSuspended,
    SessionLocked,
    DisplayOff,
    Fullscreen,
    UserPaused,
    RemoteSession,

    /// <summary>쉴 이유가 없다.</summary>
    Active,
}

internal sealed record PolicySignals(
    bool SystemSuspended = false, bool SessionLocked = false, bool DisplayOff = false, bool Fullscreen = false, bool UserPaused = false,
    bool RemoteSession = false, bool EnergySaver = false, bool OnBattery = false)
{
    /// <summary>절전 모드에서 그리는 횟수. 이때는 전환 효과도 끈다(§8.2).</summary>
    public const int SaverFps = 15;

    /// <param name="batteryFpsCap">설정 <c>policy.batteryFpsCap</c>.</param>
    /// <returns>설정보다 낮춰야 하는 초당 횟수. 전원에 꽂혀 있으면 null.</returns>
    public int? FpsCap(int batteryFpsCap) => EnergySaver ? SaverFps : OnBattery ? batteryFpsCap : null;
}

/// <param name="Input">전역 입력을 등록해도 된다.</param>
/// <param name="Render">화면을 그려도 된다.</param>
/// <param name="Fetch">위치 자료를 받아도 된다.</param>
/// <param name="KeepImage">쉬는 동안에도 바탕화면이 보일 수 있어 마지막 화면을 남긴다.</param>
/// <param name="ReleaseGpu">게임이 쓸 수 있게 그래픽 메모리를 돌려준다.</param>
/// <param name="DeepSleep">오래 쉬었으므로 화면 프로세스까지 끝낸다.</param>
internal sealed record PolicyDecision(PolicyState State, bool Input, bool Render, bool Fetch, bool KeepImage, bool ReleaseGpu, bool DeepSleep = false);

/// <summary>신호를 모아 지금 할 일을 정한다. 쉴 때는 바로 쉬고, 깨어날 때는 전체 화면이 잠깐 풀린 것인지 3초 지켜본다.</summary>
internal sealed class PolicyEngine
{
    public static readonly TimeSpan FullscreenLinger = TimeSpan.FromSeconds(3);

    private TimeSpan? _fullscreenLeftAt, _restingSince;
    private bool _fullscreen;

    public PolicyDecision Current { get; private set; } = Decide(PolicyState.Active, new PolicySignals());

    /// <param name="now">단조 시각.</param>
    /// <param name="deepSleepAfter">이만큼 쉬면 화면 프로세스까지 끝낸다. 0이면 끝내지 않는다. 쉬는 이유가 도중에 바뀌어도 이어서 잰다.</param>
    /// <returns>결정이 바뀌었으면 true.</returns>
    public bool Update(PolicySignals signals, TimeSpan now, TimeSpan deepSleepAfter = default)
    {
        if (signals.Fullscreen)
            (_fullscreen, _fullscreenLeftAt) = (true, null);
        else if (_fullscreen)
        {
            _fullscreenLeftAt ??= now;
            if (now - _fullscreenLeftAt >= FullscreenLinger)
                (_fullscreen, _fullscreenLeftAt) = (false, null);
        }

        PolicyState state = signals switch
        {
            { SystemSuspended: true } => PolicyState.SystemSuspended,
            { SessionLocked: true } => PolicyState.SessionLocked,
            { DisplayOff: true } => PolicyState.DisplayOff,
            _ when _fullscreen => PolicyState.Fullscreen,
            { UserPaused: true } => PolicyState.UserPaused,
            { RemoteSession: true } => PolicyState.RemoteSession,
            _ => PolicyState.Active,
        };
        PolicyDecision next = Decide(state, signals);
        _restingSince = next.Render ? null : _restingSince ?? now;
        if (deepSleepAfter > TimeSpan.Zero && now - _restingSince >= deepSleepAfter)
            next = next with { DeepSleep = true };
        if (next == Current)
            return false;
        Current = next;
        return true;
    }

    private static PolicyDecision Decide(PolicyState state, PolicySignals signals)
    {
        bool active = state == PolicyState.Active;
        return new PolicyDecision(
            state, Input: active, Render: active,
            Fetch: !signals.EnergySaver && state is PolicyState.Active or PolicyState.DisplayOff or PolicyState.SessionLocked or PolicyState.RemoteSession,
            KeepImage: state is PolicyState.UserPaused or PolicyState.RemoteSession,
            ReleaseGpu: state == PolicyState.Fullscreen);
    }
}

/// <summary>포그라운드 창의 관찰 결과. 창 제목과 프로세스 이름은 담지 않는다.</summary>
internal sealed record ForegroundWindow(string Class, PixelRect Bounds, bool Cloaked, bool Minimized, bool Own);

/// <summary>전체 화면 앱이 있는가(§4.10.2). 독점 전체 화면은 셸이, 테두리 없는 전체 화면은 창 크기가 알려 준다.</summary>
internal static class FullscreenDetector
{
    private static readonly HashSet<string> ShellClasses =
    [
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "XamlExplorerHostIslandWindow", "MultitaskingViewFrame",
        "ForegroundStaging", "Windows.UI.Core.CoreWindow", "TaskListThumbnailWnd",
    ];

    /// <param name="notificationState">SHQueryUserNotificationState의 값. 읽지 못하면 null.</param>
    public static bool IsFullscreen(int? notificationState, ForegroundWindow? foreground, IReadOnlyList<PixelRect> monitors)
    {
        // 2 = 전체 화면 앱, 3 = 독점 D3D, 4 = 프레젠테이션
        if (notificationState is 2 or 3 or 4)
            return true;
        return foreground is { Own: false, Cloaked: false, Minimized: false } window && !ShellClasses.Contains(window.Class)
            && monitors.Any(window.Bounds.Contains);
    }
}
