using System.Diagnostics;
using System.Runtime.InteropServices;
using OrcusSolarSystemWallpaperMachine.Desktop;
using OrcusSolarSystemWallpaperMachine.Desktop.Layout;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;
using OrcusSolarSystemWallpaperMachine.Ipc;

namespace OrcusSolarSystemWallpaperMachine.App;

/// <summary>
/// 시점 조절 모드. 켜져 있는 동안만 바탕화면 바로 위에 거의 투명한 창을 덮어 보통 창처럼 휠, 끌기, 키보드를 받는다.
/// 레이어 창은 그대로 두므로(WS_DISABLED, 아이콘 뒤) 이 창을 없애기만 하면 바로 고정된 바탕화면으로 돌아간다.
/// 다른 프로그램의 창은 이 창보다 위에 있어 가려지거나 막히지 않는다.
/// </summary>
internal sealed class ViewAdjust : IDisposable
{
    /// <summary>켜자마자 닫히는 트레이 메뉴 때문에 활성 창이 잠깐 바뀐다. 그동안의 변화는 보지 않는다.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(500);

    private const double ButtonStep = 1.35, KeyPan = 48;

    private readonly IReadOnlyList<(AdjustSurface Surface, Layer Layer, LayerTarget Target)> _surfaces;
    private readonly AdjustBar _bar;
    private readonly long _started = Stopwatch.GetTimestamp();

    public ViewAdjust(IDesktopEnvironment environment, IReadOnlyList<Layer> layers, UiCamera camera, AppText text)
    {
        _surfaces = [.. layers.Select(l => (new AdjustSurface(Area(l.Target), text), l, l.Target))];
        foreach ((AdjustSurface surface, Layer layer, _) in _surfaces)
        {
            surface.Wheel += (at, delta) => Zoom(layer, UiCamera.WheelFactor(delta), at);
            surface.Dragged += (dx, dy) => layer.View?.Session.PanView(dx, dy);
            surface.KeyPressed += key => OnKey(layer, key);
            surface.Closed += End;
        }

        (_, Layer first, LayerTarget target) = _surfaces[0];
        _bar = new AdjustBar(target, text);
        _bar.Stepped += direction => ZoomCenter(first, Math.Pow(ButtonStep, direction));
        _bar.ZoomSet += zoom => ZoomSet?.Invoke(zoom);
        _bar.HomeRequested += () => HomeRequested?.Invoke();
        _bar.Done += End;
        Show(camera);
        _bar.Show();
        environment.Activate(_surfaces[0].Surface.Handle);
    }

    /// <summary>Esc, 완료 단추, 창 닫기.</summary>
    public event Action? Finished;

    /// <summary>슬라이더로 확대율을 골랐다.</summary>
    public event Action<double>? ZoomSet;

    public event Action? HomeRequested;

    public AdjustBar Bar => _bar;

    public nint Surface => _surfaces[0].Surface.Handle;

    /// <summary>막 켠 뒤라 활성 창의 변화를 아직 믿을 수 없다.</summary>
    public bool Settling => Stopwatch.GetElapsedTime(_started) < Settle;

    public bool Owns(nint window) => window == _bar.Handle || _surfaces.Any(s => s.Surface.Handle == window);

    /// <summary>모니터 구성이나 크기가 그대로인가. 달라졌으면 새로 만들어야 한다.</summary>
    public bool Covers(IReadOnlyList<Layer> layers) =>
        layers.Count == _surfaces.Count && layers.Zip(_surfaces).All(p => p.First == p.Second.Layer && p.First.Target == p.Second.Target);

    /// <summary>바뀐 시점을 조작 막대에 보인다.</summary>
    public void Show(UiCamera camera) => _bar.SetZoom(camera);

    public void Dispose()
    {
        foreach ((AdjustSurface surface, _, _) in _surfaces)
            surface.Dispose();
        _bar.Dispose();
    }

    /// <summary>작업 표시줄은 비워 둔다. 화면 전체를 덮으면 Windows가 전체 화면 앱으로 보므로 한 줄을 남긴다.</summary>
    private static PixelRect Area(LayerTarget target)
    {
        PixelRect area = target.Work.Intersect(target.Bounds);
        return area == target.Bounds ? area with { Bottom = area.Bottom - 1 } : area;
    }

    private void End() => Finished?.Invoke();

    private static void Zoom(Layer layer, double factor, PixelPoint at) =>
        layer.View?.Session.ZoomView(factor, at.X - layer.Target.Bounds.Left, at.Y - layer.Target.Bounds.Top);

    private static void ZoomCenter(Layer layer, double factor)
    {
        PixelRect work = layer.Target.Work;
        Zoom(layer, factor, new PixelPoint((work.Left + work.Right) / 2, (work.Top + work.Bottom) / 2));
    }

