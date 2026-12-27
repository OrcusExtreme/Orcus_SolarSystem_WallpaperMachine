using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace DesktopProbe;

/// <summary>전역 마우스 이벤트의 수와 처리 시간만 잰다. 좌표와 대상 창은 기록하지 않는다(계획서 §4.3).</summary>
internal sealed class InputProbe(ProbeOptions options) : NativeWindow
{
    private readonly LatencyHistogram _latency = new();
    private long _moves, _buttonsDown, _buttonsUp;
    private ProbeNative.LowLevelMouseProc? _callback; // 훅이 살아 있는 동안 수거되지 않게 붙잡는다.
    private nint _hook;
    private bool _registered;
    private int _ticks;

    public void Run()
    {
        using var session = new ProbeSession(options.Seconds);
        using var process = Process.GetCurrentProcess();
        long start = Stopwatch.GetTimestamp();
        TimeSpan cpu = process.TotalProcessorTime;
        session.Run(Start, options.ForceGc ? CollectEverySecond : null, Stop);

        process.Refresh();
        double percent = (process.TotalProcessorTime - cpu) / Stopwatch.GetElapsedTime(start) / Environment.ProcessorCount * 100;
        Console.WriteLine($"백엔드 {options.Backend}: 이동 {_moves}, 버튼 누름 {_buttonsDown}, 버튼 뗌 {_buttonsUp}");
        Console.WriteLine($"처리 시간: {_latency}");
        Console.WriteLine($"CPU: 전체의 {percent:F2}% (콘솔과 타이머 포함)");
    }

    private void Start()
    {
        if (options.Backend == InputBackend.LowLevelHook)
        {
            _callback = OnHook;
            _hook = ProbeNative.SetWindowsHookEx(ProbeNative.WhMouseLl, _callback, ProbeNative.GetModuleHandle(null), 0);
            if (_hook == 0)
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "SetWindowsHookEx 실패");
            return;
        }

        const nint messageOnly = -3; // HWND_MESSAGE
        CreateHandle(new CreateParams { Parent = messageOnly });
        if (!Register(ProbeNative.RidevInputSink, Handle))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "RegisterRawInputDevices 실패");
        _registered = true;
    }

    private void Stop()
    {
        if (_hook != 0)
            Console.WriteLine($"훅 해제: {(ProbeNative.UnhookWindowsHookEx(_hook) ? "성공" : "실패(이미 제거됨)")}");
        _hook = 0;
        if (_registered)
            Console.WriteLine($"Raw Input 해제: {(Register(ProbeNative.RidevRemove, 0) ? "성공" : "실패")}");
        _registered = false;
        if (Handle != 0)
            DestroyHandle();
    }

    private static bool Register(uint flags, nint target) => ProbeNative.RegisterRawInputDevices(
        [new ProbeNative.RawInputDevice { UsagePage = 1, Usage = 2, Flags = flags, Target = target }], 1,
        (uint)Marshal.SizeOf<ProbeNative.RawInputDevice>());

    private void CollectEverySecond()
    {
        if (++_ticks % 20 == 0)
            GC.Collect(2, GCCollectionMode.Forced, blocking: true);
    }

    private nint OnHook(int code, nint message, nint data)
    {
        long start = Stopwatch.GetTimestamp();
        if (code == 0)
        {
            switch ((int)message)
            {
                case 0x200:
                    _moves++;
                    break;
                case 0x201 or 0x204 or 0x207:
                    _buttonsDown++;
                    break;
                case 0x202 or 0x205 or 0x208:
                    _buttonsUp++;
                    break;
            }
        }
        _latency.Add(start);
        return ProbeNative.CallNextHookEx(_hook, code, message, data);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == ProbeNative.WmInput)
        {
            long start = Stopwatch.GetTimestamp();
            uint size = (uint)Marshal.SizeOf<ProbeNative.RawMouseInput>();
            const uint ridInput = 0x10000003, headerSize = 24;
            if (ProbeNative.GetRawInputData(m.LParam, ridInput, out ProbeNative.RawMouseInput data, ref size, headerSize) != uint.MaxValue && data.Type == 0)
            {
                if ((data.ButtonFlags & 0x15) != 0)
                    _buttonsDown++;
                if ((data.ButtonFlags & 0x2A) != 0)
                    _buttonsUp++;
                if (data.LastX != 0 || data.LastY != 0)
                    _moves++;
            }
            _latency.Add(start);
        }
        base.WndProc(ref m);
    }
}

/// <summary>전체 화면 신호와 절전 모드 상태를 0.25초마다 읽어 바뀔 때만 출력한다(V-13, V-18).</summary>
internal static class PolicyProbe
{
    public static void Run(int seconds)
    {
        IReadOnlyList<MonitorSnapshot> monitors = DesktopInspector.ReadMonitors();
        string previous = "";
        int ticks = 0;
        using var session = new ProbeSession(seconds);
        session.Run(() => { }, () =>
        {
            if (++ticks % 5 != 0)
                return;
            int hr = NativeMethods.SHQueryUserNotificationState(out int state);
            nint foreground = ProbeNative.GetForegroundWindow();
            bool covers = NativeMethods.GetWindowRect(foreground, out NativeMethods.Rect rect)
                && monitors.Any(m => rect.ToPixelRect().Contains(m.Bounds));
            string saver = NativeMethods.GetSystemPowerStatus(out NativeMethods.SystemPowerStatus power) ? $"{power.SystemStatusFlag == 1}" : "읽기 실패";
            string line = $"QUNS={(hr >= 0 ? state : HResults.Describe(hr))}, 포그라운드가 모니터를 덮음={covers}, 절전 모드={saver}";
            if (line == previous)
                return;
            previous = line;
            Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {line}");
        }, () => { });
    }
}
