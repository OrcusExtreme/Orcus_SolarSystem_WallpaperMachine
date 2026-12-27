using Microsoft.Data.Sqlite;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;

namespace OrcusSolarSystemWallpaperMachine.Data.Repositories;

/// <summary>cache.db의 Horizons 수신 샘플과 커버리지.</summary>
public sealed class SampleRepository(SystemDatabase db, TimeProvider? time = null) : IEphemerisCache
{
    // 마지막 접근 시각은 LRU 정리에만 쓰므로 하루에 한 번만 기록한다.
    private static readonly TimeSpan AccessResolution = TimeSpan.FromDays(1);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Dictionary<(string Body, string Center), DateTimeOffset> _accessed = [];

    public StoredSamples? TryRead(string bodyId, string center, SampleGrid grid) => db.Use(c =>
    {
        double half = grid.StepDays / 2;
        var data = new double[grid.Count * 6];
        int filled = 0;
        using (SqliteCommand command = c.Command(
            """
            SELECT jd_tdb, x, y, z, vx, vy, vz FROM cache.ephemeris_samples
            WHERE body_id = $body AND center = $center AND jd_tdb BETWEEN $from AND $to ORDER BY jd_tdb
            """,
            ("$body", bodyId), ("$center", center), ("$from", grid.JdStart - half), ("$to", grid.JdEnd + half)))
        using (SqliteDataReader r = command.ExecuteReader())
        {
            while (r.Read())
            {
                // 격자 간격이 바뀐 뒤의 낡은 행이 섞이면 신뢰하지 않는다.
                if (filled == grid.Count || Math.Abs(r.GetDouble(0) - grid.JdAt(filled)) > 1e-6)
                    return null;
                for (int k = 0; k < 6; k++)
                    data[filled * 6 + k] = r.GetDouble(k + 1);
                filled++;
            }
        }

        if (filled != grid.Count)
            return null;
        Touch(c, bodyId, center);
        return new StoredSamples(data, c.Scalar<string>(
            "SELECT solution_id FROM cache.ephemeris_coverage WHERE body_id = $body AND center = $center",
            ("$body", bodyId), ("$center", center)));
    });

    public EphemerisCoverage? GetCoverage(string bodyId, string center) => db.Use(c => c.Query(
        """
        SELECT jd_start, jd_end, step_days, solution_id, fetched_utc, expires_utc, blocked_until_utc
        FROM cache.ephemeris_coverage WHERE body_id = $body AND center = $center
        """,
        r => new EphemerisCoverage(
            bodyId, center, r.GetDouble(0), r.GetDouble(1), r.GetDouble(2), r.StringOrNull(3),
            SqliteExtensions.FromDbUtc(r.GetString(4)), SqliteExtensions.FromDbUtc(r.GetString(5)),
            r.StringOrNull(6) is { } until ? SqliteExtensions.FromDbUtc(until) : null),
        ("$body", bodyId), ("$center", center)).SingleOrDefault());

    public void Store(
        SampleSegment segment, SampleGrid grid, string payloadSha256, long runId, DateTimeOffset fetchedUtc, DateTimeOffset expiresUtc) =>
        db.InTransaction(c =>
        {
            // 궤도해나 간격이 다른 샘플이 한 세그먼트에 섞이면 불연속이 생긴다.
            c.Execute(
                """
                DELETE FROM cache.ephemeris_samples WHERE body_id = $body AND center = $center AND EXISTS (
                    SELECT 1 FROM cache.ephemeris_coverage v WHERE v.body_id = $body AND v.center = $center
                      AND (v.solution_id IS NOT $solution OR v.step_days <> $step))
                """,
                ("$body", segment.BodyId), ("$center", segment.Center), ("$solution", segment.SolutionId), ("$step", segment.StepDays));

            using SqliteCommand insert = c.Command(
                "INSERT OR REPLACE INTO cache.ephemeris_samples VALUES ($body, $center, $jd, $x, $y, $z, $vx, $vy, $vz, $run)",
                ("$body", segment.BodyId), ("$center", segment.Center), ("$run", runId),
                ("$jd", 0.0), ("$x", 0.0), ("$y", 0.0), ("$z", 0.0), ("$vx", 0.0), ("$vy", 0.0), ("$vz", 0.0));
            ReadOnlySpan<double> data = segment.Data.Span;
            string[] names = ["$x", "$y", "$z", "$vx", "$vy", "$vz"];
            for (int i = 0; i < grid.Count; i++)
            {
                insert.Parameters["$jd"].Value = grid.JdAt(i);
                for (int k = 0; k < 6; k++)
                    insert.Parameters[names[k]].Value = data[i * 6 + k];
                insert.ExecuteNonQuery();
            }

            c.Execute(
                """
                INSERT OR REPLACE INTO cache.ephemeris_coverage(body_id, center, jd_start, jd_end, step_days, source, solution_id,
                    payload_sha256, fetched_utc, expires_utc, last_access_utc, fetch_state, run_id)
                VALUES ($body, $center, $start, $end, $step, 'horizons', $solution, $sha, $fetched, $expires, $fetched, 'ok', $run)
                """,
                ("$body", segment.BodyId), ("$center", segment.Center), ("$start", grid.JdStart), ("$end", grid.JdEnd),
                ("$step", grid.StepDays), ("$solution", segment.SolutionId), ("$sha", payloadSha256),
                ("$fetched", fetchedUtc.ToDbUtc()), ("$expires", expiresUtc.ToDbUtc()), ("$run", runId));
        });

    public void Block(string bodyId, string center, double stepDays, long runId, DateTimeOffset nowUtc, DateTimeOffset untilUtc) =>
        db.Use(c => c.Execute(
            """
            INSERT INTO cache.ephemeris_coverage(body_id, center, jd_start, jd_end, step_days, source, payload_sha256,
                fetched_utc, expires_utc, fetch_state, blocked_until_utc, run_id)
            VALUES ($body, $center, 0, 0, $step, 'horizons', '', $now, $now, 'blocked', $until, $run)
            ON CONFLICT(body_id, center) DO UPDATE SET fetch_state = 'blocked', blocked_until_utc = $until
            """,
            ("$body", bodyId), ("$center", center), ("$step", stepDays), ("$now", nowUtc.ToDbUtc()),
            ("$until", untilUtc.ToDbUtc()), ("$run", runId)));

    // db.Use의 잠금 안에서만 호출한다.
    private void Touch(SqliteConnection c, string bodyId, string center)
    {
        DateTimeOffset now = _time.GetUtcNow();
        if (_accessed.TryGetValue((bodyId, center), out DateTimeOffset last) && (now - last).Duration() < AccessResolution)
            return;
        _accessed[(bodyId, center)] = now;
        c.Execute(
            "UPDATE cache.ephemeris_coverage SET last_access_utc = $now WHERE body_id = $body AND center = $center",
            ("$now", now.ToDbUtc()), ("$body", bodyId), ("$center", center));
    }
}
