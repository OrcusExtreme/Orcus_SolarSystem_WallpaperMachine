using System.Text.Json.Nodes;
using OrcusSolarSystemWallpaperMachine.Data;
using OrcusSolarSystemWallpaperMachine.Data.Catalog;
using OrcusSolarSystemWallpaperMachine.Data.Repositories;
using OrcusSolarSystemWallpaperMachine.Data.Settings;
using OrcusSolarSystemWallpaperMachine.Data.Tests;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Time;
using OrcusSolarSystemWallpaperMachine.Ipc;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Ui.Tests;

/// <summary>실제 카탈로그와 케플러 폴백으로 만든 화면 세션. 네트워크를 쓰지 않는다.</summary>
internal sealed class UiFixture : IDisposable
{
    public const string Source = "https://" + UiMessageParser.Host + "/preview.html";

    private static readonly Lazy<JsonObject> SharedCatalog = new(() =>
    {
        using var ui = new UiFixture();
        ui.Ready();
        return ui.Payloads("host.catalog.sync").Single();
    });

    private readonly TempData _data = new();
    private readonly SystemDatabase _db;
    private readonly string _role;
    private long _seq;

    /// <summary>Host가 화면에 보내는 카탈로그. 읽기만 한다.</summary>
    public static JsonObject Catalog => SharedCatalog.Value;

    public UiFixture(UiRole role = UiRole.Preview)
    {
        _role = role.ToString().ToLowerInvariant();
        _db = _data.Open(Time);
        new CatalogImporter(_db).Import(TempData.CoreCatalog);
        new MissionImporter(_db).Import(Repo.PathOf("catalog", "missions.json"));
        TimeScales = new TimeScales(LeapSecondTable.Parse(File.ReadAllText(Repo.PathOf("catalog", "leap_seconds.json"))));
        Bodies = new BodyRepository(_db);
        var sun = new SunBarycenter(jd => EphemerisService.SampleSun(null, null, 30, jd));
        Ephemeris = new EphemerisService(Bodies, new KeplerPropagator(Bodies, new ElementsRepository(_db), sun));
        Clock = new SimClock(TimeScales, Time);
        Settings = new SettingsService(_db);
        var sources = new UiSources(
            Bodies, new BodyDetailRepository(_db), new MissionRepository(_db),
            ConstellationCatalog.Load(Repo.PathOf("catalog", "constellations_b1875.json")),
            ScalePresetCatalog.Load(Repo.PathOf("catalog", "scale_presets.json")), Settings, Ephemeris, Clock, TimeScales);
        Session = new UiSession(sources, json => Sent.Add(JsonNode.Parse(json)!.AsObject()), Time, "test", role);
        Session.Rejected += Rejected.Add;
    }

    public ManualTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero));

    public TimeScales TimeScales { get; }

    public BodyRepository Bodies { get; }

    public EphemerisService Ephemeris { get; }

    public SimClock Clock { get; }

    public SettingsService Settings { get; }

    public UiSession Session { get; }

    public List<JsonObject> Sent { get; } = [];

    public List<string> Rejected { get; } = [];

    public double Now => TimeScales.UtcToTdb(Time.GetUtcNow());

    public static JsonObject ReadyPayload => ReadyAs("preview");

    public static JsonObject ReadyAs(string role) => new()
    {
        ["protocol"] = 1, ["role"] = role, ["webgl2"] = false, ["maxTextureSize"] = 0, ["dpr"] = 1,
        ["viewport"] = new JsonObject { ["w"] = 1280, ["h"] = 740 }, ["uiBuild"] = "test",
    };

    public string Message(string type, JsonObject payload) => new JsonObject
    {
        ["v"] = 1, ["type"] = type, ["seq"] = ++_seq, ["ts"] = 0, ["replyTo"] = null, ["payload"] = payload,
    }.ToJsonString();

    public void Receive(string type, JsonObject payload) => Session.Receive(Source, Message(type, payload));

    /// <summary>화면이 준비됐을 때 받는 전체 상태.</summary>
    public IReadOnlyList<JsonObject> Ready()
    {
        Sent.Clear();
        Receive("ui.ready", ReadyAs(_role));
        return [.. Sent];
    }

    public IEnumerable<JsonObject> Payloads(string type) => Sent.Where(m => m["type"]!.GetValue<string>() == type).Select(m => m["payload"]!.AsObject());

    public void Dispose()
    {
        _db.Dispose();
        _data.Dispose();
    }
}
