using System.Text.Json.Nodes;

namespace OrcusSolarSystemWallpaperMachine.Ui.Tests;

/// <summary>바탕화면에서 아이콘을 피해 놓기(계획서 §7.4). 단위는 CSS px.</summary>
public class DesktopLayoutTests
{
    private sealed record Box(double X, double Y, double W, double H)
    {
        public static Box Of(JsonNode node, double w, double h) => new(node["x"]!.GetValue<double>(), node["y"]!.GetValue<double>(), w, h);

        public bool Overlaps(Box o) => X < o.X + o.W && o.X < X + W && Y < o.Y + o.H && o.Y < Y + H;

        public bool Inside(Box o) => X >= o.X && Y >= o.Y && X + W <= o.X + o.W && Y + H <= o.Y + o.H;
    }

    private static readonly Box Screen = new(0, 0, 1000, 700);

    [Fact]
    public void Physical_pixels_become_css_pixels()
    {
        JsonNode r = Js.Run("return desktop.toCssLayout(input, 1.5);", new
        {
            monitorId = "DISPLAY1", safeZonePx = new { x = 150, y = 30, w = 1500, h = 900 }, workAreaPx = new { x = 0, y = 0, w = 1920, h = 1032 },
            iconRectsPx = new[] { new { x = -3, y = 6, w = 120, h = 150 } },
        });

        Assert.Equal("""{"x":100,"y":20,"w":1000,"h":600}""", r["safe"]!.ToJsonString());
        Assert.Equal("""{"x":0,"y":0,"w":1280,"h":688}""", r["clear"]!.ToJsonString());
        Assert.Equal("""{"x":-2,"y":4,"w":80,"h":100}""", r["avoid"]![0]!.ToJsonString());
    }

    [Fact]
    public void The_status_text_takes_the_first_corner_without_icons()
    {
        static Box Place(params Box[] icons) => Box.Of(
            Js.Run("return desktop.placeHud({ w: 200, h: 80 }, input);", new { clear = Screen, avoid = icons }), 200, 80);

        Box topLeft = new(0, 0, 90, 700), topRight = new(900, 0, 100, 200), bottomRight = new(900, 600, 100, 100);
        Assert.Equal(new Box(20, 20, 200, 80), Place());
        Assert.Equal(new Box(780, 20, 200, 80), Place(topLeft));
        Assert.Equal(new Box(780, 600, 200, 80), Place(topLeft, topRight));
        // 모든 귀퉁이에 아이콘이 있으면 가장 적게 가리는 곳
        Assert.Equal(new Box(20, 600, 200, 80), Place(new(0, 0, 200, 200), topRight, bottomRight, new(0, 660, 40, 40)));
    }

    [Theory]
    [InlineData(500, 350)]
    [InlineData(60, 60)]
    [InlineData(950, 350)]
    public void A_tooltip_moves_off_the_icons_when_another_side_is_free(double x, double y)
    {
        // 평소에 고르는 자리를 아이콘으로 막는다.
        const string place = "return hit.placeTooltip({ x: input.x, y: input.y, r: 5 }, { w: 200, h: 90 }, input.screen, input.avoid);";
        Box usual = Box.Of(Js.Run(place, new { x, y, screen = Screen, avoid = Array.Empty<Box>() }), 200, 90);
        var icon = new Box(usual.X + 80, usual.Y + 30, 40, 30);

        Box moved = Box.Of(Js.Run(place, new { x, y, screen = Screen, avoid = new[] { icon } }), 200, 90);

        Assert.True(moved.Inside(Screen));
        Assert.False(moved.Overlaps(icon));
    }

    [Fact]
    public void A_tooltip_with_no_free_side_covers_as_little_as_it_can_and_stays_on_screen()
    {
        Box[] icons = [new(0, 0, 1000, 340), new(0, 360, 480, 340), new(520, 360, 480, 40)];

        Box at = Box.Of(Js.Run("return hit.placeTooltip({ x: 500, y: 350, r: 5 }, { w: 200, h: 90 }, input.screen, input.icons);", new { screen = Screen, icons }), 200, 90);

        Assert.True(at.Inside(Screen));
        Assert.Equal(517, at.X); // 오른쪽 아래의 아이콘이 가장 얇다
        Assert.Equal(354, at.Y);
    }

    [Fact]
    public void Names_are_not_written_over_icons()
    {
        JsonNode r = Js.Run("""
            const item = { id: 'mars', x: 500, y: 350, r: 6, w: 60, h: 16 }, screen = input.screen;
            const usual = hit.placeLabels([item], screen, new Map())[0];
            const icon = { x: usual.x, y: usual.y, w: 60, h: 16 };
            return { usual, moved: hit.placeLabels([item], screen, new Map(), false, [icon]), hidden: hit.placeLabels([item], screen, new Map(), false, [screen]).length };
            """, new { screen = Screen });

        Box usual = Box.Of(r["usual"]!, 60, 16), moved = Box.Of(r["moved"]![0]!, 60, 16);
        Assert.False(moved.Overlaps(usual));
        Assert.Equal(0, r["hidden"]!.GetValue<int>());
    }
}
