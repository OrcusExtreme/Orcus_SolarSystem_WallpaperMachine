using System.Buffers.Binary;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Ui.Tests;

/// <summary>자전축과 태양 방향, 고리, 표면 그림의 준비와 대체, 배포하는 파일.</summary>
public class SurfaceTests
{
    private const string Find = "const body = id => input.catalog.bodies.find(b => b.id === id) ?? input.catalog.moons.find(b => b.id === id);\n";
    private const string Rotate = """
        // 열 우선 3×3 행렬(WebGL의 mat3)로 화면 벡터를 본체 좌표로 옮긴다.
        const rotate = (m, v) => [0, 1, 2].map(r => m[r] * v[0] + m[3 + r] * v[1] + m[6 + r] * v[2]);

        """;

    private static JsonNode Run(string body) => Js.Run(Find + Rotate + body, new { catalog = UiFixture.Catalog });

    // ── 방향 ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(90)]
    [InlineData(35)]
    public void Noon_at_greenwich_puts_the_sun_over_the_prime_meridian(double elevation)
    {
        // 2000-01-01 12:00 TT(J2000)에 지구에서 본 태양의 황경은 약 280.4°, 균시차는 약 −3분이다.
        JsonNode r = Run($$"""
            const lon = (280.38 - 180) * Math.PI / 180, state = { x: 0.9833 * Math.cos(lon), y: 0.9833 * Math.sin(lon), z: 0 };
            const at = rotate(surfaces.viewToBody(body('earth'), 2451545, {{elevation}}), surfaces.sunDirection(state, {{elevation}}));
            return { lon: Math.atan2(at[1], at[0]) * 180 / Math.PI, lat: Math.asin(at[2]) * 180 / Math.PI };
            """);

        Assert.Equal(0, r["lon"]!.GetValue<double>(), 1.5);
        Assert.Equal(-23.03, r["lat"]!.GetValue<double>(), 0.1); // 1월 1일의 태양 적위
    }

    [Theory]
    [InlineData("earth", 23.44)]
    [InlineData("mars", 25.19)]
    [InlineData("jupiter", 3.13)]
    [InlineData("saturn", 26.73)]
    [InlineData("uranus", 97.77)]
    [InlineData("neptune", 28.32)]
    [InlineData("venus", 2.64)]
    public void Axes_are_tilted_as_published(string id, double tiltDeg)
    {
        // 축은 북극(IAU 정의) 방향이므로 금성은 177.4°가 아니라 2.6°, 천왕성은 82.2°로 나온다. 궤도면 대신 황도와 비교하므로 궤도 경사만큼 여유를 둔다.
        double angle = Run($"return Math.acos(surfaces.poleOf(body('{id}'))[2]) * 180 / Math.PI;").GetValue<double>();

        Assert.Equal(Math.Min(tiltDeg, 180 - tiltDeg), angle, 2.6);
    }

    [Fact]
    public void Orientation_is_a_pure_rotation_for_every_body()
    {
        double worst = Run("""
            let worst = 0;
            for (const b of [...input.catalog.bodies, ...input.catalog.moons]) for (const jd of [2415021, 2461400.37]) {
              const m = surfaces.viewToBody(b, jd, 35), col = i => m.slice(i * 3, i * 3 + 3), dot = (a, c) => a[0] * c[0] + a[1] * c[1] + a[2] * c[2];
              const [x, y, z] = [col(0), col(1), col(2)], det = dot([x[1] * y[2] - x[2] * y[1], x[2] * y[0] - x[0] * y[2], x[0] * y[1] - x[1] * y[0]], z);
              worst = Math.max(worst, Math.abs(dot(x, x) - 1), Math.abs(dot(y, y) - 1), Math.abs(dot(x, y)), Math.abs(dot(y, z)), Math.abs(det - 1));
            }
            return worst;
            """).GetValue<double>();

        Assert.InRange(worst, 0, 1e-9);
    }

