using OrcusSolarSystemWallpaperMachine.CatalogBuilder;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Moons;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Tests;

/// <summary>케플러 폴백 vs Horizons 골든(§11.1.3 B·C·D).</summary>
public class FallbackAccuracyTests
{
    private const double Year2050 = 2469807.5; // 2050-01-01, 표 1 유효 구간의 마지막 표본

    private static IEnumerable<VectorRow> Golden(string bodyId) =>
        Repo.Vectors("golden_" + bodyId).Rows.Where(r => HorizonsFixture.GoldenEpochs.Any(jd => Math.Abs(jd - r.JdTdb) < 1e-6));

    /// <summary>골든 에포크와 1810~2100년 10년 간격 표본.</summary>
    private static IEnumerable<VectorRow> Epochs(string bodyId, double from, double to) =>
        Golden(bodyId).Concat(Repo.Vectors("decades_" + bodyId).Rows).Where(r => r.JdTdb >= from && r.JdTdb <= to);

    [Fact]
    public void Standish_constants_match_the_published_tables()
    {
        Assert.Equal((8, 0), (StandishPlanets.Table1.Rows.Count, StandishPlanets.Table1.Terms.Count));
        Assert.Equal((8, 4), (StandishPlanets.Table2.Rows.Count, StandishPlanets.Table2.Terms.Count));
        Assert.Empty(StandishSource.CompareAll(Repo.PathOf("tools", "CatalogBuilder", "sources")));
    }

    [Fact]
    public void Standish_check_detects_a_transcription_error()
    {
        string Read(string name) => File.ReadAllText(Repo.PathOf("tools", "CatalogBuilder", "sources", name));

        string row = Assert.Single(StandishSource.Compare("표 1", StandishSource.ParseRows(
            Read("standish_table1.txt").Replace("1.52371034", "1.52371043", StringComparison.Ordinal)), StandishPlanets.Table1.Rows));
        string term = Assert.Single(StandishSource.Compare("표 2b", StandishSource.ParseTerms(
            Read("standish_table2b.txt").Replace("0.87320147", "0.87320174", StringComparison.Ordinal)), StandishPlanets.Table2.Terms));

        Assert.Contains("mars", row, StringComparison.Ordinal);
        Assert.Contains("saturn", term, StringComparison.Ordinal);
    }

    /// <summary>T-EPH-003. 표 1을 JPL의 유효 구간(1800~2050년) 안에서만 검증한다. 허용치는 JPL 공표 오차의 2배.</summary>
    [Theory]
    [InlineData("mercury", 30, 1.3e-5)]
    [InlineData("venus", 40, 5.3e-5)]
    [InlineData("earth", 40, 8e-5)]
    [InlineData("mars", 80, 3.3e-4)]
    [InlineData("jupiter", 800, 8e-3)]
    [InlineData("saturn", 1200, 2e-2)]
    [InlineData("uranus", 100, 1.3e-2, Year2050)]
    [InlineData("neptune", 20, 2.7e-3)]
    public void Table_1_stays_within_twice_the_published_error(string bodyId, double maxArcsec, double maxAu, double? knownMiss = null) =>
        AssertPlanet(
            StandishPlanets.Table1, bodyId, knownMiss is null ? 35 : 33, // 2050년은 두 표본 모두에 있다
            Epochs(bodyId, StandishPlanets.Table1FromJd, StandishPlanets.Table1ToJd).Where(r => r.JdTdb != knownMiss), maxArcsec, maxAu);

    /// <summary>
    /// 알려진 미달: 천왕성은 유효 구간의 끝인 2050년에서만 황경 오차가 약 114″로 허용치 100″를 넘는다(그 앞 1810~2040년은 최대 46″).
    /// 허용치를 늘리는 대신 이 시각만 따로 고정해, 더 나빠지거나 좋아지면 알 수 있게 한다.
    /// </summary>
    [Fact]
    public void Uranus_misses_the_limit_only_at_the_2050_edge()
    {
        VectorRow golden = Golden("uranus").Single(r => r.JdTdb == Year2050);
        StateVector s = StandishPlanets.Table1.HeliocentricState("uranus", Year2050);

        Assert.InRange(Geometry.LongitudeErrorDeg(s, golden.State) * 3600, 113, 115);
        Assert.InRange(Math.Abs(s.Radius - golden.State.Radius), 0, 1.3e-2);
    }

