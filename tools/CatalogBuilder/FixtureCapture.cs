using System.Globalization;
using System.Text.Json.Nodes;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;

namespace OrcusSolarSystemWallpaperMachine.CatalogBuilder;

/// <summary>
/// 골든 픽스처 캡처. 천체당 최대 3건(작은 격자, 골든 에포크, 사다리 표본 또는 행성의 10년 간격 표본)과 오류 4건만 요청하며
/// 이미 있는 파일은 다시 받지 않는다.
/// </summary>
internal static class FixtureCapture
{
    public static async Task<int> RunAsync(string sources, string output, CancellationToken ct)
    {
        Directory.CreateDirectory(output);
        var plan = new List<(string Name, HorizonsFixture Fixture, bool ExpectError)>();
        foreach (JsonNode? node in CatalogAssembler.LoadBodies(sources))
        {
            JsonNode ephemeris = node!["ephemeris"]!;
            if (ephemeris["horizons"] is not { } horizons)
                continue;
            string id = node["id"]!.GetValue<string>();
            string command = horizons["command"]!.GetValue<string>(), center = horizons["center"]!.GetValue<string>();
            SampleGrid grid = HorizonsFixture.GridFor(ephemeris["class"]!.GetValue<string>(), ephemeris["sampleStepDays"]!.GetValue<double>());
            plan.Add(($"grid_{id}", New("grid", command, center, grid, null), false));
            plan.Add(($"golden_{id}", New("epochs", command, center, null, HorizonsFixture.EpochsFor(grid)), false));
            if (node["kind"]!.GetValue<string>() == "planet")
                plan.Add(($"decades_{id}", New("epochs", command, center, null, HorizonsFixture.DecadeEpochs), false));
            if (ephemeris["elementsRef"]?.GetValue<string>() is "ladder:sun" or "ladder:ssb")
            {
                string elementsCenter = ephemeris["elementsRef"]!.GetValue<string>() == "ladder:ssb" ? "500@0" : "500@10";
                plan.Add(($"ladder_{id}", New("elements", command, elementsCenter, null, HorizonsFixture.LadderEpochsFor(id)), false));
            }
        }

        double[] j2000 = [AstroConstants.J2000];
        plan.Add(("error_no_match", New("epochs", "DES=9999 ZZ99;", "500@10", null, j2000), true));
        plan.Add(("error_ambiguous", New("epochs", "Jupiter", "500@10", null, j2000), true));
        plan.Add(("error_out_of_span", New("epochs", "599", "500@10", null, [1000000.5]), true));
        plan.Add(("error_bad_center", New("epochs", "399", "500@77", null, j2000), true));

        var audit = new InMemoryFetchAuditLog();
        using var gate = new RequestGate(audit, TimeProvider.System, new RequestLimits { MinInterval = TimeSpan.FromSeconds(2) });
        using HttpClient http = HorizonsClient.CreateHttpClient();
        int sent = 0, failed = 0;
        foreach ((string name, HorizonsFixture fixture, bool expectError) in plan)
        {
            string path = Path.Combine(output, name + ".json");
            if (File.Exists(path))
                continue;
            HorizonsRequest request = fixture.ToRequest();
            using IDisposable lease = await gate.AcquireAsync(ct) ?? throw new InvalidOperationException("일일 요청 상한에 도달했습니다.");
            using HttpResponseMessage response = await http.GetAsync(request.Uri, ct);
            string body = await response.Content.ReadAsStringAsync(ct);
            sent++;
            audit.Append(new FetchAuditEntry(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, request.Endpoint, "", 1, "ok"));

            string outcome = Describe(fixture, request, (int)response.StatusCode, body, out bool isError);
            Console.WriteLine($"{name,-22} HTTP {(int)response.StatusCode} {body.Length,7}B  {outcome}");
            if (isError != expectError)
            {
                // 예상과 다른 응답은 픽스처로 남기지 않는다. 다음 실행에서 이 항목만 다시 시도한다.
                failed++;
                continue;
            }

            (fixture with
            {
                CapturedUtc = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                HttpStatus = (int)response.StatusCode,
                Body = body,
            }).Save(path);
        }

        Console.WriteLine($"요청 {sent}건, 예상과 다른 응답 {failed}건, 계획 {plan.Count}건");
        return failed == 0 ? 0 : 1;
    }

    private static HorizonsFixture New(string kind, string command, string center, SampleGrid? grid, double[]? epochs) =>
        new(kind, command, center, grid, epochs, "", 0, "");

    private static string Describe(HorizonsFixture fixture, HorizonsRequest request, int status, string body, out bool isError)
    {
        Core.Error? error;
        string? ok = null;
        if (status != 200)
            error = HorizonsErrorClassifier.FromHttpStatus(status, body);
        else if (fixture.Kind == "elements")
        {
            var parsed = HorizonsElementsParser.Parse(body, request);
            error = parsed.Error;
            if (parsed.IsOk)
                ok = $"{parsed.Value.Rows.Count}행 {parsed.Value.TargetName} [{parsed.Value.SolutionId}]";
        }
        else
        {
            var parsed = HorizonsVectorParser.Parse(body, request);
            error = parsed.Error;
            if (parsed.IsOk)
                ok = $"{parsed.Value.Rows.Count}행 {parsed.Value.TargetName} [{parsed.Value.SolutionId}]";
        }

        isError = error is not null;
        return ok ?? $"{(error as HorizonsError)?.Class}/{error!.Code}: {error.Message[..Math.Min(160, error.Message.Length)]}";
    }
}