    [Fact]
    public void Rotation_rates_agree_with_the_catalog_periods()
    {
        JsonObject r = Run("""
            const out = {};
            for (const [id, [, rate]] of Object.entries(surfaces.PRIME_MERIDIAN)) if (body(id)?.physical.rotationPeriodH) out[id] = 360 / rate * 24 / body(id).physical.rotationPeriodH;
            return out;
            """).AsObject();

        Assert.True(r.Count >= 9);
        foreach ((string id, JsonNode? ratio) in r)
        {
            // 카탈로그의 명왕성은 황도 기준 역행(음수)이고, IAU는 왜소행성의 축을 도는 방향으로 정해 늘 양수다. 같은 회전이다.
            double sign = id == "pluto" ? -1 : 1;
            Assert.True(Math.Abs(ratio!.GetValue<double>() - sign) < 0.01, $"{id}: {ratio}");
        }

        Assert.True(Run("return surfaces.poleOf(body('pluto'))[2];").GetValue<double>() < 0); // 그래서 축이 황도 남쪽을 향한다
        Assert.Equal(AstroConstants.ObliquityRad, Js.Number("surfaces.OBLIQUITY"), 15);
    }

    [Fact]
    public void Sun_direction_matches_the_projection()
    {
        // 화면에서 태양이 있는 쪽과 빛이 오는 쪽이 같아야 한다.
        double worst = Js.Run("""
            const s = { rMaxAu: 10, fraction: r => r / 10 }, layout = { cx: 0, cy: 0, rMaxPx: 100 };
            let worst = 0;
            for (const e of [90, 35, 10]) for (const [x, y, z] of [[1, 2, 0.3], [-4, 1, -0.5], [0.1, -3, 2]]) {
              const at = projection.createProjection(s, layout, e)(x, y, z, {}), sun = surfaces.sunDirection({ x, y, z }, e), k = Math.hypot(x, y, z) * 10;
              worst = Math.max(worst, Math.abs(-at.x / k - sun[0]), Math.abs(at.y / k - sun[1]), Math.abs(-at.depth / k - sun[2]));
            }
            return worst;
            """).GetValue<double>();

        Assert.InRange(worst, 0, 1e-12);
        Assert.Equal([0, 0, 1], Js.Run("return surfaces.sunDirection({ x: 0, y: 0, z: 0 }, 90);").Deserialize()); // 태양 자신
    }

    // ── 모양과 고리 ───────────────────────────────────────────────

    [Fact]
    public void Saturn_is_flattened_and_its_ring_has_the_real_proportions()
    {
        JsonNode r = Run("return { saturn: surfaces.axesOf(body('saturn')), moon: surfaces.axesOf(body('moon')), ring: surfaces.ringOf(body('saturn')), none: surfaces.ringOf(body('mars')), extent: surfaces.extentOf(body('mars')) };");
        double[] axes = r["saturn"]!.Deserialize();

        Assert.Equal(0.902, axes[2] / axes[0], 0.001);
        Assert.Equal([1, 1, 1], r["moon"]!.Deserialize());
        Assert.Equal(2.42, r["ring"]!["outerRatio"]!.GetValue<double>(), 0.01);
        Assert.Null(r["none"]);
        Assert.Equal(1, r["extent"]!.GetValue<double>());
    }

    [Fact]
    public void Ring_strip_puts_the_epsilon_ring_at_its_radius()
    {
        double[] alpha = Js.Run("const s = surfaces.ringStrip(surfaces.RINGS.uranus, 1024);\nreturn Array.from({ length: 1024 }, (_, i) => s[i * 4 + 3]);").Deserialize();
        int peak = Array.IndexOf(alpha, alpha.Max());

        Assert.Equal(51149, 41000 + (peak + 0.5) / 1024 * 11000, 30.0);
        Assert.InRange(alpha.Count(a => a == 0), 300, 1000); // 고리 사이는 비어 있다
    }

    [Fact]
    public void Every_body_has_a_surface_and_unseen_ones_are_marked_as_imagined()
    {
        JsonObject r = Run("""
            const out = {};
            for (const b of [...input.catalog.bodies, ...input.catalog.moons]) {
              const rows = panel.panelModel(b, null, null, input.catalog).sections.find(s => s.id === 'source').rows;
              out[b.id] = { map: surfaces.MAPS[b.id]?.file ?? null, pattern: surfaces.patternOf(b.id), artistic: b.surfaceIsArtistic, note: panel.loupeNote(b, true), plain: panel.loupeNote(b, false), surface: rows.find(r => r.label === '표면').value };
            }
            return out;
            """).AsObject();

        foreach ((string id, JsonNode? body) in r)
        {
            bool mapped = body!["map"] is not null;
            if (body["artistic"]!.GetValue<bool>())
                Assert.False(mapped, id); // 관측된 적 없는 표면에 지도를 붙이지 않는다
            if (id == "sun")
                continue;
            Assert.Equal(!mapped, body["note"]!.GetValue<string>().StartsWith("상상도", StringComparison.Ordinal));
            Assert.Equal(!mapped, body["surface"]!.GetValue<string>().Contains("상상도"));
            Assert.StartsWith("색만 표현", body["plain"]!.GetValue<string>());
        }

        foreach (string id in new[] { "orcus", "quaoar", "gonggong", "sedna" })
            Assert.Null(r[id]!["map"]);
    }

