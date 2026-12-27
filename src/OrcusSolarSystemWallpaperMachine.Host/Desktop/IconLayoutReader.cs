using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OrcusSolarSystemWallpaperMachine.Host.Desktop;

internal readonly record struct PixelPoint(int X, int Y);

internal sealed record ComStep(string Call, string HResult);

/// <summary>바탕화면 아이콘 배치. 항목 이름은 읽지 않는다.</summary>
/// <param name="Steps">호출 순서와 각 호출의 HRESULT. 실패하면 그 호출이 마지막이다.</param>
internal sealed record IconLayout(
    bool Available, IReadOnlyList<ComStep> Steps, int? Count, string? FolderFlags, bool? IconsHidden, bool? AutoArrange, bool? SnapToGrid,
    int? ViewMode, int? IconSize, PixelPoint? Spacing, PixelPoint? ListViewOrigin, IReadOnlyList<PixelPoint> Positions, double ElapsedMs);

/// <summary>IFolderView로 아이콘 위치를 읽는다(계획서 §4.6.1). STA 스레드에서 호출한다.</summary>
internal static class IconLayoutReader
{
    private const uint AllItems = 2; // SVGIO_ALLVIEW

    public static IconLayout Read(nint listView)
    {
        long start = Stopwatch.GetTimestamp();
        var steps = new List<ComStep>();
        var acquired = new List<object>();
        var positions = new List<PixelPoint>();
        int? count = null, viewMode = null, iconSize = null;
        uint? flags = null;
        PixelPoint? spacing = null, origin = null;
        bool complete = false;

        bool Ok(string call, int hr)
        {
            steps.Add(new ComStep(call, HResults.Describe(hr)));
            return hr >= 0;
        }

        T? As<T>(object? source, string call) where T : class
        {
            if (source is null)
                return null;
            acquired.Add(source);
            if (source is T typed)
                return typed;
            Ok(call, unchecked((int)0x80004002));
            return null;
        }

        try
        {
            Guid shellWindows = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
            Guid unknown = new("00000000-0000-0000-C000-000000000046");
            const uint clsctxAll = 0x17;
            object? raw = null;
            if (Ok("CoCreateInstance(ShellWindows)", NativeMethods.CoCreateInstance(shellWindows, 0, clsctxAll, unknown, out raw))
                && As<IShellWindows>(raw, "QueryInterface(IShellWindows)") is { } windows)
            {
                object desktop = 0; // CSIDL_DESKTOP
                object? root = null;
                const int swcDesktop = 8, needDispatch = 1;
                if (Ok("IShellWindows.FindWindowSW(SWC_DESKTOP)", windows.FindWindowSW(ref desktop, ref root, swcDesktop, out _, needDispatch, out raw))
                    && As<IServiceProvider>(raw, "QueryInterface(IServiceProvider)") is { } provider)
                {
                    Guid topLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
                    Guid shellBrowser = typeof(IShellBrowser).GUID;
                    if (Ok("IServiceProvider.QueryService(STopLevelBrowser)", provider.QueryService(topLevelBrowser, shellBrowser, out raw))
                        && As<IShellBrowser>(raw, "QueryInterface(IShellBrowser)") is { } browser
                        && Ok("IShellBrowser.QueryActiveShellView", browser.QueryActiveShellView(out raw))
                        && As<IFolderView2>(raw, "QueryInterface(IFolderView2)") is { } view)
                    {
                        if (Ok("IFolderView2.GetCurrentFolderFlags", view.GetCurrentFolderFlags(out uint f)))
                            flags = f;
                        if (Ok("IFolderView2.GetViewModeAndIconSize", view.GetViewModeAndIconSize(out int mode, out int size)))
                            (viewMode, iconSize) = (mode, size);
                        if (Ok("IFolderView.GetSpacing", view.GetSpacing(out NativeMethods.Point cell)))
                            spacing = new PixelPoint(cell.X, cell.Y);

                        NativeMethods.Point corner = default;
                        if (listView != 0 && NativeMethods.ClientToScreen(listView, ref corner))
                            origin = new PixelPoint(corner.X, corner.Y);

                        if (Ok("IFolderView.ItemCount", view.ItemCount(AllItems, out int items)))
                        {
                            count = items;
                            complete = ReadPositions(view, items, positions, Ok);
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException)
        {
            Ok(ex.GetType().Name, ex.HResult);
        }
        finally
        {
            for (int i = acquired.Count - 1; i >= 0; i--)
                Marshal.ReleaseComObject(acquired[i]);
        }

        return new IconLayout(
            complete, steps, count, flags is { } value ? $"0x{value:X8}" : null, Has(flags, 0x1000), Has(flags, 0x1), Has(flags, 0x4),
            viewMode, iconSize, spacing, origin, positions, Math.Round(Stopwatch.GetElapsedTime(start).TotalMilliseconds, 1));
    }

    /// <summary>응답이 없을 때의 결과.</summary>
    public static IconLayout Unavailable(string call, int hresult) =>
        new(false, [new ComStep(call, HResults.Describe(hresult))], null, null, null, null, null, null, null, null, null, [], 0);

    private static bool? Has(uint? flags, uint mask) => flags is { } value ? (value & mask) != 0 : null;

    private static bool ReadPositions(IFolderView2 view, int count, List<PixelPoint> positions, Func<string, int, bool> ok)
    {
        for (int i = 0; i < count; i++)
        {
            int hr = view.Item(i, out nint pidl);
            if (hr < 0)
                return ok($"IFolderView.Item[{i}]", hr);
            try
            {
                hr = view.GetItemPosition(pidl, out NativeMethods.Point at);
                if (hr < 0)
                    return ok($"IFolderView.GetItemPosition[{i}]", hr);
                positions.Add(new PixelPoint(at.X, at.Y));
            }
            finally
            {
                Marshal.FreeCoTaskMem(pidl);
            }
        }
        return ok($"IFolderView.GetItemPosition x{count}", 0);
    }

    // 쓰지 않는 메서드는 vtable 자리만 맞춘다. 순서는 Windows SDK의 shobjidl_core.h, exdisp.h, servprov.h를 따른다.
    [ComImport]
    [Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85")]
    [InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IShellWindows
    {
        void Count();
        void Item();
        void NewEnum();
        void Register();
        void RegisterPending();
        void Revoke();
        void OnNavigate();
        void OnActivated();

        [PreserveSig]
        int FindWindowSW(
            ref object location, ref object? root, int windowClass, out int window, int options,
            [MarshalAs(UnmanagedType.IDispatch)] out object? dispatch);
    }

    [ComImport]
    [Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        [PreserveSig]
        int QueryService(in Guid service, in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? instance);
    }

    [ComImport]
    [Guid("000214E2-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        void GetWindow();
        void ContextSensitiveHelp();
        void InsertMenusSB();
        void SetMenuSB();
        void RemoveMenusSB();
        void SetStatusTextSB();
        void EnableModelessSB();
        void TranslateAcceleratorSB();
        void BrowseObject();
        void GetViewStateStream();
        void GetControlWindow();
        void SendControlMsg();

        [PreserveSig]
        int QueryActiveShellView([MarshalAs(UnmanagedType.IUnknown)] out object? view);
    }

    [ComImport]
    [Guid("1AF3A467-214F-4298-908E-06B03E0B39F9")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFolderView2
    {
        void GetCurrentViewMode();
        void SetCurrentViewMode();
        void GetFolder();

        [PreserveSig]
        int Item(int index, out nint pidl);

        [PreserveSig]
        int ItemCount(uint flags, out int count);

        void Items();
        void GetSelectionMarkedItem();
        void GetFocusedItem();

        [PreserveSig]
        int GetItemPosition(nint pidl, out NativeMethods.Point position);

        [PreserveSig]
        int GetSpacing(out NativeMethods.Point spacing);

        void GetDefaultSpacing();
        void GetAutoArrange();
        void SelectItem();
        void SelectAndPositionItems();

        // IFolderView2
        void SetGroupBy();
        void GetGroupBy();
        void SetViewProperty();
        void GetViewProperty();
        void SetTileViewProperties();
        void SetExtendedTileViewProperties();
        void SetText();
        void SetCurrentFolderFlags();

        [PreserveSig]
        int GetCurrentFolderFlags(out uint flags);

        void GetSortColumnCount();
        void SetSortColumns();
        void GetSortColumns();
        void GetItem();
        void GetVisibleItem();
        void GetSelectedItem();
        void GetSelection();
        void GetSelectionState();
        void InvokeVerbOnSelection();
        void SetViewModeAndIconSize();

        [PreserveSig]
        int GetViewModeAndIconSize(out int mode, out int size);
    }
}
