using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace OrcusSolarSystemWallpaperMachine.Host.Tests;

public class DesktopTopologyTests
{
    private const int Shell = 10;
    private static readonly PixelRect Screen = new(-1920, 0, 1920, 1080); // 왼쪽에 보조 모니터

    private static WindowNode Window(nint handle, string name, params WindowNode[] children) =>
        new(handle, name, Shell, 0, 0, true, Screen, children);

    private static WindowNode DefView() => Window(2, "SHELLDLL_DefView", Window(3, "SysListView32"));

    [Fact]
    public void Raised_uses_progman_as_parent_and_child_worker_as_wallpaper()
    {
        DesktopTopology t = DesktopTopology.Classify([Window(1, "Progman", DefView(), Window(4, "WorkerW"))], Screen);

        Assert.Equal(new DesktopTopology(DesktopTopologyKind.Raised, 1, 2, 3, 4), t);
    }

    [Fact]
    public void Legacy_uses_the_worker_right_after_the_icon_host()
    {
        WindowNode[] top =
        [
            Window(9, "WorkerW") with { Visible = false },
            Window(5, "WorkerW", DefView()),
            Window(6, "WorkerW"),
            Window(1, "Progman"),
        ];

        Assert.Equal(new DesktopTopology(DesktopTopologyKind.Legacy, 6, 2, 3, 6), DesktopTopology.Classify(top, Screen));
    }

    [Theory]
    [InlineData("process")]
    [InlineData("hidden")]
    [InlineData("small")]
    public void Legacy_rejects_a_worker_that_cannot_be_the_wallpaper(string defect)
    {
        WindowNode wallpaper = Window(6, "WorkerW");
        wallpaper = defect switch
        {
            "process" => wallpaper with { ProcessId = Shell + 1 },
            "hidden" => wallpaper with { Visible = false },
            _ => wallpaper with { Rect = new PixelRect(0, 0, 1920, 1080) },
        };

        DesktopTopology t = DesktopTopology.Classify([Window(5, "WorkerW", DefView()), wallpaper, Window(1, "Progman")], Screen);

        Assert.Equal(DesktopTopologyKind.Unknown, t.Kind);
        Assert.Equal(0, t.Parent);
    }

    [Fact]
    public void Icons_without_a_wallpaper_worker_are_unsplit()
    {
        // 실측(26200.10251): 숨은 최상위 WorkerW가 여러 개 있어도 배경 창이 아니다.
        DesktopTopology t = DesktopTopology.Classify(
            [Window(9, "WorkerW") with { Visible = false, Rect = new PixelRect(0, 0, 136, 39) }, Window(1, "Progman", DefView())], Screen);

        Assert.Equal(new DesktopTopology(DesktopTopologyKind.Unsplit, 1, 2, 3, 0), t);
    }

    [Fact]
    public void Missing_progman_means_no_shell() =>
        Assert.Equal(DesktopTopologyKind.NoShell, DesktopTopology.Classify([Window(6, "WorkerW")], Screen).Kind);

    [Theory]
    [InlineData(new[] { 2, 7, 4 }, true)]
    [InlineData(new[] { 7, 2, 4 }, false)] // 아이콘 위
    [InlineData(new[] { 2, 4, 7 }, false)] // 정적 배경 아래
    [InlineData(new[] { 2, 4 }, false)]    // 삽입되지 않음
    public void Raised_layer_must_sit_between_icons_and_wallpaper(int[] order, bool valid)
    {
        var topology = new DesktopTopology(DesktopTopologyKind.Raised, 1, 2, 3, 4);

        Assert.Equal(valid, topology.IsLayerOrderValid([.. order.Select(h => Window(h, "x"))], 7));
    }

    [Fact]
    public void Same_hierarchy_detects_order_style_and_leftover_changes()
    {
        WindowNode[] before = [Window(1, "Progman", DefView(), Window(4, "WorkerW"))];

        Assert.True(DesktopTopology.SameHierarchy(before, [Window(1, "Progman", DefView(), Window(4, "WorkerW"))]));
        Assert.False(DesktopTopology.SameHierarchy(before, [Window(1, "Progman", Window(4, "WorkerW"), DefView())]));
        Assert.False(DesktopTopology.SameHierarchy(before, [Window(1, "Progman", DefView(), Window(7, "Layer"), Window(4, "WorkerW"))]));
        Assert.False(DesktopTopology.SameHierarchy(before, [Window(1, "Progman", DefView(), Window(4, "WorkerW") with { Style = 1 })]));
    }

    [Theory]
    [InlineData(0, "0x00000000 S_OK")]
    [InlineData(unchecked((int)0x80070005), "0x80070005 E_ACCESSDENIED")]
    [InlineData(unchecked((int)0x8000FFFF), "0x8000FFFF")]
    public void Hresults_always_show_the_exact_value(int value, string expected) => Assert.Equal(expected, HResults.Describe(value));
}
