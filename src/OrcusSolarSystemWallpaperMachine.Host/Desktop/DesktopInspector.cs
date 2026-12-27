using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace OrcusSolarSystemWallpaperMachine.Host.Desktop;

internal sealed record OsInfo(int Build, int? Ubr, string? DisplayVersion, string Architecture);

internal sealed record MonitorSnapshot(
    string Device, bool Primary, PixelRect Bounds, PixelRect WorkArea, uint DpiX, uint DpiY, int RefreshHz, PixelRect? SecondaryTaskbar);

internal sealed record TaskbarInfo(string Edge, PixelRect Rect, bool AutoHide);

internal sealed record ProgmanDpi(string Awareness, bool PerMonitorV2, uint Dpi);

internal sealed record WebViewRuntime(string? Version, string HResult);

/// <summary>다른 검증 항목의 판단에 참고하는 값.</summary>
internal sealed record EnvironmentInfo(
    IReadOnlyList<string> DisplayAdapters, bool MouseButtonsSwapped, int? LowLevelHooksTimeoutMs, int? UserNotificationState, bool? EnergySaverOn);

internal sealed record SectionError(string Section, string Type, string HResult);

/// <summary>한 번의 읽기 전용 관찰 결과.</summary>
internal sealed record DesktopSnapshot(
    OsInfo Os, IReadOnlyList<WindowNode> ShellWindows, DesktopTopology Topology, ProgmanDpi? ProgmanDpi, IReadOnlyList<MonitorSnapshot> Monitors,
    TaskbarInfo? Taskbar, IconLayout Icons, WebViewRuntime WebView2, EnvironmentInfo? Environment, IReadOnlyList<SectionError> Errors);

/// <summary>바탕화면과 실행 환경을 읽기만 한다. 0x052C를 포함해 상태를 바꾸는 메시지는 보내지 않는다.</summary>
internal static class DesktopInspector
{
    private static readonly TimeSpan IconTimeout = TimeSpan.FromSeconds(5);

    public static DesktopSnapshot Capture()
    {
        var errors = new List<SectionError>();
        T Section<T>(string name, Func<T> read, T fallback)
        {
            try
            {
                return read();
            }
            catch (Exception ex)
            {
                // 메시지에는 경로가 들어갈 수 있어 형식과 HRESULT만 남긴다.
                errors.Add(new SectionError(name, ex.GetType().Name, HResults.Describe(ex.HResult)));
                return fallback;
            }
        }

        OsInfo os = Section("os", ReadOs, new OsInfo(System.Environment.OSVersion.Version.Build, null, null, "unknown"));
        IReadOnlyList<MonitorSnapshot> monitors = Section<IReadOnlyList<MonitorSnapshot>>("monitors", ReadMonitors, []);
        IReadOnlyList<WindowNode> windows = Section<IReadOnlyList<WindowNode>>("windows", ReadShellWindows, []);
        DesktopTopology topology = DesktopTopology.Classify(windows, VirtualScreen(monitors));
        return new DesktopSnapshot(
            os, windows, topology,
            Section("progmanDpi", () => ReadProgmanDpi(windows), null),
            monitors,
            Section("taskbar", ReadTaskbar, null),
            Section("icons", () => ReadIcons(topology.ListView), IconLayoutReader.Unavailable("IconLayoutReader", unchecked((int)0x80004005))),
            ReadWebView2(),
            Section("environment", ReadEnvironment, null),
            errors);
    }

    public static PixelRect VirtualScreen(IReadOnlyList<MonitorSnapshot> monitors) =>
        monitors.Count == 0 ? default : monitors.Select(m => m.Bounds).Aggregate((a, b) => a.Union(b));

    /// <summary>Explorer가 소유한 Progman과 WorkerW, 그 자손을 Z-order 순서로 읽는다.</summary>
    public static IReadOnlyList<WindowNode> ReadShellWindows()
    {
        var handles = new List<nint>();
        NativeMethods.EnumWindows((window, _) =>
        {
            if (ClassOf(window) is "Progman" or "WorkerW")
                handles.Add(window);
            return true;
        }, 0);

        nint progman = handles.FirstOrDefault(h => ClassOf(h) == "Progman");
        if (progman == 0)
            return [];
        int shell = ProcessOf(progman);
        return [.. handles.Where(h => ProcessOf(h) == shell).Select(ReadTree)];
    }

    internal static WindowNode ReadTree(nint root)
    {
        // EnumChildWindows는 모든 자손을 Z-order 순서로 준다. 부모별로 묶어 트리로 되돌린다.
        var byParent = new Dictionary<nint, List<nint>>();
        NativeMethods.EnumChildWindows(root, (window, _) =>
        {
            nint parent = NativeMethods.GetAncestor(window, NativeMethods.GaParent);
            if (!byParent.TryGetValue(parent, out List<nint>? siblings))
                byParent[parent] = siblings = [];
            siblings.Add(window);
            return true;
        }, 0);

        WindowNode Build(nint window, int depth)
        {
            NativeMethods.GetWindowRect(window, out NativeMethods.Rect rect);
            IReadOnlyList<WindowNode> children = depth < 8 && byParent.TryGetValue(window, out List<nint>? list)
                ? [.. list.Select(c => Build(c, depth + 1))]
                : [];
            return new WindowNode(
                window, ClassOf(window), ProcessOf(window),
                unchecked((uint)NativeMethods.GetWindowLongPtr(window, NativeMethods.GwlStyle)),
                unchecked((uint)NativeMethods.GetWindowLongPtr(window, NativeMethods.GwlExStyle)),
                NativeMethods.IsWindowVisible(window), rect.ToPixelRect(), children);
        }

        return Build(root, 0);
    }

