using OrcusSolarSystemWallpaperMachine.Core.Logging;
using OrcusSolarSystemWallpaperMachine.Desktop;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;
using OrcusSolarSystemWallpaperMachine.Ipc;
using Serilog;
using Serilog.Events;

namespace OrcusSolarSystemWallpaperMachine.App;

/// <summary>
/// 설정 창. 바탕화면, 상세 패널과 브라우저 프로세스 하나를 함께 쓴다. 열 때 만들고 닫으면 없애므로 닫혀 있는 동안에는 메모리를 쓰지 않는다.
/// </summary>
internal sealed class SettingsHost(IDesktopEnvironment environment, UiFactory factory, ILogger log) : IDisposable
{
    private const int WidthCss = 720, HeightCss = 700, MinWidthCss = 480, MinHeightCss = 360;
    private const uint DarkMode = 20;

    private SettingsForm? _form;
    private UiAppStatus? _status;

    /// <summary>화면을 만들지 못했다.</summary>
    public event Action? Failed;

    public event Action? Closed;

    /// <summary>화면이 만들어졌다. 페이지를 열기 전에 부른다.</summary>
    public event Action<UiSession>? Created;

    public bool IsOpen => _form is not null;

    public nint Handle => _form?.Handle ?? 0;

    public UiView? View { get; private set; }

    public UiSession? Session => View?.Session;

    /// <summary>이미 열려 있으면 앞으로 가져온다.</summary>
    public async void Open(AppText text)
    {
        if (_form is { } open)
        {
            if (open.WindowState == FormWindowState.Minimized)
                open.WindowState = FormWindowState.Normal;
            environment.Activate(open.Handle);
            return;
        }

        var form = _form = new SettingsForm(Place()) { Text = text["Orcus SolarSystem WallpaperMachine 설정", "Orcus SolarSystem WallpaperMachine settings"] };
        const int on = 1;
        _ = DesktopNative.DwmSetWindowAttribute(form.Handle, DarkMode, on, sizeof(int));
        form.FormClosed += (_, _) => OnClosed(form);
        form.Show();
        environment.Activate(form.Handle);
        try
        {
            UiView view = await factory.CreateAsync(form.Handle, UiRole.Settings, form.ClientSize.Width, form.ClientSize.Height);
            if (_form != form)
            {
                view.Dispose(); // 기다리는 동안 닫았다
                return;
            }

            View = view;
            view.Failed += browserGone => SynchronizationContext.Current?.Post(_ => OnFailed(view, browserGone), null);
            view.Session.SettingsRequested += request =>
            {
                if (request is SettingsClose)
                    SynchronizationContext.Current?.Post(_ => Close(), null); // 메시지를 처리하는 도중에 화면을 없애지 않는다
            };
            form.ClientSizeChanged += (_, _) =>
            {
                if (form.WindowState != FormWindowState.Minimized)
                    view.Fit(form.ClientSize.Width, form.ClientSize.Height);
            };
            form.Move += (_, _) => view.Moved();
            form.Activated += (_, _) => view.Focus();
            view.Fit(form.ClientSize.Width, form.ClientSize.Height); // 기다리는 동안 크기를 바꿨을 수 있다
            Created?.Invoke(view.Session);
            if (_status is not null)
                view.Session.SetStatus(_status);
            view.Open();
            view.Focus();
        }
        catch (Exception ex)
        {
            log.Event(LogEventLevel.Error, "settings.open.fail", ex);
            if (_form == form)
                Close();
            Failed?.Invoke();
        }
    }

    public void SetTitle(AppText text)
    {
        if (_form is not null)
            _form.Text = text["Orcus SolarSystem WallpaperMachine 설정", "Orcus SolarSystem WallpaperMachine settings"];
    }

    public void SetStatus(UiAppStatus status)
    {
        _status = status;
        Session?.SetStatus(status);
    }

    public void Close() => _form?.Close();

    public void Dispose() => Close();

    private void OnClosed(SettingsForm form)
    {
        if (_form != form)
            return;
        UiView? view = View;
        (_form, View) = (null, null);
        view?.Dispose();
        Closed?.Invoke();
    }

    private void OnFailed(UiView view, bool browserGone)
    {
        if (View != view)
            return;
        Close();
        if (browserGone)
            factory.Reset();
        Failed?.Invoke();
    }

    /// <summary>주 모니터의 작업 영역 가운데.</summary>
    private Placement Place()
    {
        IReadOnlyList<MonitorSnapshot> monitors = environment.Monitors();
        if ((monitors.FirstOrDefault(m => m.Primary) ?? monitors.FirstOrDefault()) is not { } monitor)
            return new Placement(new Rectangle(0, 0, WidthCss, HeightCss), new Size(MinWidthCss, MinHeightCss));
        double scale = monitor.DpiX > 0 ? monitor.DpiX / 96.0 : 1;
        PixelRect work = monitor.WorkArea;
        int width = Math.Min((int)(WidthCss * scale), work.Width), height = Math.Min((int)(HeightCss * scale), work.Height);
        return new Placement(
            new Rectangle(work.Left + ((work.Width - width) / 2), work.Top + ((work.Height - height) / 2), width, height),
            new Size((int)(MinWidthCss * scale), (int)(MinHeightCss * scale)));
    }

    private readonly record struct Placement(Rectangle Bounds, Size Minimum);

    private sealed class SettingsForm : Form
    {
        public SettingsForm(Placement place)
        {
            AutoScaleMode = AutoScaleMode.None; // 글자와 배치는 화면이 배율에 맞춘다
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.Window;
            MinimumSize = place.Minimum;
            Bounds = place.Bounds;
            Icon = TrayIcon.Draw();
        }

        /// <summary>앞으로 가져오는 일은 <see cref="IDesktopEnvironment.Activate"/>가 한다. 자동 점검이 쓰던 창의 초점을 빼앗지 않는다.</summary>
        protected override bool ShowWithoutActivation => true;
    }
}
