using System.Text.Json.Nodes;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;

namespace OrcusSolarSystemWallpaperMachine.CatalogBuilder;

/// <param name="Bodies">비어 있으면 전체.</param>
/// <param name="WorkDir">받은 응답과 보낸 기록을 두는 곳. null이면 <c>artifacts/seed</c>.</param>
/// <param name="Output">null이면 전체는 <c>seed/seed.db</c>, 일부는 작업 폴더의 <c>partial.db</c>.</param>
internal sealed record SeedOptions(bool DryRun, IReadOnlyList<string> Bodies, string? WorkDir, string? Output)
{
    /// <returns>알 수 없는 옵션이 있거나 값이 빠졌으면 null.</returns>
    public static SeedOptions? Parse(IReadOnlyList<string> args)
    {
        var options = new SeedOptions(false, [], null, null);
        for (int i = 0; i < args.Count; i++)
        {
            string? value = i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[i + 1] : null;
            SeedOptions? next = (args[i], value) switch
            {
                ("--dry-run", _) => options with { DryRun = true },
                ("--bodies", { } v) => options with { Bodies = v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) },
                ("--work", { } v) => options with { WorkDir = v },
                ("--output", { } v) => options with { Output = v },
                _ => null,
            };
            if (next is null)
                return null;
            options = next;
            if (args[i] != "--dry-run")
                i++;
        }

        return options;
    }
}

internal static class SeedCommand
{
    public const int Failed = 1, BadUsage = 2, Paused = 3;

    public static async Task<int> RunAsync(SeedOptions options, string root, HttpClient http, TimeProvider time, TextWriter console, CancellationToken ct)
    {
        string work = Path.GetFullPath(options.WorkDir ?? Path.Combine(root, "artifacts", "seed"));
        bool full = options.Bodies.Count == 0;
        string output = Path.GetFullPath(options.Output ?? (full ? Path.Combine(root, "seed", "seed.db") : Path.Combine(work, "partial.db")));
        JsonArray bodies = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(root, "catalog", "core.catalog.json"), ct))!["bodies"]!.AsArray();
        IReadOnlyList<SeedRequest> plan;
        try
        {
            plan = SeedPlan.Create(bodies, options.Bodies);
        }
        catch (ArgumentException ex)
        {
            console.WriteLine(ex.Message);
            return BadUsage;
        }

        var log = new SeedRequestLog(Path.Combine(work, "requests.tsv"));
        SeedRequest[] left = [.. plan.Where(r => SeedBuilder.Cached(work, r) is null)];
        Describe(plan, left, log, time, work, output, console);
        if (options.DryRun)
        {
            console.WriteLine("--dry-run이라 요청을 보내지 않고 파일도 만들지 않았습니다.");
            return 0;
        }

        using var client = new HorizonsClient(http, log, new HorizonsClientOptions { Limits = SeedBuilder.Limits }, time);
        SeedOutcome outcome;
        try
        {
            outcome = await new SeedBuilder(work, client, time, console.WriteLine).RunAsync(plan, output, full, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            outcome = SeedOutcome.Paused;
        }

        console.WriteLine(outcome switch
        {
            SeedOutcome.Done => "완료",
            SeedOutcome.Paused => "멈췄습니다. 같은 명령을 다시 실행하면 받은 곳부터 이어집니다. daily_limit이면 하루 뒤에 실행하십시오.",
            _ => "받지 못한 항목이 있어 시드를 만들지 않았습니다.",
        });
        return outcome switch { SeedOutcome.Done => 0, SeedOutcome.Paused => Paused, _ => Failed };
    }

    private static void Describe(
        IReadOnlyList<SeedRequest> plan, SeedRequest[] left, SeedRequestLog log, TimeProvider time, string work, string output, TextWriter console)
    {
        static string Mb(long bytes) => FormattableString.Invariant($"{bytes / 1e6:F1}MB");
        console.WriteLine("천체                  행    요청    요소"); // 한글은 두 칸을 차지한다
        foreach (IGrouping<string, SeedRequest> body in plan.GroupBy(r => r.BodyId))
        {
            SeedEstimate e = SeedPlan.Estimate([.. body]);
            console.WriteLine(FormattableString.Invariant($"{body.Key,-14}{e.Rows,10:N0}{e.Requests,8}{e.ElementSets,8}"));
        }

        SeedEstimate all = SeedPlan.Estimate(plan), rest = SeedPlan.Estimate(left);
        DateTimeOffset now = time.GetUtcNow();
        int sentToday = log.CountSentBetween(now - TimeSpan.FromDays(1), now);
        console.WriteLine(FormattableString.Invariant($"합계 {all.Rows:N0}행, 요청 {all.Requests}건, 원시 자료 {Mb(all.RawBytes)}, seed.db 약 {Mb(all.DbBytes)}"));
        console.WriteLine($"이미 받은 요청 {plan.Count - left.Length}건, 남은 요청 {left.Length}건(받을 양 약 {Mb(rest.DownloadBytes)})");
        console.WriteLine(
            $"요청 간격 {SeedBuilder.Limits.MinInterval.TotalSeconds:0}초 이상, 분당 {SeedBuilder.Limits.PerMinute}건, 하루 {SeedBuilder.Limits.PerDay}건" +
            $"(최근 24시간에 {sentToday}건 보냄). 간격만으로 최소 {Math.Ceiling(SeedBuilder.MinDuration(left.Length).TotalMinutes):0}분");
        console.WriteLine($"작업 폴더 {work}");
        console.WriteLine($"결과 {output}");
    }
}
