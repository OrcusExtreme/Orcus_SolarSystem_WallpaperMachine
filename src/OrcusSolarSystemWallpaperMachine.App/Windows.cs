using System.Buffers.Binary;
using System.Drawing.Drawing2D;
using OrcusSolarSystemWallpaperMachine.Desktop;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace OrcusSolarSystemWallpaperMachine.App;

/// <summary>
/// 모니터 하나를 덮는 레이어 창. 숨은 최상위 창으로 만들어 바탕화면에 넣는다. 입력은 받지 않는다(WS_DISABLED).
/// WebView가 없거나 쉬는 동안에는 마지막 화면을 직접 그린다.
/// </summary>
internal sealed class LayerWindow : NativeWindow, IDisposable
{
    private const int WmEraseBackground = 0x14, WmNcDestroy = 0x82;

    private byte[]? _backdrop;
    private bool _disposing;

    public LayerWindow(PixelRect bounds) => CreateHandle(new CreateParams
    {
        Style = unchecked((int)(DesktopNative.WsPopup | DesktopNative.WsDisabled | DesktopNative.WsClipChildren)),
        ExStyle = unchecked((int)(DesktopNative.WsExNoActivate | DesktopNative.WsExToolWindow)),
        X = bounds.Left, Y = bounds.Top, Width = bounds.Width, Height = bounds.Height,
    });

    /// <summary>우리가 없애지 않았는데 창이 사라졌다. Explorer가 끝나면 자식인 레이어도 함께 파괴된다.</summary>
    public event Action? Destroyed;

    /// <summary>화면 대신 보여 줄 PNG. 드물게 그리므로 풀어 두지 않는다.</summary>
    public byte[]? Backdrop
    {
        get => _backdrop;
        set
        {
            _backdrop = value;
            if (Handle != 0)
                DesktopNative.RedrawWindow(Handle, 0, 0, DesktopNative.RdwInvalidate | DesktopNative.RdwErase);
        }
    }

    /// <summary>PNG 머리글에 적힌 크기. PNG가 아니면 null.</summary>
    public static Size? SizeOf(ReadOnlySpan<byte> png) =>
        png.Length > 24 && png[..8].SequenceEqual<byte>([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])
            ? new Size(BinaryPrimitives.ReadInt32BigEndian(png[16..]), BinaryPrimitives.ReadInt32BigEndian(png[20..]))
            : null;

    public void Dispose()
    {
        _disposing = true;
        if (Handle != 0)
            DestroyHandle();
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WmEraseBackground:
                Paint(m.WParam);
                m.Result = 1;
                return;
            case WmNcDestroy when !_disposing:
                base.WndProc(ref m);
                Destroyed?.Invoke();
                return;
        }

        base.WndProc(ref m);
    }

    private void Paint(nint dc)
    {
        NativeMethods.GetWindowRect(Handle, out NativeMethods.Rect rect);
        PixelRect size = rect.ToPixelRect();
        using var g = Graphics.FromHdc(dc);
        g.Clear(Theme.Background);
        if (_backdrop is not { } png)
            return;
        try
        {
            using var stream = new MemoryStream(png);
            using var image = Image.FromStream(stream);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(image, 0, 0, size.Width, size.Height);
        }
        catch (Exception ex) when (ex is ArgumentException or System.Runtime.InteropServices.ExternalException)
        {
            // 읽을 수 없는 그림이면 배경색만 남긴다.
        }
    }
}

internal static class Theme
{
    public static readonly Color Background = Color.FromArgb(5, 6, 10), Panel = Color.FromArgb(16, 18, 26), Window = Color.FromArgb(11, 13, 20);
    public static readonly Color Text = Color.FromArgb(226, 230, 240), Line = Color.FromArgb(58, 66, 88);
}

/// <summary>상세 패널 창. 작업 표시줄과 Alt+Tab에 나타나지 않는 최상위 팝업이라 레이어와 달리 키보드와 스크롤을 받는다.</summary>
internal sealed class PanelWindow : NativeWindow, IDisposable
{
    private const int WmEraseBackground = 0x14, WmClose = 0x10, WmActivate = 0x06, WmKeyDown = 0x100, VkEscape = 0x1B;
    private const uint CornerPreference = 33, DarkMode = 20;

    public PanelWindow()
    {
        CreateHandle(new CreateParams
        {
            Caption = "Orcus SolarSystem WallpaperMachine 천체 정보",
            Style = unchecked((int)(DesktopNative.WsPopup | DesktopNative.WsClipChildren)),
            ExStyle = (int)(DesktopNative.WsExToolWindow | DesktopNative.WsExTopmost),
            Width = 400, Height = 600,
        });
        const int round = 2, on = 1;
        // Windows 10에는 둥근 모서리가 없어 실패하지만 모양만 다르다.
        _ = DesktopNative.DwmSetWindowAttribute(Handle, CornerPreference, round, sizeof(int));
        _ = DesktopNative.DwmSetWindowAttribute(Handle, DarkMode, on, sizeof(int));
    }

    public event Action? CloseRequested;

    /// <summary>키보드가 이 창으로 왔다. WebView로 넘겨야 한다.</summary>
    public event Action? Activated;

    public PixelRect Bounds { get; private set; }

    /// <summary>보이는 상태는 바꾸지 않는다.</summary>
    public void Move(PixelRect bounds, bool show)
    {
        Bounds = bounds;
        const nint topmost = -1;
        DesktopNative.SetWindowPos(
            Handle, topmost, bounds.Left, bounds.Top, bounds.Width, bounds.Height, DesktopNative.SwpNoActivate | (show ? DesktopNative.SwpShowWindow : 0));
    }

    public void Hide() => DesktopNative.SetWindowPos(
        Handle, 0, 0, 0, 0, 0,
        DesktopNative.SwpNoActivate | DesktopNative.SwpNoMove | DesktopNative.SwpNoSize | DesktopNative.SwpNoZOrder | DesktopNative.SwpHideWindow);

    public void Dispose()
    {
        if (Handle != 0)
            DestroyHandle();
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WmEraseBackground:
                using (var g = Graphics.FromHdc(m.WParam))
                    g.Clear(Theme.Panel);
                m.Result = 1;
                return;
            case WmClose or WmKeyDown when m.Msg == WmClose || m.WParam == VkEscape:
                CloseRequested?.Invoke();
                return;
            case WmActivate when (m.WParam & 0xFFFF) != 0:
                Activated?.Invoke();
                return;
        }

        base.WndProc(ref m);
    }
}

/// <summary>시스템 알림을 받는 숨은 최상위 창. 메시지 전용 창에는 알림이 오지 않는다.</summary>
internal sealed class NoticeWindow : NativeWindow, IDisposable
{
    public NoticeWindow() => CreateHandle(new CreateParams
    {
        Caption = "Orcus SolarSystem WallpaperMachine", Style = unchecked((int)DesktopNative.WsPopup), ExStyle = (int)DesktopNative.WsExToolWindow,
    });

    public delegate void NoticeHandler(int message, nint wParam, nint lParam);

    public event NoticeHandler? Received;

    /// <summary>Explorer가 작업 표시줄을 새로 만들 때 모든 최상위 창에 보내는 메시지.</summary>
    public static int TaskbarCreated { get; } = (int)DesktopNative.RegisterWindowMessage("TaskbarCreated");

    public void Dispose() => DestroyHandle();

    protected override void WndProc(ref Message m)
    {
        Received?.Invoke(m.Msg, m.WParam, m.LParam);
        base.WndProc(ref m);
    }
}
