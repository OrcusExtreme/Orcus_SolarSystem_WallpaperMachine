using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Binding;

/// <summary>실제 바탕화면. 창 제목이나 아이콘 이름은 읽지 않는다.</summary>
internal sealed class Win32DesktopShell : IDesktopShell
{
    private const uint SplitMessage = 0x052C, AbortIfHung = 0x2;

    public DesktopTopology Detect() =>
        DesktopTopology.Classify(DesktopInspector.ReadShellWindows(), DesktopInspector.VirtualScreen(DesktopInspector.ReadMonitors()));

    public void RequestSplit(nint progman, nint wParam, nint lParam) =>
        DesktopNative.SendMessageTimeout(progman, SplitMessage, wParam, lParam, AbortIfHung, 1000, out _);

    public void Wait(TimeSpan time) => Thread.Sleep(time);

    public bool IsWindow(nint window) => window != 0 && DesktopNative.IsWindow(window);

    public void MakeChild(nint window)
    {
        DesktopNative.SetWindowLongPtr(
            window, NativeMethods.GwlStyle, unchecked((nint)(DesktopNative.WsChild | DesktopNative.WsDisabled | DesktopNative.WsClipChildren)));
        DesktopNative.SetWindowLongPtr(window, NativeMethods.GwlExStyle, unchecked((nint)DesktopNative.WsExNoActivate));
    }

    // SetParent는 이전 부모가 없던 창에서도 0을 돌려줄 수 있어 결과를 부모로 확인한다.
    public bool SetParent(nint window, nint parent)
    {
        _ = DesktopNative.SetParent(window, parent);
        return parent == 0 || NativeMethods.GetAncestor(window, NativeMethods.GaParent) == parent;
    }

    public bool ApplyLayered(nint window)
    {
        nint exStyle = NativeMethods.GetWindowLongPtr(window, NativeMethods.GwlExStyle);
        DesktopNative.SetWindowLongPtr(window, NativeMethods.GwlExStyle, exStyle | (nint)DesktopNative.WsExLayered);
        const uint alpha = 0x2; // LWA_ALPHA
        return DesktopNative.SetLayeredWindowAttributes(window, 0, 255, alpha);
    }

    public bool Place(nint window, nint parent, nint insertAfter, PixelRect bounds)
    {
        // 가상 화면의 원점이 음수인 모니터 배치에서도 맞도록 부모 좌표로 바꾼다.
        var rect = new NativeMethods.Rect { Left = bounds.Left, Top = bounds.Top, Right = bounds.Right, Bottom = bounds.Bottom };
        _ = DesktopNative.MapWindowPoints(0, parent, ref rect, 2);
        return DesktopNative.SetWindowPos(
            window, insertAfter, rect.Left, rect.Top, bounds.Width, bounds.Height, DesktopNative.SwpNoActivate | DesktopNative.SwpShowWindow);
    }

    public IReadOnlyList<WindowNode> Children(nint parent) => DesktopInspector.ReadTree(parent).Children;

    public void Hide(nint window) => DesktopNative.SetWindowPos(
        window, 0, 0, 0, 0, 0,
        DesktopNative.SwpNoActivate | DesktopNative.SwpNoMove | DesktopNative.SwpNoSize | DesktopNative.SwpNoZOrder | DesktopNative.SwpHideWindow);

    public void Redraw(nint window) => DesktopNative.RedrawWindow(
        window, 0, 0, DesktopNative.RdwInvalidate | DesktopNative.RdwErase | DesktopNative.RdwAllChildren | DesktopNative.RdwUpdateNow);

    // SPI_SETDESKWALLPAPER에 NULL을 주면 등록된 배경을 다시 읽는다. 플래그가 0이라 레지스트리에는 쓰지 않는다.
    public void ReapplyWallpaper() => DesktopNative.SystemParametersInfo(0x14, 0, 0, 0);
}
