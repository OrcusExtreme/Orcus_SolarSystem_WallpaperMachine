using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jint;
using Jint.Runtime.Modules;
using SystemBG.Data;
using SystemBG.Data.Catalog;
using SystemBG.Data.Repositories;
using SystemBG.Data.Settings;
using SystemBG.Data.Tests;
using SystemBG.Ephemeris;
using SystemBG.Ephemeris.Kepler;
using SystemBG.Ephemeris.Time;
using SystemBG.Ipc;
using SystemBG.Tests;

namespace SystemBG.Ui.Tests;

/// <summary>화면의 실제 JS 모듈을 .NET 안에서 실행한다. 브라우저 기능(DOM, 캔버스)은 없다.</summary>
internal static class Js
{
    public static readonly string Root = Repo.PathOf("src", "ui", "js");

    private static readonly JsonSerializerOptions InputJson = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private const string Prelude = """
        import * as scale from './core/scale.js';
        import * as projection from './core/projection.js';
        import * as orbit from './core/orbit.js';
        import * as telemetry from './core/telemetry.js';
        import * as format from './core/format.js';
        import * as hit from './core/hit.js';
        import * as ipc from './core/ipc.js';
        import * as model from './core/model.js';
        import * as panel from './core/panel-model.js';
        import * as camera from './core/camera.js';
        import * as sizes from './core/sizes.js';
        import * as hud from './core/hud.js';
        import * as surfaces from './core/surfaces.js';
        import * as noise from './core/noise.js';
        import * as shaders from './render/shaders.js';
        import * as textures from './render/textures.js';
        import * as caches from './render/caches.js';
        import * as controls from './view/controls.js';

        const digits = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/';
        const values = new Map([...digits].map((c, i) => [c, i]));
        function toBytes(text) {
          const clean = text.replace(/=+$/, ''), out = new Uint8Array(Math.floor(clean.length * 3 / 4));
          let bits = 0, count = 0, at = 0;
          for (let i = 0; i < clean.length; i++) {
            bits = (bits << 6) | values.get(clean[i]);
            count += 6;
            if (count >= 8) { count -= 8; out[at++] = (bits >> count) & 255; }
          }
          return out;
        }

        """;

    // 모듈은 순수 함수뿐이라 스레드마다 엔진 하나를 다시 쓴다. 매번 만들면 테스트 시간이 대부분 준비에 든다.
    [ThreadStatic]
    private static Engine? _engine;

    private static int _runs;

    /// <param name="body">결과를 return하는 함수 본문. 입력은 <c>input</c>으로 받는다.</param>
    public static JsonNode Run(string body, object? input = null)
    {
        Engine engine = _engine ??= new Engine(o => o.EnableModules(new CachedLoader()).TimeoutInterval(TimeSpan.FromSeconds(30)));
        string name = $"test{Interlocked.Increment(ref _runs)}";
        engine.SetValue("inputJson", JsonSerializer.Serialize(input, InputJson));
        engine.Modules.Add(name, $"{Prelude}\nconst input = JSON.parse(inputJson);\nexport const result = JSON.stringify((() => {{\n{body}\n}})());");
        return JsonNode.Parse(engine.Modules.Import(name).Get("result").AsString())!;
    }
    public static double Number(string expression, object? input = null) => Run($"return {expression};", input).GetValue<double>();

    public static string Text(string expression, object? input = null) => Run($"return {expression};", input).GetValue<string>();
}

/// <summary>같은 파일을 테스트마다 다시 분석하지 않는다. 실행 상태는 엔진마다 새로 만든다.</summary>
internal sealed class CachedLoader : IModuleLoader
{
    private static readonly ConcurrentDictionary<string, Prepared<Acornima.Ast.Module>> Parsed = new();
    private readonly DefaultModuleLoader _files = new(Js.Root);

    public ResolvedSpecifier Resolve(string? referencingModuleLocation, ModuleRequest moduleRequest) => _files.Resolve(referencingModuleLocation, moduleRequest);

    public Module LoadModule(Engine engine, ResolvedSpecifier resolved) =>
        ModuleFactory.BuildSourceTextModule(engine, Parsed.GetOrAdd(resolved.Uri!.LocalPath, path => Engine.PrepareModule(File.ReadAllText(path), path)));
}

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
    private long _seq;

    /// <summary>Host가 화면에 보내는 카탈로그. 읽기만 한다.</summary>
    public static JsonObject Catalog => SharedCatalog.Value;

    public UiFixture()
    {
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
        Session = new UiSession(sources, json => Sent.Add(JsonNode.Parse(json)!.AsObject()), Time, "test");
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

    public static JsonObject ReadyPayload => new()
    {
        ["protocol"] = 1, ["role"] = "preview", ["webgl2"] = false, ["maxTextureSize"] = 0, ["dpr"] = 1,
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
        Receive("ui.ready", ReadyPayload);
        return [.. Sent];
    }

    public IEnumerable<JsonObject> Payloads(string type) => Sent.Where(m => m["type"]!.GetValue<string>() == type).Select(m => m["payload"]!.AsObject());

    public void Dispose()
    {
        _db.Dispose();
        _data.Dispose();
    }
}
