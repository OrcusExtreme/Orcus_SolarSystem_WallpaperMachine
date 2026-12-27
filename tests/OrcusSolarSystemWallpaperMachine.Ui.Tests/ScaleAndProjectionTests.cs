using System.Text.Json.Nodes;
using OrcusSolarSystemWallpaperMachine.Data.Catalog;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Ui.Tests;

public class ScaleAndProjectionTests
{
    private static readonly JsonNode Table = JsonNode.Parse(File.ReadAllText(Repo.PathOf("catalog", "scale_presets.json")))!;

    public static TheoryData<string> Presets => ["inner", "planets8", "kuiper", "deep"];

    private static JsonNode Run(string preset, string body, string law = "piecewise") => Js.Run(
        "const preset = input.table.presets.find(p => p.id === input.preset);\n"
        + "const s = scale.createScale(preset, input.table.r0Au, input.law);\n" + body,
        new { table = Table, preset, law });

    [Theory]
    [InlineData("inner", new[] { 0.387, 0.723, 1.0, 1.524, 2.77 }, new[] { 129, 188, 229, 294, 421 })]
    [InlineData("planets8", new[] { 0.387, 0.723, 1.0, 1.524, 2.77, 5.203, 9.537, 19.19, 30.07, 32 }, new[] { 87, 124, 154, 187, 229, 285, 342, 402, 452, 468 })]
    [InlineData("kuiper", new[] { 0.387, 1.0, 5.203, 30.07, 39.5, 50, 68, 105 }, new[] { 63, 115, 215, 346, 374, 402, 433, 468 })]
    [InlineData("deep", new[] { 0.387, 1.0, 5.203, 30.07, 100, 300, 1000 }, new[] { 47, 93, 160, 256, 337, 398, 468 })]
    public void Presets_reproduce_the_pixel_table_of_the_plan(string preset, double[] radii, int[] pixels)
    {
        double[] actual = Js.Run(
            "const s = scale.createScale(input.table.presets.find(p => p.id === input.preset), input.table.r0Au, 'piecewise');\nreturn input.radii.map(r => s.fraction(r) * 468);",
            new { table = Table, preset, radii }).Deserialize();

        for (int i = 0; i < pixels.Length; i++)
            Assert.InRange(actual[i], pixels[i] - 1.0, pixels[i] + 1.0);
    }

    [Theory]
    [MemberData(nameof(Presets))]
    public void Distance_order_is_preserved_inside_and_beyond_the_range(string preset)
    {
        foreach (string law in new[] { "linear", "piecewise", "log", "power" })
        {
            JsonNode result = Run(preset, """
                let previous = 0, broken = 0;
                for (let i = 1; i <= 4000; i++) {
                  const r = 0.01 * Math.pow(s.rMaxAu * 1.5 / 0.01, i / 4000), f = s.fraction(r);
                  if (!(f > previous)) broken++;
                  previous = f;
                }
                return { broken, zero: s.fraction(0), end: s.fraction(s.rMaxAu) };
                """, law);

            Assert.Equal(0, result["broken"]!.GetValue<int>());
            Assert.Equal(0, result["zero"]!.GetValue<double>());
            Assert.Equal(1, result["end"]!.GetValue<double>(), 12);
        }
    }

    [Theory]
    [InlineData("planets8")]
    [InlineData("kuiper")]
    [InlineData("deep")]
    public void Slope_is_continuous_at_every_knot(string preset)
    {
        double worst = Run(preset, """
            const h = 1e-6, at = u => s.fraction(input.table.r0Au * Math.expm1(u));
            let worst = 0;
            for (const [r] of preset.knots.slice(1)) {
              const u = Math.log1p(r / input.table.r0Au);
              worst = Math.max(worst, Math.abs((at(u) - at(u - h)) - (at(u + h) - at(u))) / h);
            }
            return worst;
            """).GetValue<double>();

        Assert.InRange(worst, 0, 1e-4);
    }

    [Theory]
    [InlineData("inner", new[] { 0.387, 0.723, 1.0, 1.524 })]
    [InlineData("planets8", new[] { 0.387, 0.723, 1.0, 1.524, 5.203 })]
    [InlineData("kuiper", new[] { 0.387, 0.723, 1.0, 1.524, 5.203 })]
    [InlineData("deep", new[] { 0.387, 0.723, 1.0, 1.524, 5.203 })]
    public void Neighbouring_orbits_stay_at_least_22_pixels_apart(string preset, double[] radii)
    {
        double gap = Js.Number(
            "scale.minAdjacentGapPx(scale.createScale(input.table.presets.find(p => p.id === input.preset), input.table.r0Au, 'piecewise'), 468, input.radii)",
            new { table = Table, preset, radii });

        Assert.True(gap >= 22, $"{preset}: {gap:F1}px");
    }

    [Theory]
    [MemberData(nameof(Presets))]
    public void Inverse_returns_the_original_distance(string preset) => Assert.InRange(
        Run(preset, "return Math.max(...[0.3, 1, 2.5].map(r => Math.abs(scale.inverseFraction(s, s.fraction(r)) - r)));").GetValue<double>(), 0, 1e-9);

