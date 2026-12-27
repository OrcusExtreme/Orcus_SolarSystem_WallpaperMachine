using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using OrcusSolarSystemWallpaperMachine.CatalogBuilder;
using OrcusSolarSystemWallpaperMachine.Data;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;

const string usage = """
    사용법: CatalogBuilder <명령>  (저장소 루트에서 실행)
      verify-standish    코드의 JPL 근사 요소를 원문 표와 대조
      capture-fixtures   골든 픽스처 캡처(최대 59건, 이미 받은 항목은 건너뜀)
      build-catalog      sources/와 픽스처로 catalog/*.json 생성
      shared-fixtures    C#·TS 공용 Hermite 픽스처 생성
      seed-sample        캡처한 픽스처만으로 작은 표본 시드 DB 생성(네트워크 사용 안 함)
      build-seed         1900~2100년 시드 DB 생성. JPL Horizons에 요청 약 150건을 보냄(--build-seed도 같음)
        --dry-run          요청을 보내지 않고 행 수, 요청 수, 용량만 표시
        --bodies <id,...>  일부 천체만. 결과는 배포에 넣지 않는 partial.db
        --work <폴더>      받은 응답을 두는 곳(기본 artifacts\seed). 다시 실행하면 이어서 받음
        --output <파일>    결과 파일(기본 seed\seed.db)
    """;

Console.OutputEncoding = Encoding.UTF8;
string root = FindRoot();
string sources = Path.Combine(root, "tools", "CatalogBuilder", "sources");
string fixtures = Path.Combine(root, "tests", "fixtures", "horizons");

switch (args.FirstOrDefault())
{
    case "verify-standish":
    {
        IReadOnlyList<string> differences = StandishSource.CompareAll(sources);
        foreach (string difference in differences)
            Console.Error.WriteLine(difference);
        Console.WriteLine(differences.Count == 0
            ? $"일치: 표 1 {StandishPlanets.Table1.Rows.Count}행, 표 2a {StandishPlanets.Table2.Rows.Count}행, 표 2b {StandishPlanets.Table2.Terms.Count}행"
            : $"불일치 {differences.Count}건");
        return differences.Count == 0 ? 0 : 1;
    }

    case "capture-fixtures":
        return await FixtureCapture.RunAsync(sources, fixtures, CancellationToken.None);

    case "build-catalog":
        CatalogAssembler.Build(sources, fixtures, Path.Combine(root, "catalog"));
        Console.WriteLine("catalog/ 생성 완료");
        return 0;

    case "shared-fixtures":
        WriteHermiteCases(Path.Combine(root, "tests", "fixtures", "shared", "hermite_cases.json"));
        return 0;

    case "seed-sample":
    {
        string path = Path.Combine(root, "seed", "seed.sample.db");
        WriteSeedSample(path);
        Console.WriteLine($"{path} ({new FileInfo(path).Length / 1024}KB)");
        return 0;
    }

    case "build-seed" or "--build-seed":
    {
        if (SeedOptions.Parse(args[1..]) is not { } options)
        {
            Console.Error.WriteLine(usage);
            return SeedCommand.BadUsage;
        }

        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true; // 저장하던 파일을 마치고 끝낸다
            stop.Cancel();
        };
        using HttpClient http = HorizonsClient.CreateHttpClient();
        return await SeedCommand.RunAsync(options, root, http, TimeProvider.System, Console.Out, stop.Token);
    }

    default:
        Console.Error.WriteLine(usage);
        return 2;
}

string FindRoot()
{
    for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
    {
        if (File.Exists(Path.Combine(dir.FullName, "OrcusSolarSystemWallpaperMachine.sln")))
            return dir.FullName;
    }

    throw new DirectoryNotFoundException("OrcusSolarSystemWallpaperMachine.sln이 있는 저장소 루트를 찾을 수 없습니다.");
}

void WriteSeedSample(string path)
{
    var segments = new List<(SampleSegment, SampleGrid)>();
    var elements = new List<(string, OrbitalElements, string?)>();
    foreach (JsonNode? node in CatalogAssembler.LoadBodies(sources))
    {
        string id = node!["id"]!.GetValue<string>();
        string file = Path.Combine(fixtures, $"grid_{id}.json");
        if (File.Exists(file))
        {
            HorizonsFixture fixture = HorizonsFixture.Load(file);
            string center = fixture.Center switch { "500@0" => "ssb", "500@399" => "earth", _ => "sun" };
            HorizonsTable<VectorRow> table = HorizonsVectorParser.Parse(fixture.Body, fixture.ToRequest()).Value;
            segments.Add((table.ToSegment(id, center, fixture.Grid!.Value), fixture.Grid.Value));
        }

        file = Path.Combine(fixtures, $"ladder_{id}.json");
        if (File.Exists(file))
        {
            HorizonsFixture fixture = HorizonsFixture.Load(file);
            HorizonsTable<OrbitalElements> table = HorizonsElementsParser.Parse(fixture.Body, fixture.ToRequest()).Value;
            elements.AddRange(table.Rows.Select(el => (id, el, table.SolutionId)));
        }
    }

    SeedSchema.Create(
        path,
        new Dictionary<string, string>
        {
            ["scope"] = "sample",
            ["generated_utc"] = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
        },
        segments,
        elements);
}

// 기대값은 보간기를 거치지 않고 3차 다항식을 직접 계산한 값이다. 3차 Hermite는 3차식을 정확히 재현해야 한다.
void WriteHermiteCases(string path)
{
    var random = new Random(20261226);
    var cases = new JsonArray();
    foreach (double h in new[] { 0.125, 2.0, 30.0, 365.0 })
    {
        double[][] c = [.. Enumerable.Range(0, 3).Select(_ =>
            Enumerable.Range(0, 4).Select(k => Math.Round((random.NextDouble() - 0.5) * 4 / Math.Pow(h, k), 12)).ToArray())];
        double P(int axis, double t) => c[axis][0] + t * (c[axis][1] + t * (c[axis][2] + t * c[axis][3]));
        double V(int axis, double t) => c[axis][1] + t * (2 * c[axis][2] + t * 3 * c[axis][3]);
        JsonArray State(double t) => new([.. Enumerable.Range(0, 3).Select(a => P(a, t)).Concat(Enumerable.Range(0, 3).Select(a => V(a, t))).Select(v => (JsonNode)v)]);
        foreach (double s in new[] { 0.0, 0.1, 0.5, 0.73, 1.0 })
            cases.Add(new JsonObject { ["h"] = h, ["s"] = s, ["a"] = State(0), ["b"] = State(h), ["expected"] = State(s * h) });
    }

    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    CatalogAssembler.Write(path, new JsonObject { ["description"] = "3차 Hermite: 상태는 [x, y, z, vx, vy, vz]", ["tolerance"] = 1e-12, ["cases"] = cases });
    Console.WriteLine($"{cases.Count}건: {path}");
}
