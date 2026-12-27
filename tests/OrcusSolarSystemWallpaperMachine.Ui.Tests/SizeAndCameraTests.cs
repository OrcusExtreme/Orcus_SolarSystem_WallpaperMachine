using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Ui.Tests;

/// <summary>실제 비율을 지키는 천체 크기, 히트 영역과의 분리, 확대와 이동.</summary>
public partial class SizeAndCameraTests
{
    private static readonly string[] Laws = ["linear", "piecewise"];
    private static readonly string[] Settings = ["true", "50", "100", "150", "200", "300"];

    public static TheoryData<string, string, double> Views
    {
        get
        {
            var data = new TheoryData<string, string, double>();
            foreach (string preset in new[] { "inner", "planets8", "kuiper", "deep" })
            {
                foreach (string law in Laws)
                {
                    foreach (double zoom in new[] { 0.5, 1, 40, 1000 })
                        data.Add(preset, law, zoom);
                }
            }

            return data;
        }
    }

    /// <summary>본문에서 s = 축척, size(id, setting) = 표시 크기, sizing(setting) = 크기 기준.</summary>
    private static JsonNode Run(string preset, string law, double rMaxPx, string body, double zoom = 1) => Js.Run("""
        const catalog = input.catalog, s = scale.createScale(catalog.scale.presets.find(p => p.id === input.preset), catalog.scale.r0Au, input.law);
        const parse = v => (v === 'true' ? v : Number(v)), sizing = v => sizes.createSizing(catalog.bodies, s, input.rMaxPx, parse(v), input.zoom);
        const body = id => catalog.bodies.find(b => b.id === id) ?? catalog.moons.find(b => b.id === id);
        const size = (id, v) => sizes.visualRadius(body(id).kind, body(id).physical.radiusKm, sizing(v));

        """ + body, new { catalog = UiFixture.Catalog, preset, law, rMaxPx, zoom, settings = Settings });

    [Theory]
    [InlineData("jupiter", 10.97)]
    [InlineData("saturn", 9.14)]
    [InlineData("uranus", 3.98)]
    [InlineData("neptune", 3.86)]
    [InlineData("venus", 0.95)]
    [InlineData("mars", 0.53)]
    [InlineData("mercury", 0.38)]
    [InlineData("pluto", 0.19)]
    public void Catalog_radii_give_the_known_ratios_to_the_earth(string id, double expected)
    {
        double ratio = Run("planets8", "linear", 468, $"return sizes.relativeRadius(body('{id}').physical.radiusKm, body('earth').physical.radiusKm);").GetValue<double>();

        Assert.Equal(expected, ratio, 0.006);
    }

    [Theory]
    [MemberData(nameof(Views))]
    public void Drawn_sizes_keep_the_ratios_at_every_scale(string preset, string law, double zoom)
    {
        double worst = Run(preset, law, 468 * zoom, """
            let worst = 0;
            for (const v of input.settings) {
              const { earthPx, earthKm, dotPx } = sizing(v);
              for (const [id] of sizes.PLANETS) {
                const { drawn } = size(id, v), exact = body(id).physical.radiusKm / earthKm * earthPx;
                worst = Math.max(worst, Math.abs(drawn - Math.max(dotPx, exact)));
              }
            }
            return worst;
            """, zoom).GetValue<double>();

        Assert.InRange(worst, 0, 1e-9); // 점보다 작은 것만 점으로 바뀐다
    }

    [Theory]
    [MemberData(nameof(Views))]
    public void Neighbouring_planets_never_touch_at_the_default_size(string preset, string law, double zoom)
    {
        double gap = Run(preset, law, 468 * zoom, """
            const { earthPx, earthKm } = sizing('100'), radius = id => body(id).physical.radiusKm / earthKm * earthPx;
            let gap = Infinity;
            for (let i = 1; i < sizes.PLANETS.length; i++) {
              const [a, ra] = sizes.PLANETS[i - 1], [b, rb] = sizes.PLANETS[i];
              if (rb <= s.rMaxAu) gap = Math.min(gap, (s.fraction(rb) - s.fraction(ra)) * input.rMaxPx - radius(a) - radius(b));
            }
            return gap;
            """, zoom).GetValue<double>();

        Assert.True(gap >= -1e-9, $"{gap:F3}px");
    }

