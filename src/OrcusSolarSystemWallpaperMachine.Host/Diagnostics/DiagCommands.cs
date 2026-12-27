using System.Text.Encodings.Web;
using System.Text.Json;
using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using Serilog;

namespace OrcusSolarSystemWallpaperMachine.Host.Diagnostics;

internal static class DiagCommands
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>지정 시각의 전 천체 상태 벡터를 JSON으로 출력한다.</summary>
    /// <param name="refresh">먼저 Horizons에서 캐시를 받을 천체. 지정한 것만 요청한다.</param>
    public static async Task<int> EphemAsync(
        AppPaths paths, string? seedDb, DateTimeOffset utc, bool keplerOnly, IReadOnlyList<string> refresh, ILogger log, CancellationToken ct)
    {
        await using var runtime = new EphemerisRuntime(paths, seedDb, keplerOnly, log);
        int exitCode = 0;
        var refreshed = new List<object>();
        foreach (string id in refresh)
        {
            Result<SampleSegment> result = await runtime.Updater.RefreshAsync(id, ct);
            refreshed.Add(result.IsOk
                ? new { Id = id, Ok = true, Rows = result.Value.Count, result.Value.SolutionId }
                : new { Id = id, Ok = false, result.Error.Code, result.Error.Message });
            if (!result.IsOk)
                exitCode = 1;
        }

        double jd = runtime.TimeScales.UtcToTdb(utc);
        var bodies = runtime.Bodies.Bodies.Select(b => runtime.Service.GetState(b.Id, jd) is { } s
            ? (object)new
            {
                b.Id,
                s.Center,
                Source = s.Source.ToString().ToLowerInvariant(),
                Accuracy = s.Accuracy.ToString(),
                s.SolutionId,
                DistanceAu = s.State.Radius,
                Position = new[] { s.State.X, s.State.Y, s.State.Z },
                Velocity = new[] { s.State.Vx, s.State.Vy, s.State.Vz },
            }
            : new { b.Id, Source = b.Moon?.Mode == MoonMode.Schematic ? "schematic" : "unavailable" });

        Console.WriteLine(JsonSerializer.Serialize(
            new
            {
                Utc = utc,
                JdTdb = jd,
                Seed = runtime.HasSeed,
                Catalogs = Catalogs(runtime),
                Refreshed = refreshed,
                Bodies = bodies,
            },
            Json));
        return exitCode;
    }

    /// <summary>설정, 네트워크, 갱신 대기열, 보존 정책의 상태를 출력한다. 요청을 보내거나 데이터를 지우지 않는다.</summary>
    public static async Task<int> StatusAsync(AppPaths paths, string? seedDb, ILogger log)
    {
        await using var runtime = new EphemerisRuntime(paths, seedDb, keplerOnly: false, log);
        RefreshConditions conditions = runtime.Conditions();
        Console.WriteLine(JsonSerializer.Serialize(
            new
            {
                Seed = runtime.HasSeed,
                Catalogs = Catalogs(runtime),
                Settings = runtime.Settings.Snapshot(),
                Network = new { runtime.Network.IsOnline, runtime.Network.IsMetered },
                Refresh = new
                {
                    conditions.FetchEnabled,
                    conditions.AllowMetered,
                    Queue = runtime.Scheduler.Queue(conditions.VisibleBodies).Select(b => b.Id),
                },
                RetentionDue = runtime.Retention.IsDue(),
                Missions = runtime.Bodies.Bodies
                    .Select(b => (b.Id, Visits: runtime.Missions.ForBody(b.Id)))
                    .Where(b => b.Visits.Count > 0)
                    .ToDictionary(b => b.Id, b => b.Visits.Select(v => $"{v.EventDate} {v.NameKo} ({v.EventType})")),
                Constellations = new { runtime.Constellations.Names.Count, WithKoreanName = runtime.Constellations.Names.Values.Count(n => n.Ko is not null) },
            },
            Json));
        return 0;
    }

    private static IEnumerable<object> Catalogs(EphemerisRuntime runtime) =>
        runtime.Imports.Select(i => new { i.File, Status = i.Status.ToString(), i.Errors });
}
