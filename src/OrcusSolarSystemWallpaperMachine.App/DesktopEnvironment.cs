using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using OrcusSolarSystemWallpaperMachine.Desktop;
using OrcusSolarSystemWallpaperMachine.Desktop.Binding;
using OrcusSolarSystemWallpaperMachine.Desktop.Guard;
using OrcusSolarSystemWallpaperMachine.Desktop.Icons;
using OrcusSolarSystemWallpaperMachine.Desktop.Input;
using OrcusSolarSystemWallpaperMachine.Desktop.Policy;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace OrcusSolarSystemWallpaperMachine.App;

/// <summary>앱이 Windows와 바탕화면에 묻고 시키는 일 전부. 자동 점검에서는 화면 밖의 가짜 바탕화면으로 바꾼다.</summary>
internal interface IDesktopEnvironment
{
    IDesktopShell Shell { get; }

    IIconSource Icons { get; }

    ICursorProbe Cursor { get; }

    /// <summary>이보다 움직이면 끌기로 본다 [물리 px].</summary>
    int DragDistance { get; }

    IReadOnlyList<MonitorSnapshot> Monitors();

    TaskbarInfo? Taskbar();

    PixelPoint CursorAt();

    /// <summary>사용자가 마지막으로 입력한 뒤 지난 시간.</summary>
    TimeSpan Idle();

    /// <param name="backend">설정 <c>interaction.inputBackend</c>.</param>
    IMouseSource CreateMouse(string backend, PointerQueue queue);

    IPolicySensor CreateSensor(nint window, Action foregroundChanged);

    /// <summary>상세 패널, 설정 창, 시점 조절 모드에 키보드를 준다. Windows가 거절할 수 있다.</summary>
    void Activate(nint window);

    /// <summary>전역 단축키를 등록한다. 누르면 <paramref name="window"/>에 WM_HOTKEY가 온다.</summary>
    /// <returns>다른 프로그램이 쓰고 있으면 false.</returns>
    bool RegisterHotkey(nint window, Hotkey hotkey);

    void UnregisterHotkey(nint window);

    /// <summary>Windows를 시작할 때 실행할 프로그램의 목록.</summary>
    IRunKey RunKey { get; }

    /// <summary>검사를 통과한 https 주소를 기본 브라우저로 연다.</summary>
    bool OpenExternal(Uri address);
}

/// <summary>실제 바탕화면.</summary>
internal sealed class WindowsDesktop : IDesktopEnvironment
{
    private const int HotkeyId = 1;

    public IDesktopShell Shell { get; } = new Win32DesktopShell();

    public IIconSource Icons { get; } = new ShellIconSource();

    public ICursorProbe Cursor { get; } = new Win32CursorProbe();

    public int DragDistance => Math.Max(4, NativeMethods.GetSystemMetrics(DesktopNative.SmCxDrag));

    public IReadOnlyList<MonitorSnapshot> Monitors() => DesktopInspector.ReadMonitors();

    public TaskbarInfo? Taskbar() => DesktopInspector.ReadTaskbar();

    public PixelPoint CursorAt() => DesktopNative.GetCursorPos(out NativeMethods.Point at) ? new PixelPoint(at.X, at.Y) : default;

    public TimeSpan Idle()
    {
        var info = new DesktopNative.LastInputInfo { Size = (uint)Marshal.SizeOf<DesktopNative.LastInputInfo>() };
        // 32비트 시각은 49.7일마다 처음으로 돌아가므로 부호 없는 뺄셈으로 잰다.
        return DesktopNative.GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.Tick)) : TimeSpan.Zero;
    }

    public IMouseSource CreateMouse(string backend, PointerQueue queue) =>
        backend == "llhook" ? new LowLevelHookSource(queue, TimeProvider.System) : new RawInputSource(queue, TimeProvider.System);

    public IPolicySensor CreateSensor(nint window, Action foregroundChanged) => new PolicySensor(window, foregroundChanged);

    public void Activate(nint window) => DesktopNative.SetForegroundWindow(window);

    public bool RegisterHotkey(nint window, Hotkey hotkey) => DesktopNative.RegisterHotKey(window, HotkeyId, hotkey.Modifiers, hotkey.Key);

    public void UnregisterHotkey(nint window) => DesktopNative.UnregisterHotKey(window, HotkeyId);

    public IRunKey RunKey { get; } = new RegistryRunKey();

    /// <summary>주소를 실행 파일 자리에 그대로 넘긴다. 명령줄을 거치지 않으므로 인수로 갈라질 일이 없다.</summary>
    public bool OpenExternal(Uri address)
    {
        try
        {
            using var browser = Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            return false;
        }
    }
}
