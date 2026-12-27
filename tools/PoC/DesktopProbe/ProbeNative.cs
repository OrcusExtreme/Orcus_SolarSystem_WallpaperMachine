using System.Runtime.InteropServices;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace DesktopProbe;

/// <summary>상태를 바꾸는 Win32 호출. 이 도구에만 둔다.</summary>
internal static class ProbeNative
{
    internal const uint WsPopup = 0x80000000, WsChild = 0x40000000, WsDisabled = 0x08000000, WsClipChildren = 0x02000000;
    internal const uint WsExLayered = 0x00080000, WsExNoActivate = 0x08000000, WsExToolWindow = 0x00000080;
    internal const uint SwpNoActivate = 0x10, SwpShowWindow = 0x40, SwpHideWindow = 0x80, SwpNoMove = 0x2, SwpNoSize = 0x1, SwpNoZOrder = 0x4;
    internal const uint RdwInvalidate = 0x1, RdwErase = 0x4, RdwAllChildren = 0x80, RdwUpdateNow = 0x100;
    internal const uint RidevRemove = 0x1, RidevInputSink = 0x100;
    internal const int WmInput = 0xFF, WhMouseLl = 14;

    internal delegate nint LowLevelMouseProc(int code, nint message, nint data);

    [StructLayout(LayoutKind.Sequential)]
    internal struct RawInputDevice
    {
        public ushort UsagePage, Usage;
        public uint Flags;
        public nint Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct WindowPlacement
    {
        public int Length;
        public uint Flags, ShowCommand;
        public NativeMethods.Point Minimized, Maximized;
        public NativeMethods.Rect Normal;
    }

    /// <summary>RAWINPUTHEADER(24) + RAWMOUSE(24), x64.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 48)]
    internal struct RawMouseInput
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(24)] public ushort Flags;
        [FieldOffset(28)] public ushort ButtonFlags;
        [FieldOffset(36)] public int LastX;
        [FieldOffset(40)] public int LastY;
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
    internal static extern nint SendMessageTimeout(nint window, uint message, nint wParam, nint lParam, uint flags, uint timeout, out nint result);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    internal static extern nint SetWindowLongPtr(nint window, int index, nint value);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern nint SetParent(nint child, nint parent);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool IsWindow(nint window);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    internal static extern int MapWindowPoints(nint from, nint to, ref NativeMethods.Rect rect, uint points);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool RedrawWindow(nint window, nint rect, nint region, uint flags);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SystemParametersInfo(uint action, uint param, nint value, uint flags);

    [DllImport("user32.dll")]
    internal static extern nint GetDC(nint window);

    [DllImport("user32.dll")]
    internal static extern int ReleaseDC(nint window, nint dc);

    [DllImport("gdi32.dll")]
    internal static extern uint GetPixel(nint dc, int x, int y);

    /// <summary>숨은 창과 WS_DISABLED 창은 건너뛴다. 그래서 시험 창 대신 그 위나 아래의 창이 나온다.</summary>
    [DllImport("user32.dll")]
    internal static extern nint WindowFromPoint(NativeMethods.Point point);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetLayeredWindowAttributes(nint window, out uint key, out byte alpha, out uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetWindowPlacement(nint window, ref WindowPlacement placement);

    /// <summary>화면 합성이 한 번 끝날 때까지 기다린다.</summary>
    [DllImport("dwmapi.dll")]
    internal static extern int DwmFlush();

    [DllImport("user32.dll")]
    internal static extern nint GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool RegisterRawInputDevices([In] RawInputDevice[] devices, uint count, uint size);

    [DllImport("user32.dll")]
    internal static extern uint GetRawInputData(nint input, uint command, out RawMouseInput data, ref uint size, uint headerSize);

    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    internal static extern nint SetWindowsHookEx(int id, LowLevelMouseProc callback, nint module, uint thread);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool UnhookWindowsHookEx(nint hook);

    [DllImport("user32.dll")]
    internal static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW")]
    internal static extern nint GetModuleHandle(string? name);
}
