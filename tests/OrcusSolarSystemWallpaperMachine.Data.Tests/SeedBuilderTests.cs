using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OrcusSolarSystemWallpaperMachine.CatalogBuilder;
using OrcusSolarSystemWallpaperMachine.Data.Catalog;
using OrcusSolarSystemWallpaperMachine.Data.Repositories;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Time;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Data.Tests;

/// <summary>전체 시드 생성기. 응답은 모두 모의이며 실제 대량 조회는 하지 않는다.</summary>
public sealed class SeedBuilderTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 0, 0, 0, TimeSpan.Zero);

    private readonly TempData _temp = new();
    private readonly InstantTimeProvider _time = new(Now);

    private string Work => Path.Combine(_temp.Dir, "work");

    public void Dispose() => _temp.Dispose();

    private static JsonArray Catalog() => JsonNode.Parse(File.ReadAllText(TempData.CoreCatalog))!["bodies"]!.AsArray();

    private async Task<(int Exit, string Text)> Run(HttpMessageHandler handler, params string[] args)
    {
        var console = new StringWriter();
        SeedOptions options = SeedOptions.Parse([.. args, "--work", Work, "--output", _temp.SeedDb])!;
        int exit = await SeedCommand.RunAsync(options, Repo.Root, new HttpClient(handler), _time, console, TestContext.Current.CancellationToken);
        return (exit, console.ToString());
    }

    [Fact]
    public void Plan_covers_two_centuries_within_one_day_of_requests()
    {
        IReadOnlyList<SeedRequest> plan = SeedPlan.Create(Catalog(), []);
        SeedEstimate all = SeedPlan.Estimate(plan);

        Assert.Equal(19, plan.Select(r => r.BodyId).Distinct().Count());
        // 계획서 §5.5.2의 253,240행에 천체마다 양끝 여유 2칸씩을 더한 값.
        Assert.Equal(253_240 + 19 * 2 * SeedPlan.Margin, all.Rows);
        Assert.InRange(all.Requests, 140, SeedBuilder.Limits.PerDay - 1);
        Assert.InRange(all.DbBytes / 1e6, 12, 15);
        Assert.Equal(plan.Count, plan.Select(r => r.Key).Distinct().Count());
        Assert.All(plan, r => Assert.StartsWith(HorizonsRequestBuilder.ApiUrl, r.Fixture.ToRequest().Uri.AbsoluteUri, StringComparison.Ordinal));
        Assert.Equal(21, SeedPlan.Ladder("orcus").Length);
        Assert.Equal(202, SeedPlan.Ladder("ceres").Length);
        Assert.Equal(9, SeedPlan.Ladder("sedna").Length);
    }

    [Theory]
    [InlineData(2, 10)]
    [InlineData(10, 10)]
    [InlineData(11, 10)]
    [InlineData(21, 10)]
    [InlineData(35, 10)]
    public void Chunks_join_without_gaps_and_can_be_interpolated(int rows, int max)
    {
        var whole = new SampleGrid(0.5, -7, rows);

        SampleGrid[] parts = [.. SeedPlan.Split(whole, max)];

        Assert.Equal(rows, parts.Sum(p => p.Count));
        Assert.All(parts, p => Assert.InRange(p.Count, 2, max));
        Assert.Equal(whole.JdStart, parts[0].JdStart);
        Assert.All(parts.Zip(parts.Skip(1)), p => Assert.Equal(p.First.JdEnd + 0.5, p.Second.JdStart));
    }

    [Fact]
    public async Task Dry_run_sends_nothing_and_writes_nothing()
    {
        using var handler = new StubHandler(_ => throw new InvalidOperationException());

        var (exit, text) = await Run(handler, "--dry-run");

        Assert.Equal(0, exit);
        Assert.Empty(handler.Requests);
        Assert.False(Directory.Exists(Work));
        Assert.False(File.Exists(_temp.SeedDb));
        Assert.Contains("253,316행", text, StringComparison.Ordinal);
    }

    /// <summary>만든 시드를 앱과 같은 코드로 읽는다. 표시 범위의 첫 순간과 마지막 순간, 조각의 경계까지 시드로 나와야 한다.</summary>
    [Fact]
    public async Task Built_seed_serves_the_whole_range_to_the_app()
    {
        using var handler = new StubHandler((request, _) => Task.FromResult(Reply(request)));

        var (exit, text) = await Run(handler, "--bodies", "orcus,ceres");

        Assert.True(exit == 0, text);
        using SystemDatabase db = _temp.Open(_time);
        new CatalogImporter(db).Import(TempData.CoreCatalog);
        var bodies = new BodyRepository(db);
        var service = new EphemerisService(bodies, new KeplerPropagator(bodies, new ElementsRepository(db), new SunBarycenter()), null, new SeedReader(db));
        double first = Tdb(SimClock.MinUtc), last = Tdb(SimClock.MaxUtc);
        foreach (string id in new[] { "orcus", "ceres" })
        {
            // Ceres는 두 조각으로 나뉘므로 전체 구간은 경계를 넘는다.
            SampleSegment all = service.GetSegment(id, first, last)!;
            Assert.Equal((EphemerisSource.Seed, "JPL#61"), (all.Source, all.SolutionId));
            foreach (double jd in new[] { first, AstroConstants.J2000 + 0.3, last })
            {
                Assert.True(HermiteInterpolator.TryInterpolate(all, jd, out StateVector state));
                Assert.InRange(Geometry.Distance(state, TwoBody.Propagate(Elements, jd)), 0, 1e-6);
            }
        }

        Assert.Equal(202 + 1, new ElementsRepository(db).GetElements("ceres").Count);
        JsonNode manifest = JsonNode.Parse(await File.ReadAllTextAsync(Path.ChangeExtension(_temp.SeedDb, ".json"), TestContext.Current.CancellationToken))!;
        Assert.Equal("partial", manifest["scope"]!.GetValue<string>());
        db.Dispose();
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(_temp.SeedDb, TestContext.Current.CancellationToken))), manifest["sha256"]!.GetValue<string>());
    }

    [Fact]
    public async Task Interrupted_run_resumes_without_asking_again()
    {
        using var broken = new StubHandler((request, n) => Task.FromResult(n <= 2 ? Reply(request) : new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("") }));
        var (exit, _) = await Run(broken, "--bodies", "ceres");
        Assert.Equal(SeedCommand.Paused, exit);
        Assert.False(File.Exists(_temp.SeedDb));
        // 쓰다 만 파일은 다시 받는다.
        await File.WriteAllTextAsync(Path.Combine(Work, "ceres.vectors.001.json"), "{", TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromHours(7));

        using var handler = new StubHandler((request, _) => Task.FromResult(Reply(request)));
        (exit, string text) = await Run(handler, "--bodies", "ceres");

        Assert.True(exit == 0, text);
        Assert.Contains("이미 받은 요청 1건, 남은 요청 4건", text, StringComparison.Ordinal);
        Assert.Equal(4, handler.Requests.Count);
        Assert.Empty(handler.Requests.Intersect(broken.Requests.Take(1)));
        Assert.Empty(Directory.GetFiles(Work, "*.tmp"));

        // 다 받았으면 요청 없이 다시 만든다.
        using var none = new StubHandler(_ => throw new InvalidOperationException());
        Assert.Equal(0, (await Run(none, "--bodies", "ceres")).Exit);
    }

    [Fact]
    public async Task Daily_limit_counts_earlier_runs()
    {
        Directory.CreateDirectory(Work);
        await File.WriteAllLinesAsync(
            Path.Combine(Work, "requests.tsv"),
            Enumerable.Range(0, SeedBuilder.Limits.PerDay - 1).Select(i => $"{Now.AddHours(-1).AddSeconds(i):O}\torcus\tok\t"), TestContext.Current.CancellationToken);
        using var handler = new StubHandler((request, _) => Task.FromResult(Reply(request)));

        var (exit, text) = await Run(handler, "--bodies", "orcus");

        Assert.Equal(SeedCommand.Paused, exit);
        Assert.Single(handler.Requests);
        Assert.Contains("daily_limit", text, StringComparison.Ordinal);
        _time.Advance(TimeSpan.FromDays(1.1));
        Assert.Equal(0, (await Run(handler, "--bodies", "orcus")).Exit);
    }

    [Fact]
    public async Task Requests_are_spaced_out()
    {
        var sent = new List<long>();
        using var handler = new StubHandler((request, _) =>
        {
            sent.Add(_time.GetTimestamp());
            return Task.FromResult(Reply(request));
        });

        Assert.Equal(0, (await Run(handler, "--bodies", "venus,ceres")).Exit);

        Assert.True(sent.Count > SeedBuilder.Limits.PerMinute, $"{sent.Count}건");
        Assert.All(sent.Zip(sent.Skip(1)), p => Assert.True(p.Second - p.First >= SeedBuilder.Limits.MinInterval.Ticks));
        Assert.All(sent.Zip(sent.Skip(SeedBuilder.Limits.PerMinute)), p => Assert.True(p.Second - p.First >= TimeSpan.TicksPerMinute));
    }

    /// <summary>며칠에 걸쳐 받는 사이 궤도해가 바뀌면 예전 조각만 다시 받는다.</summary>
    [Fact]
    public async Task Chunks_from_an_older_orbit_solution_are_fetched_again()
    {
        using var old = new StubHandler((request, _) => Task.FromResult(Reply(request)));
        Assert.Equal(0, (await Run(old, "--bodies", "orcus")).Exit);
        File.Delete(Path.Combine(Work, "orcus.elements.000.json"));
        _time.Advance(TimeSpan.FromDays(3));

        using var handler = new StubHandler((request, _) => Task.FromResult(Reply(request, "JPL#62")));
        Assert.Equal(0, (await Run(handler, "--bodies", "orcus")).Exit);

        Assert.Equal(2, handler.Requests.Count);
        using SystemDatabase db = _temp.Open(_time);
        Assert.Equal("JPL#62", new SeedReader(db).TryRead("orcus", "sun", new SampleGrid(120, 0, 4))!.SolutionId);
    }

    [Fact]
    public async Task Refused_request_fails_the_build_and_keeps_the_rest()
    {
        string error = Repo.Fixture("error_no_match").Body;
        using var handler = new StubHandler((request, _) => Task.FromResult(
            request.RequestUri!.Query.Contains("90482", StringComparison.Ordinal) ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(error) } : Reply(request)));

        var (exit, text) = await Run(handler, "--bodies", "orcus,sedna");

        Assert.Equal(SeedCommand.Failed, exit);
        Assert.Contains("no_match", text, StringComparison.Ordinal);
        Assert.False(File.Exists(_temp.SeedDb));
        Assert.Equal(2, Directory.GetFiles(Work, "sedna.*.json").Length);
    }

    [Fact]
    public async Task Bad_options_are_refused()
    {
        Assert.Null(SeedOptions.Parse(["--bodies"]));
        Assert.Null(SeedOptions.Parse(["--bodies", "--dry-run"]));
        Assert.Null(SeedOptions.Parse(["--all"]));
        Assert.Equal(["orcus", "sedna"], SeedOptions.Parse(["--bodies", "orcus, sedna", "--dry-run"])!.Bodies);
        using var handler = new StubHandler(_ => throw new InvalidOperationException());

        var (exit, text) = await Run(handler, "--bodies", "vanth"); // Horizons에 위치가 없는 위성

        Assert.Equal(SeedCommand.BadUsage, exit);
        Assert.Contains("vanth", text, StringComparison.Ordinal);
    }

    private static OrbitalElements Elements { get; } = Repo.Elements("ladder_orcus").Rows[^2] with { Center = ElementCenter.Sun };

    private static double Tdb(DateTimeOffset utc) => new TimeScales(LeapSecondTable.Parse(File.ReadAllText(Repo.PathOf("catalog", "leap_seconds.json")))).UtcToTdb(utc);

    /// <summary>요청한 시각의 자료를 이체 문제로 계산해 Horizons와 같은 형식으로 답한다.</summary>
    private static HttpResponseMessage Reply(HttpRequestMessage request, string solution = "JPL#61")
    {
        Dictionary<string, string> query = request.RequestUri!.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]).Trim('\''));
        bool elements = query["EPHEM_TYPE"] == "ELEMENTS";
        HorizonsFixture fixture = Repo.Fixture(elements ? "ladder_orcus" : "grid_orcus");
        IEnumerable<string> rows;
        if (elements)
        {
            rows = query["TLIST"].Split(' ').Select(jd => FormattableString.Invariant(
                $"{jd}, date, {Elements.E:R}, {Elements.Q:R}, {Elements.IDeg:R}, {Elements.NodeDeg:R}, {Elements.ArgpDeg:R}, {Elements.TpJdTdb:R}, {Elements.NDegPerDay:R}, {Elements.M0Deg:R}, 0, {Elements.A:R}, 0, 0,"));
        }
        else
        {
            string[] size = query["STEP_SIZE"].Split(' ');
            double step = double.Parse(size[0], System.Globalization.CultureInfo.InvariantCulture) / size[1] switch { "d" => 1, "h" => 24, _ => 1440 };
            double start = Jd("START_TIME"), stop = Jd("STOP_TIME");
            rows = Enumerable.Range(0, (int)Math.Round((stop - start) / step) + 1).Select(i => start + i * step).Select(jd =>
            {
                StateVector s = TwoBody.Propagate(Elements, jd);
                return FormattableString.Invariant($"{jd:F9}, date, {s.X:E15}, {s.Y:E15}, {s.Z:E15}, {s.Vx:E15}, {s.Vy:E15}, {s.Vz:E15},");
            });
        }

        double Jd(string key) => double.Parse(query[key][3..], System.Globalization.CultureInfo.InvariantCulture);
        int soe = fixture.Body.IndexOf("$$SOE", StringComparison.Ordinal), eoe = fixture.Body.IndexOf("$$EOE", StringComparison.Ordinal);
        string header = Regex.Replace(fixture.Body[..soe], @"(Center body name:[^(]*)\(\d+\)", $"$1({query["CENTER"][4..]})")
            .Replace("JPL#61", solution, StringComparison.Ordinal);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(header + "$$SOE\\n" + string.Join("\\n", rows) + "\\n" + fixture.Body[eoe..]) };
    }
}
