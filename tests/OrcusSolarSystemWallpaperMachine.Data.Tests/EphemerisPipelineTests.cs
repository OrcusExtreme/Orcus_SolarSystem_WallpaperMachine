using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using OrcusSolarSystemWallpaperMachine.CatalogBuilder;
using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Core.Events;
using OrcusSolarSystemWallpaperMachine.Data.Catalog;
using OrcusSolarSystemWallpaperMachine.Data.Repositories;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Time;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Data.Tests;

/// <summary>T-EPH-007(소스 선택): 실제 카탈로그·SQLite·엔진을 묶은 캐시 → 시드 → 케플러 전환.</summary>
public sealed class EphemerisPipelineTests : IDisposable
{
    private const double Jd = 2461400.5; // 2026-12-26 TDB
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

    private readonly TempData _temp = new();
    private readonly InstantTimeProvider _time = new(Now);
    private SystemDatabase? _db;

    public void Dispose()
    {
        _db?.Dispose();
        _temp.Dispose();
    }

    private (EphemerisService Service, BodyRepository Bodies, SampleRepository Cache) Build()
    {
        _db?.Dispose();
        _db = _temp.Open(_time);
        new CatalogImporter(_db).Import(TempData.CoreCatalog);
        var bodies = new BodyRepository(_db);
        var cache = new SampleRepository(_db);
        var seed = new SeedReader(_db);
        var sun = new SunBarycenter(jd => EphemerisService.SampleSun(cache, seed, bodies.Find("sun")!.StepDays, jd));
        var propagator = new KeplerPropagator(bodies, new ElementsRepository(_db), sun);
        return (new EphemerisService(bodies, propagator, cache, seed), bodies, cache);
    }

    private static void StoreFixture(SampleRepository cache, string bodyId, string center) =>
        cache.Store(Repo.GridSegment(bodyId, center), Repo.Fixture("grid_" + bodyId).Grid!.Value, "sha", 1, Now, Now.AddDays(30));

    private void CreateSeed(params string[] bodyIds) => SeedSchema.Create(
        _temp.SeedDb,
        new Dictionary<string, string> { ["scope"] = "test" },
        bodyIds.Select(id => (Repo.GridSegment(id, "sun"), Repo.Fixture("grid_" + id).Grid!.Value)),
        Repo.Elements("ladder_orcus").Rows.Select(el => ("orcus", el, (string?)"JPL")));

    /// <summary>§11.1.4 스모크 범위. 캐시·시드가 없어도 전 천체의 위치가 나온다(FR-13).</summary>
    [Theory]
    [InlineData("mercury", 0.307, 0.467)]
    [InlineData("venus", 0.718, 0.729)]
    [InlineData("earth", 0.983, 0.984)]
    [InlineData("mars", 1.60, 1.67)]
    [InlineData("jupiter", 5.28, 5.39)]
    [InlineData("saturn", 9.35, 9.50)]
    [InlineData("uranus", 19.3, 19.5)]
    [InlineData("neptune", 29.8, 29.95)]
    [InlineData("ceres", 2.55, 2.98)]
    [InlineData("pluto", 35.3, 36.0)]
    [InlineData("haumea", 49.5, 50.5)]
    [InlineData("makemake", 52.3, 53.1)]
    [InlineData("eris", 95.0, 96.0)]
    [InlineData("orcus", 47.7, 48.1)]
    [InlineData("quaoar", 41.9, 45.5)]
    [InlineData("gonggong", 89, 91)]
    [InlineData("sedna", 82, 84.5)]
    public void Offline_distances_are_plausible(string bodyId, double min, double max)
    {
        EphemerisState state = Build().Service.GetState(bodyId, Jd)!;

        Assert.Equal((EphemerisSource.Kepler, AccuracyClass.Approx), (state.Source, state.Accuracy));
        Assert.InRange(state.State.Radius, min, max);
        // 예비 요소만으로도 실제 위치에서 0.2° 이내여야 한다.
        StateVector golden = Repo.Vectors("golden_" + bodyId).Rows.Single(r => r.JdTdb == Jd).State;
        Assert.InRange(Geometry.AngleDeg(state.State, golden), 0, 0.2);
    }

