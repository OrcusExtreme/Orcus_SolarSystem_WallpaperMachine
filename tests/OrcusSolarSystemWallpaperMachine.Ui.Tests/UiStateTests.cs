using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Jint;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Time;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Ui.Tests;

/// <summary>Host가 실제로 보낸 메시지를 화면 모듈에 넣어 본다.</summary>
public partial class UiStateTests
{
    private const string BuildStore = """
        const store = model.createEphemerisStore(input.catalog);
        for (const s of input.segments) store.put(ipc.decodeSegment(s, toBytes));

        """;

    private static object Input(UiFixture ui, string[] bodies, object? extra = null) => new
    {
        catalog = ui.Payloads("host.catalog.sync").Single(),
        settings = ui.Payloads("host.settings.sync").Last()["settings"],
        segments = ui.Payloads("host.ephem.segment").Where(s => bodies.Contains(s["bodyId"]!.GetValue<string>())),
        extra,
    };

    private static double[] Position(JsonNode? s) => [s!["x"]!.GetValue<double>(), s["y"]!.GetValue<double>(), s["z"]!.GetValue<double>()];

    [Fact]
    public void Positions_on_screen_equal_the_host_ephemeris()
    {
        using var ui = new UiFixture();
        ui.Ready();
        string[] ids = ["mercury", "earth", "jupiter", "orcus", "sedna", "moon"];
        double jd = ui.Now + 100.3;

        JsonNode actual = Js.Run(BuildStore + "return Object.fromEntries(input.extra.ids.map(id => [id, store.heliocentric(id, input.extra.jd)]));", Input(ui, ids, new { ids, jd }));

        foreach (string id in ids)
        {
            StateVector expected = ui.Ephemeris.GetState(id, jd)!.State;
            if (id == "moon")
                expected += ui.Ephemeris.GetState("earth", jd)!.State;
            double[] p = Position(actual[id]);
            Assert.InRange(Geometry.Distance(new StateVector(p[0], p[1], p[2], 0, 0, 0), expected), 0, 1e-6);
        }
    }

    [Fact]
    public void Leaving_the_loaded_range_keeps_bodies_moving_and_asks_for_more()
    {
        using var ui = new UiFixture();
        ui.Ready();
        double jd = ui.Now + 1000;
        JsonNode r = Js.Run(BuildStore + """
            const ids = ['earth', 'io'], jd = input.extra.jd, day = 86400;
            return {
              earth: store.heliocentric('earth', jd), io: store.relative('io', jd),
              inside: store.missingRange(ids, input.extra.now, 0), outside: store.missingRange(ids, jd, 0),
              soon: store.missingRange(['earth'], input.extra.now, 365.25 * day), fastMoon: store.missingRange(['io'], jd, 30 * day),
              backward: store.missingRange(['earth'], jd, -365.25 * day), unknown: store.missingRange(['vanth'], jd, 0),
            };
            """, Input(ui, ["earth", "io", "jupiter"], new { jd, now = ui.Now }));

        double[] p = Position(r["earth"]);
        StateVector truth = ui.Ephemeris.GetState("earth", jd)!.State;
        Assert.InRange(Geometry.AngleDeg(new StateVector(p[0], p[1], p[2], 0, 0, 0), truth), 0, 0.1); // 새 자료가 오기 전 잠깐 쓰는 근사
        double[] io = Position(r["io"]);
        Assert.InRange(Geometry.AngleDeg(new StateVector(io[0], io[1], io[2], 0, 0, 0), ui.Ephemeris.GetState("io", jd)!.State), 0, 1);

        Assert.Null(r["inside"]);
        Assert.Equal(["earth", "io"], r["outside"]!["bodies"]!.AsArray().Select(b => b!.GetValue<string>()));
        Assert.NotNull(r["soon"]);
        Assert.Null(r["fastMoon"]);
        Assert.True(jd - r["backward"]!["jdFrom"]!.GetValue<double>() > r["backward"]!["jdTo"]!.GetValue<double>() - jd);
        Assert.Null(r["unknown"]);
    }

