using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Input;

/// <summary>전역 마우스 입력을 보기만 하는 통로. 막거나 바꾸지 않는다.</summary>
internal interface IMouseSource : IDisposable
{
    /// <exception cref="Win32Exception">등록하지 못했다.</exception>
    void Start();
}

/// <summary>입력을 받는 전용 스레드. 메시지를 받아야 하므로 자기 메시지 루프를 돌린다.</summary>
internal abstract class MouseThread(string name) : IMouseSource
{
    private Thread? _thread;
    private ApplicationContext? _loop;
    private Control? _invoker;

    public void Start()
    {
        var started = new TaskCompletionSource();
        _thread = new Thread(() =>
        {
            try
            {
                _loop = new ApplicationContext();
                _invoker = new Control();
                _ = _invoker.Handle;
                Register();
                started.SetResult();
                Application.Run(_loop);
            }
            catch (Exception ex) when (started.TrySetException(ex))
            {
                // Start를 부른 쪽이 받는다.
            }
            finally
            {
                Unregister();
                _invoker?.Dispose();
            }
        })
        { IsBackground = true, Name = name, Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        started.Task.GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        try
        {
            _invoker?.BeginInvoke(() => _loop?.ExitThread());
        }
        catch (InvalidOperationException)
        {
            // 시작하지 못했거나 이미 끝난 스레드.
        }

        _thread?.Join(2000);
    }

    /// <summary>입력 스레드에서 부른다.</summary>
    protected abstract void Register();

    protected abstract void Unregister();
}

/// <summary>
/// Raw Input(기본). 메시지 전용 창에 WM_INPUT만 받으므로 처리가 늦어도 시스템 입력이 밀리지 않는다(V-06).
/// </summary>
internal sealed class RawInputSource(PointerQueue queue, TimeProvider time) : MouseThread("input-raw")
{
    private readonly Window _window = new(queue, time);
    private bool _registered;

    protected override void Register()
    {
        const nint messageOnly = -3; // HWND_MESSAGE
        _window.CreateHandle(new CreateParams { Parent = messageOnly });
        if (!Apply(DesktopNative.RidevInputSink, _window.Handle))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "RegisterRawInputDevices");
        _registered = true;
    }

    protected override void Unregister()
    {
        if (_registered)
            Apply(DesktopNative.RidevRemove, 0);
        _registered = false;
        _window.DestroyHandle();
    }

    private static bool Apply(uint flags, nint target) => DesktopNative.RegisterRawInputDevices(
        [new DesktopNative.RawInputDevice { UsagePage = 1, Usage = 2, Flags = flags, Target = target }], 1,
        (uint)Marshal.SizeOf<DesktopNative.RawInputDevice>());

    private sealed class Window(PointerQueue queue, TimeProvider time) : NativeWindow
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == DesktopNative.WmInput)
            {
                uint size = (uint)Marshal.SizeOf<DesktopNative.RawMouseInput>();
                const uint ridInput = 0x10000003, headerSize = 24;
                if (DesktopNative.GetRawInputData(m.LParam, ridInput, out DesktopNative.RawMouseInput data, ref size, headerSize) != uint.MaxValue
                    && data.Type == 0 && DesktopNative.GetCursorPos(out NativeMethods.Point at))
                {
                    var point = new PixelPoint(at.X, at.Y);
                    if ((data.ButtonFlags & (RawMouse.AnyButton | RawMouse.Wheel)) == 0)
                    {
                        queue.Add(new PointerEvent(PointerEventKind.Move, PointerButtons.None, point, time.Milliseconds()));
                    }
                    else
                    {
                        bool swapped = NativeMethods.GetSystemMetrics(NativeMethods.SmSwapButton) != 0;
                        foreach (PointerEvent e in RawMouse.Decode(data.ButtonFlags, data.ButtonData, swapped, point, time.Milliseconds()))
                            queue.Add(e);
                    }
                }
            }

            base.WndProc(ref m); // WM_INPUT은 기본 처리까지 불러야 시스템이 버퍼를 정리한다.
        }
    }
}

/// <summary>RAWMOUSE의 단추와 휠 해석.</summary>
internal static class RawMouse
{
    /// <summary>단추 변화 비트. 휠은 들지 않는다.</summary>
    public const ushort AnyButton = 0x3FF;

    /// <summary>RI_MOUSE_WHEEL. 가로 휠(0x800)은 쓰지 않는다.</summary>
    public const ushort Wheel = 0x400;