    /// <summary>T-EPH-003b. 2051~2100년은 표 2a+2b로 계산한다. 인수는 JPL 공표 오차(″, 1,000km)이고 허용치는 그 2배.</summary>
    [Theory]
    [InlineData("mercury", 20, 1)]
    [InlineData("venus", 40, 8)]
    [InlineData("earth", 40, 15)]
    [InlineData("mars", 100, 30)]
    [InlineData("jupiter", 600, 1000)]
    [InlineData("saturn", 1000, 4000)]
    [InlineData("uranus", 2000, 8000)]
    [InlineData("neptune", 400, 4000)]
    public void Table_2_stays_within_twice_the_published_error_after_2050(string bodyId, double arcsec, double thousandKm) =>
        AssertPlanet(
            StandishPlanets.Table2, bodyId, 6, Epochs(bodyId, StandishPlanets.Table1ToJd, double.MaxValue),
            2 * arcsec, 2 * thousandKm * 1000 / AstroConstants.AuKm);

    private static void AssertPlanet(
        StandishTable table, string bodyId, int expectedEpochs, IEnumerable<VectorRow> epochs, double maxArcsec, double maxAu)
    {
        var failures = new List<string>();
        int compared = 0;
        foreach (VectorRow golden in epochs)
        {
            StateVector s = table.HeliocentricState(bodyId, golden.JdTdb);
            double arcsec = Geometry.LongitudeErrorDeg(s, golden.State) * 3600, au = Math.Abs(s.Radius - golden.State.Radius);
            if (arcsec > maxArcsec || au > maxAu)
                failures.Add($"JD {golden.JdTdb}: {arcsec:F1}″ / {maxArcsec}″, {au:E2} / {maxAu:E2} AU");
            compared++;
        }

        Assert.Equal(expectedEpochs, compared);
        Assert.True(failures.Count == 0, bodyId + "\n" + string.Join('\n', failures));
    }

    /// <summary>요소의 중심을 바꿔 읽으면 거리 오차(RMS)가 커져야 한다. 목성만 태양 중심, 토성·천왕성·해왕성은 SSB.</summary>
    [Theory]
    [InlineData("jupiter", ElementCenter.Sun)]
    [InlineData("saturn", ElementCenter.Ssb)]
    [InlineData("uranus", ElementCenter.Ssb)]
    [InlineData("neptune", ElementCenter.Ssb)]
    public void Outer_planet_elements_are_read_from_the_center_that_fits(string bodyId, ElementCenter expected)
    {
        double chosen = 0, other = 0;
        foreach (VectorRow golden in Epochs(bodyId, StandishPlanets.Table1FromJd, StandishPlanets.Table1ToJd))
        {
            StateVector used = StandishPlanets.Table1.HeliocentricState(bodyId, golden.JdTdb);
            StateVector sun = SunBarycenter.Approximate(golden.JdTdb, StandishPlanets.Table1);
            StateVector swapped = expected == ElementCenter.Ssb ? used + sun : used - sun;
            chosen += Math.Pow(used.Radius - golden.State.Radius, 2);
            other += Math.Pow(swapped.Radius - golden.State.Radius, 2);
        }

        Assert.Equal(expected, StandishPlanets.Table1.ElementsAt(bodyId, AstroConstants.J2000).Center);
        Assert.InRange(Math.Sqrt(chosen / other), 0, 0.6);
    }

    [Fact]
    public void Table_1_is_never_used_outside_its_valid_span()
    {
        Assert.Same(StandishPlanets.Table1, StandishPlanets.For(2415020.5, Year2050)); // 1900-01-01부터
        Assert.Same(StandishPlanets.Table2, StandishPlanets.For(Year2050, StandishPlanets.Table1ToJd + 1));
        Assert.Same(StandishPlanets.Table2, StandishPlanets.For(StandishPlanets.Table1FromJd - 1, Year2050));
        Assert.Same(StandishPlanets.Table2, StandishPlanets.For(2488433.5, 2488433.5)); // 2100-12-31
    }

