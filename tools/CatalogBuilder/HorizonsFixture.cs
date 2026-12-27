using System.Text.Encodings.Web;
using System.Text.Json;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;

namespace OrcusSolarSystemWallpaperMachine.CatalogBuilder;

/// <summary>Horizons 응답 원문과 그 요청. 도구가 저장하고 테스트가 같은 요청 객체로 다시 파싱한다.</summary>
public sealed record HorizonsFixture(
    string Kind, string Command, string Center, SampleGrid? Grid, double[]? Epochs, string CapturedUtc, int HttpStatus, string Body)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>§11.1.2 골든 에포크(TDB).</summary>
    public static readonly double[] GoldenEpochs =
    [
        2415020.5, 2433282.5, 2451545.0, 2461041.5, 2461222.5, 2461400.5, 2461406.5, 2461577.5, 2461770.5, 2469807.5, 2488433.5,
    ];

    /// <summary>1810~2100년의 10율리우스년 간격 30개. 근사 요소(표 1·2)를 유효 구간 전체에서 대조할 때 쓴다.</summary>
    public static readonly double[] DecadeEpochs = [.. Enumerable.Range(-19, 30).Select(k => AstroConstants.J2000 + 3652.5 * k)];

    private const double ReferenceJd = 2461400.5;

    public HorizonsRequest ToRequest() => Kind switch
    {
        "grid" => HorizonsRequestBuilder.Vectors(Command, Center, Grid!.Value),
        "epochs" => HorizonsRequestBuilder.VectorsAt(Command, Center, Epochs!),
        "elements" => HorizonsRequestBuilder.ElementsAt(Command, Center, Epochs!),
        _ => throw new InvalidOperationException($"알 수 없는 픽스처 종류: {Kind}"),
    };

    public static HorizonsFixture Load(string path) =>
        JsonSerializer.Deserialize<HorizonsFixture>(File.ReadAllText(path), Json)!;

    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, Json) + "\n");

    /// <summary>기준일 주변의 작은 격자. 내행성·달은 근일점을 포함하도록 48행, 나머지는 24행.</summary>
    public static SampleGrid GridFor(string ephemClass, double stepDays)
    {
        int count = ephemClass is "planet_inner" or "moon" or "small_body" ? 48 : 24;
        long center = (long)Math.Round((ReferenceJd - AstroConstants.J2000) / stepDays);
        return new SampleGrid(stepDays, center - count / 2, count);
    }

    /// <summary>골든 에포크와 격자 사이 시각 24개. 황금비 수열이라 실행마다 같다.</summary>
    public static double[] EpochsFor(SampleGrid grid)
    {
        IEnumerable<double> between = Enumerable.Range(1, 24)
            .Select(i => Math.Round(grid.JdStart + i * 0.6180339887498949 % 1 * (grid.JdEnd - grid.JdStart), 4));
        return [.. GoldenEpochs.Concat(between).Distinct().Order()];
    }

    /// <summary>골든 에포크에 가장 가까운 사다리 에포크만. 1900~2100 전체 사다리는 받지 않는다.</summary>
    public static double[] LadderEpochsFor(string bodyId) =>
        [.. GoldenEpochs.Select(jd => ElementLadder.NearestEpoch(bodyId, jd)).Distinct().Order()];
}
