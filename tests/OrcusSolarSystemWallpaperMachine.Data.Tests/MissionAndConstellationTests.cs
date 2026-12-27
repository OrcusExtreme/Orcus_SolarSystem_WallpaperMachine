using System.Text.Json.Nodes;
using Json.Schema;
using OrcusSolarSystemWallpaperMachine.Data.Catalog;
using OrcusSolarSystemWallpaperMachine.Data.Repositories;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Data.Tests;

public sealed class MissionTests : IDisposable
{
    private static readonly string Shipped = Repo.PathOf("catalog", "missions.json");

    private readonly TempData _temp = new();
    private readonly SystemDatabase _db;

    public MissionTests()
    {
        _db = _temp.Open();
        new CatalogImporter(_db).Import(TempData.CoreCatalog);
    }

    public void Dispose()
    {
        _db.Dispose();
        _temp.Dispose();
    }

    private long Count(string table) => _db.Use(c => TempData.Long(c, $"SELECT count(*) FROM {table}"));

    [Fact]
    public void Shipped_missions_match_the_contract_and_are_imported_once()
    {
        JsonSchema schema = JsonSchema.FromText(File.ReadAllText(Repo.PathOf("contracts", "missions.schema.json")));
        EvaluationResults result = schema.Evaluate(JsonNode.Parse(File.ReadAllText(Shipped)), new EvaluationOptions { OutputFormat = OutputFormat.List });
        Assert.True(result.IsValid, string.Join('\n', result.Details.Where(d => d.Errors is not null).SelectMany(d => d.Errors!.Select(e => $"{d.InstanceLocation}: {e.Value}"))));

        Assert.Equal(CatalogImportStatus.Imported, new MissionImporter(_db).Import(Shipped).Status);
        Assert.Equal(CatalogImportStatus.Unchanged, new MissionImporter(_db).Import(Shipped).Status);

        Assert.Equal((9, 15), (Count("missions"), Count("body_missions")));
    }

    [Fact]
    public void Visits_are_listed_in_order_and_unknown_values_stay_empty()
    {
        new MissionImporter(_db).Import(Shipped);
        var missions = new MissionRepository(_db);

        Assert.Equal(
            [("voyager_1", "1979-03-05"), ("voyager_2", "1979-07-09"), ("new_horizons", "2007-02-28"), ("juno", "2016-07")],
            missions.ForBody("jupiter").Select(v => (v.MissionId, v.EventDate)));
        MissionVisit pluto = Assert.Single(missions.ForBody("pluto"));
        Assert.Equal(("New Horizons", "flyby", "2006-01-19", null), (pluto.NameEn, pluto.EventType, pluto.LaunchDate, pluto.Status));
        Assert.All(missions.ForBody("mercury"), v => Assert.Equal("completed", v.Status));
        Assert.Empty(missions.ForBody("orcus"));
    }

    /// <summary>천체가 카탈로그에서 빠졌다 돌아오면 사건이 연쇄 삭제되므로, 임무 파일이 그대로여도 다시 넣어야 한다.</summary>
    [Fact]
    public void Missions_are_imported_again_when_the_core_catalog_changed()
    {
        new MissionImporter(_db).Import(Shipped);
        _db.Use(c =>
        {
            TempData.Run(c, "DELETE FROM body_missions; UPDATE settings SET value_json = '\"other\"' WHERE key = 'catalog.core.sha256'");
            return 0;
        });

        Assert.Equal(CatalogImportStatus.Imported, new MissionImporter(_db).Import(Shipped).Status);
        Assert.Equal(15, Count("body_missions"));
    }