    private static readonly (ushort Down, ushort Up, PointerButtons Button)[] Flags =
    [
        (0x001, 0x002, PointerButtons.Left), (0x004, 0x008, PointerButtons.Right), (0x010, 0x020, PointerButtons.Middle),
        (0x040, 0x080, PointerButtons.Extra), (0x100, 0x200, PointerButtons.Extra),
    ];

    /// <param name="swapped">Raw Input은 물리 단추를 알려 주므로, 좌우를 바꾼 사용자에게는 뜻을 바꿔 준다.</param>
    /// <param name="data">휠을 돌린 양. 휠 비트가 있을 때만 뜻이 있다.</param>
    /// <returns>단추 변화와 휠. 없으면 비어 있다.</returns>
    public static IEnumerable<PointerEvent> Decode(ushort flags, ushort data, bool swapped, PixelPoint at, long time)
    {
        foreach ((ushort down, ushort up, PointerButtons physical) in Flags)
        {
            if ((flags & (down | up)) == 0)
                continue;
            PointerButtons button = (physical, swapped) switch
            {
                (PointerButtons.Left, true) => PointerButtons.Right,
                (PointerButtons.Right, true) => PointerButtons.Left,
                _ => physical,
            };
            if ((flags & down) != 0)
                yield return new PointerEvent(PointerEventKind.Down, button, at, time);
            if ((flags & up) != 0)
                yield return new PointerEvent(PointerEventKind.Up, button, at, time);
        }

        if ((flags & Wheel) != 0)
            yield return new PointerEvent(PointerEventKind.Wheel, PointerButtons.None, at, time, (short)data);
    }
}

internal static class MonotonicClock
{
    /// <summary>입력 이벤트와 상태 머신이 함께 쓰는 단조 시각.</summary>
    public static long Milliseconds(this TimeProvider time) => time.GetTimestamp() * 1000 / time.TimestampFrequency;
}

/// <summary>
/// 저수준 마우스 훅(예비). 설정으로 고를 때만 쓴다. 콜백이 끝나야 시스템이 다음 입력을 처리하므로 줄에 넣기만 하고 바로 돌아온다(V-07).
/// </summary>
internal sealed class LowLevelHookSource(PointerQueue queue, TimeProvider time) : MouseThread("input-hook")
{
    private DesktopNative.LowLevelMouseProc? _callback; // 훅이 살아 있는 동안 수거되지 않게 붙잡는다.
    private nint _hook;

    protected override void Register()
    {
        _callback = OnHook;
        _hook = DesktopNative.SetWindowsHookEx(DesktopNative.WhMouseLl, _callback, DesktopNative.GetModuleHandle(null), 0);
        if (_hook == 0)
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "SetWindowsHookEx");
    }

    protected override void Unregister()
    {
        if (_hook != 0)
            DesktopNative.UnhookWindowsHookEx(_hook);
        _hook = 0;
    }

    private nint OnHook(int code, nint message, nint data)
    {
        if (code == 0 && Decode((int)message) is { } kind)
        {
            DesktopNative.LowLevelMouse mouse = Marshal.PtrToStructure<DesktopNative.LowLevelMouse>(data);
            int delta = kind.Kind == PointerEventKind.Wheel ? WheelDelta(mouse.Data) : 0;
            queue.Add(new PointerEvent(kind.Kind, kind.Button, new PixelPoint(mouse.At.X, mouse.At.Y), time.Milliseconds(), delta));
        }

        return DesktopNative.CallNextHookEx(_hook, code, message, data);
    }

    /// <summary>MSLLHOOKSTRUCT.mouseData의 위쪽 16비트가 돌린 양이다.</summary>
    internal static int WheelDelta(uint data) => (short)(data >> 16);

    /// <summary>훅의 단추는 이미 좌우 교환이 적용된 값이다.</summary>
    internal static (PointerEventKind Kind, PointerButtons Button)? Decode(int message) => message switch
    {
        0x200 => (PointerEventKind.Move, PointerButtons.None),
        0x201 => (PointerEventKind.Down, PointerButtons.Left),
        0x202 => (PointerEventKind.Up, PointerButtons.Left),
        0x204 => (PointerEventKind.Down, PointerButtons.Right),
        0x205 => (PointerEventKind.Up, PointerButtons.Right),
        0x207 => (PointerEventKind.Down, PointerButtons.Middle),
        0x208 => (PointerEventKind.Up, PointerButtons.Middle),
        0x20A => (PointerEventKind.Wheel, PointerButtons.None),
        0x20B => (PointerEventKind.Down, PointerButtons.Extra),
        0x20C => (PointerEventKind.Up, PointerButtons.Extra),
        _ => null,
    };
}
