using System.Diagnostics;
using System.Windows.Automation;
using SystemBG.Host.Desktop;

namespace DesktopProbe;

/// <summary>IFolderView가 준 위치와 UI Automation 경계를 비교한다. 이름은 요청하지 않는다(V-08, V-09).</summary>
internal static class IconProbe
{
    public static int Run()
    {
        DesktopSnapshot snapshot = DesktopInspector.Capture();
        IconLayout icons = snapshot.Icons;
        if (!icons.Available || icons.ListViewOrigin is not { } origin)
        {
            Console.WriteLine($"IFolderView 조회 실패: {icons.Steps[^1].Call} = {icons.Steps[^1].HResult}");
            return 1;
        }

        var request = new CacheRequest { AutomationElementMode = AutomationElementMode.None };
        request.Add(AutomationElement.BoundingRectangleProperty);
        long start = Stopwatch.GetTimestamp();
        AutomationElementCollection items;
        using (request.Activate())
        {
            AutomationElement list = AutomationElement.FromHandle(snapshot.Topology.ListView);
            items = list.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
        }
        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        Console.WriteLine($"IFolderView {icons.Count}개 {icons.ElapsedMs:F1}ms, UIA {items.Count}개 {elapsed:F1}ms");

        // 보정값(dx, dy)은 모든 아이콘에서 같아야 한다. 중앙값과의 차이가 오차다.
        var offsets = new List<(double X, double Y)>();
        foreach (AutomationElement item in items)
        {
            System.Windows.Rect bounds = item.Cached.BoundingRectangle;
            (double X, double Y) nearest = icons.Positions
                .Select(p => (X: bounds.X - (p.X + origin.X), Y: bounds.Y - (p.Y + origin.Y)))
                .MinBy(d => (d.X * d.X) + (d.Y * d.Y));
            offsets.Add(nearest);
        }
        if (offsets.Count == 0)
            return 1;
        double dx = Median(offsets.Select(o => o.X)), dy = Median(offsets.Select(o => o.Y));
        double worst = offsets.Max(o => Math.Max(Math.Abs(o.X - dx), Math.Abs(o.Y - dy)));
        Console.WriteLine($"보정 dx={dx:F0}px, dy={dy:F0}px, 최대 오차 {worst:F1}px (기준 6px)");

        var hit = new LatencyHistogram();
        for (int i = 0; i < 100; i++)
        {
            PixelPoint p = icons.Positions[i % icons.Positions.Count];
            long begin = Stopwatch.GetTimestamp();
            _ = AutomationElement.FromPoint(new System.Windows.Point(p.X + origin.X, p.Y + origin.Y));
            hit.Add(begin);
        }
        Console.WriteLine($"UIA 점 조회: {hit}, p95 ≤ {hit.Percentile(95)}µs (기준 10000µs)");
        return worst <= 6 && icons.Count == items.Count ? 0 : 1;
    }

    private static double Median(IEnumerable<double> values)
    {
        double[] sorted = [.. values.Order()];
        return sorted[sorted.Length / 2];
    }
}