    // ── 절차적 무늬 ───────────────────────────────────────────────

    [Theory]
    [InlineData("rock")]
    [InlineData("ice")]
    [InlineData("tholin")]
    [InlineData("bands")]
    [InlineData("haze")]
    [InlineData("terra")]
    [InlineData("plasma")]
    public void Procedural_surface_is_repeatable_detailed_and_seamless(string pattern)
    {
        JsonNode r = Js.Run("""
            const w = 48, h = 24, make = seed => noise.proceduralTexture(input, '#a08c78', seed, w, h), a = make(7), b = make(7), c = make(8);
            const luma = (p, x, y) => p[(y * w + x) * 4] + p[(y * w + x) * 4 + 1] + p[(y * w + x) * 4 + 2];
            let seam = 0, inner = 0, lo = 1e9, hi = 0;
            for (let y = 0; y < h; y++) {
              seam += Math.abs(luma(a, 0, y) - luma(a, w - 1, y));
              for (let x = 0; x < w; x++) {
                lo = Math.min(lo, luma(a, x, y));
                hi = Math.max(hi, luma(a, x, y));
                if (x > 0) inner = Math.max(inner, Math.abs(luma(a, x, y) - luma(a, x - 1, y)));
              }
            }
            let opaque = true;
            for (let i = 3; i < a.length; i += 4) opaque &&= a[i] === 255;
            return { length: a.length, same: a.every((v, i) => v === b[i]), differs: a.some((v, i) => v !== c[i]), seam: seam / h, inner, range: hi - lo, opaque };
            """, pattern);

        Assert.Equal(48 * 24 * 4, r["length"]!.GetValue<int>());
        Assert.True(r["same"]!.GetValue<bool>() && r["differs"]!.GetValue<bool>() && r["opaque"]!.GetValue<bool>());
        Assert.True(r["range"]!.GetValue<double>() > 8, "무늬가 없다");
        Assert.True(r["seam"]!.GetValue<double>() <= r["inner"]!.GetValue<double>(), $"경도 ±180° 이음매 {r["seam"]} > {r["inner"]}");
    }

    [Fact]
    public void Each_unseen_body_gets_its_own_pattern() =>
        Assert.Equal(4, Js.Run("return ['orcus', 'quaoar', 'gonggong', 'sedna'].map(noise.seedOf);").Deserialize().Distinct().Count());

    // ── 그림 보관함 ───────────────────────────────────────────────

    /// <summary>본문에서 lib = 보관함, log = 일어난 일. finish(file, ok)로 읽기를 끝낸다.</summary>
    private static JsonNode Library(string body, int budget = 1000) => Js.Run("""
        const waiting = new Map(), log = [], images = [];
        let next = 0;
        const lib = textures.createTextureLibrary({
          load: (file, ok, fail) => { log.push(`load ${file}`); waiting.set(file, { ok, fail }); },
          generate: f => { log.push(`make ${f.pattern}`); return { bytes: 100 }; },
          upload: image => ({ handle: `h${++next}`, bytes: image.bytes }),
          release: image => { image.released = (image.released ?? 0) + 1; images.push(image); },
          remove: h => log.push(`remove ${h}`),
          changed: () => log.push('changed'),
        }, input);
        const finish = (file, ok, bytes = 400) => { const w = waiting.get(file); waiting.delete(file); if (ok) w.ok({ bytes }); else w.fail(); };
        const map = (file, pattern = 'rock') => ({ file, fallback: { pattern } });

        """ + body, budget);

    [Fact]
    public void A_map_is_loaded_once_and_used_when_ready()
    {
        JsonNode r = Library("""
            lib.beginFrame();
            const before = [lib.get('a', map('a.jpg')), lib.get('a', map('a.jpg'))];
            finish('a.jpg', true);
            lib.beginFrame();
            return { before, after: lib.get('a', map('a.jpg')), log, stats: lib.stats() };
            """);

        Assert.All(r["before"]!.AsArray(), Assert.Null);
        Assert.Equal("h1", r["after"]!.GetValue<string>());
        Assert.Equal(["load a.jpg", "changed"], r["log"]!.AsArray().Select(l => l!.GetValue<string>()));
        Assert.Equal((1, 0, 400), (r["stats"]!["maps"]!.GetValue<int>(), r["stats"]!["procedural"]!.GetValue<int>(), r["stats"]!["bytes"]!.GetValue<int>()));
    }