    private void OnKey(Layer layer, Keys key)
    {
        int step = (int)Math.Round(KeyPan * layer.Target.Scale);
        switch (key)
        {
            case Keys.Escape or Keys.Enter:
                End();
                break;
            case Keys.Add or Keys.Oemplus:
                ZoomCenter(layer, ButtonStep);
                break;
            case Keys.Subtract or Keys.OemMinus:
                ZoomCenter(layer, 1 / ButtonStep);
                break;
            case Keys.D0 or Keys.NumPad0 or Keys.Home:
                HomeRequested?.Invoke();
                break;
            case Keys.Left or Keys.Right:
                layer.View?.Session.PanView(key == Keys.Left ? step : -step, 0);
                break;
            case Keys.Up or Keys.Down:
                layer.View?.Session.PanView(0, key == Keys.Up ? step : -step);
                break;
        }
    }
}

/// <summary>바탕화면 위, 모든 프로그램 창 아래에 놓이는 입력용 창. 눈에 보이지 않는다.</summary>
internal sealed class AdjustSurface : NativeWindow, IDisposable
{
    private const int WmClose = 0x10, WmEraseBackground = 0x14, WmSetCursor = 0x20, WmWindowPosChanging = 0x46, WmKeyDown = 0x100;
    private const int WmMouseMove = 0x200, WmLeftDown = 0x201, WmLeftUp = 0x202, WmMiddleDown = 0x207, WmMiddleUp = 0x208, WmMouseWheel = 0x20A, WmCaptureChanged = 0x215;
    private const int DragIntervalMs = 8;

    private PixelPoint _from; // 끄는 동안 마지막으로 알린 위치
    private bool _dragging;
    private long _sentAt;

    public AdjustSurface(PixelRect area, AppText text)
    {
        CreateHandle(new CreateParams
        {
            Caption = text["Orcus SolarSystem WallpaperMachine 시점 조절", "Orcus SolarSystem WallpaperMachine view adjust"],
            Style = unchecked((int)DesktopNative.WsPopup), ExStyle = (int)(DesktopNative.WsExLayered | DesktopNative.WsExToolWindow),
            X = area.Left, Y = area.Top, Width = area.Width, Height = area.Height,
        });
        // 완전히 투명하면 화면에 없는 창과 구분하기 어렵다. 255분의 1은 눈에 보이지 않는다.
        DesktopNative.SetLayeredWindowAttributes(Handle, 0, 1, DesktopNative.LwaAlpha);
        DesktopNative.SetWindowPos(
            Handle, DesktopNative.HwndBottom, 0, 0, 0, 0,
            DesktopNative.SwpNoMove | DesktopNative.SwpNoSize | DesktopNative.SwpNoActivate | DesktopNative.SwpShowWindow);
    }

    /// <summary>화면 좌표와 돌린 양.</summary>
    public event Action<PixelPoint, int>? Wheel;

    public event Action<int, int>? Dragged;

    public event Action<Keys>? KeyPressed;

    public event Action? Closed;

    public void Dispose()
    {
        if (Handle != 0)
            DestroyHandle();
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WmWindowPosChanging:
                // 활성 창이 돼도 맨 위로 올라오지 않게 한다. WINDOWPOS의 두 번째 칸이 순서 자리다.
                Marshal.WriteIntPtr(m.LParam, nint.Size, DesktopNative.HwndBottom);
                break;
            case WmLeftDown or WmMiddleDown:
                (_dragging, _from) = (true, At(m.LParam));
                DesktopNative.SetCapture(Handle);
                return;
            case WmMouseMove when _dragging:
                if (Environment.TickCount64 - _sentAt >= DragIntervalMs)
                    Drag(At(m.LParam));
                return;
            case WmLeftUp or WmMiddleUp when _dragging:
                Drag(At(m.LParam));
                _dragging = false;
                DesktopNative.ReleaseCapture();
                return;
            case WmCaptureChanged:
                _dragging = false;
                break;
            case WmMouseWheel:
                Wheel?.Invoke(At(m.LParam), (short)(m.WParam >> 16));
                return;
            case WmKeyDown:
                KeyPressed?.Invoke((Keys)(int)m.WParam);
                return;
            case WmClose:
                Closed?.Invoke();
                return;
            case WmSetCursor:
                Cursor.Current = Cursors.SizeAll;
                m.Result = 1;
                return;
            case WmEraseBackground:
                using (var g = Graphics.FromHdc(m.WParam))
                    g.Clear(Theme.Background);
                m.Result = 1;
                return;
        }

        base.WndProc(ref m);
    }

    /// <summary>창 밖으로 끌면 음수가 되므로 부호 있는 16비트로 읽는다.</summary>
    private static PixelPoint At(nint packed) => new((short)packed, (short)(packed >> 16));

    private void Drag(PixelPoint to)
    {
        int dx = to.X - _from.X, dy = to.Y - _from.Y;
        if (dx == 0 && dy == 0)
            return;
        (_from, _sentAt) = (to, Environment.TickCount64);
        Dragged?.Invoke(dx, dy);
    }
}