    [Fact]
    public void Every_body_except_schematic_moons_has_an_offline_position()
    {
        var (service, bodies, _) = Build();

        string[] missing = [.. bodies.Bodies.Where(b => service.GetState(b.Id, Jd) is null).Select(b => b.Id).Order()];

        Assert.Equal(["dysnomia", "hiiaka", "mk2", "namaka", "vanth", "weywot", "xiangliu"], missing);
        Assert.Null(service.GetState("unknown", Jd));
        // 위성은 궤도 반지름 근처에 있어야 한다: 이오 421,800km, 트리톤 354,800km.
        Assert.InRange(service.GetState("io", Jd)!.State.Radius * AstroConstants.AuKm, 4.19e5, 4.24e5);
        Assert.InRange(service.GetState("triton", Jd)!.State.Radius * AstroConstants.AuKm, 3.54e5, 3.56e5);
        Assert.Equal("jupiter", service.GetState("io", Jd)!.Center);
    }

    /// <summary>JPL 표 1은 2050년까지만 유효하다. 그 뒤는 표 2로 계산하고 낮은 정확도로 표시한다.</summary>
    [Fact]
    public void Planets_after_2050_are_flagged_as_long_term()
    {
        var (service, _, _) = Build();

        Assert.Equal(AccuracyClass.Approx, service.GetState("mars", 2469807.5)!.Accuracy); // 2050-01-01
        Assert.Equal(AccuracyClass.ApproxLongTerm, service.GetState("mars", 2488433.5)!.Accuracy); // 2100-12-31
        Assert.Equal(AccuracyClass.Approx, service.GetState("orcus", 2488433.5)!.Accuracy);
        // 경계를 걸치는 구간은 통째로 표 2를 쓴다.
        SampleSegment across = service.GetSegment("mars", StandishPlanets.Table1ToJd - 100, StandishPlanets.Table1ToJd + 100)!;
        Assert.Equal(AccuracyClass.ApproxLongTerm, across.Accuracy);
        double first = across.JdStart;
        Assert.InRange(Geometry.Distance(StateVector.FromSpan(across.Data.Span), StandishPlanets.Table2.HeliocentricState("mars", first)), 0, 1e-15);
    }

    [Fact]
    public void Cache_wins_over_seed_and_seed_over_kepler()
    {
        CreateSeed("mars", "orcus");
        var (service, _, cache) = Build();
        StateVector golden = Repo.Vectors("golden_mars").Rows.Single(r => r.JdTdb == Jd).State;

        Assert.Equal(EphemerisSource.Seed, service.GetState("mars", Jd)!.Source);
        Assert.Equal(EphemerisSource.Kepler, service.GetState("venus", Jd)!.Source);

        StoreFixture(cache, "mars", "sun");
        EphemerisState cached = service.GetState("mars", Jd)!;
        Assert.Equal((EphemerisSource.Horizons, AccuracyClass.Precise), (cached.Source, cached.Accuracy));
        Assert.InRange(Geometry.Distance(cached.State, golden), 0, 5e-6);

        // 일부만 덮는 구간은 섞지 않고 통째로 다음 소스를 쓴다.
        SampleSegment beyond = service.GetSegment("mars", Jd, Jd + 2000)!;
        Assert.Equal(EphemerisSource.Kepler, beyond.Source);
        Assert.Equal(beyond.Count * 6, beyond.Data.Length);
    }

