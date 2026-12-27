using OrcusSolarSystemWallpaperMachine.Data.Catalog;
using OrcusSolarSystemWallpaperMachine.Data.Maintenance;
using OrcusSolarSystemWallpaperMachine.Data.Repositories;
using OrcusSolarSystemWallpaperMachine.Data.Settings;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Time;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Data.Tests;

/// <summary>T-DATA-003: 창 밖 샘플 삭제, 감사 로그 상한, 용량 상한(LRU).</summary>
public sealed class RetentionTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

    private readonly TempData _temp = new();
    private readonly ManualTimeProvider _time = new(Now);
    private readonly TimeScales _scales = new(LeapSecondTable.Parse(File.ReadAllText(Repo.PathOf("catalog", "leap_seconds.json"))));
    private readonly SystemDatabase _db;
    private readonly BodyRepository _bodies;
    private readonly SampleRepository _cache;

    public RetentionTests()
    {
        File.Copy(Repo.PathOf("catalog", "examples", "voyager.plugin.json"), Path.Combine(_temp.UserCatalogs, "voyager.json"));
        _db = _temp.Open(_time);
        new CatalogImporter(_db, _time).Import(TempData.CoreCatalog, _temp.UserCatalogs);
        _bodies = new BodyRepository(_db);
        _cache = new SampleRepository(_db, _time);
    }

    public void Dispose()
    {
        _db.Dispose();
        _temp.Dispose();
    }

    private double JdNow => _scales.UtcToTdb(_time.GetUtcNow());

    private RetentionJob Job(RetentionLimits? limits = null) => new(_db, _bodies, _scales, _time, limits);

    private SampleGrid Fill(string bodyId, double back, double forward, double step)
    {
        SampleGrid grid = SampleGrid.Covering(JdNow - back, JdNow + forward, step);
        var data = new double[grid.Count * 6];
        for (int i = 0; i < data.Length; i++)
            data[i] = i;
        _cache.Store(
            new SampleSegment(bodyId, "sun", grid.JdStart, step, grid.Count, data, EphemerisSource.Horizons, AccuracyClass.Precise, "JPL"),
            grid, "sha", 1, _time.GetUtcNow(), _time.GetUtcNow().AddDays(30));
        return grid;
    }

    private long Count(string sql) => _db.Use(c => TempData.Long(c, "SELECT count(*) FROM cache." + sql));

    [Fact]
    public void Samples_older_than_twice_the_window_are_deleted()
    {
        SampleGrid grid = Fill("mars", back: 400, forward: 730, step: 5); // 뒤쪽 창은 60일
        double cutoff = JdNow - 120;
        int expected = Enumerable.Range(0, grid.Count).Count(i => grid.JdAt(i) < cutoff);

        RetentionReport report = Job().Run();

        Assert.Equal(expected, report.SamplesDeleted);
        EphemerisCoverage coverage = _cache.GetCoverage("mars", "sun")!;
        Assert.InRange(coverage.JdStart, cutoff, cutoff + 5);
        Assert.Equal(grid.JdEnd, coverage.JdEnd);
        // 남은 구간은 그대로 읽힌다.
        SampleGrid rest = SampleGrid.Covering(coverage.JdStart, coverage.JdEnd, 5);
        Assert.Equal((grid.Count - expected) * 6.0 - 1 + expected * 6, _cache.TryRead("mars", "sun", rest)!.Data[^1]);
        Assert.Equal(0, Job().Run().SamplesDeleted);
    }

    [Fact]
    public void Samples_outside_the_recorded_coverage_and_of_removed_bodies_are_deleted()
    {
        Fill("mars", 60, 730, 5);
        SampleGrid shorter = Fill("mars", 60, 300, 5); // 더 짧은 구간으로 다시 받으면 뒤쪽 행이 남는다
        Fill("voyager1", 30, 365, 10);
        File.Delete(Path.Combine(_temp.UserCatalogs, "voyager.json"));
        new CatalogImporter(_db, _time).Import(TempData.CoreCatalog, _temp.UserCatalogs);
        _bodies.Reload();

        Job().Run();

        Assert.Equal(shorter.Count, Count("ephemeris_samples"));
        Assert.Equal(1, Count("ephemeris_coverage"));
    }

    [Fact]
    public void Blocked_bodies_stay_blocked()
    {
        _cache.Block("orcus", "sun", 120, 1, Now, Now.AddDays(7));

        Job().Run();

        Assert.Equal(Now.AddDays(7), _cache.GetCoverage("orcus", "sun")!.BlockedUntilUtc);
    }

    [Fact]
    public void Audit_log_keeps_ninety_days_and_a_maximum_number_of_rows()
    {
        var audit = new FetchAuditRepository(_db);
        void Append(double daysAgo, int count)
        {
            for (int i = 0; i < count; i++)
            {
                DateTimeOffset at = Now.AddDays(-daysAgo);
                audit.Append(new FetchAuditEntry(at, at, "orcus", "horizons.vectors", "{}", 1, "ok"));
            }
        }

        Append(91, 3);
        Append(89, 5);
        Append(1, 7);

        Assert.Equal(3, Job().Run().AuditRowsDeleted);
        Assert.Equal(12, Count("fetch_audit_log"));
        Assert.Equal(2, Job(new RetentionLimits { AuditRows = 10 }).Run().AuditRowsDeleted);
        Assert.Equal(3, Count("fetch_audit_log WHERE started_utc < '2026-12-01'"));
    }

    [Fact]
    public void Least_recently_used_plugin_bodies_are_evicted_until_the_cache_fits()
    {
        // 창 안의 행 수가 충분하도록 간격을 줄인다. 천체마다 수백 KB가 된다.
        SampleGrid grid = Fill("voyager1", 30, 365, 0.1);
        Fill("voyager2", 30, 365, 0.1);
        Fill("orcus", 700, 3600, 1);
        _time.Advance(TimeSpan.FromDays(2));
        Assert.NotNull(_cache.TryRead("voyager1", "sun", grid)); // voyager2가 더 오래 쓰이지 않은 천체가 된다
        long before = CacheFileBytes();

        RetentionReport report = Job(new RetentionLimits { MaxCacheBytes = before * 7 / 10 }).Run();

        Assert.Equal(["voyager2"], report.EvictedBodies);
        Assert.Null(_cache.GetCoverage("voyager2", "sun"));
        Assert.NotNull(_cache.GetCoverage("voyager1", "sun"));
        Assert.True(report.BytesAfter <= before * 7 / 10, $"{report.BytesBefore} → {report.BytesAfter}");
        Assert.True(CacheFileBytes() <= before * 7 / 10, $"파일이 줄지 않았습니다: {before} → {CacheFileBytes()}");

        // 코어 천체는 상한을 넘어도 지우지 않는다.
        Assert.Equal(["voyager1"], Job(new RetentionLimits { MaxCacheBytes = 1 }).Run().EvictedBodies);
        Assert.NotNull(_cache.GetCoverage("orcus", "sun"));
    }

    [Fact]
    public void Job_is_due_monthly_and_after_the_clock_moved_back()
    {
        RetentionJob job = Job();
        Assert.True(job.IsDue());

        job.Run();
        Assert.False(job.IsDue());
        _time.Advance(TimeSpan.FromDays(29));
        Assert.False(job.IsDue());
        _time.Advance(TimeSpan.FromDays(1));
        Assert.True(job.IsDue());

        job.Run();
        _time.ShiftWallClock(TimeSpan.FromDays(-3650));
        Assert.True(job.IsDue());
        Assert.Empty(new SettingsService(_db).Corrected); // 내부 키는 사용자 설정으로 취급하지 않는다
    }

    // 체크포인트가 끝나면 WAL은 비어 있어야 한다.
    private long CacheFileBytes()
    {
        _db.Use(c => { TempData.Run(c, "PRAGMA cache.wal_checkpoint(TRUNCATE)"); return 0; });
        Assert.Equal(0, new FileInfo(_temp.CacheDb + "-wal").Length);
        return new FileInfo(_temp.CacheDb).Length;
    }
}
