using System.Runtime.InteropServices;
using SystemBG.Desktop;
using SystemBG.Desktop.Binding;
using SystemBG.Desktop.Icons;
using SystemBG.Desktop.Input;
using SystemBG.Desktop.Policy;
using SystemBG.Host.Desktop;

namespace SystemBG.App;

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

    /// <summary>상세 패널에 키보드를 준다. Windows가 거절할 수 있다.</summary>
    void Activate(nint window);
}

/// <summary>실제 바탕화면.</summary>
internal sealed class WindowsDesktop : IDesktopEnvironment
{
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
}
