using System.Text.Json.Nodes;

namespace SystemBG.Ui.Tests;

public class FormatAndHitTests
{
    private const string Unknown = "자료 미확인";

    [Theory]
    [InlineData("null")]
    [InlineData("undefined")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("'12'")]
    public void Every_formatter_says_unknown_instead_of_inventing_a_value(string value)
    {
        JsonArray texts = Js.Run($"""
            const v = {value};
            return [format.fixed(v, 2, ' AU'), format.significant(v, 4, ' km'), format.scientific(v, 4, ' kg'), format.kilometres(v, true), format.kilometres(v, false),
              format.duration(v), format.period(v)];
            """).AsArray();

        Assert.All(texts, t => Assert.Equal(Unknown, t!.GetValue<string>()));
    }

    [Theory]
    [InlineData("format.fixed(47.9734, 2, ' AU')", "47.97 AU")]
    [InlineData("format.fixed(12345.678, 1)", "12,345.7")]
    [InlineData("format.fixed(0, 2)", "0.00")]
    [InlineData("format.significant(69911, 6, ' km')", "69,911 km")]
    [InlineData("format.significant(1.3262, 4)", "1.326")]
    [InlineData("format.significant(0.52, 3)", "0.52")]
    [InlineData("format.scientific(1.898125e27, 4, ' kg')", "1.898 × 10²⁷ kg")]
    [InlineData("format.scientific(9.9999e20, 3)", "1.00 × 10²¹")]
    [InlineData("format.scientific(4.2e-5, 2)", "4.2 × 10⁻⁵")]
    [InlineData("format.kilometres(1, false)", "149,597,871 km")]
    [InlineData("format.kilometres(47.9734, true)", "약 7,177,000,000 km")]
    [InlineData("format.duration(499.0048)", "8분 19초")]
    [InlineData("format.duration(23939)", "6시간 39분")]
    [InlineData("format.duration(59.7)", "1분")]
    [InlineData("format.duration(3599.6)", "1시간")]
    [InlineData("format.duration(86390)", "1일")]
    [InlineData("format.duration(1.28)", "1.3초")]
    [InlineData("format.duration(90000)", "1일 1시간")]
    [InlineData("format.period(-243.0226)", "243일 (역행)")]
    [InlineData("format.period(0.41354)", "9.925시간")]
    [InlineData("format.period(90560)", "247.9년")]
    [InlineData("format.constellationName({ la: 'Hydra', ko: '바다뱀자리' })", "바다뱀자리 (Hydra)")]
    [InlineData("format.constellationName({ la: 'Antlia', ko: null })", "Antlia")]
    [InlineData("format.constellationName(undefined)", Unknown)]
    public void Known_values_are_formatted_for_reading(string expression, string expected) => Assert.Equal(expected, Js.Text(expression));

    [Theory]
    [InlineData("'planet', 69911", 12.2, 20.2)]
    [InlineData("'planet', 6371", 5.5, 16)]
    [InlineData("'dwarf_planet', 1188.3", 3.2, 16)]
    [InlineData("'dwarf_candidate', null", 3, 16)] // 반지름을 모르는 천체
    [InlineData("'star', 695700", 20, 24)]
    [InlineData("'moon', 2410", 2, 12)]
    public void Small_and_unmeasured_bodies_still_get_a_usable_target(string arguments, double rendered, double hit)
    {
        JsonNode r = Js.Run($"const r = hit.renderRadius({arguments});\nreturn [r, hit.hitRadius({arguments.Split(',')[0]}, r)];");

        Assert.Equal(rendered, r[0]!.GetValue<double>(), 0.06);
        Assert.Equal(hit, r[1]!.GetValue<double>(), 0.06);
    }

    private static (string? Hit, string[] Candidates, bool Ambiguous) HitTest(string regions, double x, double y, string? selected = null)
    {
        JsonNode r = Js.Run($"return hit.hitTest({regions}, input.x, input.y, input.selected);", new { x, y, selected });
        return (r["hit"]?.GetValue<string>(), [.. r["candidates"]!.AsArray().Select(c => c!.GetValue<string>())], r["ambiguous"]!.GetValue<bool>());
    }

    private const string Pair = "[{ id: 'a', kind: 'planet', x: 100, y: 100, r: 16 }, { id: 'b', kind: 'dwarf_planet', x: 124, y: 100, r: 16 }]";

