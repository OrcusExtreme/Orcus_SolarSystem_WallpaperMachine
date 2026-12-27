using System.Text.Json.Nodes;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Ui.Tests;

public class OrbitAndTelemetryTests
{
    private static object State(StateVector s) => new { x = s.X, y = s.Y, z = s.Z, vx = s.Vx, vy = s.Vy, vz = s.Vz };

    private static StateVector ToState(JsonNode s)
    {
        double V(string name) => s[name]!.GetValue<double>();
        return new(V("x"), V("y"), V("z"), V("vx"), V("vy"), V("vz"));
    }

    [Theory]
    [InlineData("mercury", "sun")]
    [InlineData("earth", "sun")]
    [InlineData("orcus", "sun")]
    [InlineData("moon", "earth")]
    public void Interpolation_is_identical_to_the_host(string body, string center)
    {
        SampleSegment segment = Repo.GridSegment(body, center);
        double end = segment.JdStart + (segment.StepDays * (segment.Count - 1));
        double[] times = [segment.JdStart, segment.JdStart + (segment.StepDays * 0.37), (segment.JdStart + end) / 2, end - (segment.StepDays * 0.01), end];

        JsonArray actual = Js.Run(
            "const s = { ...input.segment, data: Float64Array.from(input.segment.data) };\nreturn input.times.map(t => orbit.sampleSegment(s, t));",
            new { segment = new { jdStart = segment.JdStart, stepDays = segment.StepDays, n = segment.Count, data = segment.Data.ToArray() }, times }).AsArray();

        for (int i = 0; i < times.Length; i++)
        {
            Assert.True(HermiteInterpolator.TryInterpolate(segment, times[i], out StateVector expected));
            Assert.InRange(Geometry.Distance(ToState(actual[i]!), expected), 0, 1e-13);
        }
    }

    [Fact]
    public void Segment_ends_are_inside_and_anything_further_is_not()
    {
        // 실제로 났던 오류: 끝 시각을 다시 나누면 반올림으로 범위를 벗어나 상태가 비었다.
        JsonNode result = Js.Run("""
            let missing = 0, outside = 0;
            for (const step of [0.0367, 0.0799, 0.125, 0.332, 0.5, 3, 120]) for (let n = 2; n < 400; n++) {
              const jdStart = Math.floor(2461400.5 / step) * step, s = { jdStart, stepDays: step, n, data: new Float64Array(n * 6) };
              if (!orbit.sampleSegment(s, jdStart) || !orbit.sampleSegment(s, jdStart + step * (n - 1))) missing++;
              if (orbit.sampleSegment(s, jdStart - step * 0.01) || orbit.sampleSegment(s, jdStart + step * (n - 0.99))) outside++;
            }
            return { missing, outside };
            """);

        Assert.Equal(0, result["missing"]!.GetValue<int>());
        Assert.Equal(0, result["outside"]!.GetValue<int>());
    }

    [Theory]
    [InlineData(1.0, 0.0167, 0.001, 88.0, 102.9, 10)]
    [InlineData(39.4, 0.2247, 20.57, 268.6, 73.0, 170)]
    [InlineData(9.6, 0.05, 156.8, 172.0, 66.1, 300)] // 역행
    [InlineData(549.5, 0.8613, 11.93, 144.5, 311.0, 358)] // 세드나처럼 길쭉한 궤도
    public void Two_body_motion_and_elements_match_the_host(double a, double e, double inc, double node, double argp, double m0)
    {
        const double epoch = 2461400.5;
        double n = Math.Sqrt(AstroConstants.SunGm / (a * a * a)) / AstroConstants.DegToRad;
        var elements = new OrbitalElements(ElementCenter.Sun, ElementModel.Osculating, epoch, a, e, inc, node, argp, m0, n);
        double dt = 0.3 * 360 / n;

        JsonNode result = Js.Run(
            "return { ellipse: orbit.osculatingEllipse(input.state, orbit.SUN_GM), later: orbit.propagateState(input.state, input.dt, orbit.SUN_GM) };",
            new { state = State(TwoBody.Propagate(elements, epoch)), dt });

        JsonNode o = result["ellipse"]!;
        double Value(string name) => o[name]!.GetValue<double>();
        Assert.Equal(1, Value("a") / a, 9);
        Assert.Equal(e, Value("e"), 9);
        Assert.Equal(inc, Value("inclinationDeg"), 6);
        Assert.Equal(node, Value("nodeDeg"), 4);
        Assert.Equal(0, Math.IEEERemainder(argp - Value("argpDeg"), 360), 4);
        Assert.Equal(m0, Value("meanAnomaly") / AstroConstants.DegToRad, 5);
        Assert.InRange(Geometry.Distance(ToState(result["later"]!), TwoBody.Propagate(elements, epoch + dt)) / a, 0, 1e-8);
    }

    [Fact]
    public void Circular_flat_orbit_has_no_singularity()
    {
        JsonNode result = Js.Run("""
            const v = Math.sqrt(orbit.SUN_GM), o = orbit.osculatingEllipse({ x: 0, y: 1, z: 0, vx: -v, vy: 0, vz: 0 }, orbit.SUN_GM);
            const vertices = [...orbit.orbitVertices(o)];
            return { finite: vertices.every(Number.isFinite) && [o.nodeDeg, o.argpDeg, o.meanAnomaly].every(Number.isFinite), e: o.e, count: vertices.length / 4 };
            """);

        Assert.True(result["finite"]!.GetValue<bool>());
        Assert.InRange(result["e"]!.GetValue<double>(), 0, 1e-12);
        Assert.Equal(256, result["count"]!.GetValue<int>());
    }

