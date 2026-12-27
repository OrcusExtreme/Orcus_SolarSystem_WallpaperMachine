using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Automation;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Icons;

/// <summary>아이콘 배치를 읽는 방법. 시험에서는 가짜로 바꾼다.</summary>
internal interface IIconSource
{
    /// <summary>IFolderView로 읽는다. 약 30ms.</summary>
    IconLayout ReadLayout(nint listView);

    /// <summary>UI Automation으로 실제 경계를 읽는다. 약 110ms이므로 보정할 때만 쓴다.</summary>
    IReadOnlyList<PixelRect> ReadBounds(nint listView);

    /// <summary>한 점이 아이콘 위인가. 약 2ms.</summary>
    bool IsIconAt(PixelPoint at);
}

/// <summary>실제 바탕화면의 아이콘. 이름은 요청하지 않는다. STA 스레드에서 부른다.</summary>
internal sealed class ShellIconSource : IIconSource
{
    public IconLayout ReadLayout(nint listView) => IconLayoutReader.Read(listView);

    public IReadOnlyList<PixelRect> ReadBounds(nint listView)
    {
        if (listView == 0)
            return [];
        // 목록 요소는 요청을 켜기 전에 얻는다. AutomationElementMode.None이 켜진 동안 얻은 요소에는 UI 핸들이 없어
        // FindAll이 "SafeHandle cannot be null (pHandle)"로 실패한다.
        AutomationElement list = AutomationElement.FromHandle(listView);
        var request = new CacheRequest { AutomationElementMode = AutomationElementMode.None };
        request.Add(AutomationElement.BoundingRectangleProperty);
        using (request.Activate())
        {
            AutomationElementCollection items =
                list.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
            // 화면 밖의 항목은 경계가 비어 있거나 무한대로 온다. 그런 항목은 위치 점과 칸 크기로 회피한다.
            return [.. items.Cast<AutomationElement>().Select(i => i.Cached.BoundingRectangle).Where(IsUsable).Select(ToPixels)];
        }
    }

    public bool IsIconAt(PixelPoint at) =>
        AutomationElement.FromPoint(new Point(at.X, at.Y)).Current.ControlType == ControlType.ListItem;

    private static bool IsUsable(Rect r) => !r.IsEmpty && double.IsFinite(r.X + r.Y + r.Width + r.Height) && r is { Width: > 0, Height: > 0 };

    private static PixelRect ToPixels(Rect r) => new((int)Math.Floor(r.Left), (int)Math.Floor(r.Top), (int)Math.Ceiling(r.Right), (int)Math.Ceiling(r.Bottom));
}

/// <summary>
/// 아이콘 위치 지도를 최신으로 유지한다. 읽기에 실패하면 지난 지도를 그대로 쓴다. 한 스레드에서만 <see cref="Refresh"/>를 부르고, 읽기는 어디서나 한다.
/// 아이콘을 읽지 못해도 앱은 돌아야 하므로 어떤 예외도 밖으로 내보내지 않고 <paramref name="failed"/>로 알린다.
/// </summary>
/// <param name="failed">읽기에 실패했을 때. 되풀이되는 실패로 기록이 넘치지 않게 예외 종류마다 한 번만 부른다. 읽은 스레드에서 부른다.</param>
internal sealed class IconTracker(IIconSource source, Action<Exception>? failed = null)
{
    /// <summary>이만큼 연속으로 실패하면 지도를 믿지 않고 한 점씩 묻는다.</summary>
    public const int MaxFailures = 3;

    private sealed record CalibrationKey(int? IconSize, int? ViewMode, PixelPoint? Spacing, double Scale);

    private volatile IconMap? _map;
    private volatile int _failures;
    private CalibrationKey? _key;
    private readonly ConcurrentDictionary<Type, bool> _reported = new();

    /// <summary>한 번도 읽지 못했으면 null.</summary>
    public IconMap? Map => _map;

    public int Failures => _failures;

    /// <summary>마지막으로 잰 보정. 기본값을 쓰는 중이면 null.</summary>
    public IconCalibration? Calibration { get; private set; }

    /// <returns>지도가 바뀌었으면 true.</returns>
    public bool Refresh(nint listView, double scale)
    {
        IconMap? next = null;
        try
        {
            IconLayout layout = source.ReadLayout(listView);
            if (layout is { Available: true, IconsHidden: not true })
                Calibrate(layout, listView, scale);
            next = IconMap.Build(layout, Calibration, scale);
        }
        catch (Exception ex)
        {
            Report(ex); // 아래에서 실패로 센다.
        }

        if (next is null)
        {
            _failures++;
            return false;
        }

        _failures = 0;
        if (_map is { } old && old.Rects.SequenceEqual(next.Rects))
            return false;
        _map = next;
        return true;
    }

    /// <summary>한 점이 아이콘 위인가. 알 수 없으면 아이콘으로 본다(아이콘의 클릭을 가로채지 않는 쪽이 안전하다).</summary>
    /// <param name="ask">지도를 쓰지 않고 매번 묻는다(설정 <c>interaction.iconGuard = uia</c>).</param>
    public bool Blocks(PixelPoint at, bool ask = false)
    {
        if (!ask && _failures < MaxFailures)
            return _map?.Blocks(at) ?? true;
        try
        {
            return source.IsIconAt(at);
        }
        catch (Exception ex)
        {
            Report(ex);
            return true;
        }
    }

    private void Calibrate(IconLayout layout, nint listView, double scale)
    {
        var key = new CalibrationKey(layout.IconSize, layout.ViewMode, layout.Spacing, scale);
        if (key == _key && Calibration is not null)
            return;
        (_key, Calibration) = (key, null);
        if (layout is not { ListViewOrigin: { } origin, Positions.Count: > 0 })
            return;
        PixelPoint reach = layout.Spacing is { X: > 0, Y: > 0 } cell ? new PixelPoint(cell.X / 2, cell.Y / 2) : new PixelPoint(50, 50);
        try
        {
            Calibration = IconCalibration.Fit(layout.Positions, origin, source.ReadBounds(listView), reach);
        }
        catch (Exception ex)
        {
            Report(ex); // 위치는 읽었으므로 넉넉한 기본값으로 계속한다. 다음 갱신 때 다시 잰다.
        }
    }

    // 여기서 UI Automation의 예외 형식으로 가르지 않는다. 그 어셈블리를 불러오지 못한 것이 원인이면 가르는 코드가 다시 실패한다.
    private void Report(Exception ex)
    {
        if (_reported.TryAdd(ex.GetType(), true))
            failed?.Invoke(ex);
    }
}