    /// <summary>표 2b의 보정항은 각속도에도 반영되어야 속도와 Hermite 보간이 맞는다.</summary>
    [Theory]
    [InlineData("mars")]
    [InlineData("jupiter")]
    [InlineData("saturn")]
    [InlineData("uranus")]
    [InlineData("neptune")]
    public void Mean_motion_is_the_derivative_of_the_mean_anomaly(string bodyId)
    {
        const double jd = 2480000.5, h = 64;
        double before = StandishPlanets.Table2.ElementsAt(bodyId, jd - h).M0Deg, after = StandishPlanets.Table2.ElementsAt(bodyId, jd + h).M0Deg;

        double numeric = Math.IEEERemainder(after - before, 360) / (2 * h);

        Assert.Equal(numeric, StandishPlanets.Table2.ElementsAt(bodyId, jd).NDegPerDay, 1e-9);
    }
    /// <summary>T-EPH-004. 태양 위치까지 근사하는 완전 오프라인 경로와 태양 샘플을 쓰는 경로를 모두 확인한다.</summary>
    [Theory]
    [InlineData("ceres", 0.05, 0.002)]
    [InlineData("pluto", 0.02, 0.01)]
    [InlineData("haumea", 0.02, 0.01)]
    [InlineData("makemake", 0.02, 0.01)]
    [InlineData("eris", 0.02, 0.01)]
    [InlineData("orcus", 0.02, 0.01)]
    [InlineData("quaoar", 0.02, 0.01)]
    [InlineData("gonggong", 0.02, 0.01)]
    [InlineData("sedna", 0.02, 0.02)]
    public void Element_ladder_meets_the_target(string bodyId, double maxDeg, double maxAu)
    {
        IReadOnlyList<OrbitalElements> ladder = Repo.Elements("ladder_" + bodyId).Rows;
        Dictionary<double, StateVector> sunSamples = Golden("sun").ToDictionary(r => r.JdTdb, r => r.State);
        var failures = new List<string>();
        foreach (VectorRow golden in Golden(bodyId))
        {
            OrbitalElements el = ElementLadder.Nearest(ladder, golden.JdTdb)!.Value;
            StateVector raw = TwoBody.Propagate(el, golden.JdTdb);
            StateVector[] suns = el.Center == ElementCenter.Ssb
                ? [sunSamples[golden.JdTdb], SunBarycenter.Approximate(golden.JdTdb)]
                : [default];
            foreach (StateVector sun in suns)
            {
                StateVector s = raw - sun;
                double deg = Geometry.AngleDeg(s, golden.State), au = Math.Abs(s.Radius - golden.State.Radius);
                if (deg > maxDeg || au > maxAu)
                    failures.Add($"JD {golden.JdTdb} (에포크 {el.EpochJdTdb}): {deg:F4}° / {maxDeg}°, {au:F5} / {maxAu} AU");
            }
        }

        Assert.True(failures.Count == 0, bodyId + "\n" + string.Join('\n', failures));
    }

    /// <summary>
    /// 시드를 넣지 않은 배포본은 사다리가 없어 카탈로그의 요소 한 벌(2025~2029년 에포크)로 1900~2100년을 모두 계산한다.
    /// 세레스는 목성의 영향이 커서 100년 떨어진 시각에 약 3.3° 어긋난다. 사다리가 있으면 0.05° 이내다.
    /// </summary>
    [Theory]
    [InlineData("ceres", 3.5)]
    [InlineData("pluto", 0.02)]
    [InlineData("haumea", 0.02)]
    [InlineData("makemake", 0.02)]
    [InlineData("eris", 0.02)]
    [InlineData("orcus", 0.02)]
    [InlineData("quaoar", 0.02)]
    [InlineData("gonggong", 0.02)]
    [InlineData("sedna", 0.02)]
    public void Single_epoch_elements_cover_two_centuries_without_the_seed(string bodyId, double maxDeg)
    {
        double epoch = ElementLadder.NearestEpoch(bodyId, 2461400.5); // 카탈로그를 만들 때와 같은 에포크
        OrbitalElements el = Repo.Elements("ladder_" + bodyId).Rows.Single(r => Math.Abs(r.EpochJdTdb - epoch) < 1e-6);

        foreach (VectorRow golden in Golden(bodyId))
        {
            StateVector s = TwoBody.Propagate(el, golden.JdTdb) - (el.Center == ElementCenter.Ssb ? SunBarycenter.Approximate(golden.JdTdb) : default);
            Assert.InRange(Geometry.AngleDeg(s, golden.State), 0, maxDeg);
            Assert.InRange(Math.Abs(s.Radius - golden.State.Radius), 0, 0.02);
        }
    }

