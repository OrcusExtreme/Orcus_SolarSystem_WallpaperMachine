using System.Text;
using DesktopProbe;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace OrcusSolarSystemWallpaperMachine.Host.Tests;

public class LayerDiagnosisTests
{
    private const uint Marker = 0xF0901E, Other = 0x202020;

    private static PixelSample[] Samples(int count, uint screen, uint surface, bool exposed) =>
        [.. Enumerable.Repeat(new PixelSample(default, screen, surface, "x", exposed), count)];

    [Theory]
    [InlineData(Marker, Marker, true, true, "Visible")]
    [InlineData(Other, Marker, true, true, "NotComposed")]
    [InlineData(Other, LayerDiagnosis.InvalidColor, true, true, "NotPainted")]
    [InlineData(Other, Other, true, true, "NotPainted")]
    [InlineData(Other, Marker, false, true, "Covered")]
    [InlineData(Other, Marker, true, false, "SamplingError")]
    [InlineData(Marker, Marker, true, false, "Visible")] // 표식 색을 읽었다면 읽기는 되는 것이다.
    public void Each_cause_has_its_own_verdict(uint screen, uint surface, bool exposed, bool samplingOk, string expected) =>
        Assert.Equal(expected, LayerDiagnosis.Judge(Samples(16, screen, surface, exposed), Marker, samplingOk).ToString());

    [Fact]
    public void Covered_points_do_not_hide_a_visible_layer()
    {
        PixelSample[] samples = [.. Samples(12, Other, Marker, exposed: false), .. Samples(3, Marker, Marker, exposed: true), .. Samples(1, Other, Marker, exposed: true)];

        Assert.Equal(LayerVerdict.Visible, LayerDiagnosis.Judge(samples, Marker, samplingOk: true));
    }

    [Fact]
    public void A_match_under_another_program_is_not_evidence()
    {
        Assert.Equal(LayerVerdict.Covered, LayerDiagnosis.Judge(Samples(16, Marker, Marker, exposed: false), Marker, samplingOk: true));
    }

    [Fact]
    public void Grid_has_sixteen_points_inside_the_monitor()
    {
        PixelPoint[] grid = LayerDiagnosis.Grid(new PixelRect(-1920, 0, 0, 1080));

        Assert.Equal(16, grid.Distinct().Count());
        Assert.Equal(new PixelPoint(-1536, 216), grid[0]);
        Assert.Equal(new PixelPoint(-384, 864), grid[^1]);
    }

    [Fact]
    public void Colors_are_printed_as_rgb()
    {
        Assert.Equal("#1E90F0", LayerDiagnosis.Hex(Marker));
        Assert.Equal("없음", LayerDiagnosis.Hex(LayerDiagnosis.InvalidColor));
        Assert.Equal("#202020 2곳, #1E90F0 1곳", LayerDiagnosis.Colors([Other, Marker, Other]));
    }

    [Fact]
    public void Styles_are_named()
    {
        Assert.Equal("WS_CHILD | WS_VISIBLE | WS_DISABLED | WS_CLIPCHILDREN", WindowReport.StyleNames(0x5A000000));
        Assert.Equal("WS_EX_TOOLWINDOW | WS_EX_NOREDIRECTIONBITMAP", WindowReport.ExStyleNames(0x00200080));
        Assert.Equal("-", WindowReport.ExStyleNames(0));
    }

    [Fact]
    public void Describing_a_missing_window_does_not_throw() => Assert.Contains("읽기 실패", WindowReport.Describe("x", 0));

    /// <summary>매니페스트에 supportedOS가 없으면 자식 창에 WS_EX_LAYERED를 적용할 때 오류 87로 실패한다.</summary>
    [Fact]
    public void The_probe_declares_windows_10_support() =>
        Assert.Contains("{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}", Encoding.ASCII.GetString(File.ReadAllBytes(typeof(ProbeOptions).Assembly.Location)));
}