    /// <summary>풀어 둔 픽셀은 올린 뒤에도, 늦게 도착해 버릴 때도 한 번만 놓아준다.</summary>
    [Fact]
    public void Decoded_pixels_are_released_once_after_upload_or_when_late()
    {
        JsonNode r = Library("""
            lib.beginFrame();
            lib.get('a', map('a.jpg'));
            lib.get('b', map('b.jpg'));
            lib.get('c', map(null, 'ice'));
            finish('a.jpg', true);
            const uploaded = images.length;
            lib.reset();
            finish('b.jpg', true);
            lib.beginFrame();
            lib.get('c', map(null, 'ice'));
            lib.beginFrame();
            return { uploaded, released: images.map(i => i.released), bytes: lib.stats().bytes };
            """);

        Assert.Equal(1, r["uploaded"]!.GetValue<int>());
        Assert.Equal([1, 1, 1], r["released"]!.AsArray().Select(n => n!.GetValue<int>()));
        Assert.Equal(100, r["bytes"]!.GetValue<int>());
    }

    [Fact]
    public void Missing_or_broken_maps_fall_back_to_a_pattern_one_per_frame()
    {
        JsonNode r = Library("""
            const use = () => [lib.get('orcus', map(null, 'ice')), lib.get('mars', map('mars.jpg')), lib.get('ring', { file: 'ring.png', fallback: null })];
            const frames = [];
            lib.beginFrame();
            use();
            finish('mars.jpg', false);
            finish('ring.png', false);
            for (let i = 0; i < 3; i++) { lib.beginFrame(); frames.push(use()); }
            return { frames, log: log.filter(l => l !== 'changed'), stats: lib.stats() };
            """);
        string?[][] frames = [.. r["frames"]!.AsArray().Select(f => f!.AsArray().Select(h => h?.GetValue<string>()).ToArray())];

        Assert.Equal(["h1", null, null], frames[0]);
        Assert.Equal(["h1", "h2", null], frames[1]);
        Assert.Equal(["h1", "h2", null], frames[2]); // 대신할 무늬가 없는 그림은 없는 채로 둔다
        Assert.Equal(["load mars.jpg", "load ring.png", "make ice", "make rock"], r["log"]!.AsArray().Select(l => l!.GetValue<string>()));
        Assert.Equal(["mars.jpg", "ring.png"], r["stats"]!["failed"]!.AsArray().Select(l => l!.GetValue<string>()));
        Assert.Equal(2, r["stats"]!["procedural"]!.GetValue<int>());
    }

    [Fact]
    public void Least_recently_used_textures_make_room_but_visible_ones_stay()
    {
        JsonNode r = Library("""
            for (const id of ['a', 'b', 'c']) {
              lib.beginFrame();
              lib.get(id, map(`${id}.jpg`));
              if (id !== 'a') lib.get('a', map('a.jpg'));
              finish(`${id}.jpg`, true);
            }
            const use = ids => { lib.beginFrame(); for (const id of ids) lib.get(id, map(`${id}.jpg`)); }, removed = () => log.filter(l => l.startsWith('remove'));
            use(['a', 'c']);
            const evicted = removed(), bytes = lib.stats().bytes;
            use(['a', 'c', 'd', 'e']);
            finish('d.jpg', true);
            finish('e.jpg', true);
            use(['a', 'c', 'd', 'e']);
            const visible = removed().length, over = lib.stats().bytes;
            use(['a']);
            use(['a']);
            return { evicted, bytes, visible, over, settled: lib.stats().bytes };
            """);

        Assert.Equal(["remove h2"], r["evicted"]!.AsArray().Select(l => l!.GetValue<string>())); // a는 계속 쓰고 있어 b가 나간다
        Assert.Equal(800, r["bytes"]!.GetValue<int>());
        Assert.Equal(1, r["visible"]!.GetValue<int>()); // 한 화면에 다 쓰이는 동안은 상한을 넘어도 지우지 않는다
        Assert.Equal(1600, r["over"]!.GetValue<int>());
        Assert.InRange(r["settled"]!.GetValue<int>(), 400, 1000); // 화면에서 사라지면 상한 안으로 돌아온다
    }

