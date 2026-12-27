using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using OrcusSolarSystemWallpaperMachine.Data;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;

namespace OrcusSolarSystemWallpaperMachine.CatalogBuilder;

internal enum SeedOutcome
{
    Done,

    /// <summary>서버가 정해진 요청을 받아들이지 않았다. 원인을 고쳐야 한다.</summary>
    Failed,

    /// <summary>하루 상한이나 통신 오류로 멈췄다. 다시 실행하면 이어서 받는다.</summary>
    Paused,
}

/// <summary>
/// 계획한 요청을 하나씩 보내 응답 원문을 작업 폴더에 모으고, 다 모이면 seed.db를 만든다.
/// 이미 받은 응답은 다시 받지 않으므로 언제 끊겨도 이어서 할 수 있다.
/// </summary>
/// <param name="report">진행 상황 한 줄.</param>
internal sealed class SeedBuilder(string workDir, HorizonsClient client, TimeProvider time, Action<string> report)
{
    /// <summary>앱보다 느리게 보낸다. 전체를 하루 안에 받을 수 있고, 하루 상한은 앱과 같다.</summary>
    public static readonly RequestLimits Limits = new() { MinInterval = TimeSpan.FromSeconds(2) };

    /// <summary>응답 시간을 뺀, 요청 간격만으로 걸리는 시간.</summary>
    public static TimeSpan MinDuration(int requests) => requests * TimeSpan.FromMinutes(1) / Limits.PerMinute;

    /// <summary>받아 둔 응답. 요청이 달라졌거나 읽을 수 없으면 없는 것으로 본다.</summary>
    public static HorizonsFixture? Cached(string workDir, SeedRequest request)
    {
        string path = PathOf(workDir, request);
        if (!File.Exists(path))
            return null;
        try
        {
            HorizonsFixture saved = HorizonsFixture.Load(path);
            return saved.ToRequest().Uri == request.Fixture.ToRequest().Uri && Solution(request, saved) is { IsOk: true } ? saved : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            return null; // 저장하다 끊긴 파일이다. 새로 받아 덮어쓴다.
        }
    }

    /// <param name="output">만들 seed.db. 옆에 같은 이름의 .json 설명 파일을 함께 만든다.</param>
    /// <param name="full">카탈로그의 모든 천체를 담는가. 배포 스크립트는 전체 시드만 넣는다.</param>
    public async Task<SeedOutcome> RunAsync(IReadOnlyList<SeedRequest> plan, string output, bool full, CancellationToken ct)
    {
        Directory.CreateDirectory(workDir);
        var saved = new Dictionary<string, HorizonsFixture>();
        foreach (SeedRequest request in plan)
        {
            if (Cached(workDir, request) is { } fixture)
                saved.Add(request.Key, fixture);
        }

        int failed = 0;
        foreach (IGrouping<string, SeedRequest> body in plan.GroupBy(r => r.BodyId))
        {
            var fresh = new HashSet<string>();
            // 여러 날에 걸쳐 받는 동안 소천체의 궤도해가 바뀌면, 먼저 받은 조각을 한 번 더 받아 하나로 맞춘다.
            for (IEnumerable<SeedRequest> needed = body.Where(r => !saved.ContainsKey(r.Key)); needed.Any(); needed = Outdated(body, saved, fresh))
            {
                foreach (SeedRequest request in needed.ToArray())
                {
                    fresh.Add(request.Key);
                    (HorizonsFixture? fixture, HorizonsError? error) = await FetchAsync(request, ct);
                    if (fixture is not null)
                    {
                        saved[request.Key] = fixture;
                        report($"{saved.Count,4}/{plan.Count} {request.Key} {request.Rows}행");
                        continue;
                    }

                    report($"     {request.Key} 실패: {error!.Code} {error.Message}");
                    if (error.Class is not (HorizonsErrorClass.Permanent or HorizonsErrorClass.Validation))
                        return SeedOutcome.Paused;
                    saved.Remove(request.Key);
                    failed++;
                }
            }
        }

        if (failed > 0)
            return SeedOutcome.Failed;
        Write(plan, saved, output, full);
        return SeedOutcome.Done;
    }

    private static string PathOf(string workDir, SeedRequest request) => Path.Combine(workDir, request.Key + ".json");

    private static SeedRequest[] Outdated(IEnumerable<SeedRequest> body, Dictionary<string, HorizonsFixture> saved, HashSet<string> fresh)
    {
        // 행성은 기간에 따라 다른 자료 이름이 올 수 있다. 번호가 붙은 소천체의 궤도해만 비교한다.
        var solutions = body.Where(r => saved.ContainsKey(r.Key))
            .Select(r => (Request: r, Id: Solution(r, saved[r.Key]).Value, saved[r.Key].CapturedUtc))
            .Where(s => s.Id.StartsWith("JPL#", StringComparison.Ordinal))
            .OrderByDescending(s => s.CapturedUtc, StringComparer.Ordinal).ToArray();
        return [.. solutions.Where(s => s.Id != solutions[0].Id && !fresh.Contains(s.Request.Key)).Select(s => s.Request)];
    }

