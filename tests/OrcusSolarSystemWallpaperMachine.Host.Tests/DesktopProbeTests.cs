using DesktopProbe;

namespace OrcusSolarSystemWallpaperMachine.Host.Tests;

public class DesktopProbeTests
{
    [Theory]
    [InlineData("layer")]
    [InlineData("layer --send-052c --content webview")]
    [InlineData("input --backend llhook")]
    [InlineData("icons")]
    [InlineData("policy")]
    [InlineData("restore --reapply-wallpaper")]
    public void Nothing_runs_without_the_interactive_flag(string command)
    {
        FormatException ex = Assert.Throws<FormatException>(() => ProbeOptions.Parse(command.Split(' ')));

        Assert.Contains("--interactive", ex.Message);
    }

    [Fact]
    public void Defaults_are_the_least_intrusive()
    {
        ProbeOptions options = ProbeOptions.Parse(["layer", "--interactive"]);

        Assert.Equal(30, options.Seconds);
        Assert.False(options.SendSplitMessage);
        Assert.False(options.ReapplyWallpaper);
        Assert.False(options.LayeredFix);
        Assert.Equal(LayerContent.Color, options.Content);
        Assert.Equal(InputBackend.RawInput, ProbeOptions.Parse(["input", "--interactive"]).Backend);
    }

    [Fact]
    public void Options_are_read_in_any_order()
    {
        ProbeOptions options = ProbeOptions.Parse(["layer", "--content", "webview", "--interactive", "--no-layered", "--seconds", "600"]);

        Assert.Equal(LayerContent.WebView, options.Content);
        Assert.False(options.Layered);
        Assert.Equal(600, options.Seconds);
        Assert.True(ProbeOptions.Parse(["layer", "--layered-fix", "--interactive"]) is { LayeredFix: true, Layered: true });
    }

    [Theory]
    [InlineData("")]
    [InlineData("explorer --interactive")]
    [InlineData("layer --interactive --seconds 0")]
    [InlineData("layer --interactive --seconds 601")]
    [InlineData("layer --interactive --seconds")]
    [InlineData("layer --interactive --backend llhook")]
    [InlineData("layer --interactive --no-layered --layered-fix")]
    [InlineData("icons --interactive --layered-fix")]
    [InlineData("input --interactive --send-052c")]
    [InlineData("input --interactive --backend driver")]
    public void Invalid_arguments_are_rejected(string command) =>
        Assert.Throws<FormatException>(() => ProbeOptions.Parse(command.Split(' ', StringSplitOptions.RemoveEmptyEntries)));

    [Fact]
    public void Histogram_reports_bucket_upper_bounds()
    {
        var histogram = new LatencyHistogram();
        Assert.Null(histogram.Percentile(99));

        for (int i = 0; i < 99; i++)
            histogram.AddMicroseconds(4.5);
        histogram.AddMicroseconds(1_000_000);

        Assert.Equal(5, histogram.Percentile(50));
        Assert.Equal(5, histogram.Percentile(99));
        Assert.Equal(20_001, histogram.Percentile(100));
        Assert.Equal(1_000_000, histogram.MaxMicroseconds);
        Assert.Equal(100, histogram.Count);
    }
}
