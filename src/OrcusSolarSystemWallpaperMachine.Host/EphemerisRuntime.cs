using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Core.Events;
using OrcusSolarSystemWallpaperMachine.Core.Logging;
using OrcusSolarSystemWallpaperMachine.Data;
using OrcusSolarSystemWallpaperMachine.Data.Catalog;
using OrcusSolarSystemWallpaperMachine.Data.Maintenance;
using OrcusSolarSystemWallpaperMachine.Data.Repositories;
using OrcusSolarSystemWallpaperMachine.Data.Settings;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Time;
using OrcusSolarSystemWallpaperMachine.Host.Diagnostics;
using Serilog;
using Serilog.Events;

namespace OrcusSolarSystemWallpaperMachine.Host;

/// <summary>
/// DB, 카탈로그, 설정, 천체력 엔진의 조립. <see cref="Scheduler"/>는 만들기만 하고 시작하지 않는다.
/// 상주 프로그램만 <see cref="RefreshScheduler.Start"/>를 부르고, 쉬는 동안에는 <see cref="PolicyAllows"/>로 막는다.
/// </summary>
internal sealed class EphemerisRuntime : IAsyncDisposable
{
    private readonly SystemDatabase _db;
    private readonly HorizonsClient _client;
    private volatile bool _policyAllows = true;

    /// <param name="keplerOnly">캐시와 시드를 쓰지 않고 오프라인 폴백만 사용한다(진단용).</param>
    public EphemerisRuntime(AppPaths paths, string? seedDb, bool keplerOnly, ILogger log)
    {
        TimeProvider time = TimeProvider.System;
        IEventBus bus = Bus = new EventBus(ex => log.Event(LogEventLevel.Error, "bus.handler.fail", ex));
        TimeScales = new TimeScales(LeapSecondTable.Parse(File.ReadAllText(Path.Combine(paths.CatalogDir, "leap_seconds.json"))));
        Constellations = ConstellationCatalog.Load(Path.Combine(paths.CatalogDir, "constellations_b1875.json"));
        Links = LinkAllowlist.Load(Path.Combine(paths.CatalogDir, "link_allowlist.json"));
        _db = SystemDatabase.Open(paths.AppDb, paths.CacheDb, seedDb ?? paths.SeedDb);
        try
        {
            IReadOnlyList<CatalogImportResult> bodies = new CatalogImporter(_db).Import(
                Path.Combine(paths.CatalogDir, "core.catalog.json"), paths.UserCatalogDir);
            CatalogImportResult missions = new MissionImporter(_db).Import(Path.Combine(paths.CatalogDir, "missions.json"));
            Imports = [bodies[0], missions, .. bodies.Skip(1)];
            Settings = new SettingsService(_db, bus);
            RuntimeLog.Startup(log, _db, Imports.Take(2), Imports.Skip(2), Settings);

            Bodies = new BodyRepository(_db);
            Details = new BodyDetailRepository(_db);
            Missions = new MissionRepository(_db);
            var samples = new SampleRepository(_db);
            ISampleStore? cache = keplerOnly ? null : samples;
            ISampleStore? seed = keplerOnly ? null : new SeedReader(_db);
            double sunStep = Bodies.Find("sun")!.StepDays;
            var sun = new SunBarycenter(jd => EphemerisService.SampleSun(cache, seed, sunStep, jd));
            Service = new EphemerisService(Bodies, new KeplerPropagator(Bodies, new ElementsRepository(_db), sun), cache, seed);

            var audit = new LoggedFetchAudit(new FetchAuditRepository(_db), log);
            _client = new HorizonsClient(HorizonsClient.CreateHttpClient(), audit);
            RuntimeLog.Subscribe(log, bus, _client.Breaker);
            Updater = new EphemerisCacheUpdater(Bodies, samples, _client, TimeScales, time);
            Scheduler = new RefreshScheduler(Bodies, Updater, Network, _client.Breaker, audit, Conditions, bus, time);
            bus.Subscribe<SettingsChanged>(e =>
            {
                if (e.Keys.Any(k => k is SettingKeys.FetchEnabled or SettingKeys.MeteredFetch))
                    Scheduler.Reschedule();
            });
            Retention = new RetentionJob(_db, Bodies, TimeScales);
        }
        catch
        {
            _db.Dispose();
            throw;
        }
    }

    public IEventBus Bus { get; }

    /// <summary>정책상 자료를 받아도 되는가. 스케줄러가 요청 직전마다 읽는다.</summary>
    public bool PolicyAllows
    {
        get => _policyAllows;
        set => _policyAllows = value;
    }

    public TimeScales TimeScales { get; }

    public ConstellationCatalog Constellations { get; }

    public LinkAllowlist Links { get; }

    public BodyRepository Bodies { get; }

    public BodyDetailRepository Details { get; }

    public MissionRepository Missions { get; }

    public SettingsService Settings { get; }

    public EphemerisService Service { get; }

    public EphemerisCacheUpdater Updater { get; }

    public INetworkStatus Network { get; } = new WindowsNetworkStatus();

    public RefreshScheduler Scheduler { get; }

    public RetentionJob Retention { get; }

    /// <summary>코어 카탈로그, 탐사 임무, 사용자 파일 순.</summary>
    public IReadOnlyList<CatalogImportResult> Imports { get; }

    public bool HasSeed => _db.HasSeed;

    public RefreshConditions Conditions() => new(
        Settings.Get<bool>(SettingKeys.FetchEnabled),
        Settings.Get<bool>(SettingKeys.MeteredFetch),
        PolicyAllows,
        Bodies.VisibleIn(Settings.Get<string>(SettingKeys.Preset)));

    public async ValueTask DisposeAsync()
    {
        await Scheduler.DisposeAsync();
        _client.Dispose();
        _db.Dispose();
    }
}