    private static Core.Result<string> Solution(SeedRequest request, HorizonsFixture fixture)
    {
        HorizonsRequest sent = fixture.ToRequest();
        if (request.IsElements)
            return HorizonsElementsParser.Parse(fixture.Body, sent) is { IsOk: true } e ? e.Value.SolutionId ?? "" : new Core.Error("unreadable", request.Key);
        return HorizonsVectorParser.Parse(fixture.Body, sent) is { IsOk: true } v ? v.Value.SolutionId ?? "" : new Core.Error("unreadable", request.Key);
    }

    private async Task<(HorizonsFixture? Fixture, HorizonsError? Error)> FetchAsync(SeedRequest request, CancellationToken ct)
    {
        HorizonsRequest message = request.Fixture.ToRequest();
        string body;
        if (request.IsElements)
        {
            var fetched = await client.FetchElementsAsync(request.BodyId, message, ct);
            if (!fetched.IsOk)
                return (null, (HorizonsError)fetched.Error);
            body = fetched.Value.RawBody;
        }
        else
        {
            var fetched = await client.FetchVectorsAsync(request.BodyId, message, ct);
            if (!fetched.IsOk)
                return (null, (HorizonsError)fetched.Error);
            body = fetched.Value.RawBody;
        }

        HorizonsFixture fixture = request.Fixture with
        {
            CapturedUtc = time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture), HttpStatus = 200, Body = body,
        };
        // 쓰다 끊겨도 반쪽 파일이 남지 않게 한다.
        string path = PathOf(workDir, request), partial = path + ".tmp";
        fixture.Save(partial);
        File.Move(partial, path, overwrite: true);
        return (fixture, null);
    }

    private void Write(IReadOnlyList<SeedRequest> plan, Dictionary<string, HorizonsFixture> saved, string output, bool full)
    {
        var segments = new List<(SampleSegment, SampleGrid)>();
        var elements = new List<(string, OrbitalElements, string?)>();
        foreach (SeedRequest request in plan)
        {
            HorizonsFixture fixture = saved[request.Key];
            if (request.IsElements)
            {
                HorizonsTable<OrbitalElements> table = HorizonsElementsParser.Parse(fixture.Body, fixture.ToRequest()).Value;
                elements.AddRange(table.Rows.Select(el => (request.BodyId, el, table.SolutionId)));
            }
            else
            {
                HorizonsTable<VectorRow> table = HorizonsVectorParser.Parse(fixture.Body, fixture.ToRequest()).Value;
                segments.Add((table.ToSegment(request.BodyId, request.Center, fixture.Grid!.Value), fixture.Grid.Value));
            }
        }

        string scope = full ? "full" : "partial", generated = time.GetUtcNow().ToString("O", CultureInfo.InvariantCulture);
        string partial = output + ".tmp";
        SeedSchema.Create(
            partial,
            new Dictionary<string, string> { ["scope"] = scope, ["generated_utc"] = generated, ["source"] = "JPL Horizons" },
            segments, elements);
        if (!SeedSchema.IsUsable(partial))
            throw new InvalidDataException("만든 시드를 다시 읽을 수 없습니다.");
        File.Move(partial, output, overwrite: true);

        // 배포 스크립트가 SQLite 없이도 전체 시드인지, 중간에 바뀌지 않았는지 확인한다.
        using FileStream file = File.OpenRead(output);
        File.WriteAllText(
            Path.ChangeExtension(output, ".json"),
            new JsonObject
            {
                ["scope"] = scope, ["generatedUtc"] = generated, ["bodies"] = plan.Select(r => r.BodyId).Distinct().Count(),
                ["rows"] = segments.Sum(s => (long)s.Item2.Count), ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(file)),
            }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        report($"{output} ({file.Length / 1e6:F1}MB)");
    }
}

/// <summary>
/// 보낸 요청의 시각을 파일에 이어 적는다. 하루에 여러 번 나눠 실행해도 하루 상한을 지킨다.
/// </summary>
internal sealed class SeedRequestLog : IFetchAuditLog
{
    private readonly string _path;
    private readonly InMemoryFetchAuditLog _log = new();

    public SeedRequestLog(string path)
    {
        _path = path;
        if (!File.Exists(path))
            return;
        foreach (string line in File.ReadLines(path))
        {
            string[] f = line.Split('\t');
            if (f.Length == 4 && DateTimeOffset.TryParse(f[0], CultureInfo.InvariantCulture, out DateTimeOffset sent))
                _log.Append(new FetchAuditEntry(sent, sent, f[1], "", "", 1, f[2], ErrorCode: f[3]));
        }
    }

    public long Append(FetchAuditEntry entry)
    {
        if (entry.WasSent)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.AppendAllText(_path, FormattableString.Invariant($"{entry.StartedUtc:O}\t{entry.BodyId}\t{entry.Outcome}\t{entry.ErrorCode}\n"));
        }

        return _log.Append(entry);
    }

    public int CountSentBetween(DateTimeOffset fromUtc, DateTimeOffset toUtc) => _log.CountSentBetween(fromUtc, toUtc);
}