    public static IReadOnlyList<MonitorSnapshot> ReadMonitors()
    {
        var secondary = new List<PixelRect>();
        NativeMethods.EnumWindows((window, _) =>
        {
            if (ClassOf(window) == "Shell_SecondaryTrayWnd" && NativeMethods.GetWindowRect(window, out NativeMethods.Rect rect))
                secondary.Add(rect.ToPixelRect());
            return true;
        }, 0);

        var monitors = new List<MonitorSnapshot>();
        NativeMethods.EnumDisplayMonitors(0, 0, (nint monitor, nint _, ref NativeMethods.Rect _, nint _) =>
        {
            var info = new NativeMethods.MonitorInfoEx { Size = Marshal.SizeOf<NativeMethods.MonitorInfoEx>() };
            if (!NativeMethods.GetMonitorInfo(monitor, ref info))
                return true;
            if (NativeMethods.GetDpiForMonitor(monitor, 0, out uint x, out uint y) < 0)
                x = y = 0;
            PixelRect bounds = info.Monitor.ToPixelRect();
            monitors.Add(new MonitorSnapshot(
                info.Device, (info.Flags & 1) != 0, bounds, info.Work.ToPixelRect(), x, y, RefreshRate(info.Device),
                secondary.Where(bounds.Contains).Select(r => (PixelRect?)r).FirstOrDefault()));
            return true;
        }, 0);
        return monitors;
    }

    private static int RefreshRate(string device)
    {
        nint dc = NativeMethods.CreateDC("DISPLAY", device, null, 0);
        if (dc == 0)
            return 0;
        try
        {
            return NativeMethods.GetDeviceCaps(dc, NativeMethods.VRefresh);
        }
        finally
        {
            NativeMethods.DeleteDC(dc);
        }
    }

    private static OsInfo ReadOs()
    {
        using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        return new OsInfo(
            System.Environment.OSVersion.Version.Build, key?.GetValue("UBR") as int?, key?.GetValue("DisplayVersion") as string,
            RuntimeInformation.OSArchitecture.ToString());
    }

    private static ProgmanDpi? ReadProgmanDpi(IReadOnlyList<WindowNode> windows)
    {
        if (windows.FirstOrDefault(w => w.Class == "Progman") is not { } progman)
            return null;
        nint context = NativeMethods.GetWindowDpiAwarenessContext(progman.Handle);
        string awareness = NativeMethods.GetAwarenessFromDpiAwarenessContext(context) switch
        {
            0 => "unaware",
            1 => "system",
            2 => "perMonitor",
            _ => "invalid",
        };
        return new ProgmanDpi(
            awareness, NativeMethods.AreDpiAwarenessContextsEqual(context, NativeMethods.PerMonitorAwareV2), NativeMethods.GetDpiForWindow(progman.Handle));
    }

    internal static TaskbarInfo? ReadTaskbar()
    {
        var data = new NativeMethods.AppBarData { Size = Marshal.SizeOf<NativeMethods.AppBarData>() };
        if (NativeMethods.SHAppBarMessage(NativeMethods.AbmGetTaskbarPos, ref data) == 0)
            return null;
        string edge = data.Edge switch { 0 => "left", 1 => "top", 2 => "right", 3 => "bottom", _ => "unknown" };
        PixelRect rect = data.Rect.ToPixelRect();
        bool autoHide = (NativeMethods.SHAppBarMessage(NativeMethods.AbmGetState, ref data) & 1) != 0;
        return new TaskbarInfo(edge, rect, autoHide);
    }

    private static IconLayout ReadIcons(nint listView)
    {
        IconLayout? layout = null;
        var thread = new Thread(() =>
        {
            try
            {
                layout = IconLayoutReader.Read(listView);
            }
            catch (Exception ex)
            {
                layout = IconLayoutReader.Unavailable(ex.GetType().Name, ex.HResult);
            }
        })
        { IsBackground = true, Name = "poc-inspect-icons" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return thread.Join(IconTimeout) ? layout! : IconLayoutReader.Unavailable("IconLayoutReader", HResults.Timeout);
    }

    private static WebViewRuntime ReadWebView2()
    {
        try
        {
            return new WebViewRuntime(CoreWebView2Environment.GetAvailableBrowserVersionString(), HResults.Describe(0));
        }
        catch (Exception ex)
        {
            return new WebViewRuntime(null, $"{HResults.Describe(ex.HResult)} ({ex.GetType().Name})");
        }
    }

    private static EnvironmentInfo ReadEnvironment()
    {
        var adapters = new List<string>();
        var device = new NativeMethods.DisplayDevice { Size = Marshal.SizeOf<NativeMethods.DisplayDevice>() };
        for (uint i = 0; NativeMethods.EnumDisplayDevices(null, i, ref device, 0); i++)
            if ((device.StateFlags & 1) != 0 && !adapters.Contains(device.Description))
                adapters.Add(device.Description);

        using RegistryKey? desktop = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
        return new EnvironmentInfo(
            adapters,
            NativeMethods.GetSystemMetrics(NativeMethods.SmSwapButton) != 0,
            desktop?.GetValue("LowLevelHooksTimeout") as int?,
            NativeMethods.SHQueryUserNotificationState(out int state) >= 0 ? state : null,
            NativeMethods.GetSystemPowerStatus(out NativeMethods.SystemPowerStatus power) ? power.SystemStatusFlag == 1 : null);
    }

    internal static string ClassOf(nint window)
    {
        char[] buffer = new char[256];
        return new string(buffer, 0, NativeMethods.GetClassName(window, buffer, buffer.Length));
    }

    private static int ProcessOf(nint window)
    {
        _ = NativeMethods.GetWindowThreadProcessId(window, out int id);
        return id;
    }
}
