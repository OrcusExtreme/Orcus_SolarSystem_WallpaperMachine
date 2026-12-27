using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace DesktopProbe;

/// <param name="Dx">모든 아이콘에 공통인 보정값.</param>
/// <param name="Worst">보정한 뒤에도 남는 가장 큰 차이 [px].</param>
internal readonly record struct IconFit(double Dx, double Dy, double Worst);

/// <summary>IFolderView가 준 위치와 UI Automation 경계를 비교한다. 이름은 요청하지 않는다(V-08, V-09).</summary>
internal static class IconProbe
{
    public static int Run()
    {
        DesktopSnapshot snapshot = DesktopInspector.Capture();
        IconLayout icons = snapshot.Icons;
        if (!icons.Available || icons.ListViewOrigin is not { } origin)
        {
            Console.WriteLine($"IFolderView 조회 실패: {icons.Steps[^1].Call} = {icons.Steps[^1].HResult}, 아이콘 목록 창 0x{snapshot.Topology.ListView:X}");
            return 1;
        }

        long start = Stopwatch.GetTimestamp();
        IReadOnlyList<Rect> items = ReadItemBounds(snapshot.Topology.ListView);
        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        Rect[] bounds = [.. items.Where(IsUsable)];
        Console.WriteLine($"IFolderView {icons.Count}개 {icons.ElapsedMs:F1}ms, UIA {items.Count}개 {elapsed:F1}ms(경계가 없는 항목 {items.Count - bounds.Length}개)");

        if (Compare(icons.Positions, origin, bounds) is not { } fit)
        {
            Console.WriteLine("비교할 아이콘이 없습니다. 바탕 화면 아이콘 표시가 켜져 있는지 확인하십시오.");
            return 1;
        }
        Console.WriteLine($"보정 dx={fit.Dx:F0}px, dy={fit.Dy:F0}px, 최대 오차 {fit.Worst:F1}px (기준 6px)");

        MeasurePointQueries(bounds, snapshot.Topology.ListView);
        return fit.Worst <= 6 && icons.Count == bounds.Length ? 0 : 1;
    }

    /// <summary>목록 창의 항목 경계를 한 번에 읽는다. 항목은 경계만 담고 실제 UI를 가리키지 않는다.</summary>
    internal static IReadOnlyList<Rect> ReadItemBounds(nint listView)
    {
        ArgumentOutOfRangeException.ThrowIfZero(listView);
        // 목록 요소는 요청을 켜기 전에 얻는다. AutomationElementMode.None이 켜진 동안 얻은 요소에는 UI 핸들이 없어
        // FindAll이 "SafeHandle cannot be null (pHandle)"로 실패한다.
        AutomationElement list = AutomationElement.FromHandle(listView);
        var request = new CacheRequest { AutomationElementMode = AutomationElementMode.None };
        request.Add(AutomationElement.BoundingRectangleProperty);
        using (request.Activate())
        {
            AutomationElementCollection items =
                list.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
            return [.. items.Cast<AutomationElement>().Select(item => item.Cached.BoundingRectangle)];
        }
    }

    /// <summary>보정값은 모든 아이콘에서 같아야 하므로 중앙값과의 차이를 오차로 본다. 비교할 것이 없으면 null.</summary>
    internal static IconFit? Compare(IReadOnlyList<PixelPoint> positions, PixelPoint origin, IReadOnlyList<Rect> bounds)
    {
        if (positions.Count == 0 || !bounds.Any(IsUsable))
            return null;
        (double X, double Y)[] offsets =
        [
            .. bounds.Where(IsUsable).Select(b => positions
                .Select(p => (X: b.X - (p.X + origin.X), Y: b.Y - (p.Y + origin.Y)))
                .MinBy(d => (d.X * d.X) + (d.Y * d.Y))),
        ];
        double dx = Median(offsets.Select(o => o.X)), dy = Median(offsets.Select(o => o.Y));
        return new IconFit(dx, dy, offsets.Max(o => Math.Max(Math.Abs(o.X - dx), Math.Abs(o.Y - dy))));
    }

    /// <summary>화면 밖의 항목은 경계가 비어 있거나 무한대로 온다.</summary>
    private static bool IsUsable(Rect r) => !r.IsEmpty && double.IsFinite(r.X + r.Y + r.Width + r.Height) && r is { Width: > 0, Height: > 0 };

    private static void MeasurePointQueries(Rect[] bounds, nint listView)
    {
        Point[] centers = [.. bounds.Select(b => new Point(b.X + (b.Width / 2), b.Y + (b.Height / 2)))];
        int exposed = centers.Count(c => ProbeNative.WindowFromPoint(new NativeMethods.Point { X = (int)c.X, Y = (int)c.Y }) == listView);
        var hit = new LatencyHistogram();
        int failed = 0;
        for (int i = 0; i < 100; i++)
        {
            long begin = Stopwatch.GetTimestamp();
            try
            {
                _ = AutomationElement.FromPoint(centers[i % centers.Length]);
            }
            catch (ElementNotAvailableException)
            {
                failed++;
            }
            hit.Add(begin);
        }
        Console.WriteLine($"UIA 점 조회: {hit}, p95 ≤ {hit.Percentile(95)}µs (기준 10000µs), 실패 {failed}회");
        Console.WriteLine($"가려지지 않은 아이콘 {exposed}/{centers.Length}개{(exposed < centers.Length ? ". 가린 창을 최소화해야 아이콘의 조회 시간이 됩니다." : "")}");
    }

    private static double Median(IEnumerable<double> values)
    {
        double[] sorted = [.. values.Order()];
        return sorted[sorted.Length / 2];
    }
}