    [Fact]
    public void Unbound_motion_is_not_drawn_as_an_ellipse()
    {
        JsonNode result = Js.Run("""
            const fast = { x: 1, y: 0, z: 0, vx: 0, vy: 0.03, vz: 0 };
            return { ellipse: orbit.osculatingEllipse(fast, orbit.SUN_GM), later: orbit.propagateState(fast, 10, orbit.SUN_GM), unknownMass: orbit.propagateState(fast, 10, null) };
            """);

        Assert.Null(result["ellipse"]);
        Assert.Equal(0.3, result["later"]!["y"]!.GetValue<double>(), 12);
        Assert.Equal(0.3, result["unknownMass"]!["y"]!.GetValue<double>(), 12);
    }

    [Fact]
    public void The_body_sits_on_its_drawn_orbit()
    {
        // 궤도선과 천체가 어긋나 보이지 않아야 한다. 가장 가까운 선분까지의 거리로 본다.
        double worst = Js.Number("""
            (() => {
              const s = input, o = orbit.osculatingEllipse(s, orbit.SUN_GM), v = orbit.orbitVertices(o), n = v.length / 4;
              let best = Infinity;
              for (let i = 0; i < n; i++) {
                const a = i * 4, b = ((i + 1) % n) * 4, d = [0, 1, 2].map(k => v[b + k] - v[a + k]), p = [s.x, s.y, s.z].map((c, k) => c - v[a + k]);
                const t = Math.min(1, Math.max(0, (p[0] * d[0] + p[1] * d[1] + p[2] * d[2]) / (d[0] ** 2 + d[1] ** 2 + d[2] ** 2)));
                best = Math.min(best, Math.hypot(...p.map((c, k) => c - t * d[k])));
              }
              return best;
            })()
            """, State(Repo.Vectors("golden_orcus").Rows[0].State));

        Assert.InRange(worst, 0, 0.005);
    }

    [Fact]
    public void Telemetry_matches_an_independent_calculation()
    {
        StateVector mars = Repo.Vectors("golden_mars").Rows[0].State, earth = Repo.Vectors("golden_earth").Rows[0].State;
        JsonNode t = Js.Run(
            "return telemetry.computeTelemetry(input.mars, input.earth, 2461400.5, { mu: orbit.SUN_GM });", new { mars = State(mars), earth = State(earth) });

        double Value(string name) => t[name]!.GetValue<double>();
        StateVector g = mars - earth;
        Assert.Equal(mars.Radius, Value("sunAu"), 12);
        Assert.Equal(g.Radius, Value("earthAu"), 12);
        Assert.Equal(mars.Radius * AstroConstants.AuKm / 299792.458, Value("sunLightSeconds"), 4);
        Assert.Equal(mars.Speed * AstroConstants.AuKm / 86400, Value("speedKmS"), 9);
        Assert.Equal(Geometry.AngleDeg(earth * -1, g), Value("elongationDeg"), 8);
        // 황도 → 적도 회전은 길이와 각도를 바꾸지 않는다. 적위는 회전 행렬로 따로 구한다.
        double z = (g.Y * Math.Sin(AstroConstants.ObliquityRad)) + (g.Z * Math.Cos(AstroConstants.ObliquityRad));
        Assert.Equal(Math.Asin(z / g.Radius) / AstroConstants.DegToRad, Value("decDeg"), 6);
        Assert.InRange(t["orbit"]!["a"]!.GetValue<double>(), 1.523, 1.525);
        Assert.InRange(t["orbit"]!["nextPerihelionJd"]!.GetValue<double>() - 2461400.5, 0, 687.1);
    }

    [Fact]
    public void Earth_and_sun_leave_meaningless_values_empty()
    {
        JsonNode result = Js.Run("""
            const e = { x: 1, y: 0, z: 0, vx: 0, vy: 0.0172, vz: 0 }, sun = { x: 0, y: 0, z: 0, vx: 0, vy: 0, vz: 0 };
            return { earth: telemetry.computeTelemetry(e, e, 0, { isEarth: true }), sun: telemetry.computeTelemetry(sun, e, 0, { isSun: true }), alone: telemetry.computeTelemetry(e, null, 0) };
            """);

        Assert.Null(result["earth"]!["earthAu"]);
        Assert.Null(result["earth"]!["raDeg"]);
        Assert.Null(result["sun"]!["sunAu"]);
        Assert.Null(result["sun"]!["elongationDeg"]);
        Assert.Equal(1, result["sun"]!["earthAu"]!.GetValue<double>());
        Assert.Null(result["alone"]!["earthAu"]);
    }

    [Theory]
    [InlineData(88.793, 7.407, "Ori")] // 베텔게우스
    [InlineData(152.093, 11.967, "Leo")] // 레굴루스
    [InlineData(37.955, 89.264, "UMi")] // 북극성
    [InlineData(279.235, 38.784, "Lyr")] // 직녀성
    [InlineData(247.352, -26.432, "Sco")] // 안타레스
    [InlineData(317.195, -88.956, "Oct")] // 팔분의자리 시그마
    [InlineData(2.097, 29.090, "And")] // 알페라츠
    [InlineData(201.298, -11.161, "Vir")] // 스피카
    public void Bright_stars_fall_in_their_constellations(double ra, double dec, string expected)
    {
        JsonNode file = JsonNode.Parse(File.ReadAllText(Repo.PathOf("catalog", "constellations_b1875.json")))!;

        Assert.Equal(expected, Js.Text("telemetry.constellationAt(input.ra, input.dec, input.boundaries)", new { ra, dec, boundaries = file["boundaries"] }));
    }
}
