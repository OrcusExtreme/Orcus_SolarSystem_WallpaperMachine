using System.Text.Json.Nodes;
using Json.Schema;
using OrcusSolarSystemWallpaperMachine.Data.Catalog;
using OrcusSolarSystemWallpaperMachine.Data.Repositories;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Data.Tests;

/// <summary>T-DATA-002와 스키마 계약.</summary>
public sealed class CatalogTests : IDisposable
{
    private static readonly string Example = File.ReadAllText(Repo.PathOf("catalog", "examples", "voyager.plugin.json"));
    private static readonly JsonSchema Schema = JsonSchema.FromText(File.ReadAllText(Repo.PathOf("contracts", "catalog.schema.json")));

    private readonly TempData _temp = new();
    private readonly SystemDatabase _db;

    public CatalogTests() => _db = _temp.Open();

    public void Dispose()
    {
        _db.Dispose();
        _temp.Dispose();
    }

    private IReadOnlyList<CatalogImportResult> Import() => new CatalogImporter(_db).Import(TempData.CoreCatalog, _temp.UserCatalogs);

    private void WritePlugin(string name, string json) => File.WriteAllText(Path.Combine(_temp.UserCatalogs, name), json);

    private long Count(string where) => _db.Use(c => TempData.Long(c, $"SELECT count(*) FROM bodies WHERE {where}"));

    [Fact]
    public void Core_catalog_contains_the_v1_set()
    {
        Assert.Equal(CatalogImportStatus.Imported, Assert.Single(Import()).Status);

        Assert.Equal(18, Count("kind <> 'moon'"));
        Assert.Equal(15, Count("kind = 'moon'"));
        Assert.Equal(8, Count("kind = 'planet' AND radius_km IS NOT NULL AND mass_kg IS NOT NULL AND pole_ra_deg IS NOT NULL"));
        Assert.Equal(5, Count("kind = 'dwarf_planet'"));
        Assert.Equal(4, Count("kind = 'dwarf_candidate'"));
        Assert.Equal(9, _db.Use(c => TempData.Long(c, "SELECT count(*) FROM orbital_elements WHERE source = 'horizons_elements'")));

        // 문헌 출처를 확보하지 못한 값은 비워 둔다.
        Assert.Equal(1, Count("body_id = 'orcus' AND radius_km IS NULL AND mass_kg IS NULL"));

        BodyDescriptor orcus = new BodyRepository(_db).Find("orcus")!;
        Assert.Equal(("90482;", "DES=2004 DW;", "sun", 120.0), (orcus.HorizonsCommand, orcus.HorizonsAltCommand, orcus.CenterId, orcus.StepDays));
        Assert.Equal("ssb", new BodyRepository(_db).Find("sun")!.CenterId);
        Assert.Equal("earth", new BodyRepository(_db).Find("moon")!.CenterId);
    }

    [Fact]
    public void Unchanged_files_are_skipped_and_edits_are_picked_up()
    {
        WritePlugin("a.json", Example);
        Import();
        Assert.All(Import(), r => Assert.Equal(CatalogImportStatus.Unchanged, r.Status));

        WritePlugin("a.json", Example.Replace("보이저 1호", "보이저 일호", StringComparison.Ordinal));
        Assert.Equal([CatalogImportStatus.Unchanged, CatalogImportStatus.Imported], Import().Select(r => r.Status));
        Assert.Equal(1, Count("name_ko = '보이저 일호'"));
    }

    [Fact]
    public void Reimporting_the_core_keeps_user_bodies()
    {
        WritePlugin("a.json", Example);
        Import();
        _db.Use(c => { TempData.Run(c, "UPDATE settings SET value_json = '\"stale\"' WHERE key = 'catalog.core.sha256'"); return 0; });

        Assert.Equal([CatalogImportStatus.Imported, CatalogImportStatus.Unchanged], Import().Select(r => r.Status));

        Assert.Equal(3, Count("origin = 'user'"));
    }

    [Fact]
    public void Deleting_a_plugin_removes_its_bodies()
    {
        WritePlugin("a.json", Example);
        Import();
        File.Delete(Path.Combine(_temp.UserCatalogs, "a.json"));

        Import();

        Assert.Equal(0, Count("origin = 'user'"));
        WritePlugin("a.json", Example);
        Assert.Equal(CatalogImportStatus.Imported, Import()[1].Status);
    }

    [Fact]
    public void Two_plugins_cannot_claim_the_same_body()
    {
        WritePlugin("a.json", Example);
        WritePlugin("b.json", Example);

        Assert.Equal(
            [CatalogImportStatus.Imported, CatalogImportStatus.Imported, CatalogImportStatus.Rejected],
            Import().Select(r => r.Status));
    }

    [Fact]
    public void Plugin_with_only_elements_is_accepted()
    {
        WritePlugin("e.json", Mutate(b =>
        {
            b["ephemeris"]!.AsObject().Remove("horizons");
            b["ephemeris"]!["fallbackElements"] = Elements(e: 0.5, a: 3.0);
        }));

        CatalogImportResult result = Import()[1];
        Assert.True(result.Status == CatalogImportStatus.Imported, string.Join('\n', result.Errors));
        Assert.Single(new ElementsRepository(_db).GetElements("voyager1"));
    }