    [Theory]
    [MemberData(nameof(Views))]
    public void Sun_core_never_reaches_the_orbit_of_mercury(string preset, string law, double zoom)
    {
        double[] r = Run(preset, law, 468 * zoom, "return [size('sun', '100').drawn, s.fraction(sizes.PLANETS[0][1]) * input.rMaxPx, sizing('100').sunTruePx / sizing('100').earthPx];", zoom).Deserialize();

        if (r[1] > 5.6) // 수성 궤도 자체가 몇 픽셀이면 코어의 최소 크기가 이긴다
            Assert.True(r[0] <= r[1] * 0.46, $"{r[0]:F1}px, 수성 {r[1]:F1}px");
        Assert.Equal(109.2, r[2], 0.1); // 비교용 원은 실제 비율이다
    }

    [Theory]
    [InlineData("inner", 141.8181818)]
    [InlineData("planets8", 14.625)]
    public void Exact_size_uses_the_distance_scale(string preset, double auPx)
    {
        JsonNode r = Run(preset, "linear", 468, "const z = sizing('true');\nreturn { multiplier: z.multiplier, earth: z.earthPx, dot: size('earth', 'true').drawn, normal: sizing('100').multiplier };");

        Assert.Equal(1, r["multiplier"]!.GetValue<double>(), 12);
        Assert.Equal(6371.0084 / 149597870.7 * auPx, r["earth"]!.GetValue<double>(), 1e-6);
        Assert.Equal(1.5, r["dot"]!.GetValue<double>());
        Assert.InRange(r["normal"]!.GetValue<double>(), 100, 10000);
    }

    [Fact]
    public void Bodies_without_a_measured_size_get_a_marker_and_say_so()
    {
        JsonNode r = Run("kuiper", "linear", 468, """
            return ['orcus', 'quaoar', 'gonggong', 'sedna'].map(id => ({
              radius: body(id).physical.radiusKm, small: size(id, '50'), large: size(id, '300'), note: panel.loupeNote(body(id), true), hit: hit.hitRadius(body(id).kind, size(id, '100').drawn) }));
            """);

        foreach (JsonNode? body in r.AsArray())
        {
            Assert.Null(body!["radius"]);
            Assert.False(body["small"]!["known"]!.GetValue<bool>());
            Assert.Equal(1, body["small"]!["drawn"]!.GetValue<double>());
            Assert.Equal(1, body["large"]!["drawn"]!.GetValue<double>()); // 배율을 바꿔도 크기를 아는 것처럼 커지지 않는다
            Assert.Contains("크기 자료 미확인", body["note"]!.GetValue<string>());
            Assert.Equal(16, body["hit"]!.GetValue<double>());
        }
    }

    [Fact]
    public void Planet_distances_are_the_published_mean_elements()
    {
        string table = File.ReadAllText(Repo.PathOf("tools", "CatalogBuilder", "sources", "standish_table1.txt"));
        double[] published = [.. PlanetRow().Matches(table).Select(m => double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))];

