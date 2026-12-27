using Microsoft.Data.Sqlite;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Time;

namespace OrcusSolarSystemWallpaperMachine.Data.Maintenance;

public sealed record RetentionLimits
{
    public TimeSpan Interval { get; init; } = TimeSpan.FromDays(30);
    public long MaxCacheBytes { get; init; } = 50 * 1024 * 1024;
    public TimeSpan AuditAge { get; init; } = TimeSpan.FromDays(90);
    public int AuditRows { get; init; } = 5000;
}

/// <param name="EvictedBodies">용량 상한 때문에 캐시를 비운 플러그인 천체.</param>
public sealed record RetentionReport(int SamplesDeleted, IReadOnlyList<string> EvictedBodies, int AuditRowsDeleted, long BytesBefore, long BytesAfter);

/// <summary>cache.db 보존 정책(§5.5.6). 월 1회 유휴 시간에 실행한다. 지워도 시드나 케플러로 위치가 나오므로 화면에는 영향이 없다.</summary>
public sealed class RetentionJob(
    SystemDatabase db, IBodyDirectory bodies, TimeScales timeScales, TimeProvider? time = null, RetentionLimits? limits = null)
{
    // 사용자 설정과 같은 표를 쓰지만 스키마에 없는 내부 키라서 설정 서비스에는 보이지 않는다.
    private const string LastRunKey = "maintenance.retention.lastRunUtc";

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly RetentionLimits _limits = limits ?? new RetentionLimits();

    /// <summary>한 번도 실행하지 않았거나 주기가 지났으면 true. 시계가 뒤로 가서 기록이 미래가 된 경우도 포함한다.</summary>
    public bool IsDue()
    {
        string? json = db.Use(c => c.Scalar<string>("SELECT value_json FROM settings WHERE key = $k", ("$k", LastRunKey)));
        if (json is null)
            return true;
        TimeSpan since = _time.GetUtcNow() - SqliteExtensions.FromDbUtc(json.Trim('"'));
        return since >= _limits.Interval || since < TimeSpan.Zero;
    }

    public RetentionReport Run()
    {
        DateTimeOffset now = _time.GetUtcNow();
        long before = db.Use(FileBytes);
        int samples = 0, audit = 0;
        var evicted = new List<string>();
        db.InTransaction(c =>
        {
            samples = TrimSamples(c, timeScales.UtcToTdb(now));
            audit = TrimAudit(c, now);
            while (UsedBytes(c) > _limits.MaxCacheBytes && EvictOldestPlugin(c, evicted) is { } removed)
                samples += removed;
            c.PutSetting(LastRunKey, $"\"{now.ToDbUtc()}\"", now);
        });

        // 두 PRAGMA는 트랜잭션 밖에서만 동작한다. incremental_vacuum은 한 행씩 진행하므로 끝까지 읽어야 한다.
        long after = db.Use(c =>
        {
            c.Query("PRAGMA cache.incremental_vacuum", _ => 0);
            c.Query("PRAGMA cache.wal_checkpoint(TRUNCATE)", _ => 0);
            return FileBytes(c);
        });
        return new RetentionReport(samples, evicted, audit, before, after);
    }

    private int TrimSamples(SqliteConnection c, double jdNow)
    {
        int deleted = 0;
        List<(string Body, string Center, double JdEnd)> coverage = c.Query(
            "SELECT body_id, center, jd_end FROM cache.ephemeris_coverage", r => (r.GetString(0), r.GetString(1), r.GetDouble(2)));
        foreach ((string id, string center, double jdEnd) in coverage)
        {
            if (bodies.Find(id) is not { } body)
            {
                deleted += DeleteBody(c, id);
                continue;
            }

            double from = jdNow - 2 * EphemerisCacheUpdater.Window(body).Back;
            deleted += c.Execute(
                "DELETE FROM cache.ephemeris_samples WHERE body_id = $body AND center = $center AND (jd_tdb < $from OR jd_tdb > $to)",
                ("$body", id), ("$center", center), ("$from", from), ("$to", jdEnd + 1e-6));
            double? first = c.Query(
                "SELECT min(jd_tdb) FROM cache.ephemeris_samples WHERE body_id = $body AND center = $center",
                r => r.DoubleOrNull(0), ("$body", id), ("$center", center))[0];

            // 차단 기록은 샘플이 없어도 남긴다. 지우면 막아 둔 천체를 다시 요청하게 된다.
            if (first is { } start)
            {
                c.Execute(
                    "UPDATE cache.ephemeris_coverage SET jd_start = max(jd_start, $start) WHERE body_id = $body AND center = $center",
                    ("$start", start), ("$body", id), ("$center", center));
            }
            else
            {
                c.Execute(
                    "DELETE FROM cache.ephemeris_coverage WHERE body_id = $body AND center = $center AND fetch_state <> 'blocked'",
                    ("$body", id), ("$center", center));
            }
        }

        return deleted;
    }

    private int TrimAudit(SqliteConnection c, DateTimeOffset now) => c.Execute(
        """
        DELETE FROM cache.fetch_audit_log WHERE started_utc < $cutoff
           OR run_id <= (SELECT run_id FROM cache.fetch_audit_log ORDER BY run_id DESC LIMIT 1 OFFSET $rows)
        """,
        ("$cutoff", (now - _limits.AuditAge).ToDbUtc()), ("$rows", _limits.AuditRows));

    /// <returns>지운 샘플 수. 비울 플러그인 천체가 더 없으면 null.</returns>
    private int? EvictOldestPlugin(SqliteConnection c, List<string> evicted)
    {
        string? oldest = c.Query(
                "SELECT body_id FROM cache.ephemeris_coverage WHERE fetch_state = 'ok' ORDER BY last_access_utc, body_id", r => r.GetString(0))
            .FirstOrDefault(id => bodies.Find(id) is { IsUserDefined: true });
        if (oldest is null)
            return null;
        evicted.Add(oldest);
        return DeleteBody(c, oldest);
    }

    private static int DeleteBody(SqliteConnection c, string bodyId)
    {
        c.Execute("DELETE FROM cache.ephemeris_coverage WHERE body_id = $body", ("$body", bodyId));
        return c.Execute("DELETE FROM cache.ephemeris_samples WHERE body_id = $body", ("$body", bodyId));
    }

    private static long FileBytes(SqliteConnection c) => c.Scalar<long>("PRAGMA cache.page_count") * c.Scalar<long>("PRAGMA cache.page_size");

    /// <summary>빈 페이지를 뺀 크기. 트랜잭션 안에서는 파일이 아직 줄지 않으므로 이 값으로 상한을 판단한다.</summary>
    private static long UsedBytes(SqliteConnection c) =>
        (c.Scalar<long>("PRAGMA cache.page_count") - c.Scalar<long>("PRAGMA cache.freelist_count")) * c.Scalar<long>("PRAGMA cache.page_size");
}
