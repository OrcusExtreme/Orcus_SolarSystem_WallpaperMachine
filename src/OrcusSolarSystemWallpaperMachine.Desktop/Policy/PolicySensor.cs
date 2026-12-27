using System.Runtime.InteropServices;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Policy;

/// <summary>정책 신호의 출처. 자동 점검에서는 가짜로 바꾼다.</summary>
internal interface IPolicySensor : IDisposable
{
    /// <summary>사용자가 트레이에서 쉬게 했다.</summary>
    bool UserPaused { get; set; }

    /// <returns>신호가 바뀌었을 수 있으면 true.</returns>
    /// <param name="resumed">절전에서 깨어났다.</param>
    bool OnMessage(int message, nint wParam, nint lParam, out bool resumed);

    /// <param name="fullscreenMatters">설정 <c>policy.fullscreenSuspend</c>.</param>
    PolicySignals Read(bool fullscreenMatters);
}

/// <summary>
/// 정책 신호를 모은다. 알림으로 오는 것(잠금, 화면 꺼짐, 절전)은 <see cref="OnMessage"/>가 받고, 나머지는 <see cref="Read"/>할 때 읽는다.
/// 창을 가진 UI 스레드에서만 쓴다.
/// </summary>
internal sealed class PolicySensor : IPolicySensor
{
    private const int WmPowerBroadcast = 0x218, WmSessionChange = 0x2B1;
    private const int PowerSuspend = 0x4, PowerResumeAutomatic = 0x12, PowerSettingChange = 0x8013;
    private const int SessionLock = 0x7, SessionUnlock = 0x8;
    private const uint CloakedAttribute = 14;

    private readonly nint _window;
    private readonly DesktopNative.WinEventProc _foreground; // 훅이 살아 있는 동안 수거되지 않게 붙잡는다.
    private readonly nint _hook, _display;
    private readonly bool _session;
    private bool _suspended, _locked, _displayOff;

    /// <param name="window">알림을 받을 최상위 창.</param>
    /// <param name="foregroundChanged">포그라운드 창이 바뀌었을 때. 같은 스레드에서 부른다.</param>
    public PolicySensor(nint window, Action foregroundChanged)
    {
        _window = window;
        _session = DesktopNative.WTSRegisterSessionNotification(window, 0);
        _display = DesktopNative.RegisterPowerSettingNotification(window, DesktopNative.ConsoleDisplayState, 0);
        _foreground = (_, _, _, _, _, _, _) => foregroundChanged();
        _hook = DesktopNative.SetWinEventHook(DesktopNative.EventSystemForeground, DesktopNative.EventSystemForeground, 0, _foreground, 0, 0, 0);
    }

    public bool UserPaused { get; set; }

    public bool OnMessage(int message, nint wParam, nint lParam, out bool resumed)
    {
        resumed = false;
        switch (message, (int)wParam)
        {
            case (WmPowerBroadcast, PowerSuspend):
                _suspended = true;
                return true;
            case (WmPowerBroadcast, PowerResumeAutomatic):
                (_suspended, resumed) = (false, true);
                return true;
            case (WmPowerBroadcast, PowerSettingChange) when lParam != 0:
                var setting = Marshal.PtrToStructure<DesktopNative.PowerBroadcastSetting>(lParam);
                if (setting.Setting != DesktopNative.ConsoleDisplayState)
                    return false;
                _displayOff = setting.Data == 0;
                return true;
            case (WmSessionChange, SessionLock):
                _locked = true;
                return true;
            case (WmSessionChange, SessionUnlock):
                _locked = false;
                return true;
            default:
                return false;
        }
    }

    public PolicySignals Read(bool fullscreenMatters)
    {
        bool known = NativeMethods.GetSystemPowerStatus(out NativeMethods.SystemPowerStatus power);
        return new PolicySignals(
            _suspended, _locked, _displayOff,
            fullscreenMatters && FullscreenDetector.IsFullscreen(
                NativeMethods.SHQueryUserNotificationState(out int state) >= 0 ? state : null, ReadForeground(),
                [.. DesktopInspector.ReadMonitors().Select(m => m.Bounds)]),
            UserPaused,
            NativeMethods.GetSystemMetrics(DesktopNative.SmRemoteSession) != 0,
            EnergySaver: known && power.SystemStatusFlag == 1,
            OnBattery: known && power.AcLineStatus == 0); // 1 = 전원, 255 = 알 수 없음
    }

    private static ForegroundWindow? ReadForeground()
    {
        nint window = DesktopNative.GetForegroundWindow();
        if (window == 0 || !NativeMethods.GetWindowRect(window, out NativeMethods.Rect rect))
            return null;
        _ = NativeMethods.GetWindowThreadProcessId(window, out int process);
        bool cloaked = DesktopNative.DwmGetWindowAttribute(window, CloakedAttribute, out int value, sizeof(int)) >= 0 && value != 0;
        const uint minimized = 0x20000000; // WS_MINIMIZE
        return new ForegroundWindow(
            DesktopInspector.ClassOf(window), rect.ToPixelRect(), cloaked,
            ((uint)NativeMethods.GetWindowLongPtr(window, NativeMethods.GwlStyle) & minimized) != 0, process == Environment.ProcessId);
    }

    public void Dispose()
    {
        if (_hook != 0)
            DesktopNative.UnhookWinEvent(_hook);
        if (_display != 0)
            DesktopNative.UnregisterPowerSettingNotification(_display);
        if (_session)
            DesktopNative.WTSUnRegisterSessionNotification(_window);
    }
}
