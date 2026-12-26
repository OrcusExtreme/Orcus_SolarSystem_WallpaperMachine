using System.Text.Encodings.Web;
using System.Text.Json;
using SystemBG.Core;
using SystemBG.Ephemeris;

namespace SystemBG.Host.Diagnostics;

internal static class DiagCommands
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>지정 시각의 전 천체 상태 벡터를 JSON으로 출력한다.</summary>
    /// <param name="refresh">먼저 Horizons에서 캐시를 받을 천체. 지정한 것만 요청한다.</param>
    public static async Task<int> EphemAsync(
        AppPaths paths, string? seedDb, DateTimeOffset utc, bool keplerOnly, IReadOnlyList<string> refresh, CancellationToken ct)
    {
        using var runtime = new EphemerisRuntime(paths, seedDb, keplerOnly);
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
                Catalogs = runtime.Imports.Select(i => new { i.File, Status = i.Status.ToString(), i.Errors }),
                Refreshed = refreshed,
                Bodies = bodies,
            },
            Json));
        return exitCode;
    }
}
