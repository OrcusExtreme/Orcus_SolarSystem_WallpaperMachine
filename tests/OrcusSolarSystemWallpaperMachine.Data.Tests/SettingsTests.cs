using System.Text.Json.Nodes;
using Json.Schema;
using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Core.Events;
using OrcusSolarSystemWallpaperMachine.Data.Catalog;
using OrcusSolarSystemWallpaperMachine.Data.Settings;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Data.Tests;

public sealed class SettingsTests : IDisposable
{
    private static readonly string SchemaText = File.ReadAllText(Repo.PathOf("contracts", "settings.schema.json"));

    private readonly TempData _temp = new();
    private readonly EventBus _bus = new();
    private readonly List<SettingsChanged> _events = [];
    private SystemDatabase _db;

    public SettingsTests()
    {
        _db = _temp.Open();
        _bus.Subscribe<SettingsChanged>(_events.Add);
    }

    public void Dispose()
    {
        _db.Dispose();
        _temp.Dispose();
    }

    private SettingsService Reopen()
    {
        _db.Dispose();
        _db = _temp.Open();
        return new SettingsService(_db, _bus);
    }

    private void Store(string key, string json) => _db.Use(c =>
    {
        TempData.Run(c, $"INSERT INTO settings(key, value_json, updated_utc) VALUES ('{key}', '{json}', '2026')");
        return 0;
    });

    [Fact]
    public void Fresh_install_returns_the_schema_defaults()
    {
        var settings = new SettingsService(_db);

        Assert.Equal("planets8", settings.Get<string>("view.preset"));
        Assert.Equal(85, settings.Get<int>("render.brightness"));
        Assert.True(settings.Get<bool>("data.fetchEnabled"));
        Assert.False(settings.Get<bool>("general.autostart"));
        Assert.Empty(settings.Corrected);
        Assert.Equal(JsonNode.Parse(SchemaText)!["properties"]!.AsObject().Count, settings.Snapshot().Count);
        Assert.Equal(0, _db.Use(c => TempData.Long(c, "SELECT count(*) FROM settings"))); // 기본값은 저장하지 않는다
    }

    [Fact]
    public void Changes_survive_a_restart_and_are_announced()
    {
        var settings = new SettingsService(_db, _bus);

        Result<IReadOnlyList<string>> result = settings.Patch(new JsonObject
        {
            ["view.preset"] = "deep", ["render.fpsCap"] = "display", ["layout.centerOffset"] = new JsonObject { ["x"] = 0.1, ["y"] = -0.3 },
            ["render.brightness"] = 85,
        });

        Assert.Equal(["view.preset", "render.fpsCap", "layout.centerOffset"], result.Value); // 그대로인 값은 알리지 않는다
        Assert.Equal(result.Value, Assert.Single(_events).Keys);
        SettingsService reopened = Reopen();
        Assert.Equal("deep", reopened.Get<string>("view.preset"));
        Assert.Equal("display", reopened.Get<string>("render.fpsCap"));
        Assert.Equal(-0.3, reopened.Snapshot()["layout.centerOffset"]!["y"]!.GetValue<double>());
    }

    [Theory]
    [InlineData("render.brightness", "101", "invalid_setting")]
    [InlineData("view.preset", "\"galaxy\"", "invalid_setting")]
    [InlineData("data.fetchEnabled", "null", "invalid_setting")]
    [InlineData("catalog.core.sha256", "\"x\"", "unknown_setting")]
    public void One_bad_value_rejects_the_whole_patch(string key, string json, string code)
    {
        var settings = new SettingsService(_db, _bus);

        Result<IReadOnlyList<string>> result = settings.Patch(new JsonObject { ["layers.grid"] = true, [key] = JsonNode.Parse(json) });

        Assert.Equal(code, result.Error!.Code);
        Assert.False(settings.Get<bool>("layers.grid"));
        Assert.Empty(_events);
        Assert.False(Reopen().Get<bool>("layers.grid"));
    }

    [Fact]
    public void Whole_numbers_written_as_decimals_are_stored_as_integers()
    {
        var settings = new SettingsService(_db);

        Assert.True(settings.Patch(JsonNode.Parse("""{ "render.brightness": 60.0, "render.fpsCap": 30.0 }""")!.AsObject()).IsOk);

        Assert.Equal(60, settings.Get<int>("render.brightness"));
        Assert.Equal(30, Reopen().Get<int>("render.fpsCap"));
    }