    [Fact]
    public void Schema_accepts_shipped_catalogs()
    {
        foreach (string path in new[] { TempData.CoreCatalog, Repo.PathOf("catalog", "examples", "voyager.plugin.json") })
        {
            EvaluationResults result = Evaluate(File.ReadAllText(path));
            Assert.True(result.IsValid, path + "\n" + string.Join('\n', result.Details.Where(d => d.Errors is not null)
                .SelectMany(d => d.Errors!.Select(e => $"{d.InstanceLocation}: {e.Value}"))));
        }
    }

    public static TheoryData<string, string, bool> InvalidPlugins => new()
    {
        // 이름, JSON, JSON Schema로도 걸러지는지 여부
        { "bad json", "{ \"schemaVersion\": 1, ", false },
        { "future schema", Example.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 2", StringComparison.Ordinal), true },
        { "duplicate json key", Example.Replace("\"id\": \"voyager1\",", "\"id\": \"voyager1\", \"id\": \"voyager9\",", StringComparison.Ordinal), false },
        { "duplicate id", Example.Replace("\"voyager2\"", "\"voyager1\"", StringComparison.Ordinal), false },
        { "core collision", Example.Replace("\"voyager1\"", "\"earth\"", StringComparison.Ordinal), false },
        { "bad id", Example.Replace("\"voyager1\"", "\"Voyager-1\"", StringComparison.Ordinal), true },
        { "unknown property", Mutate(b => b["script"] = "x"), true },
        { "long name", Mutate(b => b["name"]!["en"] = new string('x', 81)), true },
        { "long summary", Mutate(b => b["i18n"]!["ko"]!["summary"] = new string('가', 201)), true },
        { "control character", Mutate(b => b["i18n"]!["ko"]!["summary"] = "a\u0007b"), true },
        { "command injection", Mutate(b => b["ephemeris"]!["horizons"]!["command"] = "-31'&CENTER='0"), true },
        { "bad center", Mutate(b => b["ephemeris"]!["horizons"]!["center"] = "coord@399"), true },
        { "zero step", Mutate(b => b["ephemeris"]!["sampleStepDays"] = 0), true },
        { "infinite step", Example.Replace("\"sampleStepDays\": 10", "\"sampleStepDays\": 1e999", StringComparison.Ordinal), false },
        { "no source", Mutate(b => b["ephemeris"]!.AsObject().Remove("horizons")), true },
        { "negative eccentricity", Mutate(b => b["ephemeris"]!["fallbackElements"] = Elements(e: -0.1, a: 3)), true },
        { "zero axis", Mutate(b => b["ephemeris"]!["fallbackElements"] = Elements(e: 0.1, a: 0)), true },
        { "hyperbola with positive axis", Mutate(b => b["ephemeris"]!["fallbackElements"] = Elements(e: 1.5, a: 3)), false },
        { "negative radius", Mutate(b => b["physical"] = new JsonObject { ["radiusKm"] = -1 }), true },
        { "http link", Mutate(b => b["links"] = new JsonArray(new JsonObject { ["id"] = "x", ["url"] = "http://example.com/" })), true },
        { "script link", Mutate(b => b["links"] = new JsonArray(new JsonObject { ["id"] = "x", ["url"] = "javascript:alert(1)" })), true },
        { "bad color", Mutate(b => b["display"]!["color"] = "red"), true },
        { "unknown parent", Mutate(b => b["parent"] = "nibiru"), false },
        { "moon without orbit", Mutate(b => b["kind"] = "moon"), true },
        { "type mismatch", Mutate(b => b["name"] = 5), true },
        { "too large", Example + new string(' ', CatalogLoader.MaxFileBytes), false },
    };

    [Theory]
    [MemberData(nameof(InvalidPlugins))]
    public void Invalid_plugin_is_rejected_with_a_reason(string name, string json, bool schemaRejects)
    {
        WritePlugin("bad.json", json);
        WritePlugin("good.json", Mutate(b => b["id"] = "probe_ok", keepOthers: false));

        IReadOnlyList<CatalogImportResult> results = Import();

        CatalogImportResult bad = results.Single(r => r.File == "bad.json");
        Assert.Equal((name, CatalogImportStatus.Rejected), (name, bad.Status));
        Assert.NotEmpty(bad.Errors);
        Assert.All(bad.Errors, e => Assert.False(string.IsNullOrWhiteSpace(e)));
        Assert.Equal(CatalogImportStatus.Imported, results.Single(r => r.File == "good.json").Status);
        Assert.Equal(1, Count("origin = 'user'"));
        if (schemaRejects)
            Assert.False(Evaluate(json).IsValid);
    }

    private static EvaluationResults Evaluate(string json) =>
        Schema.Evaluate(JsonNode.Parse(json), new EvaluationOptions { OutputFormat = OutputFormat.List });

    private static JsonObject Elements(double e, double a) => new()
    {
        ["center"] = "sun", ["epochJdTdb"] = 2461200.5, ["aAu"] = a, ["e"] = e, ["iDeg"] = 10, ["nodeDeg"] = 20, ["argpDeg"] = 30,
        ["m0Deg"] = 40, ["nDegPerDay"] = 0.19,
    };

    private static string Mutate(Action<JsonObject> edit, bool keepOthers = true)
    {
        JsonNode root = JsonNode.Parse(Example)!;
        JsonArray bodies = root["bodies"]!.AsArray();
        while (!keepOthers && bodies.Count > 1)
            bodies.RemoveAt(1);
        edit(bodies[0]!.AsObject());
        return root.ToJsonString();
    }
}
