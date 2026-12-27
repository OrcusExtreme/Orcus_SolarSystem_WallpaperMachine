using OrcusSolarSystemWallpaperMachine.Data.Catalog;
using OrcusSolarSystemWallpaperMachine.Data.Repositories;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Data.Tests;

public sealed class BodyDetailTests : IDisposable
{
    private readonly TempData _data = new();

    public void Dispose() => _data.Dispose();

    [Fact]
    public void Details_keep_unknown_values_empty()
    {
        using SystemDatabase db = _data.Open();
        new CatalogImporter(db).Import(TempData.CoreCatalog);

        Dictionary<string, BodyDetail> all = new BodyDetailRepository(db).All().ToDictionary(b => b.Id);

        Assert.Equal(33, all.Count);
        Assert.Equal(15, all.Values.Count(b => b.Moon is not null));
        foreach (string id in new[] { "orcus", "quaoar", "gonggong", "sedna" })
        {
            Assert.Null(all[id].Physical.RadiusKm);
            Assert.Null(all[id].Physical.MassKg);
        }

        Assert.NotNull(all["jupiter"].Physical.RadiusKm);
        Assert.Equal("orcus", all["vanth"].ParentId);
        Assert.Contains("kuiper", all["eris"].Presets);
        Assert.Equal(("암석 행성", "Terrestrial planet"), (all["mars"].ClassLabel, all["mars"].En.ClassLabel));
        Assert.All(all.Values, b => Assert.Equal(b.Badges.Count, b.En.Badges.Count));
    }

    [Fact]
    public void Scale_table_has_the_four_presets_in_order() => Assert.Equal(
        ["inner", "planets8", "kuiper", "deep"],
        ScalePresetCatalog.Load(Repo.PathOf("catalog", "scale_presets.json")).Presets.Select(p => p.Id));
}
