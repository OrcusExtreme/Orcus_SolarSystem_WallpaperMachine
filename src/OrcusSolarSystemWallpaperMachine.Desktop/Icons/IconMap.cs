using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Icons;

/// <summary>IFolderView가 준 위치 점에서 아이콘과 이름이 차지하는 사각형까지의 보정.</summary>
/// <param name="Worst">보정한 뒤에도 남는 가장 큰 차이 [px].</param>
internal readonly record struct IconCalibration(int Dx, int Dy, int Width, int Height, double Worst)
{
    /// <summary>이보다 어긋나면 보정을 믿지 않는다(V-08 기준).</summary>
    public const double Tolerance = 6;

    /// <summary>
    /// 같은 순간의 위치와 실제 경계를 짝지어 보정값을 구한다(§4.6.1). 보기 모드와 아이콘 크기마다 달라 상수로 두지 않는다.
    /// </summary>
    /// <param name="positions">목록 창 기준 위치.</param>
    /// <param name="origin">목록 창의 화면 좌표.</param>
    /// <param name="bounds">화면 좌표의 경계. 순서는 위치와 달라도 된다.</param>
    /// <param name="reach">이보다 먼 짝은 같은 아이콘으로 보지 않는다. 격자 간격의 절반.</param>
    /// <returns>비교할 것이 없거나 오차가 기준을 넘으면 null.</returns>
    public static IconCalibration? Fit(IReadOnlyList<PixelPoint> positions, PixelPoint origin, IReadOnlyList<PixelRect> bounds, PixelPoint reach)
    {
        if (positions.Count == 0)
            return null;
        var pairs = new List<(int X, int Y, PixelRect Bounds)>(bounds.Count);
        foreach (PixelRect b in bounds)
        {
            (int X, int Y) = positions
                .Select(p => (X: b.Left - p.X - origin.X, Y: b.Top - p.Y - origin.Y))
                .MinBy(d => ((long)d.X * d.X) + ((long)d.Y * d.Y));
            if (Math.Abs(X) <= reach.X && Math.Abs(Y) <= reach.Y)
                pairs.Add((X, Y, b));
        }

        if (pairs.Count == 0)
            return null;
        int dx = Median(pairs.Select(p => p.X)), dy = Median(pairs.Select(p => p.Y));
        double worst = pairs.Max(p => Math.Max(Math.Abs(p.X - dx), Math.Abs(p.Y - dy)));
        return worst <= Tolerance
            ? new IconCalibration(dx, dy, pairs.Max(p => p.Bounds.Width), pairs.Max(p => p.Bounds.Height), worst)
            : null;
    }

    private static int Median(IEnumerable<int> values)
    {
        int[] sorted = [.. values.Order()];
        return sorted[sorted.Length / 2];
    }
}

/// <summary>아이콘이 차지하는 자리. 만든 뒤에는 바뀌지 않으므로 여러 스레드가 함께 읽는다.</summary>
/// <param name="Rects">화면 좌표. 여유까지 포함한다.</param>
internal sealed record IconMap(IReadOnlyList<PixelRect> Rects)
{
    /// <summary>바탕 화면 아이콘 표시가 꺼져 있다.</summary>
    public static IconMap Empty { get; } = new([]);

    private readonly PixelRect _all = Rects.Count == 0 ? default : Rects.Aggregate((a, b) => a.Union(b));

    public bool Blocks(PixelPoint at)
    {
        if (!_all.Contains(at))
            return false;
        foreach (PixelRect rect in Rects)
        {
            if (rect.Contains(at))
                return true;
        }

        return false;
    }

    /// <param name="calibration">null이면 격자 칸 전체를 넉넉하게 잡는다.</param>
    /// <returns>위치를 읽지 못했으면 null.</returns>
    public static IconMap? Build(IconLayout layout, IconCalibration? calibration, double scale)
    {
        if (layout.IconsHidden == true)
            return Empty;
        if (!layout.Available || layout.ListViewOrigin is not { } origin)
            return null;

        PixelPoint cell = layout.Spacing is { X: > 0, Y: > 0 } spacing ? spacing : new PixelPoint((int)(100 * scale), (int)(100 * scale));
        int icon = layout.IconSize ?? cell.X;
        // 위치 점은 아이콘의 왼쪽 위이고 이름은 칸 전체를 쓴다. 재지 못했을 때는 칸의 왼쪽 끝까지 넓힌다.
        (int dx, int dy, int width, int height, int margin) = calibration is { } c
            ? (c.Dx, c.Dy, c.Width, c.Height, (int)Math.Ceiling(4 * scale))
            : (-Math.Max(0, (cell.X - icon) / 2), 0, cell.X, cell.Y, (int)Math.Ceiling(8 * scale));
        return new IconMap(
        [
            .. layout.Positions.Select(p =>
            {
                int left = p.X + origin.X + dx, top = p.Y + origin.Y + dy;
                return new PixelRect(left, top, left + width, top + height).Inflate(margin);
            }),
        ]);
    }
}