        Assert.Equal(published, Js.Run("return sizes.PLANETS.map(p => p[1]);").Deserialize());
    }

    // ── HUD 문구와 설정 ───────────────────────────────────────────

    [Theory]
    [InlineData("hud.distanceText('linear', 14.625, 1)", "거리: 실제 선형 · 1 AU = 14.6px · 확대 1×")]
    [InlineData("hud.distanceText('linear', 5850.4, 400)", "거리: 실제 선형 · 1 AU = 5,850px · 확대 400×")]
    [InlineData("hud.distanceText('piecewise', 14.6, 2.25)", "거리: 가독성 압축 (비선형) · 확대 2.3×")]
    [InlineData("hud.sizeText({ exact: true })", "행성 크기: 실제 1× · 작은 천체는 점으로 표시")]
    [InlineData("hud.sizeText({ exact: false, multiplier: 3321, earthPx: 2 })", "행성 크기: 상호 비율 유지 · 실제의 약 3,300배")]
    [InlineData("hud.sizeText({ exact: false, multiplier: null, earthPx: 4.76 })", "행성 크기: 상호 비율 유지 · 지구 반지름 4.8px")]
    public void Hud_names_the_distance_law_and_the_size_factor(string expression, string expected) => Assert.Equal(expected, Js.Text(expression));

    [Fact]
    public void Settings_start_with_true_distances_and_proportional_sizes()
    {
        using var ui = new UiFixture();

        JsonObject start = ui.Settings.Snapshot();
        Assert.Equal("linear", start["view.scaleLaw"]!.GetValue<string>());
        Assert.Equal("100", start["view.bodySize"]!.ToJsonString());
        Assert.False(start["layers.sunTrueSize"]!.GetValue<bool>());

        bool Accepts(string patch) => ui.Settings.Patch(JsonNode.Parse(patch)!.AsObject()).IsOk;
        Assert.True(Accepts("""{"view.bodySize":"true"}"""));
        Assert.True(Accepts("""{"view.bodySize":300,"view.scaleLaw":"piecewise","layers.sunTrueSize":true}"""));
        Assert.Equal("300", ui.Settings.Snapshot()["view.bodySize"]!.ToJsonString());
        Assert.False(Accepts("""{"view.bodySize":75}"""));
        Assert.False(Accepts("""{"view.bodySize":"300"}"""));
        Assert.False(Accepts("""{"view.scaleLaw":"cubic"}"""));
    }

    // ── 확대와 이동 ───────────────────────────────────────────────

    private const string Base = "const base = { cx: 640, cy: 370, rMaxPx: 346 }, view = { w: 1280, h: 740 };\n";

    [Fact]
    public void Screen_and_scene_coordinates_are_inverse()
    {
        double worst = Js.Run(Base + """
            let worst = 0;
            for (const cam of [camera.HOME, { zoom: 37.5, x: -812.25, y: 433 }, { zoom: 1000, x: 9e4, y: -2e5 }]) {
              const layout = camera.applyCamera(base, cam);
              for (const [x, y] of [[0, 0], [640, 370], [1279, 3], [17.5, 739]]) {
                const p = camera.toScreen(layout, camera.toScene(layout, x, y));
                worst = Math.max(worst, Math.abs(p.x - x), Math.abs(p.y - y));
              }
            }
            return worst;
            """).GetValue<double>();

        Assert.InRange(worst, 0, 1e-8);
    }

    [Fact]
    public void Zoom_keeps_the_point_under_the_cursor()
    {
        double worst = Js.Run(Base + """
            let cam = camera.HOME, worst = 0;
            for (const [x, y, f] of [[900, 200, 1.28], [900, 200, 5], [30, 700, 40], [31, 698, 0.1], [600, 300, 100], [600, 300, 0.0001]]) {
              const before = camera.toScene(camera.applyCamera(base, cam), x, y);
              cam = camera.zoomAt(base, cam, x, y, f);
              const after = camera.toScreen(camera.applyCamera(base, cam), before);
              worst = Math.max(worst, Math.abs(after.x - x), Math.abs(after.y - y));
            }
            return worst;
            """).GetValue<double>();

        Assert.InRange(worst, 0, 1e-8);
    }

    [Fact]
    public void Zoom_is_limited_and_returns_to_the_start()
    {
        JsonNode r = Js.Run(Base + """
            const far = camera.zoomAt(base, camera.HOME, 100, 100, 1e9), near = camera.zoomAt(base, camera.HOME, 100, 100, 1e-9);
            const back = camera.zoomAt(base, camera.zoomAt(base, camera.HOME, 111, 222, 8), 111, 222, 1 / 8);
            return { far: far.zoom, near: near.zoom, max: camera.MAX_ZOOM, min: camera.MIN_ZOOM, back };
            """);

        Assert.Equal(r["max"]!.GetValue<double>(), r["far"]!.GetValue<double>());
        Assert.Equal(r["min"]!.GetValue<double>(), r["near"]!.GetValue<double>());
        Assert.Equal(1, r["back"]!["zoom"]!.GetValue<double>(), 12);
        Assert.Equal(0, r["back"]!["x"]!.GetValue<double>(), 9);
        Assert.Equal(0, r["back"]!["y"]!.GetValue<double>(), 9);
    }

    [Fact]
    public void Panning_cannot_lose_the_solar_system()
    {
        JsonNode r = Js.Run(Base + """
            const out = [];
            for (const zoom of [0.5, 1, 300]) for (const [dx, dy] of [[1e7, 0], [-1e7, 0], [0, 1e7], [0, -1e7]]) {
              const layout = camera.applyCamera(base, camera.clampCamera(base, camera.panBy({ zoom, x: 0, y: 0 }, dx, dy), view));
              out.push(layout.cx + layout.rMaxPx >= 39.9 && layout.cx - layout.rMaxPx <= view.w - 39.9 && layout.cy + layout.rMaxPx >= 39.9 && layout.cy - layout.rMaxPx <= view.h - 39.9);
            }
            const free = camera.clampCamera(base, camera.panBy({ zoom: 4, x: 10, y: 20 }, 5, -7), view);
            return { ok: out.every(Boolean), free };
            """);

        Assert.True(r["ok"]!.GetValue<bool>());
        Assert.Equal((4, 15, 13), (r["free"]!["zoom"]!.GetValue<double>(), r["free"]!["x"]!.GetValue<double>(), r["free"]!["y"]!.GetValue<double>()));
    }

    [Theory]
    [InlineData("linear")]
    [InlineData("piecewise")]
    public void Zoom_moves_bodies_exactly_like_a_photograph(string law)
    {
        // 어떤 거리 법칙이든 확대한 화면은 확대 전 화면의 닮음꼴이어야 궤도, 천체, 히트 영역이 어긋나지 않는다.
        double worst = Js.Run(Base + """
            const s = scale.createScale(input.catalog.scale.presets[1], input.catalog.scale.r0Au, input.law), cam = { zoom: 23, x: -310, y: 95 };
            const near = camera.applyCamera(base, cam), a = projection.createProjection(s, base, 35), b = projection.createProjection(s, near, 35);
            let worst = 0;
            for (const p of [[1, 0.2, 0.01], [-5, 1, -0.1], [20, -12, 3]]) {
              const from = a(...p, {}), to = b(...p, {}), expected = camera.toScreen(near, camera.toScene(base, from.x, from.y));
              worst = Math.max(worst, Math.abs(expected.x - to.x), Math.abs(expected.y - to.y));
            }
            return worst;
            """, new { catalog = UiFixture.Catalog, law }).GetValue<double>();

        Assert.InRange(worst, 0, 1e-8);
    }

    [Theory]
    [InlineData(0.0067, 300)]
    [InlineData(0.2056, 40000)]
    [InlineData(0.84, 900)]
    [InlineData(0.05, 346000)]
    public void Orbit_line_stays_smooth_when_zoomed(double e, double radiusPx)
    {
        // 원에 가까운 부분에서 선분과 곡선 사이의 틈
        double n = Js.Number("orbit.orbitDetail(input.e, input.radiusPx)", new { e, radiusPx });

        Assert.InRange(n, 256, 8192);
        Assert.InRange(radiusPx * (1 - Math.Cos(Math.PI / n)), 0, 0.25);
    }

    [Fact]
    public void Crowded_inner_planets_offer_a_choice_in_the_linear_view()
    {
        // 8행성 선형에서 지구를 누르면 히트 영역이 겹치는 이웃이 모두 목록에 오른다.
        JsonNode r = Run("planets8", "linear", 346, """
            const regions = ['sun', 'mercury', 'venus', 'earth', 'mars', 'jupiter'].map((id, i) => {
              const au = i === 0 ? 0 : sizes.PLANETS[i - 1][1], { drawn } = size(id, '100');
              return { id, kind: body(id).kind, x: 640 + s.fraction(au) * 346, y: 370, r: hit.hitRadius(body(id).kind, drawn) };
            });
            const earth = regions[3];
            return hit.hitTest(regions, earth.x, earth.y);
            """);

        Assert.True(r["ambiguous"]!.GetValue<bool>());
        Assert.Equal("earth", r["hit"]!.GetValue<string>());
        Assert.Equal(["earth", "mars", "mercury", "sun", "venus"], r["candidates"]!.AsArray().Select(c => c!.GetValue<string>()).Order(StringComparer.Ordinal));
    }

    [GeneratedRegex(@"^(?:Mercury|Venus|EM Bary|Mars|Jupiter|Saturn|Uranus|Neptune)\s+(-?\d+\.\d+)", RegexOptions.Multiline)]
    private static partial Regex PlanetRow();
}