    [Fact]
    public void Losing_the_context_starts_over_and_ignores_late_images()
    {
        JsonNode r = Library("""
            lib.beginFrame();
            lib.get('a', map('a.jpg'));
            const late = waiting.get('a.jpg');
            lib.reset();
            late.ok({ bytes: 400 });
            const stats = lib.stats();
            lib.beginFrame();
            const again = lib.get('a', map('a.jpg'));
            finish('a.jpg', true);
            return { stats, again, ready: lib.get('a', map('a.jpg')), loads: log.filter(l => l.startsWith('load')).length, removed: log.filter(l => l.startsWith('remove')).length };
            """);

        Assert.Equal(0, r["stats"]!["bytes"]!.GetValue<int>());
        Assert.Null(r["again"]);
        Assert.Equal("h1", r["ready"]!.GetValue<string>());
        Assert.Equal(2, r["loads"]!.GetValue<int>());
        Assert.Equal(0, r["removed"]!.GetValue<int>());
    }

    // ── 배포하는 파일과 셰이더 ────────────────────────────────────

    private static readonly string TextureDir = Repo.PathOf("src", "ui", "textures");

    [Fact]
    public void Bundled_textures_exist_are_small_and_are_credited()
    {
        string[] used = [.. Js.Run("""
            const maps = Object.values(surfaces.MAPS).flatMap(m => [m.file, m.night, m.clouds]), rings = Object.values(surfaces.RINGS).map(r => r.file);
            return [...maps, ...rings].filter(Boolean);
            """).AsArray().Select(f => f!.GetValue<string>()).Order(StringComparer.Ordinal)];
        FileInfo[] files = [.. new DirectoryInfo(TextureDir).GetFiles().OrderBy(f => f.Name, StringComparer.Ordinal)];
        string attribution = File.ReadAllText(Repo.PathOf("docs", "ASSETS_ATTRIBUTION.md"));

        Assert.Equal(used, files.Select(f => f.Name)); // 쓰지 않는 그림을 배포하지 않는다
        Assert.InRange(files.Sum(f => f.Length), 1, 40L * 1024 * 1024);
        foreach (FileInfo file in files)
        {
            (int width, int height) = ImageSize(File.ReadAllBytes(file.FullName));
            Assert.True(width <= 2048 && (height * 2 == width || height == 1), $"{file.Name}: {width}x{height}");
            Assert.Contains($"`{file.Name}`", attribution);
        }

        foreach (JsonNode? map in Js.Run("return Object.values(surfaces.MAPS).map(m => m.credit);").AsArray())
            Assert.False(string.IsNullOrWhiteSpace(map!.GetValue<string>()));
    }

    [Fact]
    public void Shader_declares_exactly_the_uniforms_the_renderer_sets()
    {
        string renderer = File.ReadAllText(Path.Combine(Js.Root, "render", "bodies-gl.js"));
        string shader = Js.Text("shaders.VERTEX + shaders.FRAGMENT");
        string[] declared = [.. Regex.Matches(shader, @"uniform \w+ (u\w+);").Select(m => m.Groups[1].Value).Order(StringComparer.Ordinal)];
        string list = Regex.Match(renderer, @"const UNIFORMS = \[(.*?)\];", RegexOptions.Singleline).Groups[1].Value;

        Assert.Equal(declared, Regex.Matches(list, @"'(u\w+)'").Select(m => m.Groups[1].Value).Order(StringComparer.Ordinal));
        foreach (string name in declared.Except(["uSurface", "uNight", "uClouds", "uRingStrip"])) // 표본 추출기는 이름 목록으로 한 번에 정한다
            Assert.Contains($"at.{name},", renderer);
        Assert.All(["VERTEX", "FRAGMENT"], s => Assert.StartsWith("#version 300 es", Js.Text($"shaders.{s}")));
    }

    private static (int Width, int Height) ImageSize(byte[] file)
    {
        if (file[0] == 0x89) // PNG: IHDR
            return (BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(20)));
        for (int i = 2; i < file.Length;)
        {
            int marker = file[i + 1], length = BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(i + 2));
            if (marker is 0xC0 or 0xC1 or 0xC2) // JPEG: SOF
                return (BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(i + 7)), BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(i + 5)));
            i += 2 + length;
        }

        throw new InvalidDataException("크기를 찾지 못했다.");
    }
}
