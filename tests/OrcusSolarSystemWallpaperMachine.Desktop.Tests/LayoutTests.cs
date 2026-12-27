using OrcusSolarSystemWallpaperMachine.Desktop.Layout;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Tests;

public class LayoutTests
{
    private static readonly MonitorSnapshot Main = new(@"\\.\DISPLAY1", true, new(0, 0, 1920, 1080), new(0, 0, 1920, 1032), 96, 96, 60, null);
    private static readonly MonitorSnapshot Side = new(@"\\.\DISPLAY2", false, new(-2560, -200, 0, 1240), new(-2560, -200, 0, 1168), 144, 144, 60, null);

    private static readonly LayerTarget Target = LayerTarget.For("primary", [Side, Main], null)[0];

    private static PixelRect Icon(int column, int row) => new((column * 76) + 4, (row * 100) + 4, (column * 76) + 76, (row * 100) + 90);

    private static PixelRect[] Column(int column, int count) => [.. Enumerable.Range(0, count).Select(r => Icon(column, r))];

    [Fact]
    public void Each_mode_covers_the_expected_monitors()
    {
        Assert.Equal(new LayerTarget("DISPLAY1", Main.Bounds, Main.WorkArea, 1), Target);
        Assert.Equal([("DISPLAY2", 1.5), ("DISPLAY1", 1.0)], LayerTarget.For("all", [Side, Main], null).Select(t => (t.Id, t.Scale)));

        LayerTarget span = Assert.Single(LayerTarget.For("span", [Side, Main], null));
        Assert.Equal((new PixelRect(-2560, -200, 1920, 1240), Main.WorkArea), (span.Bounds, span.Work)); // 태양계는 주 모니터에
        Assert.Equal("DISPLAY1", LayerTarget.For("span", [Main], null)[0].Id);
        Assert.Empty(LayerTarget.For("primary", [], null));
    }

    [Theory]
    [InlineData("bottom", 0, 0, 1920, 1032)]
    [InlineData("top", 0, 48, 1920, 1080)]
    [InlineData("left", 48, 0, 1920, 1080)]
    [InlineData("right", 0, 0, 1872, 1080)]
    public void Room_is_kept_for_a_taskbar_that_hides(string edge, int left, int top, int right, int bottom)
    {
        MonitorSnapshot monitor = Main with { WorkArea = Main.Bounds };
        PixelRect bar = edge is "left" or "right" ? new(0, 0, 48, 1080) : new(0, 0, 1920, 48);

        Assert.Equal(new PixelRect(left, top, right, bottom), LayerTarget.For("primary", [monitor], new TaskbarInfo(edge, bar, true))[0].Work);
        Assert.Equal(monitor.Bounds, LayerTarget.For("primary", [monitor], new TaskbarInfo(edge, bar, false))[0].Work);
    }

    [Fact]
    public void Columns_of_icons_move_the_safe_zone_aside()
    {
        PixelRect safe = SafeZone.Compute(Target, [.. Column(0, 9), .. Column(1, 4)], avoidBands: true);

        Assert.Equal(new PixelRect(152 + 12, 24, 1896, 1008), safe);
        Assert.Equal(new PixelRect(24, 24, 1896, 1008), SafeZone.Compute(Target, Column(0, 9), avoidBands: false));
    }

    [Fact]
    public void A_few_scattered_icons_do_not_make_a_band()
    {
        var full = new PixelRect(24, 24, 1896, 1008);

        Assert.Equal(full, SafeZone.Compute(Target, Column(0, 2), true));
        Assert.Equal(full, SafeZone.Compute(Target, [Icon(10, 3), Icon(11, 4), Icon(12, 5), Icon(10, 6)], true));
        Assert.Equal(full, SafeZone.Compute(Target, [], true));
        Assert.Equal(full, SafeZone.Compute(Target, Column(-30, 9), true)); // 다른 모니터의 아이콘
    }

    [Fact]
    public void Right_and_top_bands_are_avoided_too()
    {
        PixelRect[] right = [.. Enumerable.Range(0, 5).Select(r => Icon(0, r).Offset(1920 - 80, 0))];
        PixelRect[] top = [.. Enumerable.Range(5, 6).Select(c => Icon(c, 0))];

        PixelRect safe = SafeZone.Compute(Target, [.. right, .. top], true);

        Assert.Equal(1844 - 12, safe.Right);
        Assert.Equal(90 + 12, safe.Top);
    }

    [Fact]
    public void A_desktop_full_of_icons_gives_up_avoiding()
    {
        PixelRect[] all = [.. Enumerable.Range(0, 25).SelectMany(c => Column(c, 10))];

        Assert.Equal(new PixelRect(24, 24, 1896, 1008), SafeZone.Compute(Target, all, true));
    }

    [Fact]
    public void The_panel_opens_away_from_the_sun()
    {
        var size = new PixelPoint(380, 500);
        PixelRect right = PanelPlacement.Place(new(1200, 500, 1220, 520), 960, size, Main.WorkArea, 1);
        PixelRect left = PanelPlacement.Place(new(700, 500, 720, 520), 960, size, Main.WorkArea, 1);

        Assert.Equal(1220 + 16, right.Left);
        Assert.Equal(700 - 16, left.Right);
        Assert.Equal((380, 500), (right.Width, right.Height));
    }

    [Theory]
    [InlineData(1890, 10)]
    [InlineData(5, 1020)]
    [InlineData(960, 540)]
    public void The_panel_always_stays_on_screen(int x, int y)
    {
        PixelRect panel = PanelPlacement.Place(new(x - 8, y - 8, x + 8, y + 8), 960, new PixelPoint(380, 700), Main.WorkArea, 1);

        Assert.True(Main.WorkArea.Contains(panel));
    }

    [Fact]
    public void A_panel_taller_than_the_screen_shows_its_top() =>
        Assert.Equal(12, PanelPlacement.Place(new(900, 500, 916, 516), null, new PixelPoint(380, 3000), Main.WorkArea, 1).Top);
}