    [Fact]
    public void Nothing_is_hit_outside_every_region()
    {
        Assert.Equal((null, 0, false), HitTest(Pair, 100, 117) is var r ? (r.Hit, r.Candidates.Length, r.Ambiguous) : default);
        Assert.Null(HitTest("[]", 0, 0).Hit);
    }

    [Fact]
    public void The_nearest_body_wins_and_the_middle_is_ambiguous()
    {
        Assert.Equal("a", HitTest(Pair, 104, 100).Hit);
        Assert.False(HitTest(Pair, 104, 100).Ambiguous);
        Assert.Equal("b", HitTest(Pair, 115, 100).Hit);
        (string? hit, string[] candidates, bool ambiguous) = HitTest(Pair, 112.5, 100);
        Assert.Equal("b", hit);
        Assert.Equal(["b", "a"], candidates);
        Assert.True(ambiguous);
    }

    [Fact]
    public void Distance_is_relative_to_the_size_of_the_target()
    {
        // 큰 표적의 가장자리보다 작은 표적의 중심에 가까우면 작은 쪽이다.
        const string regions = "[{ id: 'sun', kind: 'star', x: 0, y: 0, r: 24 }, { id: 'mercury', kind: 'planet', x: 26, y: 0, r: 16 }]";

        Assert.Equal("mercury", HitTest(regions, 18, 0).Hit);
        Assert.Equal("sun", HitTest(regions, 8, 0).Hit);
    }

    [Fact]
    public void Coincident_bodies_always_offer_a_choice()
    {
        const string regions = "[{ id: 'x', kind: 'dwarf_candidate', x: 50, y: 50, r: 16 }, { id: 'n', kind: 'planet', x: 50, y: 50, r: 16 }, { id: 'p', kind: 'dwarf_planet', x: 58, y: 50, r: 16 }]";

        (string? hit, string[] candidates, bool ambiguous) = HitTest(regions, 50, 50);
        Assert.Equal("n", hit); // 같은 자리면 행성 먼저
        Assert.Equal(["n", "x", "p"], candidates);
        Assert.True(ambiguous);
        Assert.Equal("x", HitTest(regions, 50, 50, "x").Hit); // 이미 고른 천체가 우선
    }

    [Fact]
    public void Labels_never_cover_each_other_and_keep_their_place()
    {
        JsonNode r = Js.Run("""
            const items = [];
            for (let i = 0; i < 24; i++) items.push({ id: `b${i}`, x: 100 + (i % 6) * 34, y: 100 + Math.floor(i / 6) * 22, r: 4, w: 48, h: 18 });
            const bounds = { x: 0, y: 0, w: 420, h: 300 }, previous = new Map();
            const first = hit.placeLabels(items, bounds, previous), again = hit.placeLabels(items, bounds, previous);
            let overlaps = 0;
            for (const a of first) for (const b of first) if (a.id < b.id && a.x < b.x + 48 && b.x < a.x + 48 && a.y < b.y + 18 && b.y < a.y + 18) overlaps++;
            const outside = first.filter(p => p.x < 0 || p.y < 0 || p.x + 48 > 420 || p.y + 18 > 300).length;
            return { shown: first.length, overlaps, outside, stable: JSON.stringify(first) === JSON.stringify(again), all: hit.placeLabels(items, bounds, new Map(), true).length };
            """);

        Assert.InRange(r["shown"]!.GetValue<int>(), 1, 23); // 자리가 없으면 숨긴다
        Assert.Equal(0, r["overlaps"]!.GetValue<int>());
        Assert.Equal(0, r["outside"]!.GetValue<int>());
        Assert.True(r["stable"]!.GetValue<bool>());
        Assert.Equal(24, r["all"]!.GetValue<int>());
    }

    [Theory]
    [InlineData(400, 300)]
    [InlineData(790, 10)]
    [InlineData(5, 595)]
    [InlineData(795, 595)]
    public void Tooltip_stays_on_screen(double x, double y)
    {
        JsonNode r = Js.Run("return hit.placeTooltip({ ...input, r: 5 }, { w: 300, h: 120 }, { x: 0, y: 0, w: 800, h: 600 });", new { x, y });

        Assert.InRange(r["x"]!.GetValue<double>(), 0, 500);
        Assert.InRange(r["y"]!.GetValue<double>(), 0, 480);
    }
}