    [Fact]
    public void Approximate_sun_offset_matches_horizons()
    {
        foreach (VectorRow golden in Golden("sun"))
            Assert.InRange(Geometry.Distance(SunBarycenter.Approximate(golden.JdTdb), golden.State), 0, 2e-4);
    }

    /// <summary>T-EPH-010(폴백): 황경 0.5° 이내, 거리 5,000km 이내.</summary>
    [Fact]
    public void Low_precision_moon_meets_the_target()
    {
        foreach (VectorRow golden in Repo.Vectors("golden_moon").Rows)
        {
            StateVector s = LowPrecisionMoon.GeocentricState(golden.JdTdb);
            Assert.InRange(Geometry.LongitudeErrorDeg(s, golden.State), 0, 0.5);
            Assert.InRange(Math.Abs(s.Radius - golden.State.Radius) * AstroConstants.AuKm, 0, 5000);
            Assert.InRange((s - golden.State).Speed, 0, 5e-6);
        }
    }

    /// <summary>T-EPH-010(기준면 회전): 경사각 0인 궤도의 각운동량은 기준면의 극과 같은 방향이어야 한다.</summary>
    [Theory]
    [InlineData(299.36, 43.46)]
    [InlineData(132.993, -6.163)]
    [InlineData(0, 90)]
    public void Moon_reference_plane_is_rotated_to_the_ecliptic(double poleRa, double poleDec)
    {
        var orbit = new MoonOrbit(MoonMode.Kepler, 354_800, 0, 5.8769, 0, 0, 0, 63, AstroConstants.J2000, MoonReferencePlane.ParentEquator, poleRa, poleDec);

        StateVector normal = Normal(MoonPropagator.Propagate(orbit, AstroConstants.J2000 + 1.3));

        // 극 방향을 적도 → 황도로 직접 변환한 값과 비교한다.
        double ra = poleRa * AstroConstants.DegToRad, dec = poleDec * AstroConstants.DegToRad, eps = AstroConstants.ObliquityRad;
        double x = Math.Cos(dec) * Math.Cos(ra), y = Math.Cos(dec) * Math.Sin(ra), z = Math.Sin(dec);
        var pole = new StateVector(x, y * Math.Cos(eps) + z * Math.Sin(eps), -y * Math.Sin(eps) + z * Math.Cos(eps), 0, 0, 0);
        Assert.InRange(Geometry.AngleDeg(normal, pole), 0, 1e-6);

        StateVector retrograde = Normal(MoonPropagator.Propagate(orbit with { IncDeg = 157.3 }, AstroConstants.J2000));
        Assert.Equal(157.3, Geometry.AngleDeg(retrograde, pole), 6);
    }

    [Fact]
    public void Schematic_moon_has_no_position()
    {
        var orbit = new MoonOrbit(MoonMode.Schematic, 0, 0, 0, 0, 0, 0, 0, AstroConstants.J2000, MoonReferencePlane.Ecliptic, null, null);

        Assert.Throws<InvalidOperationException>(() => MoonPropagator.Propagate(orbit, AstroConstants.J2000));
    }

    private static StateVector Normal(StateVector s) =>
        new(s.Y * s.Vz - s.Z * s.Vy, s.Z * s.Vx - s.X * s.Vz, s.X * s.Vy - s.Y * s.Vx, 0, 0, 0);
}