    [Fact]
    public void Blending_moves_between_presets_without_breaking_the_order()
    {
        JsonNode result = Js.Run("""
            const [a, b] = ['planets8', 'deep'].map(id => scale.createScale(input.presets.find(p => p.id === id), input.r0Au, 'piecewise'));
            const half = scale.blendScales(a, b, 0.5);
            let broken = 0;
            for (let r = 0.1; r < 900; r *= 1.01) if (!(half.fraction(r * 1.01) > half.fraction(r))) broken++;
            return { broken, start: scale.blendScales(a, b, 0) === a, end: scale.blendScales(a, b, 1) === b, middle: half.fraction(1) * 2 - a.fraction(1) - b.fraction(1) };
            """, Table);

        Assert.Equal(0, result["broken"]!.GetValue<int>());
        Assert.True(result["start"]!.GetValue<bool>() && result["end"]!.GetValue<bool>());
        Assert.Equal(0, result["middle"]!.GetValue<double>(), 12);
    }

    [Theory]
    [InlineData("inner", 3.3)]
    [InlineData("planets8", 32)]
    [InlineData("kuiper", 105)]
    [InlineData("deep", 1000)]
    public void Linear_scale_gives_every_astronomical_unit_the_same_length(string preset, double rangeAu)
    {
        double[] f = Run(preset, "return [0.387, 1, 5.203, 30.07, 550].map(r => s.fraction(r));", "linear").Deserialize();
        double[] radii = [0.387, 1, 5.203, 30.07, 550];

        for (int i = 0; i < radii.Length; i++)
            Assert.Equal(radii[i] / rangeAu, f[i], 12);
        Assert.True(Run(preset, "return s.linear;", "linear").GetValue<bool>());
        Assert.False(Run(preset, "return s.linear;").GetValue<bool>());
        Assert.InRange(Run(preset, "return Math.max(...[0.3, 1, 2.5].map(r => Math.abs(scale.inverseFraction(s, s.fraction(r)) - r)));", "linear").GetValue<double>(), 0, 1e-9);
    }

    [Fact]
    public void Linear_scale_is_the_default_law() =>
        Assert.True(Js.Run("return scale.createScale(input.presets[0], input.r0Au).linear;", Table).GetValue<bool>());

    [Theory]
    [InlineData("knots", "[[0,0],[2,0.5],[1,0.7],[32,1]]")]
    [InlineData("knots", "[[0,0],[1,0.5],[2,0.5],[32,1]]")]
    [InlineData("knots", "[[0,0.1],[32,1]]")]
    [InlineData("knots", "[[0,0],[30,1]]")]
    [InlineData("rMaxAu", "0")]
    [InlineData("law", "\"linear\"")]
    public void Both_sides_reject_an_invalid_table(string property, string value)
    {
        JsonNode table = Table.DeepClone();
        table["presets"]![1]![property] = JsonNode.Parse(value);

        Assert.NotNull(Js.Run("return { error: scale.presetError(input.presets[1]) };", table)["error"]);
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, table.ToJsonString());
            Assert.Throws<InvalidDataException>(() => ScalePresetCatalog.Load(file));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Layout_matches_the_plan_at_1080p()
    {
        // 작업 표시줄 48px와 여백 24px를 뺀 1872 × 984
        Assert.Equal(468, Js.Number("projection.computeLayout({ x: 24, y: 24, w: 1872, h: 984 }, 90).rMaxPx"), 6);
        // 계획서의 631px은 분모를 0.742로 반올림한 값이다. 식은 468 / (sin 30° + 0.28 cos 30°)이다.
        Assert.Equal(630.3, Js.Number("projection.computeLayout({ x: 24, y: 24, w: 1872, h: 984 }, 30).rMaxPx"), 1);
    }

    [Fact]
    public void Top_down_view_looks_from_the_ecliptic_north()
    {
        JsonNode p = Js.Run("""
            const s = { rMaxAu: 10, fraction: r => r / 10 }, project = projection.createProjection(s, { cx: 500, cy: 400, rMaxPx: 100 }, 90);
            return { x: project(1, 0, 0, {}), y: project(0, 1, 0, {}), z: project(0, 0, 1, {}), origin: project(0, 0, 0, {}) };
            """);

        Assert.Equal((510, 400), At(p["x"]!)); // 춘분점은 오른쪽
        Assert.Equal((500, 390), At(p["y"]!)); // 황경 90°는 위쪽이므로 공전은 반시계 방향
        Assert.Equal((500, 400), At(p["z"]!)); // 높이는 보이지 않는다
        Assert.Equal((500, 400), At(p["origin"]!));
    }

    [Fact]
    public void Tilted_view_shows_height_and_keeps_longitude_and_latitude()
    {
        JsonNode p = Js.Run("""
            const s = { rMaxAu: 10, fraction: r => Math.sqrt(r / 10) }, project = projection.createProjection(s, { cx: 0, cy: 0, rMaxPx: 100 }, 30);
            return { up: project(0, 0, 2.5, {}), down: project(0, 0, -2.5, {}), side: project(2.5, 0, 0, {}), far: project(0, 2.5, 0, {}), near: project(0, -2.5, 0, {}) };
            """);

        Assert.Equal(-50 * Math.Cos(Math.PI / 6), At(p["up"]!).Y, 9);
        Assert.Equal(50 * Math.Cos(Math.PI / 6), At(p["down"]!).Y, 9);
        Assert.True(p["down"]!["below"]!.GetValue<bool>());
        Assert.Equal((50, 0), At(p["side"]!));
        Assert.Equal(-25, At(p["far"]!).Y, 9);
        Assert.True(p["near"]!["depth"]!.GetValue<double>() > p["far"]!["depth"]!.GetValue<double>()); // 가까운 천체를 나중에 그린다
    }

    [Fact]
    public void Preset_file_matches_its_schema() => SchemaFiles.AssertValid("scale_presets", Table);

    private static (double X, double Y) At(JsonNode p) => (Math.Round(p["x"]!.GetValue<double>(), 9), p["y"]!.GetValue<double>());
}