    /// <summary>SSB 기준 요소를 태양 중심으로 옮길 때 태양 샘플이 있으면 근사 대신 샘플을 쓴다.</summary>
    [Fact]
    public void Sun_samples_replace_the_approximate_barycenter()
    {
        var (_, bodies, cache) = Build();
        StoreFixture(cache, "sun", "ssb");
        StateVector? Sample(double jd) => EphemerisService.SampleSun(cache, null, 30, jd);
        StateVector Orcus(SunBarycenter center) => new KeplerPropagator(bodies, new ElementsRepository(_db!), center).PropagateBody("orcus", Jd);

        StateVector sun = Sample(Jd)!.Value;

        Assert.InRange(Geometry.Distance(sun, Repo.Vectors("golden_sun").Rows.Single(r => r.JdTdb == Jd).State), 0, 5e-6);
        Assert.Null(Sample(Jd + 100_000));
        // 두 결과의 차이는 태양 위치의 차이와 같아야 한다.
        StateVector moved = Orcus(new SunBarycenter(Sample)) - Orcus(new SunBarycenter());
        Assert.InRange(Geometry.Distance(moved, SunBarycenter.Approximate(Jd) - sun), 0, 1e-12);
    }

    [Fact]
    public void Tampered_seed_segment_is_not_used()
    {
        CreateSeed("mars", "orcus");
        using (SqliteConnection seed = TempData.Raw(_temp.SeedDb))
            TempData.Run(seed, "UPDATE seed_segments SET data = zeroblob(length(data)) WHERE body_id = 'mars'");

        var (service, _, _) = Build();

        Assert.True(_db!.HasSeed);
        Assert.Equal(EphemerisSource.Kepler, service.GetState("mars", Jd)!.Source);
        Assert.Equal(EphemerisSource.Seed, service.GetState("orcus", Jd)!.Source);
    }

    [Fact]
    public void Seed_ladder_and_fallback_elements_are_merged()
    {
        CreateSeed("orcus");
        Build();

        double[] epochs = [.. new ElementsRepository(_db!).GetElements("orcus").Select(e => e.EpochJdTdb)];

        Assert.Equal(epochs.Order(), epochs);
        Assert.Equal(Repo.Elements("ladder_orcus").Rows.Count + 1, epochs.Length);
    }

    [Fact]
    public void New_orbit_solution_replaces_old_samples()
    {
        var (_, _, cache) = Build();
        StoreFixture(cache, "orcus", "sun");
        SampleGrid grid = Repo.Fixture("grid_orcus").Grid!.Value;
        SampleGrid part = grid with { Count = 5 };
        SampleSegment newer = Repo.GridSegment("orcus", "sun") with { Count = 5, SolutionId = "JPL#999" };

        cache.Store(newer, part, "sha2", 2, Now, Now.AddDays(1));

        Assert.Equal("JPL#999", cache.TryRead("orcus", "sun", part)!.SolutionId);
        Assert.Null(cache.TryRead("orcus", "sun", grid));
    }

    [Fact]
    public async Task Refresh_fills_the_cache_and_is_audited()
    {
        var (service, bodies, cache) = Build();
        using var handler = new StubHandler((request, _) => Task.FromResult(Reply(request)));
        using var client = new HorizonsClient(new HttpClient(handler), new FetchAuditRepository(_db!), time: _time);
        EphemerisCacheUpdater updater = Updater(bodies, cache, client);
        BodyDescriptor orcus = bodies.Find("orcus")!;
        Assert.True(updater.IsRefreshNeeded(orcus));

        Result<SampleSegment> result = await updater.RefreshAsync("orcus", TestContext.Current.CancellationToken);

        Assert.True(result.IsOk, result.Error?.Message);
        Assert.False(updater.IsRefreshNeeded(orcus));
        Assert.Equal(EphemerisSource.Horizons, service.GetState("orcus", Jd)!.Source);
        Assert.Equal(Now.AddDays(180), cache.GetCoverage("orcus", "sun")!.ExpiresUtc);
        Assert.Equal(1, _db!.Use(c => TempData.Long(c, "SELECT count(*) FROM cache.fetch_audit_log WHERE outcome = 'ok' AND body_id = 'orcus'")));

        _time.Advance(TimeSpan.FromDays(181));
        Assert.True(updater.IsRefreshNeeded(orcus));
    }