    [Fact]
    public void Invalid_stored_values_fall_back_to_defaults_and_are_reported()
    {
        Store("render.brightness", "9000");
        Store("view.preset", "\"deep\"");
        Store("future.setting", "{\"a\":1}");

        SettingsService settings = Reopen();

        Assert.Equal(["render.brightness"], settings.Corrected);
        Assert.Equal((85, "deep"), (settings.Get<int>("render.brightness"), settings.Get<string>("view.preset")));
        Assert.False(settings.Snapshot().ContainsKey("future.setting"));
        Assert.Equal(1, _db.Use(c => TempData.Long(c, "SELECT count(*) FROM settings WHERE key = 'future.setting'")));
        Assert.Empty(Reopen().Corrected);
    }

    [Fact]
    public void Reset_restores_defaults_without_touching_internal_keys()
    {
        new CatalogImporter(_db).Import(TempData.CoreCatalog);
        var settings = new SettingsService(_db, _bus);
        settings.Patch(new JsonObject { ["view.preset"] = "deep", ["layers.grid"] = true, ["render.iconDim"] = 0 });
        _events.Clear();

        Assert.Equal(["layers.grid"], settings.Reset("layers.grid").Value);
        Assert.Equal("deep", settings.Get<string>("view.preset"));
        Assert.Equal("unknown_setting", settings.Reset("catalog.core.sha256").Error!.Code);
        Assert.Equal(["render.iconDim", "view.preset"], settings.Reset().Value.Order());

        Assert.Equal(2, _events.Count);
        Assert.Equal("planets8", Reopen().Get<string>("view.preset"));
        Assert.Equal(CatalogImportStatus.Unchanged, new CatalogImporter(_db).Import(TempData.CoreCatalog)[0].Status);
    }

    [Fact]
    public void Returned_values_are_copies()
    {
        var settings = new SettingsService(_db);

        settings.Snapshot()["layout.centerOffset"]!["x"] = 0.2;
        settings.Get<JsonNode>("layout.centerOffset")["x"] = 0.2;

        Assert.Equal(0, settings.Snapshot()["layout.centerOffset"]!["x"]!.GetValue<int>());
    }

    /// <summary>내장 해석기는 이 파일이 쓰는 키워드만 다룬다. 표준 구현과 판정이 같아야 한다.</summary>
    [Fact]
    public void Built_in_validation_agrees_with_a_full_json_schema_validator()
    {
        JsonSchema schema = JsonSchema.FromText(SchemaText);
        var settings = new SettingsService(_db);
        string[] candidates =
        [
            "true", "false", "null", "0", "-1", "1", "15", "30", "45", "60", "60.0", "60.5", "100", "101", "0.3", "1e9", "1e400", "[]", "[30]", "{}",
            "\"\"", "\"auto\"", "\"off\"", "\"on\"", "\"display\"", "\"60\"", "\"Asia/Seoul\"", "\"Asia Seoul\"", "\"UTC\\n\"",
            """{"zoom":1,"x":0,"y":0}""", """{"zoom":1000,"x":-2000,"y":2.5}""", """{"zoom":0.4,"x":0,"y":0}""", """{"zoom":1,"x":0}""", "\"ctrl+alt+z\"",
            """{"x":0,"y":0}""", """{"x":0.3,"y":-0.3}""", """{"x":0.31,"y":0}""", """{"x":0}""", """{"x":0,"y":0,"z":0}""", """{"x":"0","y":0}""",
        ];

        var differences = new List<string>();
        int accepted = 0;
        foreach (string key in settings.Snapshot().Select(p => p.Key).ToArray())
        {
            foreach (string candidate in candidates)
            {
                string json = $"{{\"{key}\":{candidate}}}";
                bool actual = settings.Patch(JsonNode.Parse(json)!.AsObject()).IsOk;
                // JsonSchema.Net 7은 decimal 범위를 넘는 수에서 예외를 던진다. 어느 설정에도 허용되지 않는 값이다.
                bool expected = candidate != "1e400" && schema.Evaluate(JsonNode.Parse(json)).IsValid;
                accepted += actual ? 1 : 0;
                if (actual != expected)
                    differences.Add($"{json}: 내장 {actual}, 표준 {expected}");
            }
        }

        Assert.Empty(differences);
        Assert.InRange(accepted, 50, 400);
    }
}
