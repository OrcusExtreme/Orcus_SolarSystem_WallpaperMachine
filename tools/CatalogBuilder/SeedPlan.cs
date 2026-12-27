using System.Text.Json.Nodes;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;

namespace OrcusSolarSystemWallpaperMachine.CatalogBuilder;

/// <param name="Key">작업 폴더에 저장할 파일 이름(확장자 제외). 같은 요청이면 항상 같다.</param>
/// <param name="Center">카탈로그의 중심 이름: sun, ssb, earth.</param>
/// <param name="Fixture">보낼 요청. 응답 본문은 비어 있다.</param>
internal sealed record SeedRequest(string Key, string BodyId, string Center, HorizonsFixture Fixture)
{
    public bool IsElements => Fixture.Kind == "elements";

    public int Rows => Fixture.Grid?.Count ?? Fixture.Epochs!.Length;
}

/// <summary>1900~2100년 시드에 필요한 Horizons 요청 목록(§5.5.2). 네트워크를 쓰지 않는다.</summary>
internal static class SeedPlan
{
    public const double FromJd = 2415020.5, ToJd = 2488434.5; // 1900-01-01 ~ 2101-01-01
    public const double MoonFromJd = 2460676.5, MoonToJd = 2462502.5; // 2025-01-01 ~ 2030-01-01

    /// <summary>
    /// 양끝의 여유 칸. 화면에 보낼 구간은 표시 범위보다 한 칸 넓게 읽으므로, 여유가 없으면 1900년과 2100년 근처가 통째로 근사값이 된다.
    /// 한 칸은 UTC와 TDB의 차이를 위한 것이다.
    /// </summary>
    public const int Margin = 2;

    private const int MaxLadderEpochs = 100;

    /// <summary>실제 응답에서 잰 값: 머리말 약 5KB에 한 행이 196바이트.</summary>
    private const int HeaderBytes = 5000, RowBytes = 196;

    /// <summary>seed.db 크기와 원시 자료 크기의 비. 같은 크기의 임의 자료를 넣어 쟀다.</summary>
    private const double DbOverhead = 1.08;

    /// <param name="bodies">카탈로그의 천체 목록. Horizons 지정자가 없는 천체는 건너뛴다.</param>
    /// <param name="only">비어 있으면 전부.</param>
    /// <exception cref="ArgumentException">목록에 없거나 Horizons에서 받지 않는 천체를 골랐다.</exception>
    public static IReadOnlyList<SeedRequest> Create(JsonArray bodies, IReadOnlyCollection<string> only)
    {
        var plan = new List<SeedRequest>();
        var known = new HashSet<string>();
        foreach (JsonNode? node in bodies)
        {
            JsonNode ephemeris = node!["ephemeris"]!;
            if (ephemeris["horizons"] is not { } horizons)
                continue;
            string id = node["id"]!.GetValue<string>();
            known.Add(id);
            if (only.Count > 0 && !only.Contains(id))
                continue;

            string command = horizons["command"]!.GetValue<string>(), center = horizons["center"]!.GetValue<string>();
            string centerId = center switch { "500@0" => "ssb", "500@399" => "earth", _ => "sun" };
            bool moon = ephemeris["class"]!.GetValue<string>() == "moon";
            SampleGrid whole = SampleGrid.Covering(
                moon ? MoonFromJd : FromJd, moon ? MoonToJd : ToJd, ephemeris["sampleStepDays"]!.GetValue<double>(), Margin);
            int part = 0;
            foreach (SampleGrid grid in Split(whole))
                plan.Add(new SeedRequest($"{id}.vectors.{part++:000}", id, centerId, New("grid", command, center, grid, null)));

            if (ephemeris["elementsRef"]?.GetValue<string>() is not { } reference || !reference.StartsWith("ladder:", StringComparison.Ordinal))
                continue;
            part = 0;
            foreach (double[] epochs in Ladder(id).Chunk(MaxLadderEpochs))
                plan.Add(new SeedRequest($"{id}.elements.{part++:000}", id, centerId, New("elements", command, reference == "ladder:ssb" ? "500@0" : "500@10", null, epochs)));
        }

        string[] unknown = [.. only.Where(id => !known.Contains(id)).Order()];
        return unknown.Length == 0 ? plan : throw new ArgumentException($"시드로 만들 수 없는 천체입니다: {string.Join(", ", unknown)}", nameof(only));
    }

    /// <summary>요청당 행 수 상한으로 나눈다. 조각은 빈틈없이 이어지고, 보간할 수 있도록 두 행 이상이다.</summary>
    public static IEnumerable<SampleGrid> Split(SampleGrid grid, int maxRows = HorizonsRequestBuilder.MaxRows)
    {
        for (int done = 0; done < grid.Count;)
        {
            int left = grid.Count - done, count = Math.Min(maxRows, left);
            if (left - count == 1)
                count--;
            yield return new SampleGrid(grid.StepDays, grid.KStart + done, count);
            done += count;
        }
    }

    public static double[] Ladder(string bodyId)
    {
        double spacing = ElementLadder.SpacingDays(bodyId), first = ElementLadder.NearestEpoch(bodyId, FromJd), last = ElementLadder.NearestEpoch(bodyId, ToJd);
        return [.. Enumerable.Range(0, (int)Math.Round((last - first) / spacing) + 1).Select(i => first + i * spacing)];
    }

    public static SeedEstimate Estimate(IReadOnlyCollection<SeedRequest> plan)
    {
        long rows = plan.Where(r => !r.IsElements).Sum(r => (long)r.Rows);
        long raw = rows * 6 * sizeof(double);
        return new SeedEstimate(plan.Count, rows, plan.Where(r => r.IsElements).Sum(r => r.Rows), raw, (long)(raw * DbOverhead), plan.Sum(r => HeaderBytes + (long)r.Rows * RowBytes));
    }

    private static HorizonsFixture New(string kind, string command, string center, SampleGrid? grid, double[]? epochs) =>
        new(kind, command, center, grid, epochs, "", 0, "");
}

/// <param name="RawBytes">행마다 6개의 float64.</param>
/// <param name="DownloadBytes">받을 응답 원문. 작업 폴더에도 그대로 남는다.</param>
internal sealed record SeedEstimate(int Requests, long Rows, int ElementSets, long RawBytes, long DbBytes, long DownloadBytes);