    [Fact]
    public async Task Unknown_target_tries_the_alternative_once_then_blocks_for_a_week()
    {
        var (service, bodies, cache) = Build();
        string error = Repo.Fixture("error_no_match").Body;
        using var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(error) });
        using var client = new HorizonsClient(new HttpClient(handler), new FetchAuditRepository(_db!), time: _time);
        EphemerisCacheUpdater updater = Updater(bodies, cache, client);

        Assert.False((await updater.RefreshAsync("orcus", TestContext.Current.CancellationToken)).IsOk);

        Assert.Equal(["COMMAND=%2790482%3B%27", "COMMAND=%27DES%3D2004%20DW%3B%27"], handler.Requests.Select(u => u.Query.Split('&')[1]));
        Assert.False(updater.IsRefreshNeeded(bodies.Find("orcus")!));
        Assert.Equal(EphemerisSource.Kepler, service.GetState("orcus", Jd)!.Source); // 화면에는 영향이 없다
        _time.Advance(TimeSpan.FromDays(7.1));
        Assert.True(updater.IsRefreshNeeded(bodies.Find("orcus")!));
    }

    [Fact]
    public async Task Bodies_without_a_horizons_command_are_not_requested()
    {
        var (_, bodies, cache) = Build();
        using var handler = new StubHandler(_ => throw new InvalidOperationException());
        using var client = new HorizonsClient(new HttpClient(handler), new FetchAuditRepository(_db!), time: _time);

        Result<SampleSegment> result = await Updater(bodies, cache, client).RefreshAsync("vanth", TestContext.Current.CancellationToken);

        Assert.Equal("no_horizons_command", result.Error!.Code);
        Assert.Empty(handler.Requests);
    }

    /// <summary>모의 응답으로 한 바퀴를 돌려 요청 간격과 시계 변경(T-EPH-009) 뒤의 회복을 함께 확인한다.</summary>
    [Fact]
    public async Task Scheduled_round_fills_every_body_politely_and_recovers_from_clock_changes()
    {
        var (service, bodies, cache) = Build();
        var sent = new List<long>();
        using var handler = new StubHandler((request, _) =>
        {
            sent.Add(_time.GetTimestamp());
            return Task.FromResult(Reply(request));
        });
        var audit = new FetchAuditRepository(_db!);
        using var client = new HorizonsClient(new HttpClient(handler), audit, time: _time);
        EphemerisCacheUpdater updater = Updater(bodies, cache, client);
        var conditions = new RefreshConditions(FetchEnabled: true, AllowMetered: false, PolicyAllows: true, bodies.VisibleIn("planets8"));
        await using var scheduler = new RefreshScheduler(
            bodies, updater, new FakeNetwork(), client.Breaker, audit, () => conditions, new EventBus(), _time);
        CancellationToken ct = TestContext.Current.CancellationToken;
        string[] targets = [.. bodies.Bodies.Where(b => b.HorizonsCommand is not null).Select(b => b.Id)];

        Assert.Equal(new RefreshSummary(19, 0, RefreshBlock.None, 0), await scheduler.RunOnceAsync(ct));

        Assert.Equal(19, handler.Requests.Count);
        Assert.All(sent.Zip(sent.Skip(1)), p => Assert.InRange(TimeSpan.FromTicks(p.Second - p.First).TotalSeconds, 1.5, 2.0));
        void AssertSource(EphemerisSource expected)
        {
            double jd = Scales.UtcToTdb(_time.GetUtcNow());
            Assert.All(targets, id => Assert.Equal((id, expected), (id, service.GetState(id, jd)!.Source)));
        }

        AssertSource(EphemerisSource.Horizons);
        foreach (int days in new[] { 1, -2, 1 })
        {
            _time.ShiftWallClock(TimeSpan.FromDays(days));
            AssertSource(EphemerisSource.Horizons);
            Assert.Empty(scheduler.Queue(conditions.VisibleBodies));
        }

        foreach (double years in new[] { 10.0, -20.0 })
        {
            _time.ShiftWallClock(TimeSpan.FromDays(years * 365.25));
            Assert.All(targets.Where(id => id != "sedna"), id => Assert.NotNull(service.GetState(id, Scales.UtcToTdb(_time.GetUtcNow()))));
            Assert.Equal(RefreshBlock.None, (await scheduler.RunOnceAsync(ct)).Block);
            AssertSource(EphemerisSource.Horizons);
        }

        Assert.All(sent.Zip(sent.Skip(1)), p => Assert.True(p.Second - p.First >= TimeSpan.FromSeconds(1.5).Ticks));
    }

    [Theory]
    [InlineData("inner", 6)]
    [InlineData("planets8", 10)]
    [InlineData("kuiper", 18)]
    [InlineData("deep", 18)]
    public void Preset_lists_its_bodies_without_moons(string preset, int count)
    {
        IReadOnlySet<string> visible = Build().Bodies.VisibleIn(preset);

        Assert.Equal(count, visible.Count);
        Assert.Contains("earth", visible);
        Assert.DoesNotContain("moon", visible);
    }

    [Fact]
    public void Audit_log_counts_only_sent_requests()
    {
        Build();
        var audit = new FetchAuditRepository(_db!);
        FetchAuditEntry Entry(string outcome, DateTimeOffset at) => new(at, at.AddSeconds(1), "orcus", "horizons.vectors", "{}", 1, outcome);

        long first = audit.Append(Entry("ok", Now));
        long second = audit.Append(Entry("skipped_breaker", Now));
        audit.Append(Entry("transient_error", Now.AddDays(-2)));

        Assert.Equal(first + 1, second);
        audit.Append(Entry("ok", Now.AddYears(10))); // 시계가 10년 앞서 있을 때 남은 기록
        Assert.Equal(1, audit.CountSentBetween(Now.AddDays(-1), Now));
    }

    private static readonly TimeScales Scales = new(LeapSecondTable.Parse(File.ReadAllText(Repo.PathOf("catalog", "leap_seconds.json"))));

    private EphemerisCacheUpdater Updater(BodyRepository bodies, SampleRepository cache, HorizonsClient client) =>
        new(bodies, cache, client, Scales, _time);

    /// <summary>요청한 격자에 맞는 행을 케플러로 만들어 실제 응답 헤더와 함께 돌려준다.</summary>
    private static HttpResponseMessage Reply(HttpRequestMessage request)
    {
        HorizonsFixture fixture = Repo.Fixture("grid_orcus");
        string Value(string key) => Uri.UnescapeDataString(
            request.RequestUri!.Query.Split('&').Single(p => p.StartsWith(key + "=", StringComparison.Ordinal))[(key.Length + 1)..]).Trim('\'');
        double Jd(string key) => double.Parse(Value(key)[3..], System.Globalization.CultureInfo.InvariantCulture);
        OrbitalElements el = Repo.Elements("ladder_orcus").Rows[^2];
        var rows = new List<string>();
        string[] size = Value("STEP_SIZE").Split(' ');
        double step = double.Parse(size[0], System.Globalization.CultureInfo.InvariantCulture) / size[1] switch { "d" => 1, "h" => 24, _ => 1440 };
        double start = Jd("START_TIME");
        for (int i = 0; start + i * step <= Jd("STOP_TIME") + 1e-6; i++)
        {
            double jd = start + i * step;
            StateVector s = TwoBody.Propagate(el, jd);
            rows.Add(FormattableString.Invariant($"{jd:F9}, date, {s.X:E15}, {s.Y:E15}, {s.Z:E15}, {s.Vx:E15}, {s.Vy:E15}, {s.Vz:E15},"));
        }

        int soe = fixture.Body.IndexOf("$$SOE", StringComparison.Ordinal), eoe = fixture.Body.IndexOf("$$EOE", StringComparison.Ordinal);
        string header = Regex.Replace(fixture.Body[..soe], @"(Center body name:[^(]*)\(\d+\)", $"$1({Value("CENTER")[4..]})");
        string body = header + "$$SOE\\n" + string.Join("\\n", rows) + "\\n" + fixture.Body[eoe..];
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
    }
}
