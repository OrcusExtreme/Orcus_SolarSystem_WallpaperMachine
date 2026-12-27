using System.Runtime.InteropServices;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace OrcusSolarSystemWallpaperMachine.Desktop;

/// <summary>상태를 바꾸는 Win32 호출. 읽기 전용 호출은 <see cref="NativeMethods"/>에 있다.</summary>
internal static class DesktopNative
{
    internal const uint WsPopup = 0x80000000, WsChild = 0x40000000, WsDisabled = 0x08000000, WsClipChildren = 0x02000000;
    internal const uint WsExLayered = 0x00080000, WsExNoActivate = 0x08000000, WsExToolWindow = 0x00000080, WsExTopmost = 0x00000008;
    internal const uint SwpNoSize = 0x1, SwpNoMove = 0x2, SwpNoZOrder = 0x4, SwpNoActivate = 0x10, SwpShowWindow = 0x40, SwpHideWindow = 0x80;
    /// <summary>SetWindowPos의 순서 자리. 바탕화면(Progman)은 셸 창이라 이보다도 아래에 있다.</summary>
    internal const nint HwndBottom = 1, HwndTopmost = -1;
    internal const uint LwaAlpha = 0x2;
    internal const int WmHotkey = 0x312;
    internal const uint RdwInvalidate = 0x1, RdwErase = 0x4, RdwAllChildren = 0x80, RdwUpdateNow = 0x100;
    internal const uint RidevRemove = 0x1, RidevInputSink = 0x100;
    internal const int WmInput = 0xFF, WhMouseLl = 14;
    internal const uint GaRoot = 2;
    internal const int SmRemoteSession = 0x1000, SmCxDrag = 68;
    internal const uint EventSystemForeground = 3;

    /// <summary>GUID_CONSOLE_DISPLAY_STATE. 값 0 = 꺼짐, 1 = 켜짐, 2 = 어둡게.</summary>
    internal static readonly Guid ConsoleDisplayState = new("6FE69556-704A-47A0-8F24-C28D936FDA47");

    internal delegate nint LowLevelMouseProc(int code, nint message, nint data);

    internal delegate void WinEventProc(nint hook, uint evt, nint window, int objectId, int childId, uint thread, uint time);

    [StructLayout(LayoutKind.Sequential)]
    internal struct RawInputDevice
    {
        public ushort UsagePage, Usage;
        public uint Flags;
        public nint Target;
    }

    /// <summary>RAWINPUTHEADER(24) + RAWMOUSE(24), x64.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 48)]
    internal struct RawMouseInput
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(28)] public ushort ButtonFlags;

        /// <summary>휠이면 돌린 양(부호 있는 16비트).</summary>
        [FieldOffset(30)] public ushort ButtonData;
        [FieldOffset(36)] public int LastX;
        [FieldOffset(40)] public int LastY;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct LowLevelMouse
    {
        public NativeMethods.Point At;
        public uint Data, Flags, Time;
        public nint Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PowerBroadcastSetting
    {
        public Guid Setting;
        public uint DataLength;
        public byte Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct LastInputInfo
    {
        public uint Size, Tick;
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

    /// <summary>숨은 창과 WS_DISABLED 창은 건너뛴다. 그래서 레이어 창 대신 그 위나 아래의 바탕화면 창이 나온다.</summary>
    [DllImport("user32.dll")]
    internal static extern nint WindowFromPoint(NativeMethods.Point point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetCursorPos(out NativeMethods.Point point);

    [DllImport("user32.dll")]
    internal static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    internal static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetForegroundWindow(nint window);

    /// <summary>다른 프로세스가 창을 앞으로 가져와도 되게 한다. 사용자가 방금 실행한 프로세스만 허락할 수 있다.</summary>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool AllowSetForegroundWindow(int process);

    [DllImport("user32.dll")]
    internal static extern nint SetCapture(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool ReleaseCapture();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool UnregisterHotKey(nint window, int id);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterWindowMessageW")]
    internal static extern uint RegisterWindowMessage(string name);

    [DllImport("dwmapi.dll")]
    internal static extern int DwmGetWindowAttribute(nint window, uint attribute, out int value, int size);

    [DllImport("dwmapi.dll")]
    internal static extern int DwmSetWindowAttribute(nint window, uint attribute, in int value, int size);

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

    /// <summary>창 없는 프로그램이 자기를 부른 콘솔에 글자를 쓸 수 있게 한다.</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool AttachConsole(int process);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetLastInputInfo(ref LastInputInfo info);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW")]
    internal static extern nint GetModuleHandle(string? name);

    /// <summary>다른 프로세스에 코드를 넣지 않는 방식(WINEVENT_OUTOFCONTEXT = 0)으로만 쓴다.</summary>
    [DllImport("user32.dll")]
    internal static extern nint SetWinEventHook(uint first, uint last, nint module, WinEventProc callback, uint process, uint thread, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool UnhookWinEvent(nint hook);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern nint RegisterPowerSettingNotification(nint recipient, in Guid setting, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool UnregisterPowerSettingNotification(nint handle);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool WTSRegisterSessionNotification(nint window, uint flags);

    [DllImport("wtsapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool WTSUnRegisterSessionNotification(nint window);
}