    [Theory]
    [InlineData("\"body\": \"pluto\"", "\"body\": \"nibiru\"")]
    [InlineData("\"event\": \"rover\"", "\"event\": \"hover\"")]
    [InlineData("\"date\": \"2015-07-14\"", "\"date\": \"2015-02-30\"")]
    [InlineData("\"date\": \"2015-07-14\"", "\"date\": null")]
    [InlineData("\"schemaVersion\": 1", "\"schemaVersion\": 2")]
    [InlineData("\"id\": \"juno\"", "\"id\": \"dawn\"")]
    [InlineData("\"missions\": [", "\"missions\": 5, \"x\": [")]
    public void Broken_file_is_refused_and_the_old_data_kept(string find, string replace)
    {
        new MissionImporter(_db).Import(Shipped);
        string path = Path.Combine(_temp.Dir, "missions.json");
        string text = File.ReadAllText(Shipped);
        Assert.Contains(find, text, StringComparison.Ordinal);
        File.WriteAllText(path, text.Replace(find, replace, StringComparison.Ordinal));

        Assert.Throws<InvalidDataException>(() => new MissionImporter(_db).Import(path));

        Assert.Equal((9, 15), (Count("missions"), Count("body_missions")));
    }
}

public sealed class ConstellationTests : IDisposable
{
    private static readonly string Shipped = Repo.PathOf("catalog", "constellations_b1875.json");
    private readonly TempData _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void All_88_constellations_have_a_latin_name_and_an_area()
    {
        ConstellationCatalog catalog = ConstellationCatalog.Load(Shipped);

        Assert.Equal((88, 357), (catalog.Names.Count, catalog.Boundaries.Count));
        Assert.Equal(new ConstellationName("Sextans", "육분의자리"), catalog.Names["Sex"]);
        Assert.Null(catalog.Names["Oct"].Ko); // 국문 이름의 출처를 찾지 못했다
        Assert.Equal(53, catalog.Names.Values.Count(n => n.Ko is not null));
        Assert.Equal(53, catalog.Names.Values.Where(n => n.Ko is not null).Select(n => n.Ko).Distinct().Count());
    }

    /// <summary>경계에서 충분히 떨어진 밝은 별(B1875 근사 좌표)로 표의 순서와 열 해석을 확인한다.</summary>
    [Theory]
    [InlineData("북극", 0, 90, "UMi")]
    [InlineData("남극", 12, -90, "Oct")]
    [InlineData("베텔게우스", 5.81, 7.4, "Ori")]
    [InlineData("시리우스", 6.65, -16.5, "CMa")]
    [InlineData("베가", 18.55, 38.7, "Lyr")]
    [InlineData("안타레스", 16.37, -26.2, "Sco")]
    [InlineData("포말하우트", 22.84, -30.3, "PsA")]
    [InlineData("스피카", 13.31, -10.5, "Vir")]
    public void Boundaries_are_read_top_down(string star, double raHours, double decDeg, string expected)
    {
        ConstellationBoundary found = ConstellationCatalog.Load(Shipped).Boundaries
            .First(b => decDeg >= b.DecFromDeg && raHours >= b.RaFromH && raHours < b.RaToH);

        Assert.Equal((star, expected), (star, found.Abbreviation));
    }

    [Theory]
    [InlineData("B1875.0", "J2000.0")]
    [InlineData("[0,24,-90,\"Oct\"]", "[0,24,-89,\"Oct\"]")]
    [InlineData("[0,24,-90,\"Oct\"]", "[0,24,-90,\"Xyz\"]")]
    [InlineData("[0,24,88,\"UMi\"]", "[24,0,88,\"UMi\"]")]
    [InlineData("[0,24,88,\"UMi\"]", "[0,24]")]
    [InlineData("\"boundaries\"", "\"borders\"")]
    public void Broken_file_is_refused(string find, string replace)
    {
        string text = File.ReadAllText(Shipped);
        Assert.Contains(find, text, StringComparison.Ordinal);
        string path = Path.Combine(_temp.Dir, "constellations.json");
        File.WriteAllText(path, text.Replace(find, replace, StringComparison.Ordinal));

        Assert.Throws<InvalidDataException>(() => ConstellationCatalog.Load(path));
    }
}