/// <summary>시점 조절 모드의 조작 막대. 켜져 있다는 표시를 겸하므로 항상 위에 둔다.</summary>
internal sealed class AdjustBar : Form
{
    private const int SliderSteps = 1000;
    private const uint CornerPreference = 33;

    private readonly TrackBar _slider;
    private readonly Label _zoom;
    private bool _showing;

    public AdjustBar(LayerTarget target, AppText text)
    {
        int Px(double value) => (int)Math.Round(value * target.Scale);
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        KeyPreview = true;
        Text = text["시점 조절 중", "Adjusting view"];
        (BackColor, ForeColor) = (Theme.Panel, Theme.Text);
        Font = new Font("Malgun Gothic", Px(13), GraphicsUnit.Pixel);

        Label Caption(string value, int width = 0) => new()
        {
            Text = value, AutoSize = width == 0, Width = width, Height = Px(28), TextAlign = ContentAlignment.MiddleCenter, Margin = new Padding(Px(4), Px(3), Px(4), Px(3)),
            MinimumSize = new Size(0, Px(28)),
        };
        Button Press(string value, string name, Action act)
        {
            var button = new Button
            {
                Text = value, AccessibleName = name, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlatStyle = FlatStyle.Flat, Margin = new Padding(Px(3)),
                Padding = new Padding(Px(4), 0, Px(4), 0), MinimumSize = new Size(Px(30), Px(28)),
            };
            button.FlatAppearance.BorderColor = Theme.Line;
            button.Click += (_, _) => act();
            return button;
        }

        _slider = new TrackBar
        {
            AutoSize = false, Width = Px(190), Height = Px(28), Minimum = 0, Maximum = SliderSteps, SmallChange = 10, LargeChange = 50, TickStyle = TickStyle.None,
            AccessibleName = text["확대", "Zoom"], Margin = new Padding(0, Px(5), 0, 0),
        };
        _slider.ValueChanged += (_, _) =>
        {
            if (!_showing)
                ZoomSet?.Invoke(UiCamera.ZoomAt(_slider.Value / (double)SliderSteps));
        };
        _zoom = Caption("", Px(64));
        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Padding = new Padding(Px(8), Px(5), Px(8), Px(5)) };
        row.Controls.AddRange(
            Caption(text["시점 조절 중 · 휠로 확대, 끌어서 이동", "Adjusting view · wheel to zoom, drag to move"]),
            Press("−", text["축소", "Zoom out"], () => Stepped?.Invoke(-1)), _slider, Press("+", text["확대", "Zoom in"], () => Stepped?.Invoke(1)), _zoom,
            Press(text["처음 위치", "Reset"], text["시점 초기화", "Reset view"], () => HomeRequested?.Invoke()),
            Press(text["완료 (Esc)", "Done (Esc)"], text["시점 조절 끝내기", "Finish adjusting"], () => Done?.Invoke()));
        Controls.Add(row);

        ClientSize = row.PreferredSize;
        PixelRect work = target.Work;
        Location = new Point(Math.Max(work.Left, ((work.Left + work.Right) - Width) / 2), work.Top + Px(16));
        const int round = 2;
        _ = DesktopNative.DwmSetWindowAttribute(Handle, CornerPreference, round, sizeof(int));
    }

    /// <summary>한 단계 확대(1) 또는 축소(-1).</summary>
    public event Action<int>? Stepped;

    public event Action<double>? ZoomSet;

    public event Action? HomeRequested;

    public event Action? Done;

    /// <summary>눌러도 활성 창이 되지 않게 한다. 키보드는 바탕화면 위의 창이 받는다.</summary>
    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams p = base.CreateParams;
            p.ExStyle |= unchecked((int)(DesktopNative.WsExNoActivate | DesktopNative.WsExToolWindow | DesktopNative.WsExTopmost));
            return p;
        }
    }

    public void SetZoom(UiCamera camera)
    {
        _showing = true; // 보여 주기만 하는 것이라 다시 알리지 않는다
        _slider.Value = Math.Clamp((int)Math.Round(camera.ToSlider() * SliderSteps), 0, SliderSteps);
        _showing = false;
        _zoom.Text = camera.Zoom >= 100 ? $"{camera.Zoom:0}×" : camera.Zoom >= 10 ? $"{camera.Zoom:0.0}×" : $"{camera.Zoom:0.00}×";
    }

    /// <summary>막대의 단추에 초점이 있어도 Esc로 끝난다.</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != Keys.Escape)
            return base.ProcessCmdKey(ref msg, keyData);
        Done?.Invoke();
        return true;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Alt+F4도 완료로 본다. 창은 모드를 끝내는 쪽이 없앤다.
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Done?.Invoke();
        }

        base.OnFormClosing(e);
    }
}
