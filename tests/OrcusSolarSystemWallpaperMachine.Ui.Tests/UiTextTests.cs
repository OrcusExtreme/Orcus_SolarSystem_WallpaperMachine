using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OrcusSolarSystemWallpaperMachine.Ipc;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Ui.Tests;

/// <summary>한국어와 영어, 시간대, 설정 창의 항목, 팔레트.</summary>
public partial class UiTextTests
{
    private static readonly JsonObject Texts = Js.Run("return i18n.TEXTS;").AsObject();

    private static string[] Keys(string locale) => [.. Texts[locale]!.AsObject().Select(t => t.Key).Order(StringComparer.Ordinal)];

    [Fact]
    public void Both_languages_have_the_same_entries_and_placeholders()
    {
        Assert.Equal(Keys("ko"), Keys("en"));
        foreach (string key in Keys("ko"))
        {
            string ko = Texts["ko"]![key]!.GetValue<string>(), en = Texts["en"]![key]!.GetValue<string>();
            Assert.False(string.IsNullOrWhiteSpace(ko) || string.IsNullOrWhiteSpace(en), key);
            Assert.Equal(Slots(ko), Slots(en));
            Assert.True(key == "lang.ko" || !Hangul().IsMatch(en), $"{key}: {en}");
        }

        static string[] Slots(string text) => [.. Placeholder().Matches(text).Select(m => m.Value).Distinct().Order(StringComparer.Ordinal)];
    }

    [Fact]
    public void Every_text_the_pages_ask_for_exists()
    {
        HashSet<string> known = [.. Keys("ko")];
        string ui = Repo.PathOf("src", "ui");
        IEnumerable<string> used = Directory.GetFiles(ui, "*.html").SelectMany(f => PageKey().Matches(File.ReadAllText(f)))
            .Concat(Directory.GetFiles(Js.Root, "*.js", SearchOption.AllDirectories).SelectMany(f => CallKey().Matches(File.ReadAllText(f))))
            .Select(m => m.Groups[1].Value).Distinct();

        Assert.Equal([], used.Except(known));
    }

    /// <summary>화면 문구는 표에만 둔다. 코드에 적으면 영어 화면에 한국어가 남는다.</summary>
    [Fact]
    public void Scripts_keep_their_texts_in_the_table()
    {
        foreach (string file in Directory.GetFiles(Js.Root, "*.js", SearchOption.AllDirectories).Where(f => !f.EndsWith("i18n.js", StringComparison.Ordinal)))
        {
            string code = Comment().Replace(File.ReadAllText(file), "");
            Assert.False(Hangul().IsMatch(code), $"{Path.GetFileName(file)}: {Hangul().Match(code).Value}");
        }
    }

