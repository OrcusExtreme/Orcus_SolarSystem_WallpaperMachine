using OrcusSolarSystemWallpaperMachine.Host.Desktop;
using OrcusSolarSystemWallpaperMachine.Ipc;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Input;

/// <param name="Candidates">커서 밑의 천체. 가까운 순서.</param>
/// <param name="Ambiguous">하나로 정할 수 없어 목록에서 고르게 해야 한다.</param>
internal sealed record BodyHit(string? Body, IReadOnlyList<string> Candidates, bool Ambiguous)
{
    public static BodyHit None { get; } = new(null, [], false);
}

/// <summary>화면이 알린 천체 위치 한 벌. 만든 뒤에는 바뀌지 않는다.</summary>
/// <param name="Bounds">레이어의 화면 좌표. 천체 좌표는 이 왼쪽 위에서 잰 물리 픽셀이다.</param>
internal sealed record BodyRegions(PixelRect Bounds, double Scale, IReadOnlyList<HitRegion> Regions, Func<string, string?> KindOf)
{
    /// <summary>천체의 화면 사각형. 없으면 null.</summary>
    public PixelRect? Find(string id)
    {
        if (Regions.FirstOrDefault(r => r.Id == id) is not { } region)
            return null;
        int x = Bounds.Left + (int)Math.Round(region.Cx), y = Bounds.Top + (int)Math.Round(region.Cy), r = (int)Math.Ceiling(region.R);
        return new PixelRect(x - r, y - r, x + r, y + r);
    }
}

/// <summary>커서 밑의 천체. 규칙은 화면의 <c>core/hit.js</c>와 같고, 두 결과가 같은지는 테스트가 확인한다.</summary>
internal static class BodyHitTester
{
    private const double CoincidentPx = 12, ScoreTie = 0.15, ExitMarginPx = 4;

    /// <param name="selected">거리가 같으면 선택된 천체가 먼저다.</param>
    /// <param name="hovered">가리키던 천체. 경계에서 떨리지 않게 조금 벗어나도 유지한다.</param>
    public static BodyHit Test(BodyRegions map, PixelPoint at, string? selected, string? hovered = null)
    {
        double x = at.X - map.Bounds.Left, y = at.Y - map.Bounds.Top;
        var found = new List<(HitRegion Region, double Score)>();
        HitRegion? sticky = null;
        foreach (HitRegion region in map.Regions)
        {
            double distance = Math.Sqrt(((region.Cx - x) * (region.Cx - x)) + ((region.Cy - y) * (region.Cy - y)));
            if (distance <= region.R)
                found.Add((region, distance / region.R));
            else if (region.Id == hovered && distance <= region.R + (ExitMarginPx * map.Scale))
                sticky = region;
        }

        if (found.Count == 0)
            return sticky is null ? BodyHit.None : new BodyHit(sticky.Id, [sticky.Id], false);

        found.Sort((a, b) =>
        {
            int order = a.Score.CompareTo(b.Score);
            if (order == 0)
                order = (b.Region.Id == selected).CompareTo(a.Region.Id == selected);
            if (order == 0)
                order = Order(map.KindOf(a.Region.Id)).CompareTo(Order(map.KindOf(b.Region.Id)));
            return order != 0 ? order : string.CompareOrdinal(a.Region.Id, b.Region.Id);
        });

        bool ambiguous = false;
        if (found.Count > 1)
        {
            (HitRegion first, double firstScore) = found[0];
            (HitRegion second, double secondScore) = found[1];
            double apart = Math.Sqrt(((first.Cx - second.Cx) * (first.Cx - second.Cx)) + ((first.Cy - second.Cy) * (first.Cy - second.Cy)));
            ambiguous = apart < CoincidentPx * map.Scale || secondScore - firstScore < ScoreTie;
        }

        return new BodyHit(found[0].Region.Id, [.. found.Select(f => f.Region.Id)], ambiguous);
    }

    private static int Order(string? kind) => kind switch
    {
        "planet" => 0,
        "star" => 1,
        "dwarf_planet" => 2,
        "dwarf_candidate" => 3,
        "asteroid" or "comet" => 4,
        "moon" => 5,
        "spacecraft" => 6,
        _ => 7,
    };
}
