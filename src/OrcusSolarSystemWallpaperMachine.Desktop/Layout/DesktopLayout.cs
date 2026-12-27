using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Layout;

/// <summary>레이어 창 하나가 덮을 자리.</summary>
/// <param name="Id">모니터 이름(예: DISPLAY1). 여러 모니터에 걸치면 span.</param>
/// <param name="Work">작업 표시줄을 뺀 영역.</param>
/// <param name="Scale">배율(96 DPI = 1).</param>
internal sealed record LayerTarget(string Id, PixelRect Bounds, PixelRect Work, double Scale)
{
    /// <param name="mode">설정 <c>layout.monitors</c>: primary, all, span.</param>
    public static IReadOnlyList<LayerTarget> For(string mode, IReadOnlyList<MonitorSnapshot> monitors, TaskbarInfo? taskbar)
    {
        if (monitors.Count == 0)
            return [];
        MonitorSnapshot primary = monitors.FirstOrDefault(m => m.Primary) ?? monitors[0];
        return mode switch
        {
            "all" => [.. monitors.Select(m => Of(m, taskbar))],
            "span" when monitors.Count > 1 => [new LayerTarget("span", DesktopInspector.VirtualScreen(monitors), WorkOf(primary, taskbar), ScaleOf(primary))],
            _ => [Of(primary, taskbar)],
        };
    }

    private static LayerTarget Of(MonitorSnapshot m, TaskbarInfo? taskbar) => new(m.Device.TrimStart('\\', '.'), m.Bounds, WorkOf(m, taskbar), ScaleOf(m));

    private static double ScaleOf(MonitorSnapshot m) => m.DpiX > 0 ? m.DpiX / 96.0 : 1;

    /// <summary>자동으로 숨는 작업 표시줄은 작업 영역에서 빠지지 않으므로 나타날 자리를 직접 비워 둔다.</summary>
    private static PixelRect WorkOf(MonitorSnapshot m, TaskbarInfo? taskbar)
    {
        PixelRect work = m.WorkArea;
        if (taskbar is not { AutoHide: true } bar || !m.Primary)
            return work;
        return bar.Edge switch
        {
            "left" => work with { Left = Math.Max(work.Left, m.Bounds.Left + bar.Rect.Width) },
            "top" => work with { Top = Math.Max(work.Top, m.Bounds.Top + bar.Rect.Height) },
            "right" => work with { Right = Math.Min(work.Right, m.Bounds.Right - bar.Rect.Width) },
            "bottom" => work with { Bottom = Math.Min(work.Bottom, m.Bounds.Bottom - bar.Rect.Height) },
            _ => work,
        };
    }
}

/// <summary>태양계를 놓을 안전 영역(§7.4). 배경은 화면 전체에 그리고, 배치만 이 안에 맞춘다.</summary>
internal static class SafeZone
{
    private const int MinBandIcons = 3;
    private const double MaxBandShare = 0.35;

    /// <param name="icons">아이콘이 차지하는 자리(화면 좌표).</param>
    /// <param name="avoidBands">설정 <c>layout.iconAvoidance = bands</c>.</param>
    public static PixelRect Compute(LayerTarget target, IReadOnlyList<PixelRect> icons, bool avoidBands)
    {
        PixelRect full = target.Work.Intersect(target.Bounds).Inflate(-(int)Math.Round(24 * target.Scale));
        if (!avoidBands)
            return full;

        PixelRect safe = full;
        List<PixelRect> rest = [.. icons.Where(i => i.Intersects(target.Work))];
        int gap = (int)Math.Round(12 * target.Scale);
        // 왼쪽 띠에 든 아이콘을 위쪽 띠에서 다시 세지 않도록 차례로 덜어 낸다.
        int left = Band(rest, target.Work.Left, safe.Width, gap, i => i.Left, i => i.Right);
        if (left > 0)
            safe = safe with { Left = Math.Max(safe.Left, target.Work.Left + left + gap) };
        int right = Band(rest, -target.Work.Right, safe.Width, gap, i => -i.Right, i => -i.Left);
        if (right > 0)
            safe = safe with { Right = Math.Min(safe.Right, target.Work.Right - right - gap) };
        int top = Band(rest, target.Work.Top, safe.Height, gap, i => i.Top, i => i.Bottom);
        if (top > 0)
            safe = safe with { Top = Math.Max(safe.Top, target.Work.Top + top + gap) };

        // 너무 좁아지면 작게 그리는 대신 회피를 포기한다.
        return Math.Min(safe.Width, safe.Height) < 2 * 160 * target.Scale ? full : safe;
    }

    /// <summary>한쪽 가장자리에서 끊기지 않고 이어지는 아이콘 묶음의 두께. 띠가 아니면 0.</summary>
    /// <param name="near">가장자리에서 먼 쪽으로 커지는 좌표.</param>
    private static int Band(List<PixelRect> icons, int edge, int extent, int gap, Func<PixelRect, int> near, Func<PixelRect, int> far)
    {
        int reach = edge;
        var band = new List<PixelRect>();
        foreach (PixelRect icon in icons.OrderBy(near))
        {
            // 첫 줄은 가장자리에서 조금 떨어져 있고, 다음 줄은 앞줄에 붙어 있다.
            if (near(icon) > reach + (band.Count == 0 ? 3 * gap : 2 * gap))
                break;
            band.Add(icon);
            reach = Math.Max(reach, far(icon));
        }

        int thickness = reach - edge;
        if (band.Count < MinBandIcons || thickness > MaxBandShare * extent)
            return 0;
        icons.RemoveAll(band.Contains);
        return thickness;
    }
}

/// <summary>상세 패널을 놓을 자리(§4.9.2).</summary>
internal static class PanelPlacement
{
    /// <param name="body">천체의 화면 사각형.</param>
    /// <param name="sunX">태양의 화면 x. 화면에 없으면 null.</param>
    /// <param name="size">패널의 크기 [물리 px].</param>
    public static PixelRect Place(PixelRect body, int? sunX, PixelPoint size, PixelRect work, double scale)
    {
        PixelRect area = work.Inflate(-(int)Math.Round(12 * scale));
        int gap = (int)Math.Round(16 * scale), centerX = (body.Left + body.Right) / 2, centerY = (body.Top + body.Bottom) / 2;
        int rightAt = body.Right + gap, leftAt = body.Left - gap - size.X;
        // 태양 반대쪽을 먼저 쓴다. 그쪽에 자리가 없으면 반대편, 둘 다 없으면 화면 안으로 민다.
        bool preferRight = centerX >= (sunX ?? ((area.Left + area.Right) / 2));
        bool fitsRight = rightAt + size.X <= area.Right, fitsLeft = leftAt >= area.Left;
        int x = preferRight ? (fitsRight || !fitsLeft ? rightAt : leftAt) : (fitsLeft || !fitsRight ? leftAt : rightAt);
        int left = Clamp(x, area.Left, area.Right - size.X);
        int top = Clamp(centerY - (size.Y / 3), area.Top, area.Bottom - size.Y);
        return new PixelRect(left, top, left + size.X, top + size.Y);
    }

    // 패널이 영역보다 크면 왼쪽 위를 맞춘다.
    private static int Clamp(int value, int low, int high) => Math.Max(low, Math.Min(value, high));
}