    [Fact]
    public void Playing_at_the_edge_of_time_does_not_ask_beyond_it()
    {
        using var ui = new UiFixture();
        ui.Ready();
        ui.Clock.JumpTo(SimClock.MaxUtc);
        ui.Sent.RemoveAll(m => m["type"]!.GetValue<string>() == "host.ephem.segment");
        double jd = ui.Clock.Read().JdTdb;
        ui.Receive("ui.ephem.requestRange", new JsonObject { ["bodies"] = new JsonArray("earth"), ["jdFrom"] = jd - 100, ["jdTo"] = jd + 100, ["priority"] = "interactive" });

        Assert.Null(Js.Run(BuildStore + "return { range: store.missingRange(['earth'], input.extra, 31557600) };", Input(ui, ["earth"], jd))["range"]);
    }

    [Fact]
    public void Every_body_has_a_complete_panel_without_broken_text()
    {
        using var ui = new UiFixture();
        ui.Ready();
        string[] ids = [.. ui.Bodies.Bodies.Where(b => b.StepDays >= 0.5).Select(b => b.Id)];
        JsonObject panels = Js.Run(BuildStore + """
            const jd = input.extra, out = {};
            for (const body of [...input.catalog.bodies, ...input.catalog.moons]) {
              const state = panel.hasPosition(body) ? store.heliocentric(body.id, jd) : null, segment = store.get(body.id);
              const t = state && telemetry.computeTelemetry(state, store.heliocentric('earth', jd), jd, { isEarth: body.id === 'earth', isSun: body.kind === 'star', mu: body.kind === 'moon' ? null : store.muOf(body.id) });
              out[body.id] = [panel.panelModel(body, t, segment, input.catalog), panel.panelModel(body, null, null, input.catalog), panel.tooltipModel(body, t, segment, 3)];
            }
            return out;
            """, Input(ui, ids, ui.Now)).AsObject();

        Assert.Equal(33, panels.Count);
        foreach ((string id, JsonNode? models) in panels)
        {
            foreach (string text in Strings(models!))
                Assert.False(BrokenText().IsMatch(text), $"{id}: {text}");
        }

        string Row(string id, string label) => panels[id]![0]!["sections"]!.AsArray().SelectMany(s => s!["rows"]?.AsArray() ?? []).First(r => r!["label"]!.GetValue<string>() == label)!["value"]!.GetValue<string>();
        foreach (string id in new[] { "orcus", "quaoar", "gonggong", "sedna" })
        {
            Assert.Equal("자료 미확인", Row(id, "반지름"));
            Assert.Equal("자료 미확인", Row(id, "질량"));
            Assert.Matches(@"^\d+\.\d{4} AU$", Row(id, "태양 거리"));
        }

        foreach (string id in new[] { "vanth", "dysnomia", "hiiaka", "namaka", "mk2", "weywot", "xiangliu" })
        {
            Assert.Equal("자료 미확인", Row(id, "현재 위치"));
            Assert.Equal("자료 미확인", Row(id, "궤도 반경"));
            Assert.Equal("위치 자료 미확인", panels[id]![2]!["distance"]!.GetValue<string>());
        }

        Assert.Equal("관측 기준점", Row("earth", "지구 거리"));
        Assert.Equal("궁수자리 (Sagittarius)", Row("sun", "현재 별자리")); // 12월 26일의 태양
        Assert.Equal("+2개 겹침 · 클릭하여 선택", panels["mars"]![2]!["overlap"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("""{"view.preset":"inner"}""", null, 6, 1)]
    [InlineData("""{"view.preset":"planets8"}""", null, 10, 0)]
    [InlineData("""{"view.preset":"kuiper"}""", null, 18, 0)]
    [InlineData("""{"view.preset":"deep"}""", null, 18, 0)]
    [InlineData("""{"view.preset":"deep","layers.dwarfPlanets":false}""", null, 13, 0)]
    [InlineData("""{"view.preset":"deep","layers.candidates":false}""", null, 14, 0)]
    [InlineData("""{"view.preset":"deep","layers.moons":"always"}""", null, 18, 15)]
    [InlineData("""{"view.preset":"planets8","layers.moons":"always"}""", null, 10, 7)]
    [InlineData("""{"view.preset":"deep"}""", "jupiter", 18, 4)]
    [InlineData("""{"view.preset":"deep"}""", "io", 18, 4)] // 위성을 고르면 형제 위성도 보인다
    [InlineData("""{"view.preset":"deep"}""", "haumea", 18, 2)]
    [InlineData("""{"view.preset":"deep","layers.moons":"off"}""", "jupiter", 18, 0)]
    public void Presets_and_layer_switches_choose_what_is_drawn(string settings, string? selected, int bodies, int moons)
    {
        using var ui = new UiFixture();
        ui.Ready();
        JsonNode r = Js.Run(
            "const v = model.visibleBodies(input.catalog, { ...input.settings, ...input.extra.settings }, input.extra.selected);\nreturn [v.bodies.length, v.moons.length];",
            Input(ui, [], new { settings = JsonNode.Parse(settings), selected }));

        Assert.Equal((bodies, moons), (r[0]!.GetValue<int>(), r[1]!.GetValue<int>()));
    }

    [Fact]
    public void Clock_continues_between_syncs_and_stops_at_the_limits()
    {
        JsonNode r = Js.Run("""
            const clock = model.createClock(), out = {};
            clock.apply({ mode: 'simulation', utcMs: 1000000, jdTdb: 2461000, rate: 86400 }, 500);
            out.later = clock.read(1500);
            clock.apply({ mode: 'simulation', utcMs: model.MAX_UTC_MS - 1000, jdTdb: 2461000, rate: 31557600 }, 0);
            out.end = clock.read(60000).utcMs - model.MAX_UTC_MS;
            clock.apply({ mode: 'realtime', utcMs: 5000, jdTdb: 1, rate: 1 }, 0);
            out.live = clock.read(250);
            return out;
            """);

        Assert.Equal(1000000 + 86400000, r["later"]!["utcMs"]!.GetValue<double>());
        Assert.Equal(2461001, r["later"]!["jdTdb"]!.GetValue<double>(), 9);
        Assert.Equal(0, r["end"]!.GetValue<double>());
        Assert.True(r["live"]!["live"]!.GetValue<bool>());
        Assert.Equal(5250, r["live"]!["utcMs"]!.GetValue<double>());
    }

    [Fact]
    public void Time_limits_and_speeds_agree_with_the_host_clock()
    {
        JsonNode r = Js.Run("return { min: model.MIN_UTC_MS, max: model.MAX_UTC_MS, speeds: timeControls.SPEEDS };");

        Assert.Equal(SimClock.MinUtc.ToUnixTimeMilliseconds(), r["min"]!.GetValue<double>());
        Assert.Equal(SimClock.MaxUtc.ToUnixTimeMilliseconds(), r["max"]!.GetValue<double>());
        Assert.Equal(Enum.GetValues<SimRate>().Select(SimClock.SecondsPerSecond), r["speeds"]!.Deserialize());
    }

    [Fact]
    public void Belts_are_reproducible_and_stay_in_their_range()
    {
        JsonNode r = Js.Run("""
            const a = caches.beltPoints(1, 2000, 30, 50, 12), b = caches.beltPoints(1, 2000, 30, 50, 12), radii = [];
            for (let i = 0; i < a.length; i += 3) radii.push(Math.hypot(a[i], a[i + 1], a[i + 2]));
            return { same: a.every((v, i) => v === b[i]), differs: caches.beltPoints(2, 2000, 30, 50, 12)[0] !== a[0], min: Math.min(...radii), max: Math.max(...radii) };
            """);

        Assert.True(r["same"]!.GetValue<bool>() && r["differs"]!.GetValue<bool>());
        Assert.InRange(r["min"]!.GetValue<double>(), 29.999, 35);
        Assert.InRange(r["max"]!.GetValue<double>(), 45, 50.001);
    }

    [Fact]
    public void Unchanged_text_and_class_are_not_written_again()
    {
        JsonNode r = Js.Run("""
            let writes = 0, text = '–', name = 'badge';
            const node = {
              get textContent() { return text; }, set textContent(v) { text = v; writes++; },
              get className() { return name; }, set className(v) { name = v; writes++; },
            };
            const after = act => { writes = 0; act(); return writes; };
            return {
              same: after(() => { dom.setText(node, '–'); dom.setClass(node, 'badge'); }),
              changed: after(() => { dom.setText(node, '21:12'); dom.setClass(node, 'badge sim'); }),
              text, name,
            };
            """);

        Assert.Equal((0, 2), (r["same"]!.GetValue<int>(), r["changed"]!.GetValue<int>()));
        Assert.Equal(("21:12", "badge sim"), (r["text"]!.GetValue<string>(), r["name"]!.GetValue<string>()));
    }

    // ── 화면 파일의 문법과 안전 규칙 ──────────────────────────────

    public static TheoryData<string> Scripts => [.. Directory.GetFiles(Js.Root, "*.js", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Js.Root, f).Replace('\\', '/'))];

    [Theory]
    [MemberData(nameof(Scripts))]
    public void Script_parses_and_uses_no_forbidden_sink(string file)
    {
        string code = File.ReadAllText(Path.Combine(Js.Root, file));

        Engine.PrepareModule(code, file); // 문법 오류면 예외
        Assert.DoesNotMatch(@"innerHTML|outerHTML|insertAdjacentHTML|document\.write|createContextualFragment|DOMParser|\beval\b|new Function|srcdoc|setHTML", code);
        Assert.DoesNotMatch(@"\bfetch\(|XMLHttpRequest|WebSocket|EventSource|https?://|file://|import\(", code);
    }

    /// <summary>페이지와 그 진입점.</summary>
    public static TheoryData<string, string> Pages => new() { { "preview.html", "main.js" }, { "layer.html", "layer.js" }, { "panel.html", "panel.js" }, { "settings.html", "settings.js" } };

    [Theory]
    [MemberData(nameof(Pages))]
    public void Page_has_a_strict_policy_and_no_inline_code(string page, string script)
    {
        string html = File.ReadAllText(Repo.PathOf("src", "ui", page));
        Assert.Contains($"src=\"js/{script}\"", html);
        string policy = Regex.Match(html, "Content-Security-Policy\" content=\"([^\"]+)\"").Groups[1].Value;

        foreach (string rule in new[] { "default-src 'none'", "script-src 'self'", "style-src 'self'", "connect-src 'none'", "object-src 'none'", "frame-src 'none'", "base-uri 'none'", "form-action 'none'", "require-trusted-types-for 'script'", "trusted-types 'none'" })
            Assert.Contains(rule, policy);
        Assert.DoesNotContain("unsafe", policy);
        Assert.DoesNotMatch(@"<script(?![^>]*\ssrc=)|<style|\sstyle=|\son\w+=", html);
        Assert.DoesNotMatch("(src|href)=\"(?:https?:|file:|//)", html);
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public void Every_element_the_scripts_look_up_exists(string page, string script)
    {
        string html = File.ReadAllText(Repo.PathOf("src", "ui", page));
        HashSet<string> ids = [.. Regex.Matches(html, "\\sid=\"([^\"]+)\"").Select(m => m.Groups[1].Value)];
        // 페이지마다 쓰는 모듈만 본다. overlays.js는 함수마다 다른 요소를 찾으므로 실제로 부르는 함수만 넣는다.
        string code = File.ReadAllText(Path.Combine(Js.Root, script));
        foreach (string module in new[] { "stage", "controls", "time-controls" })
        {
            if (code.Contains($"/{module}.js'", StringComparison.Ordinal))
                code += File.ReadAllText(Path.Combine(Js.Root, "view", module + ".js"));
        }

        code += string.Concat(File.ReadAllText(Path.Combine(Js.Root, "view", "overlays.js")).Split("export function ").Skip(1)
            .Where(f => code.Contains(f[..f.IndexOf('(')], StringComparison.Ordinal)));

        string[] used = [.. Regex.Matches(code, @"byId\('([^']+)'\)").Select(m => m.Groups[1].Value)];
        Assert.NotEmpty(used);
        Assert.Empty(used.Except(ids));
    }

    private static IEnumerable<string> Strings(JsonNode node) => node switch
    {
        JsonObject o => o.Where(p => p.Value is not null).SelectMany(p => Strings(p.Value!)),
        JsonArray a => a.Where(v => v is not null).SelectMany(v => Strings(v!)),
        JsonValue v when v.TryGetValue(out string? text) => [text],
        _ => [],
    };

    [GeneratedRegex(@"null|undefined|NaN|Infinity|\[object")]
    private static partial Regex BrokenText();
}