    [Fact]
    public void An_unknown_language_falls_back_to_korean_and_the_unknown_marker_follows()
    {
        JsonArray r = Js.Run("""
            const out = [i18n.setLocale('en'), i18n.UNKNOWN, format.fixed(null, 1), i18n.setLocale('en')];
            i18n.setLocale('fr');
            return [...out, i18n.getLocale(), format.UNKNOWN];
            """).AsArray();

        Assert.Equal("""[true,"No data","No data",false,"ko","자료 미확인"]""", r.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }

    [Fact]
    public void The_english_panel_is_english_for_every_body()
    {
        JsonObject all = Js.Run("""
            i18n.setLocale('en');
            const out = {};
            for (const body of [...input.bodies, ...input.moons]) out[body.id] = [panel.panelModel(body, null, null, input), panel.tooltipModel(body, null, null, 2), panel.loupeNote(body, true)];
            return out;
            """, UiFixture.Catalog).AsObject();

        Assert.Equal(33, all.Count);
        foreach ((string id, JsonNode? models) in all)
            Assert.False(Hangul().IsMatch(Decode(models!)), $"{id}: {Hangul().Match(Decode(models!)).Value}");
        Assert.Contains("Terrestrial planet", Decode(all["mars"]!));

        static string Decode(JsonNode node) => node.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    [Theory]
    [InlineData("format.duration(499.0048)", "8 min 19 s")]
    [InlineData("format.period(-243.0226)", "243 d (retrograde)")]
    [InlineData("format.kilometres(47.9734, true)", "~7,177,000,000 km")]
    [InlineData("format.constellationName({ la: 'Hydra', ko: '바다뱀자리' })", "Hydra")]
    [InlineData("hud.distanceText('linear', 14.625, 1)", "Distance: true linear · 1 AU = 14.6px · zoom 1×")]
    public void English_values_read_naturally(string expression, string expected) =>
        Assert.Equal(expected, Js.Run($"i18n.setLocale('en');\nreturn {expression};").GetValue<string>());

    // ── 시간대 ────────────────────────────────────────────────────

    private const long Noon = 1798372805000; // 2026-12-27 12:00:05 UTC

    [Theory]
    [InlineData("UTC", "24h", true, "2026-12-27 12:00:05 UTC")]
    [InlineData("Asia/Seoul", "24h", true, "2026-12-27 21:00:05 KST")]
    [InlineData("Asia/Seoul", "24h", false, "2026-12-27 21:00 KST")]
    [InlineData("Asia/Seoul", "12h", true, "2026-12-27 오후 9:00:05 KST")]
    [InlineData("UTC", "12h", false, "2026-12-27 오후 12:00 UTC")]
    public void The_clock_follows_the_zone_and_the_format(string zone, string format, bool seconds, string expected) =>
        Assert.Equal(expected, Js.Text("timezone.clockText(input.at, input)", new { at = Noon, zone, format, seconds }));

    [Fact]
    public void Midnight_and_english_twelve_hour_clocks_are_right() => Assert.Equal(
        "2026-12-27 12:30 AM UTC", Js.Run("i18n.setLocale('en');\nreturn timezone.clockText(Date.UTC(2026, 11, 27, 0, 30), { zone: 'UTC', format: '12h', seconds: false });").GetValue<string>());

    [Theory]
    [InlineData("UTC")]
    [InlineData("Asia/Seoul")]
    [InlineData("auto")]
    public void What_the_inputs_show_comes_back_as_the_same_moment(string zone)
    {
        JsonArray r = Js.Run("""
            return [input.at, Date.UTC(1900, 0, 2), Date.UTC(2100, 11, 30, 23, 59, 59)].map(at => {
              const v = timezone.inputValues(at, input.zone);
              return timezone.parseInput(v.date, v.time, input.zone) - at;
            });
            """, new { at = Noon, zone }).AsArray();

        Assert.All(r, difference => Assert.Equal(0, difference!.GetValue<double>()));
    }

    [Theory]
    [InlineData("'', ''")]
    [InlineData("'2026-12-27', '25'")]
    [InlineData("'12/27/2026', '10:00'")]
    public void Broken_input_is_refused(string arguments) => Assert.True(Js.Run($"return {{ none: timezone.parseInput({arguments}, 'UTC') === null }};")["none"]!.GetValue<bool>());

    [Fact]
    public void An_empty_time_means_midnight_in_the_zone() => Assert.Equal(
        new DateTimeOffset(2026, 12, 26, 15, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), Js.Number("timezone.parseInput('2026-12-27', '', 'Asia/Seoul')"));

    // ── 설정 창의 항목 ───────────────────────────────────────────

    [Fact]
    public void The_settings_window_offers_only_values_the_schema_accepts()
    {
        JsonObject schema = JsonNode.Parse(File.ReadAllText(Repo.PathOf("contracts", "settings.schema.json")))!["properties"]!.AsObject();
        JsonNode[] rows = [.. Js.Run("return settingsModel.TABS.flatMap(t => t.rows.filter(r => r.key !== null));").AsArray().Select(r => r!)];

        Assert.Equal(rows.Length, rows.Select(r => r["key"]!.GetValue<string>()).Distinct().Count());
        foreach (JsonNode row in rows)
        {
            string key = row["key"]!.GetValue<string>();
            Assert.True(schema.TryGetPropertyValue(key, out JsonNode? rule), key);
            Assert.True(Texts["ko"]!.AsObject().ContainsKey($"set.{key}"), $"이름 없음: {key}");
            switch (row["kind"]!.GetValue<string>())
            {
                case "toggle":
                    Assert.Equal("boolean", rule!["type"]!.GetValue<string>());
                    break;
                case "range":
                    Assert.Equal((rule!["minimum"]!.GetValue<double>(), rule["maximum"]!.GetValue<double>()), (row["min"]!.GetValue<double>(), row["max"]!.GetValue<double>()));
                    Assert.Equal(0, Math.IEEERemainder(rule["default"]!.GetValue<double>() - row["min"]!.GetValue<double>(), row["step"]!.GetValue<double>()), 9); // 기본값이 눈금 위에 있다
                    break;
                default:
                    string[] offered = [.. row["options"]!.AsArray().Select(o => o![0]!.ToJsonString())];
                    if (rule!["enum"] is JsonArray allowed)
                        Assert.Subset(allowed.Select(v => v!.ToJsonString()).ToHashSet(), offered.ToHashSet());
                    Assert.Contains(rule["default"]!.ToJsonString(), offered);
                    break;
            }
        }
    }

    [Fact]
    public void Settings_that_do_nothing_yet_are_not_offered()
    {
        string[] keys = [.. Js.Run("return settingsModel.TABS.flatMap(t => t.rows.map(r => r.key)).filter(Boolean);").AsArray().Select(k => k!.GetValue<string>())];

        Assert.DoesNotContain("render.quality", keys);
        Assert.DoesNotContain("render.ambient", keys);
        Assert.DoesNotContain("panel.mode", keys);
    }

    // ── 팔레트, 아이콘 판, 시점 ──────────────────────────────────

    [Fact]
    public void The_colour_blind_palette_separates_the_planets_by_colour_and_dash()
    {
        JsonNode r = Js.Run("""
            const planets = input.bodies.filter(b => b.kind === 'planet');
            return {
              colors: planets.map(b => palette.orbitColor(b, 'colorblind')), dashes: planets.map(b => palette.orbitDash(b, 'colorblind').join()),
              kinds: input.bodies.map(b => palette.orbitDash(b, 'default').join() === palette.orbitDash(b, 'colorblind').join() || b.kind === 'planet'),
              same: input.bodies.every(b => palette.orbitColor(b, 'default') === b.color),
            };
            """, UiFixture.Catalog);

        string[] colors = [.. r["colors"]!.AsArray().Select(c => c!.GetValue<string>())], dashes = [.. r["dashes"]!.AsArray().Select(c => c!.GetValue<string>())];
        Assert.Equal(8, colors.Distinct().Count());
        Assert.All(colors, c => Assert.True(Luminance(c) > 0.15, c)); // 어두운 배경에서 보인다
        for (int i = 1; i < dashes.Length; i++)
            Assert.NotEqual(dashes[i - 1], dashes[i]); // 이웃한 궤도끼리는 선 모양이 다르다
        Assert.True(r["same"]!.GetValue<bool>());
        Assert.All(r["kinds"]!.AsArray(), k => Assert.True(k!.GetValue<bool>()));

        static double Luminance(string hex)
        {
            double Channel(int at)
            {
                double v = Convert.ToInt32(hex.Substring(at, 2), 16) / 255.0;
                return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            }

            return (0.2126 * Channel(1)) + (0.7152 * Channel(3)) + (0.0722 * Channel(5));
        }
    }

    [Fact]
    public void Icons_in_a_block_share_one_plate_and_lone_icons_keep_their_own()
    {
        JsonArray r = Js.Run("""
            const icon = (c, r) => ({ x: 10 + c * 76, y: 10 + r * 100, w: 72, h: 90 });
            return desktop.iconPlates([icon(0, 0), icon(0, 1), icon(0, 2), icon(1, 0), icon(1, 1), icon(1, 2), icon(6, 4)]);
            """).AsArray();

        Assert.Equal(["""{"x":10,"y":10,"w":148,"h":290}""", """{"x":466,"y":410,"w":72,"h":90}"""], r.Select(p => p!.ToJsonString()));
        Assert.Empty(Js.Run("return desktop.iconPlates([]);").AsArray());
    }

    [Fact]
    public void A_saved_view_looks_at_the_same_place_on_another_screen()
    {
        JsonNode r = Js.Run("""
            const small = { cx: 640, cy: 370, rMaxPx: 346 }, large = { cx: 1900, cy: 1000, rMaxPx: 1000 };
            const zoomed = camera.zoomAt(small, camera.HOME, 900, 200, 40), saved = camera.toSaved(small, zoomed);
            const at = camera.toScene(camera.applyCamera(small, zoomed), small.cx, small.cy), there = camera.toScene(camera.applyCamera(large, camera.fromSaved(large, saved)), large.cx, large.cy);
            const twice = camera.withZoom(saved, saved.zoom * 2), middle = camera.toScene(camera.applyCamera(small, camera.fromSaved(small, twice)), small.cx, small.cy);
            return { x: there.x - at.x, y: there.y - at.y, mx: middle.x - at.x, my: middle.y - at.y, back: camera.sliderToZoom(camera.zoomToSlider(37)), low: camera.sliderToZoom(-1), high: camera.sliderToZoom(2) };
            """);

        foreach (string axis in new[] { "x", "y", "mx", "my" })
            Assert.Equal(0, r[axis]!.GetValue<double>(), 6);
        Assert.Equal((37.0, 0.5, 1000.0), (Math.Round(r["back"]!.GetValue<double>(), 9), r["low"]!.GetValue<double>(), Math.Round(r["high"]!.GetValue<double>(), 9)));
    }

    /// <summary>시점 조절 막대는 Host가, 설정 창의 슬라이더는 화면이 계산한다. 같은 자리가 같은 확대율이어야 한다.</summary>
    [Fact]
    public void The_host_and_the_page_agree_on_the_zoom_slider()
    {
        JsonNode r = Js.Run("""
            const saved = { zoom: 4, x: 0.5, y: -0.25 };
            return { at: [0, 0.25, 0.5, 1].map(camera.sliderToZoom), back: camera.zoomToSlider(37), next: camera.withZoom(saved, 10) };
            """);

        double[] host = [.. new[] { 0, 0.25, 0.5, 1 }.Select(UiCamera.ZoomAt)];
        Assert.All(r["at"]!.AsArray().Zip(host), p => Assert.Equal(p.First!.GetValue<double>(), p.Second, 6));
        Assert.Equal(r["back"]!.GetValue<double>(), new UiCamera(37, 0, 0).ToSlider(), 9);
        UiCamera next = new UiCamera(4, 0.5, -0.25).WithZoom(10);
        Assert.Equal((r["next"]!["zoom"]!.GetValue<double>(), r["next"]!["x"]!.GetValue<double>(), r["next"]!["y"]!.GetValue<double>()), (next.Zoom, next.X, next.Y));
        Assert.Equal(Math.Exp(0.22), UiCamera.WheelFactor(120), 12); // 미리보기의 휠 한 칸(100px × 0.0022)
    }

    [GeneratedRegex(@"\p{IsHangulSyllables}+")]
    private static partial Regex Hangul();

    [GeneratedRegex(@"\{\d\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex("data-i18n(?:-label|-title)?=\"([^\"]+)\"")]
    private static partial Regex PageKey();

    [GeneratedRegex(@"\bt\('([^']+)'")]
    private static partial Regex CallKey();

    [GeneratedRegex(@"/\*[\s\S]*?\*/|(?<=^|\s)//[^\n]*", RegexOptions.Multiline)]
    private static partial Regex Comment();
}
