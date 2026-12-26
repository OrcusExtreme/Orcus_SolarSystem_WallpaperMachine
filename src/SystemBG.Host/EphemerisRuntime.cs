using SystemBG.Core;
using SystemBG.Data;
using SystemBG.Data.Catalog;
using SystemBG.Data.Repositories;
using SystemBG.Ephemeris;
using SystemBG.Ephemeris.Horizons;
using SystemBG.Ephemeris.Kepler;
using SystemBG.Ephemeris.Time;

namespace SystemBG.Host;

/// <summary>DB, 카탈로그, 천체력 엔진의 조립.</summary>
internal sealed class EphemerisRuntime : IDisposable
{
    private readonly SystemDatabase _db;
    private readonly SampleRepository _cache;
    private readonly HorizonsClient _client;

    /// <param name="keplerOnly">캐시와 시드를 쓰지 않고 오프라인 폴백만 사용한다(진단용).</param>
    public EphemerisRuntime(AppPaths paths, string? seedDb, bool keplerOnly)
    {
        TimeScales = new TimeScales(LeapSecondTable.Parse(File.ReadAllText(Path.Combine(paths.CatalogDir, "leap_seconds.json"))));
        _db = SystemDatabase.Open(paths.AppDb, paths.CacheDb, seedDb ?? paths.SeedDb);
        try
        {
            Imports = new CatalogImporter(_db).Import(Path.Combine(paths.CatalogDir, "core.catalog.json"), paths.UserCatalogDir);
            Bodies = new BodyRepository(_db);
            _cache = new SampleRepository(_db);
            ISampleStore? cache = keplerOnly ? null : _cache;
            ISampleStore? seed = keplerOnly ? null : new SeedReader(_db);
            double sunStep = Bodies.Find("sun")!.StepDays;
            var sun = new SunBarycenter(jd => EphemerisService.SampleSun(cache, seed, sunStep, jd));
            Service = new EphemerisService(Bodies, new KeplerPropagator(Bodies, new ElementsRepository(_db), sun), cache, seed);
            _client = new HorizonsClient(HorizonsClient.CreateHttpClient(), new FetchAuditRepository(_db));
            Updater = new EphemerisCacheUpdater(Bodies, _cache, _client, TimeScales, TimeProvider.System);
        }
        catch
        {
            _db.Dispose();
            throw;
        }
    }

    public TimeScales TimeScales { get; }

    public BodyRepository Bodies { get; }

    public EphemerisService Service { get; }

    public EphemerisCacheUpdater Updater { get; }

    public IReadOnlyList<CatalogImportResult> Imports { get; }

    public bool HasSeed => _db.HasSeed;

    public void Dispose()
    {
        _client.Dispose();
        _db.Dispose();
    }
}
